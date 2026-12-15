using System;

// Simulation only. No registry, service, installer or real driver access.
internal static class PawnDriverTest
{
    const string Windows = @"D:\Windows";
    const string Relative = @"System32\drivers\PawnIO.sys";
    const string Absolute = Windows + @"\" + Relative;
    const string Store = @"System32\DriverStore\FileRepository\pawnio.inf_amd64_abc\PawnIO.sys";

    static void Check(string expected, string image, string version = "2.2.0.0",
                      int? type = 1, int? start = 3, bool filePresent = true)
    {
        string result = PawnDriver.Inspect(version, type, start, image, Windows, delegate(string path) {
            if (!filePresent) return false;
            if (expected == null) throw new Exception("Unexpected filesystem access for " + image);
            return string.Equals(path, Absolute, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, Windows + @"\" + Store, StringComparison.OrdinalIgnoreCase);
        });
        if (result != expected) throw new Exception("PawnIO detection failed for " + image + " (" + version + ")");
    }

    internal static void Run()
    {
        Check("2.2.0", @"\SystemRoot\" + Store);
        Check("2.2.0", @"%systemroot%\" + Relative);
        Check("2.2.0", @"%WINDIR%\" + Relative);
        Check("2.2.0", Relative);
        Check("2.2.0", @"\??\" + Absolute);
        Check("2.2.0", @"\\?\" + Absolute);
        Check("2.2.0", "\"" + Absolute + "\"");
        Check("2.0", Absolute, "2.0");
        Check("2.1.0", Absolute, "2.1.0", start: 2);
        Check("3.0.1.7", Absolute, "3.0.1.7");

        foreach (string version in new[] { null, "", "bad", "1.9.0.0" })
            Check(null, Absolute, version);
        foreach (string invalid in new[] { null, "", @"\\host\share\PawnIO.sys", @"\??\UNC\host\PawnIO.sys",
                                         @"%TEMP%\PawnIO.sys", "PawnIO.sys", @"C:\other.sys", Absolute + " -switch" })
            Check(null, invalid);
        Check(null, Absolute, type: null);
        Check(null, Absolute, type: 16);
        Check(null, Absolute, start: null);
        Check(null, Absolute, start: 5);
        Check(null, Absolute, filePresent: false);

        try { Check(null, Absolute, start: 4); }
        catch (InvalidOperationException e)
        {
            if (e.Message.IndexOf("disabled", StringComparison.OrdinalIgnoreCase) >= 0) return;
            throw;
        }
        throw new Exception("A disabled PawnIO service must not prompt for reinstallation.");
    }
}
