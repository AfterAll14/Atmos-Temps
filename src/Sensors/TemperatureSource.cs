using System;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace AtmosTemps;

// The tray uses Automatic. Tests select a single provider to verify fallback behavior.
internal enum SensorPath { Automatic, Full, Windows, Nvidia, WindowsFirst }

internal sealed class TemperatureSource : IDisposable
{
    private readonly Computer computer;
    private readonly ISensor cpuSensor, gpuSensor;
    private readonly PackageTemperature package;
    private readonly WindowsGpu windows;
    private readonly NvidiaTemperature nvidia;
    private int cpuFast, cpuFull, gpuWindows, gpuNvidia, gpuFull;
    private bool closed;
    internal string Counts => $"intel={cpuFast} cpuFull={cpuFull} windows={gpuWindows} nvidia={gpuNvidia} gpuFull={gpuFull}";

    internal string Info { get; }
    internal string CpuName { get; }
    internal string GpuName { get; }
    internal string CpuSource { get; private set; } = "Unavailable";
    internal string GpuSource { get; private set; } = "Unavailable";

    internal TemperatureSource(bool cpu, bool gpu)
    {
        computer = new Computer { IsCpuEnabled = cpu, IsGpuEnabled = gpu };
        try
        {
            computer.Open();
            var devices = computer.Hardware.Where(h => h.HardwareType switch
            {
                HardwareType.Cpu => cpu,
                HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => gpu,
                _ => false
            }).ToArray();
            foreach (var hardware in devices)
            {
                foreach (var sensor in hardware.Sensors) DisableHistory(sensor);
                hardware.SensorAdded += DisableHistory;
                Refresh(hardware); // Some temperature channels activate on the first valid sample.
            }
            var processors = devices.Where(h => h.HardwareType == HardwareType.Cpu).ToArray();
            var cards = devices.Where(h => h.HardwareType != HardwareType.Cpu).ToArray();
            cpuSensor = processors.SelectMany(h => h.Sensors)
                .Where(s => s.SensorType == SensorType.Temperature && CpuRank(s.Name) > 0)
                .OrderByDescending(s => Valid(s.Value)).ThenByDescending(s => CpuRank(s.Name))
                .FirstOrDefault();
            // Prefer a card with its own VRAM. Windows' shared memory counters
            // are also exposed for integrated GPUs and aren't useful here.
            // Pick the device before selecting a reader. An integrated GPU with
            // a library reading must not displace a discrete card served by NVML.
            var chosen=cards.OrderByDescending(VideoMemory)
                .ThenByDescending(card=>card.Sensors.Any(s=>IsGpuCore(s)&&Valid(s.Value))).FirstOrDefault();
            gpuSensor=chosen?.Sensors.FirstOrDefault(IsGpuCore);
            // AMD always uses its discovered LibreHardwareMonitor sensor.
            if(cpuSensor?.Hardware.Identifier.ToString().StartsWith("/intelcpu/",StringComparison.Ordinal)==true)
                package=PackageTemperature.TryCreate(cpuSensor);
            if(chosen!=null)
            {
                windows=new WindowsGpu(chosen.Name);
                if(chosen.HardwareType==HardwareType.GpuNvidia)nvidia=new NvidiaTemperature(chosen.Name);
            }
            CpuName = Describe(cpu, processors, cpuSensor);
            GpuName = chosen?.Name ?? Describe(gpu, cards, gpuSensor);
            Info = "CPU: " + CpuName +
                   " | GPU: " + GpuName +
                   (cpu ? " | "+(package?.Info ?? "CPU device refresh") : "") +
                   (windows!=null ? " | "+windows.Info : "") +
                   (nvidia!=null ? " | "+nvidia.Info : "");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static int CpuRank(string label) => label switch
    {
        "CPU Package" or "Core (Tctl/Tdie)" => 5,
        "Core (Tdie)" => 4,
        "Core (Tctl)" => 3,
        "Core Max" or "CPU Cores" => 2,
        "Core Average" => 1,
        _ => 0
    };

    private static bool IsGpuCore(ISensor sensor)=>
        sensor.SensorType==SensorType.Temperature && sensor.Name=="GPU Core";

    private static float VideoMemory(IHardware device) =>
        device.Sensors.FirstOrDefault(s => s.SensorType == SensorType.SmallData &&
                                           s.Name == "GPU Memory Total")?.Value ?? 0;

    private static string Describe(bool enabled, IHardware[] devices, ISensor sensor)
    {
        if (!enabled) return "disabled";
        if (sensor != null) return sensor.Hardware.Name + " / " + sensor.Name;
        return devices.Length == 0 ? "no device" :
            string.Join(", ", devices.Select(d => d.Name)) + " / no compatible temperature sensor";
    }

    private static void DisableHistory(ISensor sensor) => sensor.ValuesTimeWindow = TimeSpan.Zero;
    private static bool Valid(float? value) => value is > 0 and <= 130;

    private static bool Refresh(IHardware device)
    {
        try { device.Update(); return true; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A failed read on one device should leave the other available.
            return false;
        }
    }

    private static double? Sample(ISensor sensor)
    {
        if (sensor == null) return null;
        // LHM 0.9.6 can retain Value when a read is skipped. A fresh finite
        // write repopulates Min even for a temperature that hasn't changed.
        sensor.ResetMin();
        if (!Refresh(sensor.Hardware) || !sensor.Min.HasValue) return null;
        var value = sensor.Value;
        return Valid(value) ? value : null;
    }

    private double? FromNvidia()
    {
        var value=nvidia?.Read();
        if(value.HasValue){ ++gpuNvidia; GpuSource="NVIDIA NVML"; }
        return value;
    }

    private double? FromWindows()
    {
        var value=windows?.Read();
        if(value.HasValue){ ++gpuWindows; GpuSource="Windows WDDM"; }
        return value;
    }

    private double? FromLibrary()
    {
        if(gpuSensor==null)return null;
        ++gpuFull;
        var value=Sample(gpuSensor);
        if(value.HasValue)GpuSource="LibreHardwareMonitor";
        return value;
    }

    internal (double? Cpu, double? Gpu) Read(SensorPath path=SensorPath.Automatic)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        CpuSource=GpuSource="Unavailable";
        double? cpu=null;
        if(cpuSensor!=null)
        {
            if(path!=SensorPath.Full)cpu=package?.Read();
            if(cpu.HasValue){ ++cpuFast; CpuSource="Intel package"; }
            else
            {
                ++cpuFull;
                cpu=Sample(cpuSensor);
                if(cpu.HasValue)CpuSource="LibreHardwareMonitor";
            }
        }
        // Short circuit each chain. Only NVIDIA hardware has an NVML reader.
        // A missing GPU never discards a valid CPU sample or vice versa.
        var gpu=path switch {
            SensorPath.Automatic => FromNvidia() ?? FromWindows() ?? FromLibrary(),
            SensorPath.WindowsFirst => FromWindows() ?? FromNvidia() ?? FromLibrary(),
            SensorPath.Windows => FromWindows(),
            SensorPath.Nvidia => FromNvidia(),
            SensorPath.Full => FromLibrary(),
            _ => throw new ArgumentOutOfRangeException(nameof(path))
        };
        return (cpu,gpu);
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        try { nvidia?.Dispose(); }
        finally { try { windows?.Dispose(); } finally { computer.Close(); } }
    }
}
