using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

// A native x64 Framework app embedded in Windows Installer's Binary table.
// No command is ever loaded from the selected folder. All matching processes
// are identified by their full executable path before signalling shutdown.
internal static class Lifecycle
{
    private const string Journal=@"SOFTWARE\AtmosTemps\Lifecycle";
    private const string Exit=@"Global\AtmosTemps.2516.0222.Exit.";

    private static bool Same(string a,string b)
    {
        return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    }

    private static bool Signal(string name)
    {
        try
        {
            using(var signal=EventWaitHandle.OpenExisting(name, System.Security.AccessControl.EventWaitHandleRights.Modify))
                return signal.Set();
        }
        catch(WaitHandleCannotBeOpenedException){ return false; }
        catch(UnauthorizedAccessException){ return false; }
    }

    private static void CloseApps(string folder)
    {
        var pending=new List<Process>();
        try
        {
            foreach(string relative in new[]{@"Lakeside\Lakeside Controls.exe","AtmosTemps.exe",@"Lakeside\node.exe"})
            {
                string target=Path.Combine(folder,relative);
                foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(relative)))
                {
                    bool include=false;
                    try
                    {
                        if(!Same(process.MainModule.FileName,target))continue;
                        include=true;
                        pending.Add(process);
                        // The tray owns its renderer. Its normal dispose closes
                        // the pipe, clears the icon and releases the LCD.
                        if(relative.EndsWith("node.exe"))continue;
                        if(!Signal(Exit+process.Id))
                        {
                            if(relative=="AtmosTemps.exe")
                                Signal(@"Local\AtmosTemps.2516.0222.Standalone.CombinedStop");
                            else process.CloseMainWindow();
                        }
                    }
                    catch(InvalidOperationException){ /* Exited during enumeration. */ }
                    catch(System.ComponentModel.Win32Exception){ /* Protected unrelated processes. */ }
                    finally { if(!include)process.Dispose(); }
                }
            }
            foreach(var process in pending)
                if(!process.WaitForExit(15000))throw new IOException("Close Atmos Temps and Lakeside controls before continuing.");
        }
        finally { foreach(var p in pending)p.Dispose(); }
    }

    private static void Prepare(string folder,string product,bool removing)
    {
        CloseApps(folder);
        var tasks=StartupTask.Snapshot(folder);
        // Pin the registered root before RemoveRegistryValues. Never take
        // an uninstall cleanup path from a command line alone.
        using(var state=Registry.LocalMachine.CreateSubKey(Journal))
        {
            state.SetValue(product,tasks,RegistryValueKind.MultiString);
            state.DeleteValue(product+".root",false);
            if(removing && Same(folder,StartupTask.RegisteredFolder()))
                state.SetValue(product+".root",folder,RegistryValueKind.String);
        }
        StartupTask.Remove(folder,tasks);
    }

    private static void Finish(string folder,string product,bool rollback)
    {
        using(var state=Registry.LocalMachine.OpenSubKey(Journal,true))
        {
            var tasks=state==null?null:state.GetValue(product) as string[];
            if(tasks==null)return;
            if(rollback)
            {
                StartupTask.Remove(folder,StartupTask.Snapshot(folder));
                if(Same(folder,StartupTask.RegisteredFolder()))
                    StartupTask.Restore(folder,tasks,null);
            }
            else if(Same(folder,state.GetValue(product+".root") as string) &&
                    StartupTask.RegisteredFolder()==null)
            {
                // Commit runs after file removal. Never delete user files,
                // the new version on upgrade, or the old tree on rollback.
                InstallFolders.RemoveEmpty(folder);
            }
            state.DeleteValue(product+".root",false);
            state.DeleteValue(product,false);
        }
    }

    private static int Main(string[] args)
    {
        try
        {
            Guid id;
            if(args.Length<3 || !Guid.TryParseExact(args[2],"B",out id))return 2;
            string product=id.ToString("B");
            if(args[1].Length<4 || args[1][1]!=':' || args[1][2]!='\\' ||
               !Char.IsLetter(args[1][0]))return 2;
            string folder=StartupTask.Folder(args[1]);
            if(folder.Length<4)return 2;
            if(args[0]=="stop")
            {
                if(Same(folder,StartupTask.RegisteredFolder()) ||
                   Same(folder,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"AtmosTemps Standalone")))
                    CloseApps(folder);
                return 0;
            }
            using(var identity=WindowsIdentity.GetCurrent())
                if(!identity.IsSystem)return 5;
            switch(args[0])
            {
                case "prepare":
                    Prepare(folder,product,args.Length==4 && Same(args[3],"ALL"));
                    break;
                case "apply":
                    if(args.Length!=5 || (args[4]!="0" && args[4]!="1") ||
                       !Same(folder,StartupTask.RegisteredFolder())) return 2;
                    // A maintenance operation only changes the requested user's setting.
                    using(var state=Registry.LocalMachine.OpenSubKey(Journal))
                    {
                        var tasks=state==null?null:state.GetValue(product) as string[];
                        if(tasks!=null)StartupTask.Restore(folder,tasks,args[3]);
                    }
                    if(args[4]=="1")StartupTask.Configure(folder,args[3],true);
                    break;
                case "restore":
                case "cleanup":
                    Finish(folder,product,args[0]=="restore");
                    break;
                default:return 2;
            }
            return 0;
        }
        catch(Exception ex)
        {
            // Never display a dialog in the noninteractive installer service.
            Console.Error.WriteLine(ex.Message);
            return ex.HResult==0?1:ex.HResult;
        }
    }
}
