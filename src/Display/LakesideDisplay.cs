using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Atmos;
using Microsoft.Win32.SafeHandles;

namespace AtmosTemps;

// Sole owner of the USB handle. It only receives a snapshot of the two
// LCD readings and never shares sensor handles with the sampling thread.
internal sealed class LakesideDisplay : IDisposable
{
    private const int Animation=1, Classic=2, Fallback=3;
    private sealed record Snapshot(Temperatures Values,long Stamp);
    private readonly AutoResetEvent wake=new(false);
    private readonly EventWaitHandle live;
    private readonly Thread worker;
    private readonly LakesideStatus metrics;
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private volatile Snapshot sample;
    private volatile bool stopping,paused,animated;
    internal volatile bool PerformanceHint;
    private volatile int angle=120,phase,frameRate=15,acceleration=0,activeBackend;
    internal volatile NamePlate Title=new(LcdName.Read());
    private volatile string issue="Connecting to LCD";
    private long lastFrame;
    internal int FrameRate
    {
        get => frameRate;
        set => frameRate=value is 15 or 24 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    internal int Rotation { get=>angle; set {angle=value;wake.Set();} }
    internal int Acceleration
    {
        get=>acceleration;
        set=>acceleration=RenderChoices.Current.Options.Exists(c=>c.Code==value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    private string Backend => RenderChoices.Current.ActiveName(activeBackend,acceleration);
    internal bool Paused { get=>paused; set {paused=value;wake.Set();} }
    internal bool Animated { get=>animated; set {animated=value;wake.Set();} }
    internal string Scene => phase switch {
        Animation=>$"Lakeside · {frameRate} fps target\nVillage and panel · {Backend}", Classic=>"Classic",
        Fallback=>"Classic · Lakeside retrying", _=>paused?"LCD paused":"Waiting for LCD"
    };
    internal string Problem => issue ?? (clock.ElapsedMilliseconds-Volatile.Read(ref lastFrame)>4000?
        "Waiting for LCD frame":null);

    internal LakesideDisplay(EventWaitHandle live,LakesideStatus metrics,bool animated)
    {
        this.live=live;
        this.metrics=metrics;
        this.animated=animated;
        worker=new Thread(Loop) {IsBackground=true,Name="AtmosTemps LCD"};
        worker.Start();
    }

    internal void Supply(double cpu,double gpu)
    {
        static int Degrees(double c) => c is >=0.5 and <=130 ?
            (int)Math.Round(c,MidpointRounding.AwayFromZero):0;
        var values=new Temperatures(Degrees(cpu),Degrees(gpu));
        if(values.Cpu==0 || values.Gpu==0)return;
        sample=new Snapshot(values,clock.ElapsedMilliseconds);
        if(phase!=Animation&&!paused)wake.Set();
    }

    private void Loop()
    {
        using var timer=new FrameTimer();
        try
        {
            while(!stopping)
            {
                if(paused || sample==null) { wake.WaitOne(); continue; }
                bool failed=false;
                issue="Connecting to LCD";
                try
                {
                    Guard.CheckService(true);
                    Guard.CheckProcesses();
                    using var panel=AtmosHid.Open();
                    Stream(panel,timer);
                }
                catch(Exception e) { failed=true; issue=e.GetBaseException().Message; }
                finally
                {
                    phase=0;
                    live.Reset();
                    metrics.Screen(0,0);
                }
                // Back off on disconnect. Sensor notifications cannot shorten
                // this interval or cause an LCD-open retry storm.
                if(failed&&!paused&&!stopping)
                {
                    long retry=clock.ElapsedMilliseconds+2000;
                    while(!stopping&&!paused)
                    {
                        long remaining=retry-clock.ElapsedMilliseconds;
                        if(remaining<=0)break;
                        wake.WaitOne((int)remaining);
                    }
                }
            }
        }
        finally { live.Reset(); }
    }

    private void Stream(AtmosHid panel,FrameTimer timer)
    {
        LakesideRenderer renderer=null;
        ControlLink link=null;
        FrameStream classic=null;
        long nextKeep=0,nextGuard=0,retry=0,nextLink=0;
        double next=0;
        string rendererError=null;
        void EndAnimation()
        {
            link?.Dispose(); link=null;
            renderer?.Dispose(); renderer=null;
        }
        void Sent(int scene,string problem)
        {
            Volatile.Write(ref lastFrame,clock.ElapsedMilliseconds);
            if(phase==0)live.Set();
            phase=scene;
            issue=problem;
        }
        try
        {
            while(!stopping&&!paused)
            {
                long now=clock.ElapsedMilliseconds;
                if(now>=nextGuard)
                {
                    Guard.CheckService(true);
                    nextGuard=now+1000;
                }
                int rotation=angle;
                if(!animated) { retry=0; rendererError=null; }
                if(renderer!=null && (!animated || renderer.Rotation!=rotation)) EndAnimation();
                var current=sample;
                var values=now-current.Stamp<3500 ? current.Values : default;
                if(animated && now>=retry)
                {
                    try
                    {
                        if(renderer==null)
                        {
                            renderer=new LakesideRenderer(rotation,acceleration,PerformanceHint);
                            if(stopping||paused)break;
                            classic=null;
                            nextKeep=0;
                            nextLink=0;
                            next=clock.Elapsed.TotalMilliseconds;
                            current=sample;
                            values=clock.ElapsedMilliseconds-current.Stamp<3500?current.Values:default;
                        }
                        if(link==null && now>=nextLink)
                        {
                            try { link=ControlLink.Host(); }
                            catch(Exception e) when(e is IOException or UnauthorizedAccessException or TimeoutException)
                            { nextLink=now+5000; }
                        }
                        renderer.SetScheduling(PerformanceHint);
                        renderer.SetTitle(Title);
                        renderer.Render(values,link,acceleration);
                    }
                    catch(Exception e)
                    {
                        rendererError="Lakeside retry · "+e.GetBaseException().Message;
                        EndAnimation();
                        retry=clock.ElapsedMilliseconds+15000;
                    }
                }
                if(stopping||paused)break;
                if(renderer!=null)
                {
                    long rendered=clock.ElapsedMilliseconds;
                    bool keep=rendered>=nextKeep;
                    if(keep) { panel.KeepAlive(); nextKeep=rendered+2800; }
                    panel.SendFrame(renderer.Jpeg,renderer.Length);
                    renderer.Report(link,values);
                    activeBackend=renderer.Backend;
                    Sent(Animation,null);

                    // Anchor to a fixed cadence. Keep drawing after a scheduling
                    // stall, skipping elapsed slots rather than dumping a burst.
                    // Change cadence at a frame boundary without restarting the
                    // village, resetting climate timers or touching sensor polling.
                    double frameMs=1000.0/frameRate;
                    next+=frameMs;
                    double finished=clock.Elapsed.TotalMilliseconds;
                    long skipped=finished>next+frameMs?
                        (long)Math.Floor((finished-next)/frameMs):0;
                    next+=skipped*frameMs;
                    metrics.Screen(renderer.Pid,Animation,true,keep,skipped,activeBackend,frameRate);
                    timer.Wait(next-clock.Elapsed.TotalMilliseconds);
                }
                else
                {
                    if(values.Cpu==0)throw new IOException("Waiting for fresh LCD data.");
                    classic??=new FrameStream(panel);
                    bool sent=classic.Update(values,rotation,clock.ElapsedMilliseconds);
                    int scene=rendererError==null?Classic:Fallback;
                    if(sent)Sent(scene,rendererError);
                    else { phase=scene; issue=rendererError; }
                    metrics.Screen(0,scene,sent);
                    wake.WaitOne(1000);
                }
            }
        }
        finally { EndAnimation(); }
    }

    public void Dispose()
    {
        stopping=true;
        wake.Set();
        worker.Join();
        wake.Dispose();
    }

    // Private high-resolution timer. No busy wait or system-wide timer changes.
    private sealed class FrameTimer : IDisposable
    {
        [DllImport("kernel32.dll",ExactSpelling=true)]
        private static extern SafeWaitHandle CreateWaitableTimerExW(IntPtr a,IntPtr n,uint flags,uint rights);
        [DllImport("kernel32.dll")]
        private static extern bool SetWaitableTimer(SafeWaitHandle h,ref long due,int period,IntPtr cb,IntPtr arg,bool resume);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(SafeWaitHandle h,uint ms);
        private readonly SafeWaitHandle handle=CreateWaitableTimerExW(IntPtr.Zero,IntPtr.Zero,2,0x100002);
        internal void Wait(double ms)
        {
            if(ms<=0)return;
            long due=-(long)Math.Ceiling(ms*10000);
            if(handle.IsInvalid||!SetWaitableTimer(handle,ref due,0,IntPtr.Zero,IntPtr.Zero,false))
                Thread.Sleep((int)Math.Ceiling(ms));
            else if(WaitForSingleObject(handle,1000)!=0)throw new IOException("LCD frame timer timed out.");
        }
        public void Dispose()=>handle.Dispose();
    }
}
