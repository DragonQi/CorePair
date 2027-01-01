using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace CorePair
{
    internal struct BatteryPoint
    {
        public long Time;
        public int Level, Flags;
    }

    // One BatteryHub device, regardless of how many transports it has. A cached
    // level is never promoted to a live reading, even if LastShown contains it.
    internal sealed class BatteryDevice
    {
        public string Id="", Name="", Via="";
        public int Kind;
        public int? Level, Left, Right, Dock;
        public bool Connected, Asleep, Charging, Full, Saved, Estimated;
        public long Timestamp;
        public BatteryPoint[] History=new BatteryPoint[0];
        public string HotKey { get {return Id==""?"wireless":"wireless "+Id;} }
        public string Type
        {
            get
            {
                switch(Kind)
                {
                    case 1:return "Мышь";
                    case 2:return "Гарнитура";
                    case 3:return "Клавиатура";
                    case 4:return "Геймпад";
                    case 5:return "Телефон";
                    case 6:return "Микрофон";
                    case 7:return "Наушники";
                    case 8:return "Колонка";
                    default:return "Устройство";
                }
            }
        }
        public string ShortName(bool model)
        {
            string s=model && Name!="" ? Name : (Kind==3?"Клав.":Type);
            var info=new System.Globalization.StringInfo(s);
            return info.LengthInTextElements>11 ? info.SubstringByTextElements(0,10)+"…" : s;
        }
        public string Status
        {
            get
            {
                if(!Connected) return "Не подключено";
                if(Asleep) return "Спящий режим";
                if(Saved) return Level.HasValue?"Последний замер":"Ожидание данных";
                if(Full) return "Полный заряд";
                if(Charging) return Estimated?"Возможно, заряжается":"Заряжается";
                return Level.HasValue?"От батареи":"Заряд неизвестен";
            }
        }
        public bool Powered { get {return Connected && !Asleep && !Saved && Charging && !Full;} }
        public bool Sleeping { get {return Connected && Asleep;} }
    }

    // BatteryHub 3.1 src/dashboard.rs::encode_status and src/history.rs::encode.
    // These are private versioned formats. Ignore extra fields and fail closed
    // on unknown layouts. Never open a HID device or write to the host profile.
    internal static class BatteryData
    {
        private const string Root=@"Software\BatteryHub\Taskbar";
        private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        public const int Limit=64;
        public static string Identity(string key)
        {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key)),0,16).Replace("-","");
        }
        private static int? Level(string s)
        {
            int n;
            return int.TryParse(s,out n) && n>=0 && n<=100 ? (int?)n : null;
        }
        private static string Clean(string s)
        {
            return new string(s.Where(c=>!char.IsControl(c)).Take(96).ToArray()).Trim();
        }
        internal static BatteryDevice Decode(string line,long now)
        {
            if(string.IsNullOrEmpty(line) || line.Length>32768) return null;
            var f=line.Split('\x1f');
            int kind;
            if(f.Length<14 || f[0].Length==0 || f[0].Length>512 ||
               f[0].StartsWith("sys:") || f[0].StartsWith("demo:") || f[0].StartsWith("settings:") ||
               f[0].StartsWith("addon:") || !int.TryParse(f[4],out kind) || kind<0 || kind>8 ||
               (f[11]!="0" && f[11]!="1")) return null;
            var d=new BatteryDevice {Id=Identity(f[0]),Name=Clean(f[1]),Via=Clean(f[3]),Kind=kind,
                Level=Level(f[5]),Charging=f[8]=="1",Full=f[9]=="1",Asleep=f[10]=="1",Connected=f[11]=="1",
                Estimated=f.Length>16 && f[16]=="1",Saved=f.Length>17 && f[17]=="1"};
            if(d.Name=="") d.Name=Clean(f[2]);
            if(d.Name=="") d.Name=d.Type;
            if(f.Length>14 && kind==7)
            {
                var parts=f[14].Split(',');
                if(parts.Length==4) {d.Left=Level(parts[0]); d.Right=Level(parts[2]);}
            }
            if(f.Length>15) d.Dock=Level(f[15]);
            long at;
            if(f.Length>18 && (f[17]=="0" || f[17]=="1") && long.TryParse(f[18],out at) && at>0 && at<=now)
                d.Timestamp=at;
            else if(!d.Saved && d.Connected && !d.Asleep && d.Level.HasValue) d.Timestamp=now;
            return d;
        }

        public static BatteryDevice[] Snapshot(string message,long now)
        {
            var result=new List<BatteryDevice>();
            var ids=new HashSet<string>();
            foreach(var row in message.Split('\n'))
            {
                var d=Decode(row,now);
                if(d!=null && ids.Add(d.Id)) result.Add(d);
                if(result.Count==256) break;
            }
            return result.ToArray();
        }

        internal static Dictionary<string,BatteryPoint[]> DecodeHistory(byte[] data,long now)
        {
            var series=new Dictionary<string,BatteryPoint[]>();
            if(data.Length<4 || Encoding.ASCII.GetString(data,0,4)!="BHH2") return series;
            for(int i=4;i<data.Length && series.Count<512;)
            {
                int n=data[i++];
                if(n==0 || data.Length-i<n+4) break;
                string key;
                try { key=Utf8.GetString(data,i,n); }
                catch(DecoderFallbackException) {break;}
                i+=n;
                int count=BitConverter.ToInt32(data,i);
                i+=4;
                if(count<0 || count>(data.Length-i)/6) break;
                var points=new List<BatteryPoint>();
                for(int j=0;j<count;j++,i+=6)
                {
                    long t=BitConverter.ToUInt32(data,i);
                    if(t>now || t<now-86400 || data[i+4]>100 || (points.Count>0 && t<points[points.Count-1].Time)) continue;
                    points.Add(new BatteryPoint{Time=t,Level=data[i+4],Flags=data[i+5]});
                }
                if(points.Count!=0) series[Identity(key)]=points.ToArray();
            }
            return series;
        }

        private static Dictionary<string,BatteryPoint[]> History(long now)
        {
            try
            {
                var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "BatteryHub","Taskbar","History.bin");
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new BinaryReader(file))
                {
                    if(file.Length<=16*1024*1024) return DecodeHistory(reader.ReadBytes((int)file.Length),now);
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(System.Security.SecurityException) {}
            return new Dictionary<string,BatteryPoint[]>();
        }

        // The taskbar can poll at 1, 5, 10, 30 or 60 minute intervals.
        // Keep the 10 minute history write interval in mind at startup.
        internal static int MaxAge(int minutes)
        {
            return minutes==30 || minutes==60 ? (minutes+2)*60 : 1200;
        }
        internal static bool Live(long received,long now,int minutes)
        {
            long seconds=60L*Math.Max(1,Math.Min(60,minutes));
            return received>0 && now>=received && now-received<=seconds+Math.Min(120,seconds+30);
        }
        private static int PollMinutes()
        {
            try
            {
                using(var root=Registry.CurrentUser.OpenSubKey(Root))
                    return root==null?1:root.GetValue("RefreshMinutes") as int? ?? 1;
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(System.Security.SecurityException) {}
            return 1;
        }
        internal static void Attach(BatteryDevice d,BatteryPoint[] history,long now,bool cache,int maxAge=1200)
        {
            d.History=history??new BatteryPoint[0];
            var last=d.History.LastOrDefault();
            if(cache)
            {
                d.Saved=true;
                d.Asleep=d.Charging=d.Full=d.Estimated=false;
                d.Left=d.Right=d.Dock=null;
                d.Level=d.Connected && last.Time>0 && now-last.Time<=maxAge ? (int?)last.Level:null;
                d.Timestamp=last.Time;
            }
            else if(!d.Connected || d.Asleep || d.Saved)
            {
                if(d.Timestamp==0 && last.Time>0 && last.Level==d.Level) d.Timestamp=last.Time;
                if(!d.Connected) {d.Level=null;d.Left=d.Right=d.Dock=null;}
            }
        }

        // Initial state before the next host poll. The Known record has no
        // live percentage and can contain obsolete charging / earbud flags.
        private static BatteryDevice[] Known(long now)
        {
            var list=new List<BatteryDevice>();
            try
            {
                using(var root=Registry.CurrentUser.OpenSubKey(Root))
                {
                    if(root==null) return list.ToArray();
                    using(var known=root.OpenSubKey("Known"))
                    using(var names=root.OpenSubKey("Names"))
                    using(var order=root.OpenSubKey("Order"))
                    using(var merged=root.OpenSubKey("Merged"))
                    {
                        if(known==null) return list.ToArray();
                        var active=new HashSet<string>((root.GetValue("LastShown") as string??"").Split('\n'));
                        foreach(var key in known.GetValueNames().OrderBy(k=>order==null?0:order.GetValue(k) as int? ??int.MaxValue).Take(256))
                        {
                            if(merged!=null && merged.GetValue(key)!=null) continue;
                            var line=known.GetValue(key) as string;
                            if(line==null || !line.StartsWith(key+"\x1f",StringComparison.Ordinal)) continue;
                            var d=Decode(line,now);
                            if(d==null) continue;
                            string name=names==null?null:names.GetValue(key) as string;
                            if(!string.IsNullOrWhiteSpace(name)) d.Name=Clean(name);
                            d.Connected=active.Contains(key);
                            list.Add(d);
                        }
                    }
                }
            }
            catch(IOException) {}
            catch(UnauthorizedAccessException) {}
            catch(System.Security.SecurityException) {}
            return list.ToArray();
        }

        public static BatteryDevice[] Read(string message=null,long received=0)
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int minutes=PollMinutes();
            int maxAge=MaxAge(minutes);
            bool cache=message==null || !Live(received,now,minutes);
            var devices=cache?Known(now):Snapshot(message,received);
            var series=History(now);
            foreach(var d in devices)
            {
                BatteryPoint[] points;
                series.TryGetValue(d.Id,out points);
                Attach(d,points,now,cache,maxAge);
            }
            return devices;
        }
    }
}
