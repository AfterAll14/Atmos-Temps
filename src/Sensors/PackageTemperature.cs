using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Cpu;
using LibreHardwareMonitor.PawnIo;

namespace AtmosTemps;

// The 0.9.6 public API updates every CPU sensor. Reuse the package part of
// IntelCpu.Update (commit 3d331e3370efb858411f19511373eff65a218701, lines
// 546-560). Only this exact build has been checked for these private fields.
// The caller owns the Computer and samples it serially on one worker.
internal sealed class PackageTemperature
{
    private const string ReviewedHash = "984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA";
    private const uint PackageThermalStatus = 0x1B1;
    private readonly IntelMsr module;
    private readonly GroupAffinity affinity;
    private readonly IParameter tjMax, slope;

    internal string Info => "Intel package only (LibreHardwareMonitor 0.9.6)";

    private PackageTemperature(IntelMsr module, GroupAffinity affinity, ISensor sensor)
    {
        this.module = module;
        this.affinity = affinity;
        tjMax = sensor.Parameters[0];
        slope = sensor.Parameters[1];
    }

    internal static PackageTemperature TryCreate(ISensor cpuSensor)
    {
        if (cpuSensor == null || cpuSensor.SensorType != SensorType.Temperature ||
            cpuSensor.Name != "CPU Package" || cpuSensor.Parameters.Count != 2)
            return null;

        var cpu = cpuSensor.Hardware;
        var type = cpu.GetType();
        if (type.Assembly != typeof(Computer).Assembly ||
            type.FullName != "LibreHardwareMonitor.Hardware.Cpu.IntelCpu" ||
            string.IsNullOrEmpty(type.Assembly.Location))
            return null;

        try
        {
            using var file = File.OpenRead(type.Assembly.Location);
            if (Convert.ToHexString(SHA256.HashData(file)) != ReviewedHash) return null;
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            if (!ReferenceEquals(type.GetField("_packageTemperature", fields)?.GetValue(cpu), cpuSensor) ||
                type.GetField("_pawnModule", fields)?.GetValue(cpu) is not IntelMsr module ||
                type.GetField("_cpuId", fields)?.GetValue(cpu) is not CpuId[][] ids ||
                ids.Length == 0 || ids[0] is not { Length: > 0 } || ids[0][0] == null)
                return null;

            var affinity = ids[0][0].Affinity;
            if (affinity.Mask == 0 || affinity.Group == ushort.MaxValue) return null;
            var reader = new PackageTemperature(module, affinity, cpuSensor);
            return reader.Read().HasValue ? reader : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or
            MemberAccessException or System.Security.SecurityException or NotSupportedException)
        {
            return null;
        }
    }

    // Return null on a missed read so the caller can try its regular hardware
    // refresh. The existing Computer retains ownership of the module.
    internal double? Read()
    {
        if (!module.ReadMsr(PackageThermalStatus, out uint status, out _, affinity) ||
            (status & 0x80000000u) == 0)
            return null;
        float delta = (status >> 16) & 0x7f;
        float celsius = tjMax.Value - slope.Value * delta;
        return celsius is > 0 and <= 130 ? celsius : null;
    }
}
