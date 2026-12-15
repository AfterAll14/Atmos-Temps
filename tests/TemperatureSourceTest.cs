// Compiled only by Test-TemperatureSource.ps1. This fixture replaces the
// library with a small in-memory device list and never opens real hardware.
using System;
using System.Collections.Generic;
using System.Linq;
using AtmosTemps;

namespace LibreHardwareMonitor.Hardware;

internal enum HardwareType { Cpu, GpuIntel, GpuAmd, GpuNvidia }
internal enum SensorType { Temperature, SmallData }

internal sealed class Computer
{
    internal static IHardware[] Devices;
    internal bool IsCpuEnabled, IsGpuEnabled;
    internal IEnumerable<IHardware> Hardware =>
        Devices.Where(h => h.HardwareType == HardwareType.Cpu ? IsCpuEnabled : IsGpuEnabled);
    internal void Open() { }
    internal void Close() { }
}

internal sealed class ISensor
{
    internal IHardware Hardware;
    internal SensorType SensorType;
    internal string Name;
    internal float? Value, Min;
    internal TimeSpan ValuesTimeWindow = TimeSpan.FromDays(1);
    internal void ResetMin() => Min = null;
}

internal sealed class IHardware
{
    internal Action<ISensor> SensorAdded;
    internal HardwareType HardwareType;
    internal string Name;
    internal string Identifier = "/unknown/0";
    internal bool Fail, Skip;
    internal int Updates;
    internal List<ISensor> Sensors = new();

    internal IHardware(HardwareType kind, string name, params (string Label, float Degrees)[] readings)
    {
        Name = name;
        HardwareType = kind;
        foreach (var (label, value) in readings)
            Sensors.Add(new ISensor {
                Hardware = this, Name = label, Value = value,
                SensorType = label == "GPU Memory Total" ? SensorType.SmallData : SensorType.Temperature
            });
    }

    internal void Update()
    {
        Updates++;
        if (Fail) throw new InvalidOperationException();
        // A skipped read leaves the last value visible with no fresh minimum.
        if (!Skip) foreach (var sensor in Sensors) sensor.Min = sensor.Value;
    }
}

public static class TemperatureSourceTest
{
    public static void Run()
    {
        PackageTemperature.Reading = WindowsGpu.Reading = NvidiaTemperature.Reading = null;
        var cpu = new IHardware(HardwareType.Cpu, "CPU", ("Core Max", 75), ("CPU Package", 53))
            { Identifier = "/intelcpu/0" };
        var integrated = new IHardware(HardwareType.GpuIntel, "iGPU", ("GPU Core", 38));
        var card = new IHardware(HardwareType.GpuAmd, "dGPU", ("GPU Hot Spot", 60),
            ("GPU Memory Total", 16000), ("GPU Core", 46), ("GPU Memory", 57));
        Computer.Devices = new[] { cpu, integrated, card };
        using (var source = new TemperatureSource(true, true))
        {
            if (source.Read() != (53d, 46d) || source.Read() != (53d, 46d))
                throw new Exception("Selection or steady reading failed");
            if (integrated.Updates != 1 || cpu.Updates != 3 || card.Updates != 3)
                throw new Exception("Repeated discovery or duplicate updates");
            if (Computer.Devices.SelectMany(h => h.Sensors).Any(s => s.ValuesTimeWindow != TimeSpan.Zero))
                throw new Exception("Sensor history still active");
            cpu.Skip = true;
            if (source.Read() != ((double?)null, 46d)) throw new Exception("Stale CPU temperature");
            cpu.Skip = false;
            card.Fail = true;
            if (source.Read() != (53d, (double?)null)) throw new Exception("GPU failure isolation");
            card.Fail = false;
            if (source.Read() != (53d, 46d)) throw new Exception("Recovery failed");
        }

        var previous = card.Updates;
        using (var source = new TemperatureSource(true, false))
            if (source.Read() != (53d, (double?)null) || card.Updates != previous)
                throw new Exception("CPU-only request accessed GPU");

        Computer.Devices = new[] {
            new IHardware(HardwareType.Cpu, "Other CPU", ("Core (Tctl/Tdie)", 47)) { Identifier = "/amdcpu/0" },
            new IHardware(HardwareType.GpuNvidia, "Other GPU", ("GPU Memory", 60))
        };
        using (var source = new TemperatureSource(true, true))
            if (source.Read() != (47d, (double?)null))
                throw new Exception("CPU selection or missing GPU core failed");

        TestNvidia(cpu, integrated);
        TestDiscreteWithoutCore(integrated);
        foreach(var kind in new[] { HardwareType.GpuAmd, HardwareType.GpuIntel })
            TestAmdCpu(kind);
    }

