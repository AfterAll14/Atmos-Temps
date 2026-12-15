using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class SetupTests
{
    private static void Require(bool condition, string reason)
    {
        if(!condition) throw new InvalidDataException(reason);
    }

    private static void TestPrompt(string tag,Func<string> runtime,Func<string> driver,
                                   bool offerDesktop,bool offerDriver,bool runnable)
    {
        using(var window=new SetupWindow(runtime,driver))
        {
            Require(!window.CanInstall && !window.OffersDesktop && !window.OffersPawn,
                    "Setup must require acknowledgement before offering installations");
            window.ShowInTaskbar=false;
            window.StartPosition=FormStartPosition.Manual;
            window.Location=new Point(-32000,-32000);
            window.Opacity=0;
            window.Show();
            Application.DoEvents();
            Require(window.Text=="Atmos Temps Setup","Incorrect product title");
            var primary=(Button)window.Controls.Find("Primary",true)[0];
            var check=(CheckBox)window.Controls.Find("Acknowledge",true)[0];
            var text=(TextBox)window.Controls.Find("Disclaimer",true)[0];
            Require(check.Visible && !check.Checked && !primary.Enabled && text.Visible &&
                    text.ReadOnly && text.Text==ProjectNotice.Disclaimer,"Disclaimer missing or pre-accepted");
            primary.PerformClick();
            Require(check.Visible && !window.CanInstall,"Unchecked disclaimer was bypassed");
            if(tag=="ready")Snapshot(window,"disclaimer");
            check.Checked=true;
            Require(window.CanInstall,"Cannot proceed after acknowledging");
            check.Checked=false;
            Require(!window.CanInstall,"Clearing acknowledgement did not disable Continue");
            check.Checked=true;
            primary.PerformClick();
            Require(!check.Visible && window.CanInstall==runnable && window.OffersDesktop==offerDesktop &&
                    window.OffersPawn==offerDriver,"Unexpected choices for "+tag);
            Snapshot(window,tag);
            var folder=(TextBox)window.Controls.Find("Folder",true)[0];
            var pcName=(TextBox)window.Controls.Find("PcName",true)[0];
            Require(primary.Text=="Continue" && !folder.Visible && !pcName.Visible,"Options shown before system check");
            if(tag!="ready") return;

            primary.PerformClick();
            Require(folder.Visible && primary.Text=="Install Atmos Temps" && window.CanInstall,
                    "Missing installation options");
            Require(window.Controls.Find("Browse",true)[0].Visible,"Folder browser missing");
            var defaults=window.SelectedOptions();
            Require(defaults.Folder==InstallOptions.DefaultFolder && defaults.DesktopShortcut &&
                    defaults.Startup && defaults.Launch,"Incorrect installation defaults");
            Require(pcName.Visible && pcName.MaxLength==LcdName.MaxLength && defaults.PcName==LcdName.Read(),
                    "Missing PC name or incorrect default");
            Snapshot(window,"options");
            string local=Path.Combine(Path.GetTempPath(),"Atmos Temps Test "+Guid.NewGuid().ToString("N"));
            var alternate=new InstallOptions(local+@"\",defaults.PcName,false,true,true);
            string args=alternate.InstallerArguments(@"C:\Setup file.msi");
            Require(args.Contains("INSTALLFOLDER=\""+local+"\"") && args.Contains(" DISCLAIMERACK=1 ") &&
                    args.Contains("DESKTOPSHORTCUT=0 STARTUPTASK=1") &&
                    args.Contains(StartupTask.User()),"Setup did not pass the selected folder and sign-in choice");
            foreach(var invalid in new[]{@"relative",@"C:\",@"\\remote\test",@"C:\Windows\System32",local+"\" BAD=1",local+@"\..\other"})
                Require(InstallOptions.ValidateFolder(invalid)!=null,"Unsafe folder accepted");
            TestDriverFolders(local);
            folder.Text="";
            Require(!window.CanInstall,"Empty path accepted");
            folder.Text=InstallOptions.DefaultFolder;
            Require(window.CanInstall,"Valid path did not restore install button");

            foreach(string bad in new[]{"","   ",new string('A',LcdName.MaxLength+1)})
            {
                pcName.Text=bad;
                Require(!window.CanInstall,"Invalid LCD name accepted");
            }
            pcName.Text=new string('W',LcdName.MaxLength);
            Require(window.CanInstall,"Max-length PC name rejected");
            const string displayName="Lac \"Étoile\" & 湖";
            pcName.Text="  "+displayName+"  ";
            Require(window.CanInstall,"Valid PC name did not restore install button");
            ((CheckBox)window.Controls.Find("DesktopShortcut",true)[0]).Checked=false;
            ((CheckBox)window.Controls.Find("Startup",true)[0]).Checked=false;
            ((CheckBox)window.Controls.Find("Launch",true)[0]).Checked=false;
            ((Button)window.Controls.Find("Secondary",true)[0]).PerformClick();
            Require(!folder.Visible && primary.Text=="Continue","Back navigation failed");
            primary.PerformClick();
            var custom=window.SelectedOptions();
            Require(!custom.DesktopShortcut && !custom.Startup && !custom.Launch,"Edited choices lost on navigation");
            Require(custom.PcName==displayName,"Edited PC name lost on navigation");
            Require(!custom.InstallerArguments(@"C:\Setup file.msi").Contains(displayName),
                    "PC name was included in the MSI arguments");
            Require(LcdName.Read()==defaults.PcName,"Editing the PC name wrote a preference before installation");
            foreach(int code in new[]{1602,1223,1603,0,3010,1641})
            {
                Require(InstallOptions.Installed(code)==(code==0 || code==3010 || code==1641),
                        "Unexpected PC name and acknowledgement save behavior for exit code "+code);
            }
            Require(custom.InstallerArguments(@"C:\Setup file.msi").Contains("STARTUPTASK=0"),
                    "The user must be able to opt out of start at sign-in");
            Snapshot(window,"opt-out");
        }
    }

    private static void TestDriverFolders(string root)
    {
        string scene=Path.Combine(root,"Lakeside");
        string vendor=Path.Combine(scene,"NVIDIA Corporation");
        string logs=Path.Combine(vendor,"umdlogs");
        string other=Path.Combine(scene,"Other");
        string file=Path.Combine(logs,"log.txt");
        Directory.CreateDirectory(logs);
        try
        {
            Require(InstallOptions.ValidateFolder(root)==null,"An empty driver log folder blocked reinstallation");
            using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read,4096,FileOptions.DeleteOnClose))
            {
                Require(InstallOptions.ValidateFolder(root)!=null,"A driver log folder containing files was accepted");
                InstallFolders.RemoveEmpty(root);
                Require(File.Exists(file),"Cleanup removed a user file");
            }
            Directory.CreateDirectory(other);
            Require(InstallOptions.ValidateFolder(root)!=null,"An unexpected directory was accepted");
            InstallFolders.RemoveEmpty(root);
            Require(!Directory.Exists(vendor) && Directory.Exists(other),"Cleanup must preserve unknown directories");
            Directory.Delete(other,false);
            foreach(string child in new[]{"Licenses",@"Lakeside\canvas",@"Lakeside\Licenses",@"Lakeside\Sim"})
                Directory.CreateDirectory(Path.Combine(root,child));
            Directory.CreateDirectory(logs);
            InstallFolders.RemoveEmpty(root);
            Require(!Directory.Exists(root),"An empty installation tree survived removal");
            InstallFolders.RemoveEmpty(root);
        }
        finally
        {
            foreach(string path in new[]{other,logs,vendor,Path.Combine(root,"Licenses"),Path.Combine(scene,"canvas"),Path.Combine(scene,"Licenses"),Path.Combine(scene,"Sim"),scene,root})
                if(Directory.Exists(path))Directory.Delete(path,false);
        }
    }

    private static void Snapshot(SetupWindow window,string tag)
    {
        Application.DoEvents();
        using(var bitmap=new Bitmap(window.Width,window.Height))
        {
            window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,window.Size));
            bitmap.Save("preview-"+tag+".png",System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    private static void TestPackages(string cache,bool network)
    {
        foreach(var package in new[]{Package.Desktop,Package.Pawn})
        {
            if(network)
            {
                string dest=Path.Combine(cache,package.FileName);
                using(var output=File.Create(dest))
                    package.WriteTo(output,delegate {},CancellationToken.None);
            }
            using(var file=File.OpenRead(Path.Combine(cache,package.FileName))) package.Verify(file);
            Console.WriteLine("Verified vendor file and signature for "+package.Name);
            using(var cancelled=new CancellationTokenSource())
            {
                cancelled.Cancel();
                try { package.WriteTo(Stream.Null,delegate {},cancelled.Token); }
                catch(OperationCanceledException) { continue; }
                throw new InvalidDataException("Cancelled download continued");
            }
        }
        var bad=Path.GetRandomFileName();
        try
        {
            using(var file=new FileStream(bad,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read))
            {
                file.SetLength(Package.Pawn.Size);
                try { Package.Pawn.Verify(file); }
                catch(InvalidDataException ex)
                {
                    Require(ex.Message.Contains("SHA-512"),"Modified payload was not rejected by digest");
                    return;
                }
            }
            throw new InvalidDataException("Modified installer was accepted");
        }
        finally { File.Delete(bad); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            DesktopRuntimeTest.Run();
            PawnDriverTest.Run();
            StartupTaskTest.Run();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Func<string> desktop=()=>"10.0.14", pawn=()=>"2.2.0", missing=()=>null;
            TestPrompt("ready",desktop,pawn,false,false,true);
            TestPrompt("neither",missing,missing,true,true,false);
            TestPrompt("desktop",missing,pawn,true,false,false);
            TestPrompt("driver",desktop,missing,false,true,true);
            TestPrompt("disabled",desktop,delegate { throw new InvalidOperationException("Windows has disabled the PawnIO driver."); },false,false,true);
            Require(Check.Result(0,false,true)==null,"Success not recognized");
            Require(Check.Result(0,false,false)!=null,"Missing component marked as installed");
            Require(Check.Result(1602,true,true).Contains("cancelled"),"Cancel not detected");
            Require(Check.Result(3010,false,true).Contains("restart"),"Restart not detected");
            Require(Check.Result(1603,true,true)!=null,"MSI failure not detected");
            Console.WriteLine("Disclaimer, prerequisites, setup choices, LCD name, cancel, failure and restart checks passed.");
            Console.WriteLine("Local .NET Desktop x64 "+(DesktopRuntime.Detect()??"absent")+
                " / PawnIO "+(new Check(PawnDriver.Detect).Version??"unavailable"));
            var setup=Assembly.LoadFile(Path.GetFullPath(args[0]));
            foreach(var name in new[]{"LICENSE.txt","DISCLAIMER.txt"})
            using(var reader=new StreamReader(setup.GetManifestResourceStream(name)))
                Require(reader.ReadToEnd()==File.ReadAllText(Path.Combine("..","portable",name)),
                        "Setup and portable package differ for "+name);
            foreach(var reference in setup.GetReferencedAssemblies())
                Require(reference.Version.Major==4,"Setup needs a non-Framework assembly");
            using(var source=setup.GetManifestResourceStream(Package.App.FileName))
            using(var copy=new FileStream(Path.GetRandomFileName(),FileMode.CreateNew,FileAccess.ReadWrite,
                                         FileShare.Read,81920,FileOptions.DeleteOnClose))
            {
                source.CopyTo(copy);
                Package.App.Verify(copy);
                Console.WriteLine("The setup executable contains the verified MSI.");
            }
            if(args.Length>1) TestPackages(args[1],args.Length>2 && args[2]=="--download");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
