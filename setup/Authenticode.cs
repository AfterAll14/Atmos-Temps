using System;
using System.IO;
using System.Runtime.InteropServices;

// WinVerifyTrust checks Windows' Authenticode policy. The SHA-512 pin in
// Packages.cs independently identifies the exact supplier and release.
internal static class Authenticode
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public int Size;
        public IntPtr Path, Handle, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public IntPtr Callback, Client;
        public int Ui, Revocation, Choice;
        public IntPtr File;
        public int StateAction;
        public IntPtr State, Reference;
        public int Flags, UiContext;
        public IntPtr Settings;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling=true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

    internal static void Check(string path)
    {
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file=new FileInfo { Size=Marshal.SizeOf(typeof(FileInfo)), Path=Marshal.StringToCoTaskMemUni(path) };
        var data=new TrustData { Size=Marshal.SizeOf(typeof(TrustData)), Ui=2, Choice=1, StateAction=1 };
        try
        {
            data.File=Marshal.AllocHGlobal(file.Size);
            Marshal.StructureToPtr(file,data.File,false);
            int result=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
            if(result!=0)
                throw new InvalidDataException("Windows could not verify the publisher signature (0x"+result.ToString("X8")+"). Nothing was run.");
        }
        finally
        {
            if(data.State!=IntPtr.Zero)
            {
                data.StateAction=2;
                WinVerifyTrust(new IntPtr(-1),ref action,ref data);
            }
            Marshal.FreeHGlobal(data.File);
            Marshal.FreeCoTaskMem(file.Path);
        }
    }
}
