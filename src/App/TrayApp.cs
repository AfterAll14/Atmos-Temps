using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AtmosTemps;

// The menu updates both processes together. Existing per-process preferences remain readable.
internal sealed class SchedulingMenuItem : ToolStripMenuItem
{
    internal int Mode { get; private set; }
    internal string Description => Mode switch {
        1 => "Prefer performance cores for the renderer only",
        2 => "Prefer performance cores for the tray only",
        3 => "Prefer performance cores",
        _ => "Windows default"
    };

    internal SchedulingMenuItem(int mode,Action<int> change) : base("Prefer performance cores")
    {
        Sync(mode);
        Click+=(_,_)=>
        {
            Sync(Mode==3?0:3);
            change(Mode);
        };
    }

    internal void Sync(int mode)
    {
        Mode=mode;
        CheckState=mode switch { 0=>CheckState.Unchecked, 3=>CheckState.Checked, _=>CheckState.Indeterminate };
        ToolTipText=mode switch {
            0 => "Windows chooses the cores automatically. Check to favour performance cores.",
            3 => "Both processes request higher performance. Clear to use Windows defaults.",
            _ => Description+". Check to apply the preference to both processes."
        };
    }

    internal static void SelfTest()
    {
        int saved=0,writes=0;
        using var item=new SchedulingMenuItem(saved,value=>{saved=value;++writes;});
        void Verify(int mode,int count,CheckState check)
        {
            if(item.Mode!=mode || item.CheckState!=check || writes!=count || (count>0 && saved!=mode))
                throw new InvalidDataException("CPU scheduling menu state mismatch.");
        }
        Verify(0,0,CheckState.Unchecked);
        item.Sync(1);
        Verify(1,0,CheckState.Indeterminate);
        item.Sync(2);
        Verify(2,0,CheckState.Indeterminate);
        item.Sync(0);
        item.PerformClick();
        Verify(3,1,CheckState.Checked);
        using var reopened=new SchedulingMenuItem(saved,_=>throw new InvalidDataException("Unexpected preference write."));
        if(!reopened.Checked)throw new InvalidDataException("The scheduling preference did not reload.");
        item.PerformClick();
        Verify(0,2,CheckState.Unchecked);
    }
}

internal sealed partial class TrayApp : ApplicationContext
{
    private readonly EventWaitHandle live = new(false, EventResetMode.ManualReset, Program.Session+"Live");
    private readonly EventWaitHandle quit = new(false, EventResetMode.ManualReset, @"Global\AtmosTemps.2516.0222.Exit."+Environment.ProcessId);
    private readonly EventWaitHandle ready = new(false, EventResetMode.ManualReset, Program.Session+"CombinedReady");
    private readonly Control ui = new();
    private readonly NotifyIcon icon = new();
    private readonly Icon image = MakeIcon();
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem status = new("Connecting...") {Enabled=false};
    private readonly Thread worker;
    private readonly LakesideStatus metrics=new();
    private readonly LakesideDisplay display;
    private bool disposed;
    internal bool Failed { get; private set; }
    private const string AppName="Atmos Temps";
    private readonly TrayMenu trayMenu;
    private const string RateKey=@"Software\AtmosTemps\Standalone";
    private const string RateValue="FrameRate";
    private const string DeviceValue="Acceleration";
    private const string HintValue="PerformanceHint";
    private static bool PreferenceError(Exception e) =>
        e is UnauthorizedAccessException or IOException or System.Security.SecurityException;

    private NameDialog nameDialog;

    private void EditName()
    {
        if(nameDialog!=null){nameDialog.Activate();return;}
        nameDialog=new NameDialog(image,display.Title.Text,plate=>
        {
            LcdName.Save(plate.Text);
            display.Title=plate;
        });
        nameDialog.FormClosed+=(_,_)=>nameDialog=null;
        nameDialog.Show();
    }

