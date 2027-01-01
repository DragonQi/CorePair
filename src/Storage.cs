using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace CorePair
{
    internal sealed class DriveSensor
    {
        public int Number;
        public string Type="",Bus="",Identity="",Provider="";
        public int? Degrees;
        public bool Asleep;
        public string Kind {get{return (Type+" "+Bus).Trim();}}
    }

    internal sealed class Volume
    {
        public string Letter;
        public string Identity="",Layout="",Signature="";
        public bool Manual;
        public DateTime Checked;
        public DriveSensor[] Candidates=new DriveSensor[0];
        public string Badge { get {
            if(Layout==VolumeLayout.Multi) return "MULTI";
            if(Layout==VolumeLayout.Span) return "SPAN";
            if(Layout==VolumeLayout.Mirror) return "Mirror";
            if(Layout.StartsWith("Spaces")) return "Spaces";
            if(Layout=="RAID") return "RAID";
            if(Layout!="") return Layout;
            return Type!=""?Type:"Том";
        } }
        public Volume With(string layout,DriveSensor[] members)
        {
            var v=(Volume)MemberwiseClone();
            v.Layout=layout; v.Drives=members; v.Manual=true;
            return v;
        }
        public DriveSensor[] Drives=new DriveSensor[0];
        public ulong Total,Free;
        public string Type
        {
            get
            {
                string kind=string.Join("/",Drives.Select(d=>d.Type).Where(k=>k!="").Distinct());
                return kind==""?"":kind;
            }
        }
        public int? Percent {get{return Total==0 || Free>Total ? (int?)null :
            (int)Math.Round((Total-Free)*100.0/Total,MidpointRounding.AwayFromZero);}}
        public int? Temperature {get{return Drives.Max(d=>d.Degrees);}}
        public Volume Expire()
        {
            var result=(Volume)MemberwiseClone();
            result.Free=result.Total=0;
            result.Candidates=Candidates.Select(d=>new DriveSensor{Number=d.Number,Type=d.Type,Bus=d.Bus,Identity=d.Identity}).ToArray();
            result.Drives=Drives.Select(d=>result.Candidates.FirstOrDefault(c=>c.Number==d.Number)??
                new DriveSensor{Number=d.Number,Type=d.Type,Bus=d.Bus,Identity=d.Identity}).ToArray();
            return result;
        }
    }

    // Only metadata IOCTLs, zero access. A letter can have several extents
    // on one or several physical devices. No file enumeration or SMART polling.
    internal static class Storage
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint mode,uint attrs,IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool DeviceIoControl(SafeFileHandle h,uint code,byte[] input,int size,
            [Out]byte[] output,int capacity,out int count,IntPtr overlapped);
        [DllImport("kernel32.dll")] static extern bool GetDevicePowerState(SafeFileHandle h,out bool on);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetDiskFreeSpaceEx(string name,out ulong available,out ulong total,out ulong free);
        [DllImport("kernel32.dll")] static extern bool SetThreadErrorMode(uint mode,out uint previous);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetVolumeNameForVolumeMountPoint(string root,StringBuilder name,int length);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint QueryDosDevice(string name,[Out]char[] names,int length);

        // Only opaque fingerprints are kept by a manual association.
        private static string Fingerprint(string value)
        {
            using(var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value)),0,16).Replace("-","");
        }
        private static Dictionary<int,long> Locate(SafeFileHandle h,long offset)
        {
            var data=new byte[1024];
            int n;
            return DeviceIoControl(h,0x560020,BitConverter.GetBytes(offset),8,data,data.Length,out n,IntPtr.Zero)
                ? VolumeLayout.Parse(data,n) : null;
        }
        internal static string Provider(byte[] data,string bus)
        {
            string label=bus=="RAID"?"RAID":bus=="Spaces"?"Spaces":"";
            if(data.Length<32) return label;
            int pos=BitConverter.ToInt32(data,8);
            if(pos<28 || pos>=data.Length || pos%2!=0) return label;
            var name=Encoding.Unicode.GetString(data,pos,data.Length-pos).Split('\0')[0].Trim().ToUpperInvariant();
            switch(name)
            {
                case "MIRROR": return "Spaces · зеркало";
                case "PARITY": return "Spaces · чётность";
                case "SIMPLE": return "Spaces · простой";
                case "RAID 0":case "RAID 1":case "RAID 5":case "RAID 6":case "RAID 10": return name;
            }
            return label;
        }
        private static SafeFileHandle Open(string name)
        {
            return CreateFile(@"\\.\"+name,0,3,IntPtr.Zero,3,0,IntPtr.Zero);
        }
        private static byte[] Query(SafeFileHandle h,uint code,int prop)
        {
            var input=prop<0?null:new byte[12];
            if(input!=null) input[0]=(byte)prop;
            var data=new byte[prop<0?32768:1024];
            int n;
            if(h.IsInvalid || !DeviceIoControl(h,code,input,input==null?0:input.Length,data,data.Length,out n,IntPtr.Zero) ||
                n<=0 || n>data.Length) return new byte[0];
            Array.Resize(ref data,n);
            return data;
        }
        internal static int[] Extents(byte[] data)
        {
            if(data.Length<32) return new int[0];
            int n=BitConverter.ToInt32(data,0);
            if(n<1 || n>(data.Length-8)/24) return new int[0];
            return Enumerable.Range(0,n).Select(i=>BitConverter.ToInt32(data,8+i*24)).Where(i=>i>=0).Distinct().OrderBy(i=>i).ToArray();
        }
        internal static int? DecodeTemp(byte[] data)
        {
            if(data.Length<28 || BitConverter.ToUInt16(data,12)==0) return null;
            int c=BitConverter.ToInt16(data,26);
            return c>0 && c<=150 ? c:(int?)null;
        }
        private static DriveSensor Probe(int number,DriveSensor prior)
        {
            var result=new DriveSensor{Number=number};
            using(var h=Open("PhysicalDrive"+number))
            {
                if(h.IsInvalid) return result;
                bool on;
                if(GetDevicePowerState(h,out on) && !on)
                {
                    result.Asleep=true;
                    if(prior!=null) {result.Type=prior.Type;result.Bus=prior.Bus;result.Identity=prior.Identity;result.Provider=prior.Provider;}
                    return result;
                }
                var device=Query(h,0x2d1084,-1);
                if(device.Length>=40 && BitConverter.ToInt32(device,16)==number && device.Skip(20).Take(16).Any(b=>b!=0))
                    result.Identity=Fingerprint(Convert.ToBase64String(device,20,16));
                const uint property=0x2d1400;
                var desc=Query(h,property,0);
                if(desc.Length>=32)
                {
                    switch(BitConverter.ToInt32(desc,28))
                    {
                        case 17:result.Bus="NVMe";break;
                        case 11:result.Bus="SATA";break;
                        case 7:result.Bus="USB";break;
                        case 10:result.Bus="SAS";break;
                        case 3:result.Bus="ATA";break;
                        case 16:result.Bus="Spaces";break;
                        case 8:result.Bus="RAID";break;
                    }
                }
                if(result.Bus=="Spaces" || result.Bus=="RAID")
                    result.Provider=Provider(Query(h,property,14),result.Bus);
                var seek=Query(h,property,7);
                if(seek.Length>=9) result.Type=seek[8]!=0?"HDD":"SSD";
                else if(result.Bus=="NVMe") result.Type="SSD";
                result.Degrees=DecodeTemp(Query(h,property,52));
            }
            return result;
        }

        internal static Volume[] Read(Volume[] previous)
        {
            var output=new List<Volume>();
            var disks=new Dictionary<int,DriveSensor>();
            uint saved,unused;
            bool quiet=SetThreadErrorMode(1,out saved);
            try
            {
                foreach(var drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed).OrderBy(d=>d.Name))
                try
                {
                    string letter=drive.Name.Substring(0,2);
                    var item=new Volume{Letter=letter};
                    int[] ids;
                    var name=new StringBuilder(128);
                    if(GetVolumeNameForVolumeMountPoint(drive.Name,name,name.Capacity)) item.Identity=Fingerprint(name.ToString());
                    using(var h=Open(letter))
                    {
                        var ranges=Query(h,0x560000,-1);
                        ids=Extents(ranges);
                        item.Signature=Convert.ToBase64String(ranges);
                        var old=previous.FirstOrDefault(v=>v.Identity==item.Identity && v.Letter==letter && v.Signature==item.Signature);
                        var now=DateTime.UtcNow;
                        if(old!=null && now>=old.Checked && (now-old.Checked).TotalMinutes<3)
                        {item.Layout=old.Layout;item.Checked=old.Checked;}
                        else
                        {
                            item.Checked=now;
                            item.Layout=VolumeLayout.Identify(ids,ranges,n=>Locate(h,n));
                        }
                    }
                    foreach(int id in ids)
                        if(!disks.ContainsKey(id)) disks[id]=Probe(id,previous.SelectMany(v=>v.Drives).FirstOrDefault(d=>d.Number==id));
                    item.Drives=ids.Select(i=>disks[i]).ToArray();
                    if(ids.Length==1) item.Layout=item.Drives[0].Provider;
                    ulong available,total,free;
                    if(!item.Drives.Any(d=>d.Asleep) && GetDiskFreeSpaceEx(drive.Name,out available,out total,out free))
                    {
                        item.Total=total; item.Free=free;
                    }
                    output.Add(item);
                }
                catch(IOException) {}
                catch(UnauthorizedAccessException) {}
                var aliases=new char[65536];
                uint size=QueryDosDevice(null,aliases,aliases.Length);
                if(size>0)
                foreach(string alias in new string(aliases,0,(int)size).Split('\0'))
                {
                    int id;
                    if(alias.StartsWith("PhysicalDrive",StringComparison.OrdinalIgnoreCase) && int.TryParse(alias.Substring(13),out id)
                        && id>=0 && !disks.ContainsKey(id) && disks.Count<64)
                        disks[id]=Probe(id,previous.SelectMany(v=>v.Candidates).FirstOrDefault(d=>d.Number==id));
                }
                var pool=disks.Values.OrderBy(d=>d.Number).ToArray();
                foreach(var v in output) v.Candidates=pool;
            }
            finally { if(quiet) SetThreadErrorMode(saved,out unused); }
            return output.ToArray();
        }
    }

    internal sealed class StorageMonitor : IDisposable
    {
        private readonly AutoResetEvent changed=new AutoResetEvent(false);
        private volatile bool running,closing;
        private Thread thread;
        private Volume[] cache=new Volume[0];
        private DateTime last;
        private readonly object gate=new object();
        public void Enable(bool value)
        {
            lock(gate)
            {
                if(running==value) return;
                running=value;
                if(!value) last=default(DateTime);
                if(thread==null)
                {
                    thread=new Thread(Poll){Name="CorePair volumes",IsBackground=true};
                    thread.Start();
                }
                changed.Set();
            }
        }
        private void Poll()
        {
            while(!closing)
            {
                if(!running) {changed.WaitOne();continue;}
                try
                {
                    var volumes=Storage.Read(cache);
                    lock(gate) if(running) { cache=volumes; last=DateTime.UtcNow; }
                }
                catch(Exception e) {Console.Error.WriteLine("Volumes: "+e.GetType().Name);}
                if(!closing) changed.WaitOne(15000);
            }
        }
        public Volume[] Get(out DateTime stamp)
        {
            lock(gate)
            {
                stamp=last;
                var age=DateTime.UtcNow-last;
                return running && age.TotalSeconds>=0 && age.TotalSeconds<=35 ? cache : cache.Select(d=>d.Expire()).ToArray();
            }
        }
        public void Dispose()
        {
            closing=true;
            changed.Set();
            if(thread==null || thread.Join(300)) changed.Dispose();
        }
    }
}
