using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace CorePair
{
    // Windows WDDM counters. Instances of different processes on the same
    // engine add up. Simultaneous engines are not additive. Match both LUID halves.
    internal sealed class WindowsGpu : IDisposable
    {
        private IntPtr query,engines,memory;
        private bool collected;
        [StructLayout(LayoutKind.Sequential)] private struct Item {public IntPtr Name;public uint Status;public double Value;}
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhOpenQueryW(string source,IntPtr user,out IntPtr query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query,string path,IntPtr user,out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("pdh.dll",CharSet=CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter,
            uint format,ref uint bytes,out uint count,IntPtr data);

        internal static bool Match(string name,ulong luid,out string engine)
        {
            engine="";
            if(name==null) return false;
            int at=name.IndexOf("luid_0x",StringComparison.OrdinalIgnoreCase);
            if(at<0) return false;
            string[] parts=name.Substring(at).Split('_');
            uint high,low,physical,index;
            const NumberStyles hex=NumberStyles.AllowHexSpecifier;
            if(parts.Length<5 || parts[1].Length<3 || parts[2].Length<3 ||
                !parts[2].StartsWith("0x",StringComparison.OrdinalIgnoreCase) || parts[3]!="phys" ||
                !uint.TryParse(parts[1].Substring(2),hex,CultureInfo.InvariantCulture,out high) ||
                !uint.TryParse(parts[2].Substring(2),hex,CultureInfo.InvariantCulture,out low) ||
                (((ulong)high<<32)|low)!=luid || !uint.TryParse(parts[4],out physical) || physical!=0) return false;
            if(parts.Length>5)
            {
                if(parts.Length<7 || parts[5]!="eng" || !uint.TryParse(parts[6],out index)) return false;
                engine=index.ToString(CultureInfo.InvariantCulture);
            }
            return true;
        }

        internal static int? Busiest(Dictionary<string,double> totals)
        {
            if(totals.Count==0) return null;
            return (int)Math.Min(100,Math.Round(totals.Values.Max(),MidpointRounding.AwayFromZero));
        }
        internal static void Record(Dictionary<string,double> totals,string name,double value,ulong luid)
        {
            string key;
            if(!(value>=0 && value<=100) || !Match(name,luid,out key) || key=="") return;
            double was;
            totals.TryGetValue(key,out was);
            totals[key]=was+value;
        }
        private static void Items(IntPtr counter,Action<string,double> accept)
        {
            if(counter==IntPtr.Zero) return;
            uint n=0,size=0;
            const uint format=0x200;
            if(PdhGetFormattedCounterArrayW(counter,format,ref size,out n,IntPtr.Zero)!=0x800007d2 ||
                size==0 || size>16*1024*1024) return;
            int stride=Marshal.SizeOf(typeof(Item));
            IntPtr buffer=Marshal.AllocHGlobal((int)size);
            try
            {
                uint capacity=size;
                if(PdhGetFormattedCounterArrayW(counter,format,ref size,out n,buffer)!=0 || n>capacity/stride) return;
                for(int i=0;i<n;++i)
                {
                    var item=(Item)Marshal.PtrToStructure(buffer+i*stride,typeof(Item));
                    if(item.Status<=1 && item.Name!=IntPtr.Zero && item.Value>=0 && !double.IsInfinity(item.Value))
                        accept(Marshal.PtrToStringUni(item.Name),item.Value);
                }
            }
            finally {Marshal.FreeHGlobal(buffer);}
        }
        public void Read(GraphicsAdapter card,ref Sample sample)
        {
            if(card==null || card.Linked) return;
            if(query==IntPtr.Zero)
            {
                if(PdhOpenQueryW(null,IntPtr.Zero,out query)!=0) return;
                if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",IntPtr.Zero,out engines)!=0) engines=IntPtr.Zero;
                if(PdhAddEnglishCounterW(query,@"\GPU Adapter Memory(*)\Dedicated Usage",IntPtr.Zero,out memory)!=0) memory=IntPtr.Zero;
            }
            if(PdhCollectQueryData(query)!=0) {Dispose();return;}
            if(collected)
            {
                var totals=new Dictionary<string,double>();
                Items(engines,(name,n)=>Record(totals,name,n,card.Luid));
                sample.GpuLoad=Busiest(totals);
            }
            collected=true;
            ulong? used=null;
            Items(memory,(name,n)=>{
                string engine;
                if(Match(name,card.Luid,out engine) && engine=="" && n<=card.Dedicated) used=(ulong)n;
            });
            if(card.Dedicated>0 && used.HasValue)
            {
                sample.VramUsed=used.Value;
                sample.VramTotal=card.Dedicated;
            }
        }
        public void Dispose()
        {
            if(query!=IntPtr.Zero) PdhCloseQuery(query);
            query=engines=memory=IntPtr.Zero;collected=false;
        }
    }
}
