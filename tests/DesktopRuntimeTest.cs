using System;
using System.IO;

// Synthetic directory trees only. No machine settings or runtime files are modified.
internal static class DesktopRuntimeTest
{
    private static void Check(string root, string expected, string scenario)
    {
        string result = DesktopRuntime.DetectAt(root);
        if (result != expected)
            throw new Exception(scenario + ": expected " + (expected ?? "missing") + ", got " + (result ?? "missing"));
    }

    private static void Native(string file, ushort machine)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using (var writer = new BinaryWriter(File.Create(file)))
        {
            writer.Write((ushort)0x5a4d);
            writer.BaseStream.Position = 0x3c;
            writer.Write(64);
            writer.Write(0x4550);
            writer.Write(machine);
        }
    }

    private static string Core(string root, string version)
    {
        string dir = Path.Combine(root, "shared", "Microsoft.NETCore.App", version);
        Native(Path.Combine(dir, "coreclr.dll"), 0x8664);
        File.WriteAllText(Path.Combine(dir, "hostpolicy.dll"), "");
        File.WriteAllText(Path.Combine(dir, "Microsoft.NETCore.App.deps.json"), "{}");
        return dir;
    }

    private static string Desktop(string root, string version)
    {
        string dir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App", version);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "System.Windows.Forms.dll"), "");
        File.WriteAllText(Path.Combine(dir, "PresentationFramework.dll"), "");
        File.WriteAllText(Path.Combine(dir, "Microsoft.WindowsDesktop.App.deps.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "Microsoft.WindowsDesktop.App.runtimeconfig.json"), "{}");
        return dir;
    }

    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "AtmosDesktopTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Check(root, null, "empty");
            string host = Path.Combine(root, "host", "fxr", "11.0.1", "hostfxr.dll");
            Native(host, 0x8664);
            Core(root, "10.0.9");
            Check(root, null, "Core alone");
            Desktop(root, "10.0.10-preview.2");
            Desktop(root, "11.0.1");
            Check(root, null, "only preview and next major");
            Desktop(root, "10.0.9");
            Check(root, "10.0.9", "matching desktop and core with newer host");
            string ui = Desktop(root, "10.0.10");
            Check(root, null, "Core too old");
            Core(root, "10.0.11-preview.1");
            Core(root, "11.0.1");
            Check(root, null, "incompatible Core");
            string core = Core(root, "10.0.11");
            Check(root, "10.0.10", "newer compatible patch");
            Native(host, 0x14c);
            Check(root, null, "x86 host");
            Native(host, 0x8664);
            Native(Path.Combine(core, "coreclr.dll"), 0xaa64);
            Check(root, null, "arm64 core");
            Core(root, "10.0.11");
            File.Delete(Path.Combine(ui, "PresentationFramework.dll"));
            Check(root, null, "no WPF");
            Desktop(root, "10.0.10");
            File.Delete(Path.Combine(ui, "System.Windows.Forms.dll"));
            Check(root, null, "no WinForms");
            Desktop(root, "10.0.10");
            File.Delete(host);
            Check(root, null, "missing hostfxr");
        }
        finally { Directory.Delete(root, true); }
    }
}
