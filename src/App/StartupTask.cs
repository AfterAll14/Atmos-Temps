using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

// Shared by the MSI helper (.NET Framework) and the tray (.NET 10).
// The task always belongs to a specific interactive user. It stores no password.
internal static class StartupTask
{
    internal const string Name="Atmos Temps startup";
    private const string LegacyPrefix="Atmos Temps - ";
    private const string Marker="Atmos Temps LCD at sign-in (61D8B857-EED0-4C95-9C62-786DEB1DFF79)";
    private const string Argument="--startup";
    internal const string InstallKey=@"SOFTWARE\AtmosTemps\Standalone";

    internal static string Folder(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
    }

    internal static string User()
    {
        using(var identity=WindowsIdentity.GetCurrent()) return identity.User.Value;
    }

    private static void ValidateUser(string user)
    {
        var id=new SecurityIdentifier(user);
        if(!id.IsAccountSid() || id.Value!=user)
            throw new ArgumentException("A Windows user account is required for start at sign-in.");
    }

    // Task Scheduler can expose a SID for the principal but DOMAIN\name for
    // the trigger, even when creation supplied the SID for both.
    private static string AccountSid(string value)
    {
        if(String.IsNullOrWhiteSpace(value))return null;
        try
        {
            var id=value.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase)
                ? new SecurityIdentifier(value)
                : (SecurityIdentifier)new NTAccount(value).Translate(typeof(SecurityIdentifier));
            return id.IsAccountSid()?id.Value:null;
        }
        catch(IdentityNotMappedException){return null;}
        catch(ArgumentException){return null;}
    }

    internal static string RegisteredFolder()
    {
        using(var key=Registry.LocalMachine.OpenSubKey(InstallKey))
        {
            var value=key==null ? null : key.GetValue("InstallFolder") as string;
            return String.IsNullOrEmpty(value) ? null : Folder(value);
        }
    }

    private static bool Same(string left,string right)
    {
        return String.Equals(left,right,StringComparison.OrdinalIgnoreCase);
    }

    private static dynamic Scheduler()
    {
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
        service.Connect();
        return service;
    }

    private static dynamic Lookup(dynamic root,string name)
    {
        try { return root.GetTask(name); }
        catch(Exception e) { if(e.HResult==unchecked((int)0x80070002)) return null; throw; }
    }

    internal static string Owner(dynamic task,string directory)
    {
        if(task==null)return null;
        string name=task.Name;
        if(!Same(name,Name) && !name.StartsWith(LegacyPrefix,StringComparison.OrdinalIgnoreCase))return null;
        dynamic d=task.Definition;
        if((string)d.RegistrationInfo.Description!=Marker || (int)d.Actions.Count!=1 ||
           (int)d.Triggers.Count!=1 || (int)d.Principal.LogonType!=3)return null;
        dynamic run=d.Actions[1];
        if((int)run.Type!=0 || !Same((string)run.Path,Path.Combine(directory,"AtmosTemps.exe")) ||
            !Same((string)run.WorkingDirectory,directory) || (string)run.Arguments!=Argument)return null;
        dynamic trigger=d.Triggers[1];
        if((int)trigger.Type!=9)return null;
        string user=AccountSid((string)d.Principal.UserId);
        if(user==null || user!=AccountSid((string)trigger.UserId))return null;
        return Same(name,Name) || Same(name,LegacyPrefix+user) ? user : null;
    }

    internal static bool IsEnabled()
    {
        string user=User(), directory=Folder(AppDomain.CurrentDomain.BaseDirectory);
        dynamic root=Scheduler().GetFolder(@"\");
        foreach(string name in new[]{Name,LegacyPrefix+user})
        {
            dynamic task=Lookup(root,name);
            if(Owner(task,directory)==user && task.Enabled)return true;
        }
        return false;
    }

    internal static void SetEnabled(bool enabled)
    {
        Configure(Folder(AppDomain.CurrentDomain.BaseDirectory),User(),enabled);
    }

    // A user-writable custom location must never become a silent elevation
    // path. Outside a protected installation Windows asks at launch instead.
    private static bool Protected(string directory)
    {
        string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if(!Same(RegisteredFolder(),directory) ||
           !directory.StartsWith(programs+@"\",StringComparison.OrdinalIgnoreCase))return false;
        for(var dir=new DirectoryInfo(directory);dir!=null&&!Same(dir.FullName,programs);dir=dir.Parent)
            if(!TrustedDirectory(dir))return false;
        return true;
    }

    internal static bool TrustedDirectory(DirectoryInfo dir)
    {
        if((dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        var acl=dir.GetAccessControl();
        if(!Trusted((SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier))))return false;
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier)))
        {
            if(rule.AccessControlType!=AccessControlType.Allow ||
               (rule.PropagationFlags&PropagationFlags.InheritOnly)!=0)continue;
            const FileSystemRights change=FileSystemRights.Write|FileSystemRights.Delete|
                FileSystemRights.DeleteSubdirectoriesAndFiles|FileSystemRights.ChangePermissions|
                FileSystemRights.TakeOwnership;
            if((rule.FileSystemRights&change)!=0 && !Trusted((SecurityIdentifier)rule.IdentityReference))
                return false;
        }
        return true;
    }

    private static bool Trusted(SecurityIdentifier sid)
    {
        return sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
            sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) ||
            sid.Value=="S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    }

    internal static void Configure(string directory,string user,bool enabled)
    {
        ValidateUser(user);
        dynamic service=Scheduler(), root=service.GetFolder(@"\");
        dynamic existing=Lookup(root,Name);
        string legacy=LegacyPrefix+user;
        if(!enabled)
        {
            if(Owner(existing,directory)==user)root.DeleteTask(Name,0);
            if(Owner(Lookup(root,legacy),directory)==user)root.DeleteTask(legacy,0);
            return;
        }
        if(existing!=null && Owner(existing,directory)!=user)
            throw new InvalidOperationException("The task “"+Name+"” belongs to another account or application. It was left unchanged.");
        Register(service,root,directory,user,Name,true,existing!=null);
        // Only retire the old name once the replacement is known to be valid.
        if(Owner(Lookup(root,legacy),directory)==user)root.DeleteTask(legacy,0);
    }

    private static void Register(dynamic service,dynamic root,string directory,string user,string name,bool enabled,bool update)
    {
        string exe=Path.Combine(directory,"AtmosTemps.exe");
        if(!File.Exists(exe) || !File.Exists(Path.Combine(directory,"AtmosTemps.dll")))
            throw new FileNotFoundException("The Atmos Temps application files are missing.");
        dynamic d=service.NewTask(0);
        d.RegistrationInfo.Description=Marker;
        d.Principal.UserId=user;
        d.Principal.LogonType=3;
        d.Principal.RunLevel=Protected(directory)?1:0;
        d.Settings.Enabled=enabled;
        d.Settings.AllowDemandStart=true;
        d.Settings.MultipleInstances=2;
        d.Settings.DisallowStartIfOnBatteries=false;
        d.Settings.StopIfGoingOnBatteries=false;
        d.Settings.ExecutionTimeLimit="PT0S";
        d.Settings.Priority=7;
        dynamic trigger=d.Triggers.Create(9);
        trigger.UserId=user;
        trigger.Delay="PT7S";
        dynamic action=d.Actions.Create(0);
        action.Path=exe;
        action.WorkingDirectory=directory;
        action.Arguments=Argument;
        // Do not overwrite an unrelated task created between lookup and registration.
        root.RegisterTaskDefinition(name,d,update?4:2,user,null,3,null);
        if(Owner(Lookup(root,name),directory)!=user)throw new IOException("Could not verify the sign-in task.");
    }

    internal static string[] Snapshot(string directory)
    {
        var saved=new List<string>();
        dynamic root=Scheduler().GetFolder(@"\");
        foreach(dynamic task in root.GetTasks(1))
        {
            string id=Owner(task,directory);
            if(id==null)continue;
            saved.Add((Same((string)task.Name,Name)?"N":"L")+((bool)task.Enabled?"1":"0")+id);
        }
        return saved.ToArray();
    }

    internal static void Remove(string directory,string[] saved)
    {
        foreach(string entry in saved)Configure(directory,entry.Substring(2),false);
    }

    internal static void Restore(string directory,string[] saved,string exceptUser)
    {
        // Restore exactly the previous names and enabled states on rollback.
        // Never use a command line, arbitrary task name or XML from the journal.
        foreach(string entry in saved)
        {
            string user=entry.Substring(2);
            if(user==exceptUser)continue;
            ValidateUser(user);
            string name=entry[0]=='N'?Name:LegacyPrefix+user;
            dynamic service=Scheduler(), root=service.GetFolder(@"\");
            Register(service,root,directory,user,name,entry[1]=='1',false);
        }
    }
}
