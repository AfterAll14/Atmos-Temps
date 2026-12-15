using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AtmosTemps;

// Task Scheduler starts this app at BelowNormal. Keep that priority and let
// Windows choose the processors. Opt out of execution-speed throttling only
// for the selected process, retaining any separate timer-resolution policy.
internal sealed class LakesideScheduling
{
    private const int ProcessPowerThrottling=4;
    private const uint ExecutionSpeed=1;
    [StructLayout(LayoutKind.Sequential)]
    private struct Policy { public uint Version, Control, State; }

    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool GetProcessInformation(SafeProcessHandle process,int kind,ref Policy policy,int length);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool SetProcessInformation(SafeProcessHandle process,int kind,ref Policy policy,int length);

    private bool requested;
    private Policy original;
    private bool saved;

    internal void Apply(Process process,bool enable)
    {
        if(requested==enable)return;
        requested=enable;
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        try
        {
            var handle=process.SafeHandle;
            var policy=new Policy{Version=1};
            int size=Marshal.SizeOf<Policy>();
            if(!GetProcessInformation(handle,ProcessPowerThrottling,ref policy,size))
            {
                Program.Note("Scheduling query unavailable: "+Marshal.GetLastWin32Error());
                return;
            }
            if(!saved){original=policy;saved=true;}
            policy.Control=(policy.Control&~ExecutionSpeed)|(enable?ExecutionSpeed:original.Control&ExecutionSpeed);
            policy.State=(policy.State&~ExecutionSpeed)|(enable?0u:original.State&ExecutionSpeed);
            if(!SetProcessInformation(handle,ProcessPowerThrottling,ref policy,size))
                Program.Note("Could not apply scheduling hint: "+Marshal.GetLastWin32Error());
        }
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or EntryPointNotFoundException)
        { Program.Note("Scheduling hint unavailable: "+e.Message); }
    }
}
