using System;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Atmos Temps Setup")]
[assembly: AssemblyProduct("Atmos Temps")]
[assembly: AssemblyVersion("0.2.4.0")]
[assembly: AssemblyFileVersion("0.2.4.0")]
[assembly: AssemblyInformationalVersion("0.2.4")]

internal sealed class SetupWindow : Form
{
    private static readonly Color Ink=Color.FromArgb(22,40,58), Muted=Color.FromArgb(74,95,114),
        Teal=Color.FromArgb(0,105,93), Amber=Color.FromArgb(140,77,8), Pale=Color.FromArgb(239,244,248);
    private static readonly Color Header=Color.FromArgb(16,33,50);
    private readonly float dpi;
    private readonly Label stage, runtimeStatus, driverStatus, note, outcome, explanation;
    private readonly Button desktop, pawn, secondary, close, install;
    private readonly Panel checks, settings, result;
    private readonly NoticePanel notice;
    private readonly TextBox folder,pcName;
    private readonly Label nameHint;
    private readonly CheckBox shortcut, startup, launch;
    private readonly ProgressBar progress;
    private readonly Func<string> detectRuntime, detectDriver;
    private Check runtime, driver;
    private CancellationTokenSource task;
    private bool installing;
    private enum Page { Notice, Check, Options, Complete }
    private Page page;

    private int Px(int value) { return (int)Math.Round(dpi*value); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        using(var banner=new SolidBrush(Header)) e.Graphics.FillRectangle(banner,0,0,ClientSize.Width,Px(92));
        using(var footer=new SolidBrush(Pale)) e.Graphics.FillRectangle(footer,0,Px(382),ClientSize.Width,ClientSize.Height-Px(382));
    }

    private T Place<T>(T control,int x,int y,int width,int height,Control parent=null) where T : Control
    {
        control.SetBounds(Px(x),Px(y),Px(width),Px(height));
        (parent??this).Controls.Add(control);
        return control;
    }

    private Label Caption(string text,int size,Color fg,bool bold,int x,int y,int width,int height,Control parent=null)
    {
        return Place(new Label {
            Text=text, ForeColor=fg, TextAlign=ContentAlignment.MiddleLeft, UseMnemonic=false,
            Font=new Font("Segoe UI",size*dpi,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel)
        },x,y,width,height,parent);
    }

    private Button ActionButton(string text,int x,int y,int w,bool primary,Control parent=null)
    {
        var button=Place(new Button {
            Text=text, FlatStyle=FlatStyle.Flat, BackColor=primary?Teal:Color.White,
            ForeColor=primary?Color.White:Ink, UseVisualStyleBackColor=false, Cursor=Cursors.Hand
        },x,y,w,38,parent);
        button.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(185,200,211);
        return button;
    }

    private CheckBox Option(string name,string text,int y,bool initial)
    {
        return Place(new CheckBox {Name=name, Text=text, ForeColor=Ink, Checked=initial,
            Cursor=Cursors.Hand, UseVisualStyleBackColor=true},28,y,540,28,settings);
    }

    internal SetupWindow(Func<string> detectRuntime,Func<string> detectDriver)
    {
        this.detectRuntime=detectRuntime;
        this.detectDriver=detectDriver;
        SuspendLayout();
        Text="Atmos Temps Setup";
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        BackColor=Color.White;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        using(var graphics=CreateGraphics()) dpi=graphics.DpiX/96f;
        ClientSize=new Size(Px(610),Px(460));
        Font=new Font("Segoe UI",14*dpi,FontStyle.Regular,GraphicsUnit.Pixel);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("App.ico"))
        using(var mark=new Icon(stream,Px(52),Px(52)))
            Place(new PictureBox {Image=mark.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,
                BackColor=Header},26,20,52,52);
        Caption("Atmos Temps",25,Color.White,true,94,12,310,38).BackColor=Header;
        Caption("Version 0.2.4  ·  Windows x64",14,Color.FromArgb(161,224,220),false,96,48,340,26).BackColor=Header;
        stage=Caption("",14,Color.White,false,448,30,134,32);
        stage.BackColor=Header;
        stage.TextAlign=ContentAlignment.MiddleRight;