    private static void TestNvidia(IHardware cpu,IHardware integrated)
    {
        var card = new IHardware(HardwareType.GpuNvidia, "Card", ("GPU Core", 48), ("GPU Memory Total", 8192));
        Computer.Devices = new[] { cpu, integrated, card };
        PackageTemperature.Reading = 45;
        WindowsGpu.Reading = 46;
        NvidiaTemperature.Reading = 47;
        using var source = new TemperatureSource(true, true);

        // Compare query counts as well as final readings. Correct output can still
        // hide the cost of polling unused sources every second.
        void Check(SensorPath mode, double? expectedCpu, double? expectedGpu, int vendor, int windows,
                   int gpuFull = 0, int cpuFull = 0)
        {
            int cu = cpu.Updates, gu = card.Updates;
            PackageTemperature.Queries = WindowsGpu.Queries = NvidiaTemperature.Queries = 0;
            var actual = mode == SensorPath.Automatic ? source.Read() : source.Read(mode);
            string cpuLabel = expectedCpu == 45 ? "Intel package" : "LibreHardwareMonitor";
            string gpuLabel = expectedGpu switch
            {
                47 => "NVIDIA NVML",
                46 => "Windows WDDM",
                48 => "LibreHardwareMonitor",
                _ => "Unavailable"
            };
            if (source.CpuSource != cpuLabel || source.GpuSource != gpuLabel)
                throw new Exception($"Unexpected sensor labels {source.CpuSource} / {source.GpuSource}");
            if (actual != (expectedCpu,expectedGpu) ||
                PackageTemperature.Queries != (mode == SensorPath.Full ? 0 : 1) ||
                NvidiaTemperature.Queries != vendor || WindowsGpu.Queries != windows ||
                cpu.Updates != cu + cpuFull || card.Updates != gu + gpuFull)
                throw new Exception($"{mode} expected ({expectedCpu}, {expectedGpu}), got {actual}. " +
                    $"Calls to package, NVML, Windows, CPU and GPU refreshes: {PackageTemperature.Queries}, " +
                    $"{NvidiaTemperature.Queries}, {WindowsGpu.Queries}, {cpu.Updates-cu}, {card.Updates-gu}");
        }

        Check(SensorPath.Automatic, 45, 47, 1, 0);
        Check(SensorPath.WindowsFirst, 45, 46, 0, 1);
        if (NvidiaTemperature.Selected != card.Name || WindowsGpu.Selected != card.Name)
            throw new Exception("Readers selected different adapters");
        Check(SensorPath.Nvidia, 45, 47, 1, 0);
        Check(SensorPath.Windows, 45, 46, 0, 1);
        Check(SensorPath.Full, 53, 48, 0, 0, gpuFull: 1, cpuFull: 1);

        NvidiaTemperature.Reading = null;
        Check(SensorPath.Nvidia, 45, null, 1, 0);
        Check(SensorPath.Automatic, 45, 46, 1, 1);
        WindowsGpu.Reading = null;
        Check(SensorPath.Automatic, 45, 48, 1, 1, gpuFull: 1);
        card.Skip = true;
        Check(SensorPath.Automatic, 45, null, 1, 1, gpuFull: 1);
        card.Skip = false;
        NvidiaTemperature.Reading = 47;
        Check(SensorPath.Windows, 45, null, 0, 1);
        Check(SensorPath.WindowsFirst, 45, 47, 1, 1);
        PackageTemperature.Reading = null;
        Check(SensorPath.Automatic, 53, 47, 1, 0, cpuFull: 1);
        PackageTemperature.Reading = 45;
        Check(SensorPath.Automatic, 45, 47, 1, 0);
    }

    private static void TestDiscreteWithoutCore(IHardware integrated)
    {
        var card = new IHardware(HardwareType.GpuNvidia, "Discrete", ("GPU Memory Total", 16384));
        Computer.Devices = new[] { integrated, card };
        WindowsGpu.Reading = 46;
        NvidiaTemperature.Reading = 47;
        using var source = new TemperatureSource(false, true);
        int prior = integrated.Updates;
        if (source.Read().Gpu != 47d || source.GpuSource != "NVIDIA NVML" ||
            source.GpuName != card.Name || NvidiaTemperature.Selected != card.Name)
            throw new Exception("A discrete GPU without a library core sensor should use NVML");
        NvidiaTemperature.Reading = null;
        if (source.Read().Gpu != 46d || WindowsGpu.Selected != card.Name)
            throw new Exception("Windows fallback selected the wrong GPU");
        WindowsGpu.Reading = null;
        if (source.Read().Gpu.HasValue || integrated.Updates != prior)
            throw new Exception("A missing discrete value must never substitute the integrated GPU");
    }

    private static void TestAmdCpu(HardwareType gpuKind)
    {
        // Some AMD processors expose distinct control and die temperatures.
        var amd = new IHardware(HardwareType.Cpu, "CPU", ("Core (Tctl)", 72), ("Core (Tdie)", 52))
            { Identifier = "/amdcpu/0" };
        var gpu = new IHardware(gpuKind, "GPU", ("GPU Core", 49));
        Computer.Devices = new[] { amd, gpu };
        PackageTemperature.Attempts = PackageTemperature.Queries = 0;
        NvidiaTemperature.Selected = null;
        NvidiaTemperature.Queries = 0;
        PackageTemperature.Reading = 41;
        NvidiaTemperature.Reading = 42;
        WindowsGpu.Reading = 43;
        using var source = new TemperatureSource(true, true);
        int cu = amd.Updates, gu = gpu.Updates;
        if (source.Read() != (52d, 43d) || amd.Updates != cu+1 || gpu.Updates != gu ||
            source.CpuSource != "LibreHardwareMonitor" || source.GpuSource != "Windows WDDM")
            throw new Exception("AMD CPU should refresh through the library and GPU through Windows");
        WindowsGpu.Reading = null;
        if (source.Read() != (52d, 49d) || gpu.Updates != gu+1)
            throw new Exception("Missing Windows temperature should trigger a GPU refresh");
        amd.Fail = true;
        WindowsGpu.Reading = 44;
        if (source.Read() != ((double?)null, 44d) || gpu.Updates != gu+1 ||
            source.CpuSource != "Unavailable" || source.GpuSource != "Windows WDDM")
            throw new Exception("Failed AMD reading should stay missing while the GPU recovers");
        if (PackageTemperature.Attempts != 0 || PackageTemperature.Queries != 0 ||
            NvidiaTemperature.Selected != null || NvidiaTemperature.Queries != 0)
            throw new Exception("Unsupported readers opened on AMD or Intel hardware");
    }
}