    private static int ReadRotation()
    {
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(RateKey);
            if(key?.GetValue("Rotation") is int angle && angle is >=0 and <360 && angle%30==0)
                return angle;
        }
        catch(Exception e) when(PreferenceError(e)) { Program.Note("Could not read the screen rotation."); }
        return 120;
    }

    private static int ReadFrameRate()
    {
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(RateKey);
            // Accept only the supported integer preference. Leave missing or
            // invalid settings untouched until the user changes the rate.
            if(key?.GetValue(RateValue,null,RegistryValueOptions.DoNotExpandEnvironmentNames) is 24) return 24;
        }
        catch(Exception e) when(PreferenceError(e)) { Program.Note("Could not read the Lakeside frame rate."); }
        return 15;
    }

    private static int ReadAcceleration()
    {
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(RateKey);
            var value=key?.GetValue(DeviceValue,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
            return RenderChoices.Current.Resolve(value).Code;
        }
        catch(Exception e) when(PreferenceError(e)) { Program.Note("Could not read the Lakeside device preference."); }
        return RenderChoices.Current.Default.Code;
    }

    private readonly LakesideScheduling trayScheduling=new();
    private static int ReadScheduling()
    {
        // Bit 0 selects the renderer. Bit 1 selects sensor and USB work.
        try
        {
            using var key=Registry.CurrentUser.OpenSubKey(RateKey);
            if(key?.GetValue(HintValue,null,RegistryValueOptions.DoNotExpandEnvironmentNames)
                is int saved && saved is >=0 and <=3)return saved;
        }
        catch(Exception e) when(PreferenceError(e)) { Program.Note("Using the default scheduling policy."); }
        return 0;
    }

    private void ApplyScheduling(int mode)
    {
        using var current=Process.GetCurrentProcess();
        trayScheduling.Apply(current,(mode&2)!=0);
        display.PerformanceHint=(mode&1)!=0;
    }

    private static void RememberSetting(string setting,object value)
    {
        try
        {
            using var key=Registry.CurrentUser.CreateSubKey(RateKey);
            key.SetValue(setting,value,value is string?RegistryValueKind.String:RegistryValueKind.DWord);
        }
        catch(Exception e) when(PreferenceError(e))
        {
            MessageBox.Show("The change applies to this session. Windows could not save the setting for next time.",
                            AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }

    internal TrayApp()
    {
        quit.Reset(); ready.Reset();
        live.Reset();
        ui.CreateControl();
        display=new LakesideDisplay(live,metrics,animated:true){
            FrameRate=ReadFrameRate(),Acceleration=ReadAcceleration()
        };
        display.Rotation=ReadRotation();
        var scheduling=new SchedulingMenuItem(ReadScheduling(),mode=>
        {
            ApplyScheduling(mode);
            RememberSetting(HintValue,mode);
        }){Enabled=OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)};
        ApplyScheduling(scheduling.Mode);
        menu.Items.Add(status);
        menu.Items.Add(new ToolStripSeparator());
        var faces=new ToolStripMenuItem("LCD face");
        var village=new ToolStripMenuItem("Lakeside") {Checked=display.Animated};
        var classic=new ToolStripMenuItem("Classic") {Checked=!display.Animated};
        var controls=new ToolStripMenuItem("Lakeside controls…"){Enabled=display.Animated};
        var rates=new ToolStripMenuItem("Lakeside frame rate"){Enabled=display.Animated};
        var acceleration=new ToolStripMenuItem("Lakeside acceleration"){Enabled=display.Animated};
        void SetFace(bool animate)
        {
            display.Animated=animate;
            village.Checked=animate;
            classic.Checked=!animate;
            rates.Enabled=animate;
            acceleration.Enabled=animate;
            controls.Enabled=animate&&!display.Paused;
        }
        village.Click+=(_,_)=>SetFace(true);
        classic.Click+=(_,_)=>SetFace(false);
        faces.DropDownItems.Add(village);
        faces.DropDownItems.Add(classic);
        menu.Items.Add(faces);
        foreach(int rate in new[]{15,24})
        {
            var item=new ToolStripMenuItem(rate+" fps"){Checked=display.FrameRate==rate};
            item.Click+=(_,_)=>
            {
                if(display.FrameRate==rate)return;
                display.FrameRate=rate;
                foreach(ToolStripMenuItem option in rates.DropDownItems)option.Checked=option==item;
                RememberSetting(RateValue,rate);
            };
            rates.DropDownItems.Add(item);
        }
        menu.Items.Add(rates);
        foreach(var choice in RenderChoices.Current.Options)
        {
            int code=choice.Code;
            string label=choice.Label;
            object preference=choice.Preference;
            var item=new ToolStripMenuItem(label){Checked=display.Acceleration==code};
            item.Click+=(_,_)=>
            {
                if(display.Acceleration==code)return;
                display.Acceleration=code;
                foreach(ToolStripMenuItem option in acceleration.DropDownItems)option.Checked=option==item;
                RememberSetting(DeviceValue,preference);
            };
            acceleration.DropDownItems.Add(item);
        }
        menu.Items.Add(acceleration);
        controls.Click+=(_,_)=>
        {
            try { LakesideRenderer.OpenControls(); }
            catch(Exception e) { MessageBox.Show(e.Message,"Lakeside controls"); }
        };
        menu.Items.Add(controls);
        menu.Items.Add("PC name…",null,(_,_)=>EditName());
        var pause = new ToolStripMenuItem("Pause display");
        pause.Click += (_,_) =>
        {
            display.Paused=!display.Paused;
            pause.Text=display.Paused?"Resume display":"Pause display";
            controls.Enabled=display.Animated&&!display.Paused;
        };
        menu.Items.Add(pause);
        var rotate = new ToolStripMenuItem("Screen rotation");
        for (int i=0; i<360; i+=30)
        {
            int rotation=i;
            var item = new ToolStripMenuItem(i+"°") {Checked=i==display.Rotation};
            item.Click += (_,_) =>
            {
                display.Rotation=rotation;
                RememberSetting("Rotation",rotation);
                foreach(ToolStripMenuItem option in rotate.DropDownItems) option.Checked=item==option;
            };
            rotate.DropDownItems.Add(item);
        }
        menu.Items.Add(rotate);
        menu.Items.Add(new ToolStripSeparator());
        var startup=new StartupMenuItem(StartupTask.IsEnabled,StartupTask.SetEnabled,
            error=>MessageBox.Show(error,AppName,MessageBoxButtons.OK,MessageBoxIcon.Warning));
        menu.Items.Add(startup);
        menu.Items.Add(scheduling);
        menu.Items.Add("Show status", null, (_,_) => MessageBox.Show(
            status.Text + "\n" + display.Scene + "\nRotation " + display.Rotation + "° clockwise\n" +
            sourceDetails+
            "\nCPU scheduling · "+scheduling.Description, AppName));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit "+AppName, null, (_,_) => quit.Set());
        icon.Icon=image;
        icon.Text=AppName;
        trayMenu=new TrayMenu(icon,menu,startup.RefreshState);
        icon.Visible=true;
        worker=new Thread(Work) {IsBackground=true,Name=AppName+" samples"};
        worker.Start();
    }

    private string lastPhase, lastMessage;
    private void Status(bool online,string phase,string message)
    {
        if(lastPhase==phase && lastMessage==message) return;
        if(online && phase=="Streaming") ready.Set(); else ready.Reset();
        if(lastPhase!=phase) Program.Note(phase + " " + message);
        lastPhase=phase;
        lastMessage=message;
        ui.BeginInvoke((Action)(() =>
        {
            status.Text=message;
            string tip=AppName+"\n"+message;
            if(tip.Length>63)tip=tip.Substring(0,60)+"...";
            trayMenu.SetTip(tip);
        }));
    }

    private void Work()
    {
        try { Loop(); }
        catch(Exception e) { Failed=true; Program.Note("ERROR "+e); }
        finally
        {
            ready.Reset();
            ui.BeginInvoke((Action)(()=>
            {
                nameDialog?.Close();
                trayMenu.Dismiss();
                ExitThread();
            }));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed=true;
            quit.Set();
            worker.Join();
            display.Dispose();
            metrics.Dispose();
            trayMenu.Dispose();
            icon.Visible=false;
            icon.Dispose(); menu.Dispose(); image.Dispose(); ui.Dispose();
            live.Dispose(); quit.Dispose(); ready.Dispose();
        }
        base.Dispose(disposing);
    }
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);

    private static Icon MakeIcon()
    {
        using (var b = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(b))
        using (var pen = new Pen(Color.FromArgb(167, 255, 178), 3))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.Black, 1, 1, 30, 30);
            g.DrawEllipse(pen, 2, 2, 28, 28);
            pen.Width = 4;
            g.DrawLine(pen, 10, 16, 10, 22);
            g.DrawLine(pen, 16, 10, 16, 22);
            g.DrawLine(pen, 22, 13, 22, 22);
            IntPtr raw = b.GetHicon();
            try { using (var i = Icon.FromHandle(raw)) return (Icon)i.Clone(); }
            finally { DestroyIcon(raw); }
        }
    }
}
