using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using Atmos;

namespace AtmosTemps;

// A single request is outstanding at a time. The LCD thread blocks on the
// pipe, without spawning a thread-pool work item for every buffered read.
internal sealed class LakesideRenderer : IDisposable
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Lakeside");
    private readonly Process child;
    private readonly Stream input, output;
    private readonly Timer watchdog;
    private readonly byte[] header = new byte[12];
    internal readonly byte[] Jpeg = new byte[200000];
    private long deadline = long.MaxValue;
    internal int Pid => child.Id;
    internal int Rotation { get; }
    internal int Length { get; private set; }
    internal int Backend => header[11];

    private static ProcessStartInfo StartInfo(string name)
    {
        // The sign-in task is elevated. Never locate code in the current
        // directory, a user's Node install, NODE_PATH, or an inherited hook.
        var info = new ProcessStartInfo(Path.Combine(Root,name))
        {
            WorkingDirectory=Root, UseShellExecute=false, CreateNoWindow=true
        };
        info.Environment.Clear();
        string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        info.Environment["SystemRoot"]=windows;
        info.Environment["WINDIR"]=windows;
        info.Environment["PATH"]=Environment.SystemDirectory;
        // Without a log directory the NVIDIA driver can create its umdlogs
        // tree inside the installed app when switching graphics devices.
        info.Environment["LOCALAPPDATA"]=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return info;
    }

    internal static void OpenControls()
    {
        using var app=Process.Start(StartInfo("Lakeside Controls.exe"));
    }

    private readonly LakesideScheduling scheduling=new();
    internal void SetScheduling(bool enabled)=>scheduling.Apply(child,enabled);

    internal LakesideRenderer(int rotation,int acceleration,bool performanceHint=true)
    {
        if(rotation<0||rotation>=360)throw new ArgumentOutOfRangeException(nameof(rotation));
        Rotation=rotation;
        var info=StartInfo("node.exe");
        info.ArgumentList.Add("--no-global-search-paths");
        info.ArgumentList.Add(Path.Combine(Root,"native.cjs"));
        info.ArgumentList.Add("--controls");
        info.ArgumentList.Add("--angle="+rotation.ToString(CultureInfo.InvariantCulture));
        info.ArgumentList.Add("--device="+acceleration.ToString(CultureInfo.InvariantCulture));
        if(RenderChoices.Current.Map.Length!=0)
            info.ArgumentList.Add("--adapters="+RenderChoices.Current.Map);
        info.RedirectStandardInput=true;
        info.RedirectStandardOutput=true;
        child=Process.Start(info);
        try
        {
            SetScheduling(performanceHint);
            input=child.StandardInput.BaseStream;
            output=child.StandardOutput.BaseStream;
            deadline=Environment.TickCount64+8000;
            watchdog=new Timer(CheckDeadline,null,500,500);
            output.ReadExactly(header,0,6);
            if(!header.AsSpan(0,6).SequenceEqual("READY\n"u8))
                throw new InvalidDataException("Unexpected Lakeside renderer handshake.");
            Volatile.Write(ref deadline,long.MaxValue);
        }
        catch { Dispose(); throw; }
    }

    private void CheckDeadline(object unused)
    {
        // A hung child must not freeze the tray or prevent falling back to
        // the built-in face. Terminating our child unblocks its pipe.
        if(Environment.TickCount64<Volatile.Read(ref deadline))return;
        try { if(!child.HasExited)child.Kill(); }
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {}
    }

    private void Request(int mode,int cpu,int gpu,int acceleration)
    {
        Span<byte> line=stackalloc byte[24];
        Utf8Formatter.TryFormat(acceleration,line,out int n);
        line[n++]=(byte)' ';
        if(mode==2 || cpu==0){
            (mode==2?"cycle\n"u8:"stale\n"u8).CopyTo(line[n..]);
            input.Write(line[..(n+6)]);return;
        }
        if(mode==1) { "sim "u8.CopyTo(line[n..]); n+=4; }
        Utf8Formatter.TryFormat(cpu,line[n..],out int width);
        n+=width;
        line[n++]=(byte)' ';
        Utf8Formatter.TryFormat(gpu,line[n..],out width);
        n+=width;
        line[n++]=(byte)'\n';
        input.Write(line[..n]);
    }

    private int Remaining => BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));

    internal void Render(Temperatures live,ControlLink link,int acceleration)
    {
        var request=link?.ReadRequest();
        int mode=request?[0]??0;
        int cpu=mode==1?request[1]:live.Cpu, gpu=mode==1?request[2]:live.Gpu;
        Volatile.Write(ref deadline,Environment.TickCount64+2500);
        Request(mode,cpu,gpu,acceleration);
        input.Flush();
        output.ReadExactly(header);
        Length=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(Length<1000 || Length>Jpeg.Length || header[4]>2 || header[5]>2 || Remaining>6000 ||
           header[8]>130 || header[9]>130 || header[10]!=mode || (Backend!=0 && Backend!=acceleration) ||
           (mode!=2 && (header[8]!=cpu || header[9]!=gpu)))
            throw new InvalidDataException("Invalid Lakeside image or temperature response.");
        output.ReadExactly(Jpeg,0,Length);
        Volatile.Write(ref deadline,long.MaxValue);
        if(Jpeg[0]!=255||Jpeg[1]!=216||Jpeg[Length-2]!=255||Jpeg[Length-1]!=217)
            throw new InvalidDataException("Incomplete Lakeside JPEG.");
    }

    // Only acknowledge values after the USB frame has actually been written.
    internal void Report(ControlLink link, Temperatures live) =>
        link?.Publish(header[10],header[8],header[9],live.Cpu,live.Gpu,header[4],header[5],Remaining);

    public void Dispose()
    {
        Volatile.Write(ref deadline,long.MaxValue);
        watchdog?.Dispose();
        try
        {
            try { input?.Dispose(); } catch(IOException) {}
            if(!child.WaitForExit(700)) { child.Kill(); child.WaitForExit(500); }
        }
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {}
        finally { output?.Dispose(); child.Dispose(); }
    }

    private NamePlate sentTitle;
    internal void SetTitle(NamePlate title)
    {
        if(ReferenceEquals(sentTitle,title))return;
        Volatile.Write(ref deadline,Environment.TickCount64+2500);
        input.Write(title.Packet);
        sentTitle=title;
    }

    internal static void CheckAccelerators()
    {
        using var renderer=new LakesideRenderer(120,0);
        var sample=new Temperatures(37,25);
        renderer.SetTitle(new NamePlate(LcdName.Read()));
        foreach(var choice in RenderChoices.Current.Options)
        {
            renderer.Render(sample,null,choice.Code);
            if(renderer.Backend!=choice.Code || AtmosHid.DryRun(renderer.Jpeg,renderer.Length)<1)
                throw new InvalidDataException("Could not render using "+choice.Label);
            Program.Note(choice.Label+" passed (backend "+renderer.Backend+")");
        }
    }

    // Separate test namespace. Never opens the USB panel or live controls.
    internal static void SelfTest()
    {
        int preferred=RenderChoices.Current.Default.Code;
        using var renderer=new LakesideRenderer(120,preferred);
        using var host=ControlLink.TestHost();
        using var client=ControlLink.TestClient();
        var real=new Temperatures(37,25);
        void Verify(Temperatures live,int mode,int cpu,int gpu)
        {
            renderer.Render(live,host,preferred);
            using var bytes=new MemoryStream(renderer.Jpeg,0,renderer.Length,false);
            using var image=Image.FromStream(bytes);
            if(image.Width!=480 || image.Height!=480 || AtmosHid.DryRun(renderer.Jpeg,renderer.Length)<1)
                throw new InvalidDataException("Unexpected Lakeside geometry or framing.");
            renderer.Report(host,live);
            var state=client.ReadStatus();
            if(state==null || state[0]!=mode || state[1]!=cpu || state[2]!=gpu ||
               state[3]!=live.Cpu || state[4]!=live.Gpu)
                throw new InvalidDataException("Lakeside live and simulated data disagree.");
        }
        var original=new NamePlate(LcdName.Read());
        renderer.SetTitle(original);
        Verify(real,0,37,25);
        renderer.SetTitle(new NamePlate("Aurora 7"));
        Verify(real,0,37,25);
        renderer.SetTitle(original);
        Verify(real,0,37,25);
        client.Request(1,81,76); Verify(real,1,81,76);
        client.Request(1,99,100); Verify(real,1,99,100);
        client.Request(1,100,10); Verify(real,1,100,10);
        client.Request(1,125,107); Verify(real,1,125,107);
        client.Request(1,130,130); Verify(real,1,130,130);
        client.Request(1,131,130); Verify(real,0,37,25);
        client.Request(1,10,131); Verify(real,0,37,25);
        client.Request(2,0,0); Verify(real,2,37,29);
        client.Request(0,0,0); Verify(default,0,0,0);
        Verify(new Temperatures(105,100),0,105,100);
        Verify(real,0,37,25);
        Program.Note("Lakeside passed live, simulation, cycle, stale and recovery checks. Acceleration "+renderer.Backend);
        renderer.Render(real,host,0);
        if(renderer.Backend!=0)throw new InvalidDataException("Failed to switch to CPU.");
        renderer.Render(real,host,preferred);
        Program.Note("Backend after restoring the preferred GPU: "+renderer.Backend);
    }
}
