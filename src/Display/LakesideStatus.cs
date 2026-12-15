using System;
using System.ComponentModel;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace AtmosTemps;

// Read-only diagnostics for observers. The app never consumes these counters.
internal sealed class LakesideStatus : IDisposable
{
    private const string Name=Program.Session+"LakesideStatus.v1";
    private MemoryMappedFile section;
    private MemoryMappedViewAccessor view;
    private readonly object gate=new();
    // v1 layout: updated ms, app PID, renderer PID, USB frames, reserved,
    // last frame ms, reserved, scene, keepalives, missed frame slots,
    // renderer code (0 for CPU) and target fps. Keep offsets stable.
    private readonly long[] fields=new long[12];
    [DllImport("kernel32.dll",ExactSpelling=true)]
    internal static extern long GetTickCount64();
    [DllImport("advapi32.dll",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string text,uint version,out IntPtr result,IntPtr size);
    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool SetKernelObjectSecurity(SafeMemoryMappedFileHandle obj,uint info,IntPtr sd);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    internal LakesideStatus()
    {
        fields[1]=Environment.ProcessId;
        try
        {
            section=MemoryMappedFile.CreateNew(Name,fields.Length*8L);
            view=section.CreateViewAccessor();
            // Keep our initial writing view. Only allow new readers from
            // this Windows account, including its non-elevated desktop.
            using var user=WindowsIdentity.GetCurrent();
            if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(
                "D:P(A;;GR;;;"+user.User.Value+")",1,out IntPtr sd,IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if(!SetKernelObjectSecurity(section.SafeMemoryMappedFileHandle,4,sd))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { LocalFree(sd); }
            Write();
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Dispose();
            Program.Note("Lakeside counters unavailable: "+e.Message);
        }
    }

    private void Write()
    {
        if(view==null)return;
        view.Write(0,0L);
        view.WriteArray(8,fields,1,fields.Length-1);
        view.Write(0,GetTickCount64());
    }

    internal void Screen(int pid,int phase,bool frame=false,bool keepAlive=false,long missed=0,int backend=0,int rate=0)
    {
        lock(gate)
        {
            fields[2]=pid;
            fields[7]=phase;
            if(frame) { fields[3]++; fields[5]=GetTickCount64(); }
            if(keepAlive)fields[8]++;
            fields[9]+=missed;
            fields[10]=backend;
            fields[11]=rate;
            Write();
        }
    }

    public void Dispose()
    {
        view?.Dispose(); view=null;
        section?.Dispose(); section=null;
    }
}
