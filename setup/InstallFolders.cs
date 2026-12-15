using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Called only on successful removal of the registered machine installation.
// These are directories, never wildcard patterns. Even a single user file
// keeps its directory and ancestors intact.
internal static class InstallFolders
{
    private static readonly string[] Paths={
        @"Lakeside\NVIDIA Corporation\umdlogs", @"Lakeside\NVIDIA Corporation",
        @"Lakeside\Sim", @"Lakeside\canvas", @"Lakeside\Licenses",
        "Lakeside", "Licenses", ""
    };

    internal static void RemoveEmpty(string folder)
    {
        if(String.IsNullOrEmpty(folder) || folder.Length<4 || folder[1]!=':' || folder[2]!='\\' ||
            !String.Equals(Path.GetFullPath(folder),folder,StringComparison.OrdinalIgnoreCase))return;
        foreach(string relative in Paths)
        {
            string path=relative.Length==0?folder:Path.Combine(folder,relative);
            RemoveDirectoryIfEmpty(path);
        }
    }

    // Validate the opened object and remove through that same handle. Never
    // follow a junction to delete another directory, even in a custom folder
    // that can change during uninstall. Windows refuses nonempty directories.
    private static void RemoveDirectoryIfEmpty(string path)
    {
        for(var current=new DirectoryInfo(path);current!=null;current=current.Parent)
            if(!current.Exists || (current.Attributes&FileAttributes.ReparsePoint)!=0)return;
        const uint delete=0x10000,readAttributes=0x80,backupSemantics=0x02000000,openReparsePoint=0x00200000;
        using(var handle=CreateFileW(path,delete|readAttributes,FileShare.Read|FileShare.Write|FileShare.Delete,
                                     IntPtr.Zero,FileMode.Open,backupSemantics|openReparsePoint,IntPtr.Zero))
        {
            if(handle.IsInvalid)return;
            TagInfo info;
            const int fileAttributeTagInfo=9,fileDispositionInfo=4;
            if(!GetFileInformationByHandleEx(handle,fileAttributeTagInfo,out info,8) ||
               (info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)return;
            var actual=new StringBuilder(path.Length+5);
            uint length=GetFinalPathNameByHandleW(handle,actual,(uint)actual.Capacity,0);
            if(length==0 || length>=actual.Capacity ||
               !String.Equals(actual.ToString(),@"\\?\"+path,StringComparison.OrdinalIgnoreCase))return;
            int remove=1;
            SetFileInformationByHandle(handle,fileDispositionInfo,ref remove,4);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TagInfo { public FileAttributes Attributes; public uint Tag; }
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name,uint access,FileShare share,IntPtr security,
                                                     FileMode creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int kind,out TagInfo data,uint size);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder name,uint size,uint flags);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref int data,uint size);
}
