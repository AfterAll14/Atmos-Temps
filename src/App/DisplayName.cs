using System;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;

// Shared by setup (.NET Framework) and the tray (.NET 10). The LCD label
// belongs to the current user. It is never a hostname or installer argument.
internal static class LcdName
{
    internal const int MaxLength=32;
    private const string Key=@"Software\AtmosTemps\Standalone";
    private const string Setting="PcName";

    internal static bool TryNormalize(string input,out string value)
    {
        value=null;
        if(String.IsNullOrWhiteSpace(input) || input.Length>MaxLength)return false;
        foreach(char c in input)
        {
            if(Char.IsControl(c) || c=='\u2028' || c=='\u2029')return false;
        }
        try { value=input.Trim().Normalize(NormalizationForm.FormC); }
        catch(ArgumentException) { return false; } // Unpaired UTF-16 surrogate.
        if(value.Length<=MaxLength)return true;
        value=null;
        return false;
    }

    internal static string Suggested
    {
        get
        {
            string value;
            return TryNormalize(Environment.MachineName.Replace('_',' '),out value)?value:"PC";
        }
    }

    internal static string Read()
    {
        try
        {
            using(var key=Registry.CurrentUser.OpenSubKey(Key))
            {
                string value;
                if(key!=null && TryNormalize(key.GetValue(Setting,null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames) as string,out value))return value;
            }
        }
        catch(UnauthorizedAccessException) {}
        catch(SecurityException) {}
        catch(IOException) {}
        return Suggested;
    }

    internal static void Save(string value)
    {
        string normalized;
        if(!TryNormalize(value,out normalized))throw new ArgumentException("Enter a PC name of 1 to 32 characters.");
        using(var key=Registry.CurrentUser.CreateSubKey(Key))
            key.SetValue(Setting,normalized,RegistryValueKind.String);
    }
}
