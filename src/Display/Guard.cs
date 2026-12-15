using System;
using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.ServiceProcess;

namespace Atmos
{
    internal static class Guard
    {
        internal static bool Running(string name)
        {
            Process[] matches = Process.GetProcessesByName(name);
            foreach (Process p in matches) p.Dispose();
            return matches.Length != 0;
        }

        internal static void CheckService(bool live)
        {
            using (var cm = new ServiceController("MasterCTRLService"))
            {
                try
                {
                    if (cm.Status != ServiceControllerStatus.Stopped && live)
                        throw new IOException("MasterCTRLService is active. Refusing to share the LCD.");
                }
                catch (InvalidOperationException e)
                {
                    var cause = e.InnerException as Win32Exception;
                    if (live && (cause == null || cause.NativeErrorCode != 1060)) throw; // Service uninstalled
                }
            }
        }

        internal static void CheckProcesses()
        {
            // The agent sends frames. The passive tray launcher can stay resident.
            foreach (var name in new[] { "CMAgent", "MasterCTRL", "CMUpdater", "dfu-util-static" })
                if (Running(name)) throw new IOException(name + " is active. Refusing to share the LCD.");
        }
    }
}
