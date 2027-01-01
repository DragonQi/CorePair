using System;
using System.Collections.Generic;
using System.Linq;

namespace CorePair
{
    // All addresses come from the volume manager, never from a read of a disk sector.
    internal static class VolumeLayout
    {
        public const string Multi="Многодисковый том", Span="Составной том", Mirror="Зеркало",
            Stripe="RAID 0", Parity="RAID 5";

        internal static Dictionary<int,long> Parse(byte[] buffer,int size)
        {
            if(size<24 || size>buffer.Length) return null;
            int n=BitConverter.ToInt32(buffer,0);
            if(n<1 || n>(size-8)/16) return null;
            var map=new Dictionary<int,long>();
            for(int i=0;i<n;++i)
            {
                int id=BitConverter.ToInt32(buffer,8+i*16);
                long address=BitConverter.ToInt64(buffer,16+i*16);
                if(id<0 || address<0 || map.ContainsKey(id)) return null;
                map[id]=address;
            }
            return map;
        }

        // LDM reports a mapping for each mirror member, or a single physical
        // location for each logical stripe. No inference from sizes/drive letters.
        public static string Identify(int[] ids,byte[] extents,Func<long,Dictionary<int,long>> locate)
        {
            if(ids.Length<2) return "";
            if(ids.Length>32) return Multi;
            var first=locate(0);
            if(first==null || !first.Keys.All(ids.Contains)) return Multi;
            if(first.Count==ids.Length)
            {
                foreach(long delta in new long[]{4096,65536,1048576,8388608})
                {
                    var next=locate(delta);
                    if(next==null || next.Count!=ids.Length || ids.Any(k=>!next.ContainsKey(k) || next[k]-first[k]!=delta))
                        return Multi;
                }
                return ids.Length==2 ? "RAID 1" : Mirror;
            }
            if(first.Count!=1) return Multi;
            int start=first.Keys.Single();
            for(long unit=4096;unit<=4194304;unit*=2)
            {
                var next=locate(unit);
                if(next==null || next.Count!=1) return Multi;
                if(next.ContainsKey(start))
                {
                    if(next[start]-first[start]!=unit) return Multi;
                    continue;
                }
                if(Repeated(ids,unit,locate,false)) return Stripe;
                if(ids.Length>=3 && Repeated(ids,unit,locate,true)) return Parity;
                break;
            }
            // Only report a span after verifying every contiguous stretch and
            // both sides of each boundary. Extents need not be returned in order.
            int count=extents.Length<8 ? 0 : BitConverter.ToInt32(extents,0);
            if(count<2 || count>128 || count>(extents.Length-8)/24) return Multi;
            var remaining=Enumerable.Range(0,count).ToList();
            long cursor=0;
            while(remaining.Count>0)
            {
                var at=locate(cursor);
                if(at==null || at.Count!=1) return Multi;
                int id=at.Keys.Single();
                int index=remaining.FindIndex(i=>BitConverter.ToInt32(extents,8+i*24)==id &&
                    BitConverter.ToInt64(extents,16+i*24)==at[id]);
                if(index<0) return Multi;
                long length=BitConverter.ToInt64(extents,24+remaining[index]*24);
                if(length<4096 || length>long.MaxValue-cursor) return Multi;
                foreach(long delta in new[]{length/8192*4096,length-4096})
                {
                    var end=locate(cursor+delta);
                    if(end==null || end.Count!=1 || !end.ContainsKey(id) || end[id]-at[id]!=delta) return Multi;
                }
                remaining.RemoveAt(index);
                cursor+=length;
            }
            return Span;
        }

        private static bool Repeated(int[] ids,long unit,Func<long,Dictionary<int,long>> locate,bool parity)
        {
            int columns=ids.Length-(parity?1:0);
            int cycle=parity?ids.Length:1;
            if(cycle*columns>256) return false;
            var pattern=new List<int>();
            var origins=new Dictionary<int,long>();
            var omitted=new HashSet<int>();
            for(int row=0; row<cycle*3; ++row)
            {
                var members=new HashSet<int>();
                for(int col=0;col<columns;col++)
                {
                    long pos=(row*columns+col)*unit;
                    var point=locate(pos);
                    if(point==null || point.Count!=1) return false;
                    int id=point.Keys.Single();
                    if(!ids.Contains(id) || !members.Add(id)) return false;
                    long origin=point[id]-row*unit;
                    if(origin<0 || (origins.ContainsKey(id) && origins[id]!=origin)) return false;
                    origins[id]=origin;
                    if(row<cycle) pattern.Add(id);
                    else if(pattern[(row%cycle)*columns+col]!=id) return false;
                    var tail=locate(pos+unit-4096);
                    if(tail==null || tail.Count!=1 || !tail.ContainsKey(id) || tail[id]-point[id]!=unit-4096) return false;
                }
                if(parity && row<cycle && !omitted.Add(ids.Single(i=>!members.Contains(i)))) return false;
            }
            return origins.Count==ids.Length;
        }
    }
}
