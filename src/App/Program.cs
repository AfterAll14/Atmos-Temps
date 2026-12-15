using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Atmos;

[assembly:DefaultDllImportSearchPaths(DllImportSearchPath.System32 | DllImportSearchPath.AssemblyDirectory)]
[assembly:System.Reflection.AssemblyTitle("Atmos Temps")]
[assembly:System.Reflection.AssemblyProduct("Atmos Temps")]
[assembly:System.Reflection.AssemblyVersion("0.2.4.0")]
namespace AtmosTemps;

internal static class Program
{
    // Keep the original exclusive LCD lock and status channel names so
    // previous installations cannot open the same panel at the same time.
    private const string Panel=@"Local\AtmosTemps.2516.0222.";
    internal const string Session=Panel+"Standalone.";
    internal static void Note(string text)=>Console.WriteLine(text);

    [STAThread]
    private static int Main(string[] args)
    {
        bool startup=args is ["--startup"];
        bool interactive=args.Length==0 || args is ["--elevated"] || startup;
        try
        {
            if(args is ["--check-accelerators"]){LakesideRenderer.CheckAccelerators();return 0;}
            if(args is ["--check-sensors"])
            {
                if(!FirstRun.EnsureAcknowledged(diagnostic:true))return 1;
                return CheckSensors();
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args is ["--self-test"])
            {
                SchedulingMenuItem.SelfTest();
                TrayMenu.SelfTest();
                AtmosHid.SelfTest();
                LakesideRenderer.SelfTest();
                Note("Default renderer preference "+RenderChoices.Current.Default.Label);
                return 0;
            }
            if(!interactive)throw new ArgumentException("Use --self-test, --check-accelerators or --check-sensors, or launch without arguments for the tray.");

            if(startup && Mutex.TryOpenExisting(Panel+"Instance",out var active))
            {
                active.Dispose();
                return 0;
            }
            // The normal launch, elevated child and sign-in task all check
            // the current account before starting hardware monitoring.
            if(!FirstRun.EnsureAcknowledged(diagnostic:false))return 1;
            if(Guard.Running("AtmosCombined") || Guard.Running("AtmosTray"))
                throw new IOException("Exit the other Atmos Temps app in the system tray before starting this version.");
            Guard.CheckProcesses();
            Guard.CheckService(true);
            using var user=WindowsIdentity.GetCurrent();
            if(!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
            {
                if(args.Length!=0 && !startup)throw new IOException("Windows did not grant access to the CPU sensors.");
                using var elevated=Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"AtmosTemps.exe")){
                    WorkingDirectory=AppContext.BaseDirectory,Arguments="--elevated",UseShellExecute=true,Verb="runas"
                });
                return elevated==null?1:0;
            }

            using var exclusive=new Mutex(true,Panel+"Instance",out bool acquired);
            if(!acquired)throw new IOException("Another copy of Atmos Temps is already running.");
            using var current=Process.GetCurrentProcess();
            current.PriorityClass=ProcessPriorityClass.BelowNormal;
            using var tray=new TrayApp();
            Application.Run(tray);
            return tray.Failed?1:0;
        }
        catch(Win32Exception e) when(interactive && e.NativeErrorCode==1223){return 1;}
        catch(Exception e)
        {
            if(interactive)MessageBox.Show(e.GetBaseException().Message,"Atmos Temps",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            else Console.Error.WriteLine(e);
            return 1;
        }
    }

    private static int CheckSensors()
    {
        using var reader=new TemperatureSource(true,true);
        Note(reader.Info);
        int valid=0;
        for(int i=0;i<3;i++)
        {
            if(i!=0)Thread.Sleep(1000);
            var (cpu,gpu)=reader.Read();
            if(cpu.HasValue && gpu.HasValue)++valid;
            Note($"CPU {Format(cpu)} ({reader.CpuSource})    GPU {Format(gpu)} ({reader.GpuSource})");
        }
        Note(reader.Counts);
        return valid==3?0:2;
    }

    private static string Format(double? value)=>value.HasValue?$"{value:F1}°C":"unavailable";
}
