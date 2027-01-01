using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Controls;

namespace CorePair
{
    internal static partial class Tests
    {
        private static void HardwareTests()
        {
            Write("");
            var cfg=new Settings(Run);
            Check(cfg.Visible==(Metrics.All & ~Metrics.Wireless) && cfg.AllVolumes && cfg.Adapter=="","clean install");
            var amd=new GraphicsAdapter{Vendor=0x1002,Device=123,Name="Radeon",Display=true,Luid=0x200000056, Pci="0A:04.0",Dedicated=8000000000};
            var intel=new GraphicsAdapter{Vendor=0x8086,Device=15,Name="Integrated graphics",Display=true,Luid=56,Pci="00:02.0"};
            var nvidia=new GraphicsAdapter{Vendor=0x10de,Device=129,Name="Discrete GPU",Display=false,Luid=0x300000056,Pci="08:00.0",Dedicated=12000000000};
            var duplicate=new GraphicsAdapter{Luid=3,KmtFlags=0x342};
            var list=GraphicsAdapters.Normalize(new[]{nvidia,intel,amd,amd,duplicate,
                new GraphicsAdapter{Luid=6,Flags=2},new GraphicsAdapter{Luid=7,Flags=1},new GraphicsAdapter{Luid=8,Vendor=0x1414}});
            Check(list.Length==3 && GraphicsAdapters.Choose(list,"")==amd &&
                GraphicsAdapters.Choose(list,intel.Id)==intel && GraphicsAdapters.Choose(list,"absent")==null,"multiple adapters");
            var totals=new Dictionary<string,double>();
            WindowsGpu.Record(totals,"pid_51_luid_0x00000002_0x00000056_phys_0_eng_0_engtype_3D",19,amd.Luid);
            WindowsGpu.Record(totals,"pid_52_luid_0x2_0x56_phys_0_eng_0_engtype_3D",18,amd.Luid);
            WindowsGpu.Record(totals,"pid_53_luid_0x2_0x56_phys_0_eng_1_engtype_Video",25,amd.Luid);
            WindowsGpu.Record(totals,"pid_54_luid_0x3_0x56_phys_0_eng_0_engtype_3D",80,amd.Luid);
            WindowsGpu.Record(totals,"pid_55_luid_0x2_0x56_phys_1_eng_0_engtype_3D",72,amd.Luid);
            WindowsGpu.Record(totals,"bad",100,amd.Luid);
            Check(WindowsGpu.Busiest(totals)==37,"same LUID and physical engine only");
            var values=Example;
            int attempts=0;
            Func<GraphicsAdapter,Metrics,Sample> win=(a,mask)=>new Sample{
                GpuLoad=a==amd?21:a==intel?10:17,GpuTemp=a==amd?(int?)58:null,VramUsed=a.Dedicated/2,VramTotal=a.Dedicated};
            using(var gpu=new GpuMonitor(true,()=>list,win,(a,m)=>{attempts++;throw new DllNotFoundException();}))
            {
                gpu.Read("",Metrics.Gpu,ref values);
                Check(values.GpuTemp==58 && values.GpuLoad==21 && values.VramTotal==amd.Dedicated,"AMD Windows path");
                gpu.Read(intel.Id,Metrics.Gpu,ref values);
                Check(values.GpuTemp==null && values.GpuLoad==10 && values.VramTotal==0 && attempts==0,"integrated no temp");
                gpu.Read(nvidia.Id,Metrics.Gpu,ref values);
                Check(attempts==1 && values.GpuLoad==17 && values.GpuTemp==null && values.Watts==null,"NVML unavailable");
                gpu.Read("missing",Metrics.Gpu,ref values);
                Check(values.GpuLoad==null && values.CpuLoad==Example.CpuLoad && values.Down==Example.Down,"absent selection");
            }
            using(var gpu=new GpuMonitor(true,()=>new GraphicsAdapter[0]))
            {
                gpu.Read("",Metrics.Gpu,ref values);
                Check(values.GpuLoad==null && values.GpuTemp==null && values.RamLoad==Example.RamLoad,"no hardware");
            }
            using(var gpu=new GpuMonitor(true,()=>list,win,(a,m)=>new Sample{GpuTemp=59,Watts=38,VramUsed=2,VramTotal=0}))
            {
                gpu.Read(nvidia.Id,Metrics.Gpu,ref values);
                Check(values.GpuLoad==17 && values.GpuTemp==59 && values.Watts==38 &&
                    values.VramUsed==nvidia.Dedicated/2 && values.VramTotal==nvidia.Dedicated,"partial provider");
            }
            using(var gpu=new GpuMonitor(true,()=>list,(a,m)=>{throw new InvalidOperationException();},(a,m)=>{throw new Exception();}))
            {
                gpu.Read(amd.Id,Metrics.Gpu,ref values);
                Check(values.GpuLoad==null && values.GpuTemp==null && values.VramTotal==0 && values.Watts==null,"provider failure");
            }
            var editor=new EditorPanel(cfg.Copy(),()=>new Sample{Adapters=list},1,true);
            var picker=(ComboBox)editor.Root.FindName("GpuChoice");
            Check(picker.Items.Count==4 && picker.SelectedIndex==0,"GPU menu");
            picker.SelectedIndex=2;
            Check(editor.Draft.Adapter==intel.Id && cfg.Adapter=="","adapter draft");
            cfg.Apply(editor.Original,editor.Draft);
            cfg=new Settings(Run);
            intel.Luid=142;
            Check(cfg.Adapter==intel.Id && GraphicsAdapters.Choose(list,cfg.Adapter)==intel,"reboot LUID");
            var before=cfg.Copy();var change=cfg.Copy();change.PickGpu("");cfg.Apply(before,change);
            Check(new Settings(Run).Adapter=="","restore automatic GPU");
            var data=new byte[44+292];
            Action<int,int> put=(i,v)=>BitConverter.GetBytes(v).CopyTo(data,i);
            long stamp;
            put(0,0x53695748);put(12,1010);put(32,44);put(36,292);put(40,1);put(44,1);
            Encoding.ASCII.GetBytes("CPU Package").CopyTo(data,56);
            data[44+268]=(byte)'C';BitConverter.GetBytes(71.5).CopyTo(data,44+284);
            Check(CpuTemperature.Decode(data,1015,out stamp)==72 && stamp==1010,"HWiNFO package");
            Check(CpuTemperature.Decode(data,1009,out stamp)==null && CpuTemperature.Decode(data,1050,out stamp)==null,"future/stale");
            put(36,int.MaxValue);
            Check(CpuTemperature.Decode(data,1015,out stamp)==null,"malformed block");
            data=new byte[24+1324];
            put(0,0x4d41484d);put(8,24);put(12,1);put(16,1324);put(20,99);put(24+1320,0x80);
            data[284]=(byte)'F';BitConverter.GetBytes(140f).CopyTo(data,1324);
            Check(CpuTemperature.Decode(data,100,out stamp)==60 && stamp==99,"Afterburner Fahrenheit");
            put(24+1320,0x90);
            Check(CpuTemperature.Decode(data,100,out stamp)==null && CpuTemperature.Decode(null,100,out stamp)==null,"no CPU input");
            Check(Fonts.Resolve("absent_family_22_03",400).Name=="Segoe UI","missing font");
            Console.WriteLine("Multiple GPUs, AMD/Intel/NVIDIA provider simulations, fresh profile, alternate CPU maps and missing sensors OK.");
        }
    }
}
