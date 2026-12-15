using System;
using System.IO;
using System.Security.Principal;

// Fake Task Scheduler definitions. No tasks are registered, executed or removed.
internal static class StartupTaskTest
{
    private const string Folder=@"C:\Example Apps\Atmos Temps";
    private const string Marker="Atmos Temps LCD at sign-in (61D8B857-EED0-4C95-9C62-786DEB1DFF79)";
    private const string Other="S-1-5-21-101-202-303-4004";

    private static void Check(string expected,string name,string principal,string trigger,
                              string path=Folder,string marker=Marker,string argument="--startup")
    {
        var task=new {
            Name=name,
            Definition=new {
                Principal=new { UserId=principal,LogonType=3 },
                RegistrationInfo=new { Description=marker },
                Triggers=new System.Collections.Generic.Dictionary<int,object> {
                    {1,new { Type=9,UserId=trigger }}
                },
                Actions=new System.Collections.Generic.Dictionary<int,object> {
                    {1,new { Type=0,Path=Path.Combine(path,"AtmosTemps.exe"),
                             WorkingDirectory=path,Arguments=argument }}
                }
            }
        };
        string actual=StartupTask.Owner(task,Folder);
        if(actual!=expected)throw new Exception("Incorrect task ownership for "+name);
    }

    internal static void Run()
    {
        string user=StartupTask.User();
        string account;
        using(var identity=WindowsIdentity.GetCurrent())account=identity.Name;
        if(StartupTask.Name!="Atmos Temps startup")throw new Exception("Unexpected sign-in task name.");
        string legacy="Atmos Temps - "+user;
        Check(user,StartupTask.Name,user,user);
        Check(user,StartupTask.Name,account,user);
        Check(user,StartupTask.Name,user,account);
        Check(user,legacy,user,account);
        Check(Other,StartupTask.Name,Other,Other);
        Check(null,legacy,Other,Other);
        Check(null,StartupTask.Name,Other,user);
        Check(null,StartupTask.Name,user,null);
        Check(null,StartupTask.Name,user,user,marker:"Other app");
        Check(null,StartupTask.Name,user,user,path:@"C:\Other");
        Check(null,StartupTask.Name,user,user,argument:"--something-else");
        Check(null,"Different task",user,user);
        Check(null,StartupTask.Name,"S-1-5-18","S-1-5-18");
    }
}
