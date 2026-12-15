using System;
using System.IO;
using Microsoft.Win32;

internal static class PawnDriver
{
    // Match LibreHardwareMonitor 0.9.6's 64-bit registration and version check.
    // The signed driver is demand-start, so a stopped service can be valid.
    internal static string Detect()
    {
        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var driver = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
        using (var app = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
        {
            if (driver == null) return null;
            const RegistryValueOptions raw = RegistryValueOptions.DoNotExpandEnvironmentNames;
            return Inspect(app == null ? null : app.GetValue("DisplayVersion", null, raw) as string,
                driver.GetValue("Type") as int?, driver.GetValue("Start") as int?,
                driver.GetValue("ImagePath", null, raw) as string,
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), File.Exists);
        }
    }

    internal static string Inspect(string displayVersion, int? type, int? start, string image,
                                   string windows, Func<string, bool> fileExists)
    {
        if (start == 4)
            throw new InvalidOperationException("Windows has disabled the PawnIO driver. Check with your administrator before continuing.");
        Version version;
        if (type != 1 || !start.HasValue || start < 0 || start > 3 ||
            !Version.TryParse(displayVersion, out version) || version.Major < 2 ||
            string.IsNullOrWhiteSpace(image)) return null;

        // Treat ImagePath solely as a filename. Do not expand arbitrary environment
        // variables, execute a registry command or probe a UNC server.
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        string path = image.Trim().Replace('/', '\\');
        if (path.Length >= 2 && path[0] == '"' && path[path.Length - 1] == '"')
            path = path.Substring(1, path.Length - 2);
        if (path.StartsWith(@"\??\", cmp) || path.StartsWith(@"\\?\", cmp))
            path = path.Substring(4);
        foreach (string prefix in new[] { @"\SystemRoot\", @"%SystemRoot%\", @"%windir%\" })
        {
            if (!path.StartsWith(prefix, cmp)) continue;
            path = windows + @"\" + path.Substring(prefix.Length);
            break;
        }
        if (path.StartsWith(@"System32\", cmp)) path = windows + @"\" + path;

        if (path.Length < 4 || !char.IsLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.IndexOf(':', 2) >= 0 || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            !path.EndsWith(@"\PawnIO.sys", cmp) || !fileExists(path)) return null;

        if (version.Revision > 0) return version.ToString();
        return version.Build < 0 ? version.ToString(2) : version.ToString(3);
    }
}
