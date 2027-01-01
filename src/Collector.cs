using System;
using System.Threading;

namespace CorePair
{
    internal struct Sample
    {
        public int? CpuLoad, CpuTemp, GpuLoad, GpuTemp;
        public int? RamLoad, RamTenths;
        public long CpuStamp;
        public ulong RamTotal,RamFree,VramTotal,VramUsed;
        public int? Watts;
        public GraphicsAdapter[] Adapters;
        public string GpuKey;
        public Volume[] Volumes;
        public BatteryDevice[] Batteries;
        public DateTime DiskStamp;
        public double? Down, Up;
        public DateTime Started;

        public Sample Current(DateTime now, int interval)
        {
            double age = (now - Started).TotalMilliseconds;
            if (age < 0 || age > Math.Max(3500, interval * 3)) return new Sample();
            Sample copy = this;
            if (!PawnIoChannel.Fresh(CpuStamp, new DateTimeOffset(now).ToUnixTimeSeconds()))
                copy.CpuTemp = null;
            return copy;
        }
    }

    // The stdin/draw thread must never wait for the GPU driver, PDH or Task Scheduler.
    internal sealed class Collector : IDisposable
    {
        private readonly Thread worker;
        private readonly AutoResetEvent changed = new AutoResetEvent(false);
        private readonly object gate = new object();
        private Sample latest;
        private readonly StorageMonitor storage=new StorageMonitor();
        private readonly System.Collections.Generic.Queue<Sample> history=new System.Collections.Generic.Queue<Sample>();
        public Sample[] History() {lock(gate) return history.ToArray();}
        private Metrics wanted;
        private int interval = 1000;
        private int version, networkEpoch;
        private bool closing;
        private string gpuSelection="";
        private string batteryMessage;
        private long receivedAt;
        private DateTime batteryRefresh;
        internal volatile bool WirelessEnabled;

        internal void ReceiveBatteries(string message)
        {
            lock(gate)
            {
                if(closing || !WirelessEnabled) return;
                batteryMessage=message;
                receivedAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                batteryRefresh=DateTime.MinValue;
            }
        }

        public Collector()
        {
            worker = new Thread(Poll) { IsBackground = true, Name = "CorePair sensors" };
            worker.Start();
        }

        public void Update(Metrics mask, int every,string selected="")
        {
            lock (gate)
            {
                if (mask == wanted && interval == every && selected==gpuSelection) return;
                if (mask != wanted || gpuSelection!=selected) latest = new Sample();
                gpuSelection=selected;
                if ((mask & Metrics.Net)==0 || (wanted & Metrics.Net)==0) networkEpoch++;
                storage.Enable((mask & Metrics.Disks)!=0);
                WirelessEnabled=(mask & Metrics.Wireless)!=0;
                if(!WirelessEnabled) {batteryMessage=null; receivedAt=0;}
                batteryRefresh=DateTime.MinValue;
                if(mask==Metrics.None) history.Clear();
                else if(mask!=wanted && history.Count!=0)
                {
                    history.Enqueue(new Sample {Started=DateTime.UtcNow});
                    while(history.Count>620) history.Dequeue();
                }
                wanted = mask;
                interval = every;
                version++;
                changed.Set();
            }
        }

        public Sample Read()
        {
            lock (gate)
            {
                var current=latest.Current(DateTime.UtcNow, interval);
                if((wanted & Metrics.Disks)!=0) current.Volumes=storage.Get(out current.DiskStamp);
                return current;
            }
        }

        private void Poll()
        {
            var network = new Network();
            int epoch=-1;
            CpuLoad cpu = null;
            GpuMonitor gpu = null;
            using (var pawn = new PawnIoChannel())
            try
            {
                while (true)
                {
                    int generation, delay;
                    Metrics mask;
                    string choice;
                    string incoming;
                    long received;
                    BatteryDevice[] batteries;
                    lock (gate)
                    {
                        if (closing) return;
                        generation = version;
                        if(epoch!=networkEpoch) { network.Reset(); epoch=networkEpoch; }
                        mask = wanted;
                        choice=gpuSelection;
                        incoming=batteryMessage;
                        received=receivedAt;
                        batteries=latest.Batteries;
                        if(WirelessEnabled && (DateTime.UtcNow>=batteryRefresh || batteryRefresh>DateTime.UtcNow.AddSeconds(35)))
                        {
                            batteries=null;
                            batteryRefresh=DateTime.UtcNow.AddSeconds(30);
                        }
                        delay = mask == Metrics.None ? Timeout.Infinite : interval;
                        changed.Reset();
                    }
                    var sample = new Sample { Started = DateTime.UtcNow };
                    if((mask & Metrics.Wireless)!=0)
                    {
                        try {sample.Batteries=batteries??BatteryData.Read(incoming,received);}
                        catch(Exception ex)
                        {
                            sample.Batteries=new BatteryDevice[0];
                            Console.Error.WriteLine("Battery data: "+ex.GetType().Name);
                        }
                    }
                    if ((mask & Metrics.Net)!=0) network.Read(ref sample,delay);
                    if ((mask & Metrics.Ram) != 0) PhysicalMemory.Read(ref sample);
                    try
                    {
                        bool temperature = (mask & Metrics.CpuTemp) != 0;
                        pawn.SetWanted(temperature);
                        if (temperature) sample.CpuTemp = pawn.Read(out sample.CpuStamp);
                    }
                    catch (Exception ex) { Console.Error.WriteLine("CPU temperature: " + ex.GetType().Name); }
                    try
                    {
                        if ((mask & Metrics.CpuLoad) != 0)
                        {
                            if (cpu == null)
                            {
                                cpu = new CpuLoad();
                                delay = Math.Min(400, delay); // first useful counter delta
                            }
                            sample.CpuLoad = cpu.Read();
                        }
                        else if (cpu != null) { cpu.Dispose(); cpu = null; }
                    }
                    catch (Exception ex) { Console.Error.WriteLine("CPU load: " + ex.GetType().Name); }
                    try
                    {
                        if ((mask & Metrics.Gpu) != 0)
                        {
                            if (gpu == null) gpu = new GpuMonitor();
                            gpu.Read(choice,mask,ref sample);
                        }
                        else if (gpu != null) { gpu.Dispose(); gpu = null; }
                    }
                    catch (Exception ex) { Console.Error.WriteLine("Sensors: " + ex.GetType().Name); }
                    lock (gate)
                    {
                        if (generation == version)
                        {
                            latest = sample;
                            if(mask!=Metrics.None)
                            {
                                sample.Adapters=null;
                                sample.Batteries=null;
                                history.Enqueue(sample);
                                while(history.Count>620 || (sample.Started-history.Peek().Started).TotalSeconds>300 ||
                                      sample.Started<history.Peek().Started) history.Dequeue();
                            }
                        }
                    }
                    changed.WaitOne(delay);
                }
            }
            finally
            {
                if (cpu != null) cpu.Dispose();
                if (gpu != null) gpu.Dispose();
            }
        }

        public void Dispose()
        {
            lock (gate) { closing = true; changed.Set(); }
            if (worker.Join(1000)) changed.Dispose();
            storage.Dispose();
        }
    }
}