        notice=Place(new NoticePanel(dpi,delegate(bool accepted) {
            if(page==Page.Notice) EnablePrimary(accepted);
        }),0,92,610,290);
        checks=Place(new Panel(),0,92,610,231);
        Caption("System check",20,Ink,true,26,15,550,31,checks);
        Caption("Setup checks for the desktop runtime and CPU sensor driver.",14,Muted,false,27,48,568,24,checks);
        Caption(".NET 10 Desktop Runtime  ·  x64",16,Ink,true,27,87,390,26,checks);
        runtimeStatus=Caption("",14,Muted,false,27,115,394,24,checks);
        desktop=ActionButton("Install .NET…",431,94,152,false,checks);
        Place(new Panel {BackColor=Pale},27,154,556,2,checks);
        Caption("PawnIO  ·  CPU sensor driver",16,Ink,true,27,168,390,26,checks);
        driverStatus=Caption("",14,Muted,false,27,196,394,24,checks);
        pawn=ActionButton("Install PawnIO…",431,174,152,false,checks);

        settings=Place(new Panel {Visible=false},0,92,610,231);
        Caption("Installation options",20,Ink,true,26,12,550,31,settings);
        Caption("Install folder",14,Ink,true,27,54,107,24,settings);
        folder=Place(new TextBox {Name="Folder", AccessibleName="Install folder",
            Text=InstallOptions.DefaultFolder, ForeColor=Ink},139,54,323,27,settings);
        var browse=ActionButton("Browse…",473,47,110,false,settings);
        browse.Name="Browse";
        Caption("PC name",14,Ink,true,27,94,107,24,settings);
        pcName=Place(new TextBox {Name="PcName", AccessibleName="PC name on the LCD",
            AccessibleDescription="Changes only the name shown on the LCD.",
            MaxLength=LcdName.MaxLength, Text=LcdName.Read(), ForeColor=Ink},139,94,323,27,settings);
        nameHint=Caption("",12,Muted,false,469,94,118,24,settings);
        nameHint.TextAlign=ContentAlignment.MiddleCenter;
        shortcut=Option("DesktopShortcut","Create a desktop shortcut",127,true);
        startup=Option("Startup","Start Atmos Temps when I sign in",160,true);
        launch=Option("Launch","Launch Atmos Temps after installation",193,true);
        result=Place(new Panel {Visible=false},0,92,610,231);
        outcome=Caption("",21,Teal,true,26,46,550,40,result);
        explanation=Caption("",15,Ink,false,27,96,550,95,result);

