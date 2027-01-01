using System;
using System.Diagnostics;
using System.Linq;

namespace CorePair
{
    internal sealed class GpuMonitor : IDisposable
    {
        private GraphicsAdapter[] cards=new GraphicsAdapter[0];
        private GraphicsAdapter active;
        private Nvidia nvml;
        private WindowsGpu windows;
        private readonly bool useNvml;
        private readonly Stopwatch discovery=new Stopwatch();
        private readonly Func<GraphicsAdapter[]> enumerate;
        private readonly Func<GraphicsAdapter,Metrics,Sample> readWindows,readVendor;
        public GpuMonitor(bool allowNvml=true,Func<GraphicsAdapter[]> enumerate=null,
            Func<GraphicsAdapter,Metrics,Sample> windowsReader=null,Func<GraphicsAdapter,Metrics,Sample> vendorReader=null)
        {
            this.enumerate=enumerate??GraphicsAdapters.List;
            useNvml=allowNvml;
            readWindows=windowsReader??Windows;
            readVendor=vendorReader??Vendor;
        }

        private Sample Vendor(GraphicsAdapter target,Metrics mask)
        {
            if(nvml==null) nvml=new Nvidia(target);
            var data=new Sample();
            nvml.Read(mask,out data.GpuLoad,out data.GpuTemp);
            nvml.Details(ref data);
            return data;
        }
        private Sample Windows(GraphicsAdapter target,Metrics mask)
        {
            var data=new Sample();
            if(windows==null) windows=new WindowsGpu();
            try {windows.Read(target,ref data);}
            catch(EntryPointNotFoundException) {}
            catch(DllNotFoundException) {}
            if((mask&Metrics.GpuTemp)!=0 && (target.Display || cards.Length==1 || data.GpuLoad>0))
                data.GpuTemp=GraphicsAdapters.Temperature(target);
            return data;
        }
        private static Sample Query(Func<GraphicsAdapter,Metrics,Sample> source,GraphicsAdapter card,Metrics mask)
        {
            try {return source(card,mask);}
            catch(Exception) {return new Sample();}
        }
        public void Read(string selected,Metrics mask,ref Sample sample)
        {
            if(!discovery.IsRunning || discovery.Elapsed.TotalSeconds>=(cards.Length==0?10:45))
            {
                discovery.Restart();
                try {cards=enumerate()??new GraphicsAdapter[0];}
                catch(Exception) {cards=new GraphicsAdapter[0];}
            }
            sample.Adapters=cards;
            sample.GpuLoad=sample.GpuTemp=sample.Watts=null;
            sample.VramTotal=sample.VramUsed=0;
            sample.GpuKey=null;
            var target=GraphicsAdapters.Choose(cards,selected);
            if(target==null || active==null || target.Luid!=active.Luid || target.Id!=active.Id)
            {
                Dispose();
                active=target;
            }
            if(target==null || target.Linked) return;
            sample.GpuKey=target.Id;
            // Do not initialise a vendor library on an idle render-only dGPU in
            // a hybrid system. Query the Windows engine counters first in that case.
            bool hybrid=!target.Display && (cards.Length>1 || (target.KmtFlags&16)!=0);
            bool vendor=useNvml && target.Vendor==0x10de && target.Pci!="" && cards.Count(a=>a.Pci==target.Pci)==1;
            var fallback=hybrid?Query(readWindows,target,mask):new Sample();
            var primary=vendor && (!hybrid || fallback.GpuLoad>0)?Query(readVendor,target,mask):new Sample();
            if(hybrid && !(fallback.GpuLoad>0) && nvml!=null) {nvml.Dispose();nvml=null;}
            if(!hybrid)
            {
                bool missing=(mask&Metrics.GpuLoad)!=0 && !primary.GpuLoad.HasValue ||
                    (mask&Metrics.GpuTemp)!=0 && !primary.GpuTemp.HasValue || primary.VramTotal==0;
                if(missing) fallback=Query(readWindows,target,mask);
                else if(windows!=null) {windows.Dispose();windows=null;}
            }
            if((mask&Metrics.GpuLoad)!=0) sample.GpuLoad=primary.GpuLoad??fallback.GpuLoad;
            if((mask&Metrics.GpuTemp)!=0) sample.GpuTemp=primary.GpuTemp??fallback.GpuTemp;
            sample.Watts=primary.Watts;
            var memory=primary.VramTotal>0 && primary.VramUsed<=primary.VramTotal?primary:fallback;
            if(memory.VramUsed<=memory.VramTotal)
            {
                sample.VramTotal=memory.VramTotal;
                sample.VramUsed=memory.VramUsed;
            }
        }

        public void Dispose()
        {
            if(nvml!=null) nvml.Dispose();
            if(windows!=null) windows.Dispose();
            nvml=null; windows=null;active=null;
        }
    }

    internal sealed partial class Settings
    {
        public string Adapter {get{return Raw("gpu.Adapter");}}
        public void PickGpu(string key)
        {
            if(path!=null) throw new InvalidOperationException();
            if(key=="") saved.Remove("gpu.Adapter");
            else saved["gpu.Adapter"]=key;
        }
    }
}
