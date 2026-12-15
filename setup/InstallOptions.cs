using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

internal sealed class InstallOptions
{
    internal readonly string Folder,PcName;
    internal readonly bool DesktopShortcut,Startup,Launch;

    internal static string DefaultFolder
    {
        get
        {
            string saved=StartupTask.RegisteredFolder();
            return saved??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Atmos Temps");
        }
    }

    internal InstallOptions(string folder,string pcName,bool desktopShortcut,bool startup,bool launch)
    {
        Folder=folder;
        if(!LcdName.TryNormalize(pcName,out PcName))
            throw new ArgumentException("Enter a valid PC name for the LCD.","pcName");
        DesktopShortcut=desktopShortcut;
        Startup=startup;
        Launch=launch;
    }

    // Keep the name in the interactive user's profile, out of the MSI
    // command line and installer logs. A pending restart is still success.
    internal void SavePcNameIfInstalled(int exitCode,Action<string> save)
    {
        if(exitCode==0 || exitCode==3010 || exitCode==1641) save(PcName);
    }

    // Older versions could leave the NVIDIA driver's empty log directory
    // after uninstall. Allow only that exact tree, with no files or links.
    private static bool EmptyOrDriverFolders(string path)
    {
        var root=new DirectoryInfo(path);
        var current=root;
        string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        bool protectedPath=path.StartsWith(programs+@"\",StringComparison.OrdinalIgnoreCase);
        foreach(string name in new[]{"Lakeside","NVIDIA Corporation","umdlogs"})
        {
            using(var items=current.EnumerateFileSystemInfos().GetEnumerator())
            {
                if(!items.MoveNext())return current==root;
                var child=items.Current as DirectoryInfo;
                if(child==null || !String.Equals(child.Name,name,StringComparison.OrdinalIgnoreCase) ||
                   (child.Attributes&FileAttributes.ReparsePoint)!=0 || items.MoveNext() ||
                   (protectedPath && !StartupTask.TrustedDirectory(child)))return false;
                current=child;
            }
        }
        using(var logs=current.EnumerateFileSystemInfos().GetEnumerator())return !logs.MoveNext();
    }

    internal static string ValidateFolder(string path)
    {
        const string invalid="Choose a valid folder on a local fixed drive.";
        if(String.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path,@"^[a-zA-Z]:\\") ||
            path.Substring(2).IndexOfAny(new[]{'"','<','>','|',':','*','?','/','%','\r','\n','\t'})>=0)
            return invalid;
        try
        {
            string dest=StartupTask.Folder(path);
            if(dest.Length>180)return "Choose a shorter path so Windows can install all files.";
            if(dest.Length<=3 || !String.Equals(dest,path.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase) ||
               new DriveInfo(dest.Substring(0,3)).DriveType!=DriveType.Fixed || File.Exists(dest))return invalid;
            foreach(string part in dest.Substring(3).Split('\\'))
            {
                if(part.Length==0 || part.EndsWith(".") || part.Trim()!=part ||
                   Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase))
                    return invalid;
            }
            for(var dir=new DirectoryInfo(dest);dir!=null;dir=dir.Parent)
                if(dir.Exists && (dir.Attributes&FileAttributes.ReparsePoint)!=0)
                    return "Choose a local folder without junctions or symbolic links.";
            var windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\";
            if((dest+@"\").StartsWith(windows,StringComparison.OrdinalIgnoreCase))
                return "Choose an application folder outside the Windows directory.";
            if(Directory.Exists(dest) && !String.Equals(dest,StartupTask.RegisteredFolder(),StringComparison.OrdinalIgnoreCase) &&
               !EmptyOrDriverFolders(dest))return "Choose an empty folder or a new subfolder for Atmos Temps.";
            return null;
        }
        catch(Exception e)
        {
            if(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
               e is NotSupportedException || e is System.Security.SecurityException) return invalid;
            throw;
        }
    }

    internal string InstallerArguments(string msi)
    {
        string error=ValidateFolder(Folder);
        if(error!=null)throw new IOException(error);
        return "/i \""+msi+"\" /passive /norestart INSTALLFOLDER=\""+StartupTask.Folder(Folder)+
            "\" DESKTOPSHORTCUT="+(DesktopShortcut?"1":"0")+" STARTUPTASK="+(Startup?"1":"0")+
            " CALLERSID=\""+StartupTask.User()+"\"";
    }

    internal void LaunchApp()
    {
        string installed=StartupTask.RegisteredFolder();
        if(!String.Equals(installed,StartupTask.Folder(Folder),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Windows did not confirm the installation folder. Use the Start menu shortcut.");
        string path=Path.Combine(installed,"AtmosTemps.exe");
        if(!File.Exists(path)) throw new FileNotFoundException("The installed app could not be found.");
        using(var process=Process.Start(new ProcessStartInfo(path) { WorkingDirectory=installed,UseShellExecute=true }))
            if(process==null)throw new IOException("Windows could not open Atmos Temps.");
    }
}
