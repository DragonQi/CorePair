using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace CorePair
{
    // Optional live publishers using the same read-only layouts as Components
    // v3.1 cputemp.rs. Never start, install or reconfigure either program.
    internal static class CpuTemperature
    {
        private static readonly string[] Labels={"CPU (Tctl/Tdie)","CPU Package","CPU Die (average)","CPU (Tdie)","CPU"};
        private static byte[] Copy(string name)
        {
            try
            {
                using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
                using(var reader=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read))
                {
                    if(reader.Capacity<24 || reader.Capacity>8*1024*1024) return null;
                    var bytes=new byte[(int)reader.Capacity];
                    return reader.ReadArray(0,bytes,0,bytes.Length)==bytes.Length?bytes:null;
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(ArgumentException) {}
            return null;
        }
        private static string Text(byte[] block,int offset,int size)
        {
            int end=Array.IndexOf(block,(byte)0,offset,size);
            return Encoding.ASCII.GetString(block,offset,end<0?size:end-offset);
        }
        private static int? Celsius(double value,string unit)
        {
            if(unit.Contains("F")) value=(value-32)/1.8;
            else if(!unit.Contains("C")) return null;
            return value>=1 && value<=125?(int?)Math.Round(value):null;
        }
        internal static int? Decode(byte[] b,long now,out long stamp)
        {
            stamp=0;
            if(b==null || b.Length<24) return null;
            uint magic=BitConverter.ToUInt32(b,0);
            bool hw=magic==0x53695748;
            if(hw?b.Length<44:magic!=0x4D41484D) return null;
            long time=hw?BitConverter.ToInt64(b,12):BitConverter.ToUInt32(b,20);
            if(!PawnIoChannel.Fresh(time,now)) return null;
            int first=BitConverter.ToInt32(b,hw?32:8),step=BitConverter.ToInt32(b,hw?36:16),count=BitConverter.ToInt32(b,hw?40:12);
            if(first<(hw?44:24) || step<(hw?292:1324) || count<=0 || count>4096 ||
                first+(long)count*step>b.Length) return null;
            int priority=int.MaxValue;
            int? best=null;
            for(int i=0;i<count;i++)
            {
                int pos=first+i*step;
                if(BitConverter.ToInt32(b,pos+(hw?0:1320))!=(hw?1:0x80)) continue;
                int rank=hw?Array.IndexOf(Labels,Text(b,pos+12,128)):0;
                if(rank<0 || rank>=priority) continue;
                var value=hw?Celsius(BitConverter.ToDouble(b,pos+284),Text(b,pos+268,16)):
                    Celsius(BitConverter.ToSingle(b,pos+1300),Text(b,pos+260,260));
                if(!value.HasValue) continue;
                priority=rank;best=value;
            }
            if(best.HasValue) stamp=time;
            return best;
        }
        public static int? Fallback(out long stamp)
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Decode(Copy(@"Global\HWiNFO_SENS_SM2"),now,out stamp)??Decode(Copy("MAHMSharedMemory"),now,out stamp);
        }
    }
}
