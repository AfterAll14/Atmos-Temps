using System.Collections.Generic;
using System;
using System.Runtime.InteropServices;

namespace AtmosTemps;

// Read the WDDM main adapter temperature (not a vendor's hot spot or VRAM).
// DXGI discovery is done once, independently of the device rendering Lakeside.
// The sensor thread owns the adapter handle and disposes it when polling ends.
internal sealed class WindowsGpu : IDisposable
{
    private uint handle;
    internal string Info { get; private set; } = "WDDM unavailable";

    internal unsafe WindowsGpu(string deviceName)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            string.IsNullOrWhiteSpace(deviceName)) return;
        try
        {
            if (!Find(deviceName.Trim(), out Luid id))
            {
                Info = "WDDM requires a unique DXGI match for " + deviceName;
                return;
            }
            var open = new OpenRequest { Adapter = id };
            int status = D3DKMTOpenAdapterFromLuid(ref open);
            if (status != 0 || open.Handle == 0)
            {
                Info = $"WDDM open failed 0x{status:X8}";
                return;
            }
            handle = open.Handle;
            // Index zero is unambiguous only for a single physical adapter.
            uint count = 0;
            status = Query(30, &count, sizeof(uint)); // KMTQAITYPE_PHYSICALADAPTERCOUNT
            if (status != 0 || count != 1)
            {
                Info = $"WDDM physical adapter count {count}, status 0x{status:X8}";
                Dispose();
                return;
            }
            Info = "WDDM main temperature on " + deviceName;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Dispose();
        }
    }

    internal unsafe double? Read()
    {
        if (handle == 0) return null;
        PerfData data = default; // PhysicalAdapterIndex = 0, clear stale data.
        int status = Query(62, &data, sizeof(PerfData)); // KMTQAITYPE_ADAPTERPERFDATA
        if (status != 0)
        {
            Info = $"WDDM temperature unavailable 0x{status:X8}";
            Dispose();
            return null;
        }
        // WDK d3dkmthk.h, D3DKMT_ADAPTER_PERFDATA.Temperature uses 0.1 °C.
        return data.Temperature is > 0 and <= 1300 ? data.Temperature / 10.0 : null;
    }

    private unsafe int Query(uint type, void* data, int size)
    {
        var q = new AdapterQuery { Handle = handle, Type = type, Data = (IntPtr)data, Size = (uint)size };
        return D3DKMTQueryAdapterInfo(ref q);
    }

    public void Dispose()
    {
        if (handle == 0) return;
        uint h = handle;
        handle = 0;
        D3DKMTCloseAdapter(ref h);
    }

    // Probe once per tray launch, never during temperature sampling. Keep the
    // original EnumAdapters1 slot even when intermediate adapters are skipped.
    internal static List<RenderAdapter> RenderAdapters()
    {
        var cards=new List<RenderAdapter>();
        try
        {
            Adapters((index,d,adapter)=>
            {
                if(index>251 || (d.Flags&3)!=0 || String.IsNullOrWhiteSpace(d.Name) ||
                   !RenderDevice(d.Adapter,out string address) || !CanRender(adapter))return;
                string model=$"{d.Vendor:X4}:{d.Device:X4}:{d.Subsystem:X8}";
                ulong luid=((ulong)(uint)d.Adapter.High<<32)|d.Adapter.Low;
                cards.Add(new RenderAdapter((int)index,d.Name.Trim(),d.Vendor,model,address,luid));
            });
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Program.Note("Direct3D adapter discovery unavailable: "+e.Message);
        }
        return cards;
    }

    private static bool CanRender(IntPtr adapter)
    {
        // Require the same feature level and event queue as the native scene.
        uint level=0xb000; // D3D_FEATURE_LEVEL_11_0
        if(D3D11CreateDevice(adapter,0,IntPtr.Zero,1,ref level,1,7,out var device,IntPtr.Zero,IntPtr.Zero)<0)
            return false;
        try
        {
            var iid=new Guid("05008617-fbfd-4051-a790-144884b4f6a9"); // IDXGIDevice2
            if(Marshal.QueryInterface(device,in iid,out var queue)<0)return false;
            Marshal.Release(queue);
            return true;
        }
        finally { Marshal.Release(device); }
    }

    private static unsafe bool RenderDevice(Luid id,out string address)
    {
        address=null;
        var open=new OpenRequest { Adapter=id };
        if(D3DKMTOpenAdapterFromLuid(ref open)!=0 || open.Handle==0)return true;
        try
        {
            // D3DKMT_ADAPTERTYPE: an indirect display can inherit its host
            // GPU's DXGI name and pass D3D11CreateDevice via that same GPU.
            uint type=0;
            var query=new AdapterQuery { Handle=open.Handle,Type=15,Data=(IntPtr)(&type),Size=sizeof(uint) };
            if(D3DKMTQueryAdapterInfo(ref query)==0 && !RenderChoices.IsRenderer(type))return false;
            AdapterAddress a=default;
            query=new AdapterQuery { Handle=open.Handle,Type=6,Data=(IntPtr)(&a),Size=(uint)sizeof(AdapterAddress) };
            if(D3DKMTQueryAdapterInfo(ref query)==0 && a.Bus<=255 && a.Device<=31 && a.Function<=7)
                address=$"{a.Bus:X2}:{a.Device:X2}.{a.Function}";
            return true;
        }
        finally { D3DKMTCloseAdapter(ref open.Handle); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct AdapterAddress { public uint Bus,Device,Function; }
    [DllImport("d3d11.dll",ExactSpelling=true)]
    private static extern int D3D11CreateDevice(IntPtr adapter,int driverType,IntPtr software,uint flags,
        ref uint levels,uint count,uint sdk,out IntPtr device,IntPtr selected,IntPtr context);

    private static bool Find(string name, out Luid id)
    {
        id=default;
        bool found=false;
        foreach(var d in Adapters())
        {
            if(!string.Equals(name,d.Name.Trim(),StringComparison.OrdinalIgnoreCase))continue;
            if(found)return false;
            id=d.Adapter;
            found=true;
        }
        return found;
    }

    private static List<Description> Adapters(Action<uint,Description,IntPtr> visit=null)
    {
        var result=new List<Description>();
        Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        if (CreateDXGIFactory1(ref iid, out IntPtr factory) < 0) return result;
        try
        {
            var enumerate = Method<EnumAdapters1>(factory, 12);
            for (uint i = 0; ; ++i)
            {
                int hr = enumerate(factory, i, out IntPtr adapter);
                if (hr == unchecked((int)0x887A0002)) return result; // DXGI_ERROR_NOT_FOUND
                if (hr < 0) return new(); // An incomplete list cannot prove a unique name.
                try
                {
                    if (Method<GetDesc1>(adapter, 10)(adapter, out Description d) < 0) return new();
                    if ((d.Flags & 2) == 0)
                    {
                        result.Add(d);
                        visit?.Invoke(i,d,adapter);
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
    }

    // ABI from Windows SDK dxgi.h and d3dkmthk.h on x64.
    private static T Method<T>(IntPtr obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));
    private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);
    private delegate int GetDesc1(IntPtr adapter, out Description description);
    [StructLayout(LayoutKind.Sequential)] private struct Luid { public uint Low, High; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public UIntPtr Video, SystemMemory, Shared;
        public Luid Adapter;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct OpenRequest { public Luid Adapter; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct AdapterQuery
    { public uint Handle, Type; public IntPtr Data; public uint Size; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] private struct PerfData
    {
        [FieldOffset(0)] public uint PhysicalAdapterIndex;
        [FieldOffset(56)] public uint Temperature;
    }
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref OpenRequest request);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref uint handle);
}
