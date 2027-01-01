using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace CorePair
{
    internal sealed class Network
    {
        // MIB_IF_ROW2, x64 Windows SDK. Skip strings and addresses entirely.
        [StructLayout(LayoutKind.Explicit, Size=1352)]
        internal struct Row
        {
            [FieldOffset(0)] public ulong Luid;
            [FieldOffset(1128)] public uint Type;
            [FieldOffset(1152)] public byte Flags;
            [FieldOffset(1156)] public uint Status;
            [FieldOffset(1208)] public ulong Received;
            [FieldOffset(1280)] public ulong Sent;
            public bool Active { get { return (Flags & 3)==1 && Status==1 && Type!=24 && Type!=131; } }
        }
        [DllImport("iphlpapi.dll")] static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(IntPtr table);

        internal static Dictionary<ulong,Row> Counters()
        {
            IntPtr table;
            if(GetIfTable2(out table)!=0 || table==IntPtr.Zero) return null;
            try
            {
                var result=new Dictionary<ulong,Row>();
                int count=Marshal.ReadInt32(table), stride=Marshal.SizeOf(typeof(Row));
                for(int i=0;i<count;i++)
                {
                    var r=(Row)Marshal.PtrToStructure(table+8+i*stride,typeof(Row));
                    if(r.Active) result[r.Luid]=r;
                }
                return result;
            }
            finally { FreeMibTable(table); }
        }

        private Dictionary<ulong,Row> previous;
        private long stamp;
        public void Reset() { previous=null; }
        public void Read(ref Sample sample,int interval)
        {
            try { Update(Counters(),Stopwatch.GetTimestamp(),interval,ref sample); }
            catch (Exception ex) { Reset(); Console.Error.WriteLine("Network: "+ex.GetType().Name); }
        }

        internal void Update(Dictionary<ulong,Row> now,long ticks,int interval,ref Sample sample)
        {
            sample.Down=sample.Up=null;
            var old=previous;
            double seconds=(ticks-stamp)/(double)Stopwatch.Frequency;
            previous=now;
            stamp=ticks;
            if(old==null || now==null || seconds<=0 || seconds>Math.Max(3.5,interval*.003)) return;
            double down=0,up=0;
            bool matched=false;
            foreach(var pair in now)
            {
                Row was, row=pair.Value;
                if(!old.TryGetValue(pair.Key,out was) || row.Received<was.Received || row.Sent<was.Sent) continue;
                matched=true;
                down+=row.Received-was.Received;
                up+=row.Sent-was.Sent;
            }
            if(!matched) return;
            sample.Down=Math.Round(down/seconds,MidpointRounding.AwayFromZero);
            sample.Up=Math.Round(up/seconds,MidpointRounding.AwayFromZero);
        }

        internal static readonly string[] Units={"Б/с","КБ/с","МБ/с","ГБ/с","ТБ/с","ПБ/с","ЭБ/с"};
        internal static string Format(double? rate,out string unit)
        {
            unit="";
            if(!rate.HasValue || !(rate>=0 && rate<=ulong.MaxValue)) return "—";
            double n=rate.Value;
            int k=0;
            while(k<Units.Length-1 && n>=(k==0 ? 1024 : 999.5)) { k++; n/=1024; }
            unit=Units[k];
            bool fraction=k>0 && n<99.95;
            return Math.Round(n,fraction?1:0,MidpointRounding.AwayFromZero)
                .ToString(fraction?"0.0":"0",CultureInfo.InvariantCulture).Replace('.',',');
        }
    }
}