        note=Caption("",14,Muted,false,27,324,558,45);
        note.AutoEllipsis=true;
        progress=Place(new ProgressBar {Visible=false},27,371,556,6);
        secondary=ActionButton("Check again",26,400,122,false);
        secondary.Name="Secondary";
        close=ActionButton("Cancel",285,400,99,false);
        install=ActionButton("Continue",397,400,186,true);
        install.Name="Primary";
        CancelButton=close;
        AcceptButton=install;
        folder.TextChanged+=delegate { UpdateOptions(); };
        pcName.TextChanged+=delegate { UpdateOptions(); };
        startup.CheckedChanged+=delegate { UpdateOptions(); };
        browse.Click+=delegate {
            using(var picker=new FolderBrowserDialog {
                Description="Choose the folder for Atmos Temps.",
                SelectedPath=System.IO.Directory.Exists(folder.Text)?folder.Text:Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                RootFolder=Environment.SpecialFolder.Desktop, ShowNewFolderButton=true
            })
                if(picker.ShowDialog(this)==DialogResult.OK) folder.Text=picker.SelectedPath;
        };
        secondary.Click+=delegate { Scan(); ShowPage(Page.Check); };
        close.Click+=delegate { if(task==null) Close(); else if(!installing) task.Cancel(); };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if(task==null || e.CloseReason!=CloseReason.UserClosing) return;
            e.Cancel=true;
            if(!installing) task.Cancel();
        };
        desktop.Click+=delegate { Start(Package.Desktop); };
        pawn.Click+=delegate { Start(Package.Pawn); };
        install.Click+=delegate {
            if(page==Page.Complete) Close();
            else if(page==Page.Notice) {
                if(!notice.Acknowledged) return;
                Scan();
                ShowPage(Page.Check);
            }
            else if(page==Page.Check) ShowPage(Page.Options);
            else Start(Package.App);
        };
        ShowPage(Page.Notice);
        ResumeLayout();
    }

    private void ShowPage(Page next)
    {
        page=next;
        notice.Visible=page==Page.Notice;
        note.Visible=page!=Page.Notice;
        checks.Visible=page==Page.Check;
        settings.Visible=page==Page.Options;
        result.Visible=page==Page.Complete;
        stage.Text=page==Page.Complete?"":"Step "+((int)page+1)+" of 3";
        close.Visible=page!=Page.Complete;
        secondary.Visible=page==Page.Check || page==Page.Options;
        secondary.Text=page==Page.Check?"Check again":"Back";
        install.Text=page==Page.Complete?"Finish":page==Page.Options?"Install Atmos Temps":"Continue";
        if(page==Page.Notice) EnablePrimary(notice.Acknowledged);
        else if(page==Page.Options) UpdateOptions();
        else EnablePrimary(page==Page.Complete || runtime.Ready);
    }

    private void EnablePrimary(bool enabled)
    {
        install.Enabled=enabled;
        install.BackColor=enabled?Teal:Color.FromArgb(212,224,231);
    }

    private void UpdateOptions()
    {
        if(page!=Page.Options || task!=null) return;
        string error=InstallOptions.ValidateFolder(folder.Text.Trim());
        nameHint.Text="LCD only · "+pcName.TextLength+"/"+LcdName.MaxLength;
        string normalized;
        if(error==null && !LcdName.TryNormalize(pcName.Text,out normalized))
            error="Enter a PC name for the LCD using up to "+LcdName.MaxLength+" characters.";
        EnablePrimary(runtime.Ready && error==null);
        Message(error??(startup.Checked ?
            "Setup adds a Start menu shortcut and creates a scheduled task for your sign-in." :
            "Setup adds a Start menu shortcut. Windows will ask for administrator approval."),error!=null);
    }

    private static void Detail(Check check, Label label, Button button, string missing)
    {
        label.ForeColor=check.Ready?Teal:Amber;
        label.Text=check.Ready?"Installed   ·   "+check.Version : check.Problem==null?missing:"Check unavailable";
        button.Visible=check.CanOffer;
        button.Enabled=check.CanOffer;
    }

    private void Message(string text,bool warning)
    {
        note.Text=text;
        note.ForeColor=warning?Amber:Muted;
    }

    private void Scan()
    {
        runtime=new Check(detectRuntime);
        driver=new Check(detectDriver);
        Detail(runtime,runtimeStatus,desktop,"Required   ·   Microsoft   ·   60 MB download");
        Detail(driver,driverStatus,pawn,"Missing   ·   namazso   ·   3.4 MB download");
        if(runtime.Problem!=null || driver.Problem!=null) Message(runtime.Problem??driver.Problem,true);
        else if(!runtime.Ready) Message("Install the x64 Desktop Runtime to continue.",true);
        else if(!driver.Ready)
            Message("PawnIO is optional during setup. Without CPU temperature access, the LCD may stay blank.",true);
        else Message("Continue to choose a folder, PC name and startup options.",false);
    }

    internal bool CanInstall { get { return install.Enabled; } }
    internal bool OffersDesktop { get { return page==Page.Check && desktop.Enabled; } }
    internal bool OffersPawn { get { return page==Page.Check && pawn.Enabled; } }
    internal InstallOptions SelectedOptions()
    {
        return new InstallOptions(folder.Text.Trim(),pcName.Text,shortcut.Checked,startup.Checked,launch.Checked);
    }

    private bool Confirm(Package target)
    {
        if(!notice.Acknowledged || (target==Package.App?page!=Page.Options:page!=Page.Check))return false;
        Scan(); // Another installer may have finished since the last scan.
        if(target==Package.App)
        {
            if(!runtime.Ready) { ShowPage(Page.Check); return false; }
            UpdateOptions();
            if(!install.Enabled) return false;
            return driver.Ready || MessageBox.Show(this,
                "Install Atmos Temps without PawnIO?\n\nThe LCD needs both CPU and GPU temperatures. If the CPU sensor is unavailable, the screen will not start. You can run setup again later to add PawnIO.",
                "CPU sensor access",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        if(!(target==Package.Desktop?runtime:driver).CanOffer) { ShowPage(Page.Check); return false; }
        var question=target==Package.Desktop?
            "Download Microsoft .NET Desktop Runtime 10.0.16 x64 (60 MB) and open the Microsoft installer?":
            "Download PawnIO 2.2.0 (3.4 MB) from the publisher’s GitHub release and open its installer?\n\nPawnIO installs a kernel driver for hardware monitoring. Use the official signed edition.";
        return MessageBox.Show(this,question+"\n\nSetup verifies the download before Windows asks for administrator approval.",
            target.Name,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }

    private async void Start(Package target)
    {
        if(task!=null || !Confirm(target)) return;
        bool app=target==Package.App;
        InstallOptions options=app?SelectedOptions():null;
        task=new CancellationTokenSource();
        var token=task.Token;
        secondary.Enabled=desktop.Enabled=pawn.Enabled=settings.Enabled=false;
        EnablePrimary(false);
        progress.Value=0;
        progress.Visible=true;
        Message(app?"Preparing Atmos Temps…":"Downloading "+target.Name+"…",false);
        int exit=0;
        string error=null;
        try
        {
            exit=await Task.Run(()=>target.Run(
                p=>Invoke((Action)delegate {
                    progress.Value=p;
                    if(p==100) Message("Verifying "+target.Name+"…",false);
                }),
                ()=>Invoke((Action)delegate {
                    installing=true;
                    close.Enabled=false;
                    Message("Follow the prompts in the "+target.Name+" installer. Setup will check again when it closes.",false);
                }),token,options));
        }
        catch(Win32Exception ex) { exit=ex.NativeErrorCode; }
        catch(Exception ex) { error=ex.Message; }
        finally
        {
            if(token.IsCancellationRequested) { exit=1223; error=null; }
            task.Dispose();
            task=null;
            installing=false;
            progress.Visible=false;
            close.Enabled=secondary.Enabled=settings.Enabled=true;
        }
        Scan();
        if(app && error==null && InstallOptions.Installed(exit))
        {
            try { ProjectNotice.Remember(false); }
            catch(Exception ex)
            {
                MessageBox.Show(this,"Setup could not save your acknowledgement. You may see the disclaimer again at launch.\n\n"+ex.Message,
                    "Atmos Temps",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            try { LcdName.Save(options.PcName); }
            catch(Exception ex)
            {
                MessageBox.Show(this,"Atmos Temps is installed, but setup could not save the PC name. "+
                    "You can change it from the tray menu.\n\n"+ex.Message,
                    "PC name",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        error=error??Check.Result(exit,app,app || (target==Package.Desktop?runtime:driver).Ready);
        if(exit==3010 || exit==1641)
        {
            ShowPage(Page.Complete);
            outcome.Text="Restart required";
            explanation.Text=error;
            Message("Atmos Temps will stay closed until Windows restarts.",false);
        }
        else if(app && exit==0 && error==null)
        {
            ShowPage(Page.Complete);
            outcome.Text="Atmos Temps is installed";
            explanation.Text="Open Atmos Temps from the Start menu. Right-click the tray icon to check sensor readings or change the display.";
            Message("You can remove Atmos Temps in Windows Settings.",false);
            if(options.Launch)
            {
                try
                {
                    options.LaunchApp();
                    explanation.Text="Look for the green Atmos Temps icon in the system tray. Right-click it to check sensor readings or change the display.";
                }
                catch(Exception ex)
                {
                    Message("Atmos Temps could not start. You can open it later from the Start menu.",true);
                    MessageBox.Show(this,ex.Message,"Launch Atmos Temps",MessageBoxButtons.OK,MessageBoxIcon.Information);
                }
            }
        }
        else
        {
            ShowPage(app && runtime.Ready?Page.Options:Page.Check);
            if(error!=null)
            {
                Message("Setup paused. Review your choices and try again.",true);
                MessageBox.Show(this,error,target.Name,MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
        }
        Activate();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Length!=0) return 1;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using(var ui=new SetupWindow(DesktopRuntime.Detect,PawnDriver.Detect)) Application.Run(ui);
        return 0;
    }
}
