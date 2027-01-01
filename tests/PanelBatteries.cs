using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace CorePair
{
    // LastShown omits sleeping devices that the live dashboard still shows.
    // The optional integration probes can wait for an actual host message.
    internal static class PanelBatteries
    {
        private static BatteryDevice[] received;
        public static BatteryDevice[] Read(Settings cfg,int pid)
        {
            if(cfg.ForWidget("wireless")==Metrics.None) return null;
            if(Environment.GetEnvironmentVariable("COREPAIR_WAIT_DEVICES")!="1") return BatteryData.Read();
            if(received!=null) return received;
            using(var sensors=new Collector())
            using(var channel=new BatteryChannel(sensors))
            {
                sensors.Update(Metrics.Wireless,500);
                var elapsed=Stopwatch.StartNew();
                Console.WriteLine("Waiting for the next BatteryHub device snapshot.");
                while(elapsed.Elapsed.TotalSeconds<75)
                {
                    channel.Sync(pid,elapsed.ElapsedMilliseconds);
                    System.Windows.Forms.Application.DoEvents();
                    var data=sensors.Read().Batteries;
                    // A host can report sleep together with a held charge.
                    // The local cache never sets the sleeping flag.
                    if(data!=null && data.Any(d=>!d.Saved || d.Sleeping))
                    {
                        foreach(var d in cfg.PanelDevices(data))
                            Console.WriteLine("Live device {0} {1}% ({2})",d.Type,d.Level,d.Status);
                        received=data;
                        return data;
                    }
                    Thread.Sleep(40);
                }
                throw new TimeoutException("No live snapshot. Check BatteryHub's device polling interval.");
            }
        }
    }
}
