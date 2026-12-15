// Fakes used only by the isolated sensor selection tests.
using System;
using LibreHardwareMonitor.Hardware;
namespace AtmosTemps;

internal sealed class PackageTemperature
{
    public static double? Reading;
    public static int Attempts, Queries;
    internal static PackageTemperature TryCreate(ISensor sensor)
    {
        ++Attempts;
        return sensor.Name=="CPU Package" ? new() : null;
    }
    internal double? Read(){ Queries++; return Reading; }
    internal string Info=>"Intel test";
}

internal sealed class WindowsGpu : IDisposable
{
    public static string Selected;
    public static double? Reading;
    public static int Queries;
    internal WindowsGpu(string name)=>Selected=name;
    internal double? Read(){ Queries++; return Reading; }
    internal string Info=>"WDDM test";
    public void Dispose(){}
}

internal sealed class NvidiaTemperature : IDisposable
{
    public static string Selected;
    public static double? Reading;
    public static int Queries;
    internal NvidiaTemperature(string name)=>Selected=name;
    internal double? Read(){ Queries++; return Reading; }
    internal string Info=>"NVIDIA test";
    public void Dispose(){}
}
