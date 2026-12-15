using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

// This bootstrapper targets .NET Framework. Never start dotnet.exe or load
// assemblies just to discover whether the x64 application can run.
internal static class DesktopRuntime
{
    internal static string Detect()
    {
        // The global install location for *every* architecture is registered
        // in the 32-bit view. The architecture is the last key component.
        string root = null;
        try
        {
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
            using (var key = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64"))
                if (key != null) root = key.GetValue("InstallLocation") as string;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (SecurityException) { }

        // The x64 apphost searches one system root. Do not combine Desktop
        // from one installation with the core runtime from a different one.
        if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        return DetectAt(root);
    }

    internal static string DetectAt(string root)
    {
        try
        {
            var fxr = Latest(Path.Combine(root, "host", "fxr"), true);
            var desktop = Latest(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App"), false);
            var core = Latest(Path.Combine(root, "shared", "Microsoft.NETCore.App"), false);
            // WindowsDesktop 10.0.N depends on Core 10.0.N with LatestPatch.
            if (fxr == null || desktop == null || core == null || core < desktop) return null;
            string ui = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App", desktop.ToString());
            string clr = Path.Combine(root, "shared", "Microsoft.NETCore.App", core.ToString());
            if (!IsX64(Path.Combine(root, "host", "fxr", fxr.ToString(), "hostfxr.dll")) ||
                !IsX64(Path.Combine(clr, "coreclr.dll")) ||
                !File.Exists(Path.Combine(clr, "hostpolicy.dll")) ||
                !File.Exists(Path.Combine(clr, "Microsoft.NETCore.App.deps.json")) ||
                !File.Exists(Path.Combine(ui, "Microsoft.WindowsDesktop.App.deps.json")) ||
                !File.Exists(Path.Combine(ui, "Microsoft.WindowsDesktop.App.runtimeconfig.json")) ||
                !File.Exists(Path.Combine(ui, "System.Windows.Forms.dll")) ||
                !File.Exists(Path.Combine(ui, "PresentationFramework.dll"))) return null;
            return desktop.ToString();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
    }

    private static Version Latest(string folder, bool host)
    {
        Version best = null;
        if (!Directory.Exists(folder)) return null;
        foreach (string dir in Directory.EnumerateDirectories(folder))
        {
            string name = Path.GetFileName(dir);
            Version v;
            if (!Version.TryParse(name, out v) || v.Build < 0 || v.Revision >= 0 || v.ToString() != name) continue;
            // A newer host can run the app. A newer major framework alone cannot.
            if (host ? v.Major < 10 : v.Major != 10 || v.Minor != 0) continue;
            if (best == null || v > best) best = v;
        }
        return best;
    }

    private static bool IsX64(string file)
    {
        using (var reader = new BinaryReader(File.OpenRead(file)))
        {
            var stream = reader.BaseStream;
            if (stream.Length < 64 || reader.ReadUInt16() != 0x5a4d) return false;
            stream.Position = 0x3c;
            int offset = reader.ReadInt32();
            if (offset < 64 || offset > stream.Length - 6) return false;
            stream.Position = offset;
            return reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x8664;
        }
    }
}
