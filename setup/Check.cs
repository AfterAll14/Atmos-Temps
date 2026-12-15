using System;
using System.ComponentModel;

internal sealed class Check
{
    internal readonly string Version, Problem;
    internal bool Ready { get { return Version!=null; } }
    internal bool CanOffer { get { return !Ready && Problem==null; } }

    internal Check(Func<string> inspect)
    {
        try { Version=inspect(); }
        catch(Exception ex) { Problem=ex.Message; }
    }

    internal static string Result(int code, bool app, bool ready)
    {
        if(code==3010 || code==1641)
            return "Windows needs a restart. Save your work and restart, then "+(app?"open Atmos Temps.":"run setup again.");
        if(code==1602 || code==1223 || code==unchecked((int)0x80070642))
            return "Installation cancelled. You can try again at any time.";
        if(code!=0)
            return "Setup returned 0x"+code.ToString("X8")+". "+new Win32Exception(code & 65535).Message;
        if(!ready)
            return "Setup finished but the component is still unavailable. Check the installation or restart Windows and check again.";
        return null;
    }
}
