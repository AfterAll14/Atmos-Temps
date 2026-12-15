using System.Security.AccessControl;
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Atmos
{
    public sealed class ControlLink : IDisposable
    {
        const string LiveName = @"Local\AtmosTemps.2516.0222.LakesideControls.v1";
        readonly string name;
        // Generation at 0. Each record has an Int64 monotonic timestamp then its Int32 fields.
        const int Size = 96, Command = 16, Status = 48;
        const long Lease = 3000;
        readonly Mutex gate;
        readonly bool host;
        readonly long generation;
        SafeFileHandle section;
        MemoryMappedViewAccessor bridge;
        long lastRequest;
        int requested, cpu, gpu;
        bool disposed;

        // Managed CreateNew lacks a Windows ACL overload. Create a page-backed section
        // with a protected DACL granting access only to the current user's SID.
        [StructLayout(LayoutKind.Sequential)]
        struct Attributes { public int length; public IntPtr descriptor; public int inherit; }
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string text, uint version, out IntPtr result, IntPtr size);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFileMappingW(IntPtr file, ref Attributes attributes,
            uint protection, uint high, uint low, string name);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
        static extern SafeWaitHandle CreateMutexExW(ref Attributes attributes,string name,uint flags,uint access);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        // The WPF and PowerShell runtimes count time asleep differently in
        // Environment.TickCount64. Exchange only Windows awake milliseconds.
        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern bool QueryUnbiasedInterruptTime(out ulong ticks);
        static long Now()
        {
            if(!QueryUnbiasedInterruptTime(out ulong ticks))
                throw new IOException("Cannot read the Lakeside clock.");
            return (long)(ticks/10000UL);
        }

        MemoryMappedViewAccessor OpenView()
        {
            using var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite);
            return map.CreateViewAccessor(0,Size,MemoryMappedFileAccess.ReadWrite);
        }

        // The installed sensor reader runs elevated. The controls can also be
        // opened from the standard desktop. Only this user's LCD command page
        // and its lock accept medium-integrity writes, never the sensor feed.
        static IntPtr Security()
        {
            using var user=WindowsIdentity.GetCurrent();
            string sid=user.User.Value;
            if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    "D:P(A;;GA;;;"+sid+")S:(ML;;NW;;;ME)",1,out IntPtr sd,IntPtr.Zero))
                throw new IOException("Cannot secure the Lakeside controls.");
            return sd;
        }

        Mutex OpenGate()
        {
            if(!host)return MutexAcl.OpenExisting(name+".Lock",MutexRights.Synchronize|MutexRights.Modify);
            IntPtr sd=Security();
            try
            {
                var a=new Attributes { length=Marshal.SizeOf<Attributes>(), descriptor=sd };
                var handle=CreateMutexExW(ref a,name+".Lock",0,0x100001);
                if(handle.IsInvalid)
                {
                    int error=Marshal.GetLastWin32Error();
                    handle.Dispose();
                    throw new IOException("Cannot open the Lakeside lock. Windows error "+error);
                }
                var mutex=new Mutex(false);
                mutex.SafeWaitHandle.Dispose();
                mutex.SafeWaitHandle=handle;
                return mutex;
            }
            finally { LocalFree(sd); }
        }

        SafeFileHandle CreateBridge()
        {
            IntPtr sd=Security();
            try
            {
                var a=new Attributes { length=Marshal.SizeOf<Attributes>(), descriptor=sd };
                var handle=CreateFileMappingW(new IntPtr(-1),ref a,4,0,Size,name);
                int error=Marshal.GetLastWin32Error();
                if(handle.IsInvalid || error==183)
                {
                    handle.Dispose();
                    throw new IOException("Cannot create a unique Lakeside host. Windows error "+error);
                }
                return handle;
            }
            finally { LocalFree(sd); }
        }

        bool Enter(int ms)
        {
            if(disposed) throw new ObjectDisposedException(nameof(ControlLink));
            try { return gate.WaitOne(ms); }
            catch(AbandonedMutexException) { return true; }
        }

        ControlLink(bool owner,bool test)
        {
            host=owner;
            name=test?LiveName+".Test":LiveName;
            try {gate=OpenGate();}
            catch(WaitHandleCannotBeOpenedException ex) {throw new IOException("No Lakeside sender.",ex);}
            try
            {
                if(!Enter(500)) throw new TimeoutException("Lakeside controls are busy.");
                try
                {
                    if(host)
                    {
                        section=CreateBridge();
                        bridge=OpenView();
                        generation=BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0);
                        bridge.Write(0,generation);
                    }
                    else
                    {
                        using var view=OpenView();
                        generation=view.ReadInt64(0);
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
            catch { Dispose(); throw; }
        }

        public static ControlLink Host() => new ControlLink(true,false);
        public static ControlLink Connect() => new ControlLink(false,false);
        public static ControlLink TestHost() => new ControlLink(true,true);
        public static ControlLink TestClient() => new ControlLink(false,true);
        static bool Fresh(long stamp) => stamp>0 && Now()-stamp is >=0 and <=Lease;

        // The UI never retains the section. When a host exits even unexpectedly,
        // its name can be reused and old UI heartbeats cannot override a new host.
        int[] Client(int[] request)
        {
            if(host) throw new InvalidOperationException();
            if(!Enter(100)) return null;
            try
            {
                using var view=OpenView();
                if(view.ReadInt64(0)!=generation) return null;
                if(request!=null)
                {
                    Write(view,Command,request);
                    return null;
                }
                if(!Fresh(view.ReadInt64(Status))) return null;
                var fields=new int[8];
                view.ReadArray(Status+8,fields,0,fields.Length);
                return fields;
            }
            catch(FileNotFoundException) { return null; }
            finally { gate.ReleaseMutex(); }
        }

        static void Write(MemoryMappedViewAccessor view,int offset,int[] fields)
        {
            view.Write(offset,0L); // Invalidate first in case a writer exits mid-transaction.
            view.WriteArray(offset+8,fields,0,fields.Length);
            view.Write(offset,Now());
        }

        public void Request(int mode,int cpu,int gpu) => Client(new[]{mode,cpu,gpu});
        public int[] ReadStatus() => Client(null);

        public int[] ReadRequest()
        {
            if(!host) throw new InvalidOperationException();
            if(Enter(0))
            {
                try
                {
                    lastRequest=bridge.ReadInt64(Command);
                    requested=bridge.ReadInt32(Command+8);
                    cpu=bridge.ReadInt32(Command+12);
                    gpu=bridge.ReadInt32(Command+16);
                }
                finally { gate.ReleaseMutex(); }
            }
            if(Fresh(lastRequest))
            {
                if(requested==1 && cpu is >=10 and <=130 && gpu is >=10 and <=130)
                    return new[]{1,cpu,gpu};
                if(requested==2) return new[]{2,0,0};
            }
            return new[]{0,0,0};
        }

        public void Publish(int mode,int cpu,int gpu,int liveCpu,int liveGpu,int goal,int target,int remainingMs)
        {
            if(!host) throw new InvalidOperationException();
            if(!Enter(0)) return;
            try { Write(bridge,Status,new[]{mode,cpu,gpu,liveCpu,liveGpu,goal,target,remainingMs}); }
            finally { gate.ReleaseMutex(); }
        }

        public void Dispose()
        {
            if(disposed) return;
            disposed=true;
            bridge?.Dispose();
            section?.Dispose();
            gate.Dispose();
        }
    }
}
