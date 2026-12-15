using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AtmosTemps;

// Core temperature only. Match a unique adapter by its LHM name before
// sampling. A driver failure or an ambiguous match leaves fallback to the caller.
internal sealed class NvidiaTemperature : IDisposable
{
    private const string Lib = "nvml.dll";
    private const uint GpuTemperature = 308; // NVML_FI_DEV_GPU_TEMP (double, Celsius)
    private const uint GpuDie = 0;          // NVML_TEMPERATURE_GPU

    [StructLayout(LayoutKind.Sequential)]
    private struct Field
    {
        internal uint Id, Scope;
        internal long Timestamp, Latency;
        internal int Type, Result;
        internal double Value; // nvmlValue_t, valid only for NVML_VALUE_TYPE_DOUBLE
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Temperature { internal uint Version, Sensor; internal int Degrees; }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr handle);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib, ExactSpelling=true, CharSet=CharSet.Ansi)]
    private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlDeviceGetFieldValues(IntPtr device, int count, ref Field field);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlDeviceGetTemperatureV(IntPtr device, ref Temperature temperature);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)]
    private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint temperature);

    private IntPtr gpu;
    private bool initialized, fields = true, versioned = true, legacy = true;
    internal string Info { get; private set; } = "NVML unavailable";

    internal NvidiaTemperature(string deviceName)
    {
        if (!Environment.Is64BitProcess || !OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(deviceName)) return;
        try
        {
            if (nvmlInit_v2() != 0) return;
            initialized = true;
            if (nvmlDeviceGetCount_v2(out uint count) != 0) return;
            var name = new StringBuilder(128);
            IntPtr selected = IntPtr.Zero;
            for (uint i = 0; i < count; i++)
            {
                name.Clear();
                if (nvmlDeviceGetHandleByIndex_v2(i, out var card) != 0 ||
                    nvmlDeviceGetName(card, name, (uint)name.Capacity) != 0) return;
                if (!string.Equals(name.ToString(), deviceName, StringComparison.OrdinalIgnoreCase)) continue;
                if (selected != IntPtr.Zero) { Info = "NVML name is ambiguous"; return; }
                selected = card;
            }
            if (selected == IntPtr.Zero) { Info = "No matching NVML adapter"; return; }
            gpu = selected;
            fields = Fractional() != null;
            Info = fields ? "NVML subdegree GPU core" : "NVML integer GPU core";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { gpu = IntPtr.Zero; }
        finally { if (gpu == IntPtr.Zero) Dispose(); }
    }

    private double? Fractional()
    {
        var value = new Field { Id = GpuTemperature, Result = -1 };
        try
        {
            if (nvmlDeviceGetFieldValues(gpu, 1, ref value) == 0 && value.Result == 0 &&
                value.Type == 0 && value.Value is > 0 and <= 130) return value.Value;
        }
        catch (EntryPointNotFoundException) { fields = false; }
        return null;
    }

    internal double? Read()
    {
        if (gpu == IntPtr.Zero) return null;
        if (fields && Fractional() is double core) return core;
        if (versioned)
        {
            var temp = new Temperature { Version = (1u << 24) | (uint)Marshal.SizeOf<Temperature>(), Sensor = GpuDie };
            try
            {
                if (nvmlDeviceGetTemperatureV(gpu, ref temp) == 0 && temp.Degrees is > 0 and <= 130)
                    return temp.Degrees;
            }
            catch (EntryPointNotFoundException) { versioned = false; }
        }
        if (legacy)
        {
            try
            {
                if (nvmlDeviceGetTemperature(gpu, GpuDie, out uint whole) == 0 && whole is > 0 and <= 130)
                    return whole;
            }
            catch (EntryPointNotFoundException) { legacy = false; }
        }
        return null;
    }

    public void Dispose()
    {
        if (!initialized) return;
        gpu = IntPtr.Zero;
        initialized = false;
        try { nvmlShutdown(); } catch (EntryPointNotFoundException) { }
    }
}
