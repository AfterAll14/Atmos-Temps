using System;

namespace AtmosTemps;

internal sealed partial class TrayApp
{
    private volatile string sourceDetails="Looking for CPU and GPU temperature sensors…";

    private void Loop()
    {
        while(!quit.WaitOne(0))
        {
            try
            {
                using var reader=new TemperatureSource(true,true);
                int misses=0;
                long next=Environment.TickCount64;
                while(!quit.WaitOne(0))
                {
                    var (cpu,gpu)=reader.Read();
                    sourceDetails=$"CPU · {reader.CpuName}\nSource · {reader.CpuSource}\nGPU · {reader.GpuName}\nSource · {reader.GpuSource}";
                    if(cpu.HasValue && gpu.HasValue)
                    {
                        misses=0;
                        double lcdGpu=Math.Round(gpu.Value,1);
                        display.Supply(cpu.Value,lcdGpu);
                        if(display.Paused)Status(false,"Paused","LCD paused");
                        else if(display.Problem is string issue)Status(false,"LCD retry",issue);
                        else Status(true,"Streaming",$"CPU {Math.Round(cpu.Value,MidpointRounding.AwayFromZero)}°C    GPU {Math.Round(lcdGpu,MidpointRounding.AwayFromZero)}°C");
                    }
                    else
                    {
                        // Only a complete, fresh pair may refresh the LCD snapshot.
                        // A short outage can recover on the existing handles.
                        string missing=cpu.HasValue?"GPU":gpu.HasValue?"CPU":"CPU and GPU";
                        Status(false,"Sensor retry",$"Waiting for {missing} temperature");
                        if(!cpu.HasValue)sourceDetails+="\nCheck that PawnIO is installed and available.";
                        if(++misses>=10)break;
                    }
                    next+=1000;
                    long now=Environment.TickCount64;
                    if(next<=now)next=now+1000;
                    if(quit.WaitOne((int)(next-now)))return;
                }
            }
            catch(Exception e) when(e is not OutOfMemoryException)
            {
                sourceDetails=e.GetBaseException().Message;
                Status(false,"Sensor retry","Sensor discovery failed · see Show status");
            }
            // Back off before a full hardware rescan, including after device loss.
            if(quit.WaitOne(10000))return;
        }
    }
}
