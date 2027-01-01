using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CorePair
{
    [Flags]
    internal enum Metrics
    {
        None = 0, CpuLoad = 1, CpuTemp = 2, GpuLoad = 4, GpuTemp = 8,
        RamLoad = 16, RamUsed = 32, Ram = RamLoad | RamUsed,
        Cpu = CpuLoad | CpuTemp, Gpu = GpuLoad | GpuTemp, Down = 64, Up = 128, Net = Down | Up, Space = 256, DriveTemp = 512,
        Disks=Space | DriveTemp, Charge=1024, Gauge=2048, Wireless=Charge | Gauge,
        All = Cpu | Gpu | Ram | Net | Disks | Wireless
    }

    internal static class Devices
    {
        public const int Wireless=5;
        public static readonly string[] Keys = {"cpu", "gpu", "ram", "net", "disks", "wireless"};
        public static readonly string[] Titles = {"CPU", "GPU", "ОЗУ", "Сеть", "Диски", "Устройства"};
        public static readonly string[] Names = {"Процессор", "Видеокарта", "Память", "Скорость", "Тома", "Беспроводные устройства"};
        public static readonly string[] Switches = {"ShowCpu", "ShowGpu", "ShowRam", "ShowNet", "ShowDisks", "ShowWireless"};
        public static readonly string[][] Labels = {new[]{"CPU","ЦП"}, new[]{"GPU","ГП"}, new[]{"RAM","ОЗУ"}, new[]{"NET","Сеть"}, new[]{"Буква и тип","Буква"}, new[]{"Тип устройства","Имя устройства"}};
        public static int Index(string key) { return Array.IndexOf(Keys, key); }
    }

    // One schema shared by all tabs. The first choice is the default.
    internal static class Options
    {
        public static readonly Dictionary<string,int[]> Allowed = new Dictionary<string,int[]> {
            {"Rows",new[]{2,1}}, {"Marks",new[]{0,1,2}}, {"Label",new[]{0,1}},
            {"Color",new[]{1,2,3,4,5,6,7}}, {"Theme",new[]{0,1,2}},
            {"Weight",new[]{600,400,700}}, {"Size",new[]{15,12,13,14,16,17,18,20}},
            {"IconSize",new[]{18,14,16,20,22,24,28}}, {"Gap",new[]{6,2,4,8,10,12}},
            {"IconGap",new[]{99,0,2,4,6,8,10,12,16}}, {"RowGap",new[]{0,2,4,6,8}},
            {"Fields",new[]{3,1,2}}, {"WidgetGap",new[]{8,0,4,12,16,24}},
            {"Hover",new[]{350,150,700,1000}}, {"HoverEnabled",new[]{1,0}}, {"Interval",new[]{1000,500,1500,2000,3000,5000}}
        };
        public static string Key(int id, string field)
        {
            return field=="WidgetGap" || field=="Interval" ? field : Devices.Keys[id]+"."+field;
        }
    }

    internal sealed partial class Settings
    {
        private SortedDictionary<string,string> saved = new SortedDictionary<string,string>(StringComparer.Ordinal);
        private readonly string path;
        public bool Values = true;

        public Settings(string directory)
        {
            path = Path.Combine(directory,"settings.ini");
            if (File.Exists(path))
                foreach (string line in File.ReadAllLines(path))
                {
                    int split = line.IndexOf('=');
                    if (split>0) saved[line.Substring(0,split)] = line.Substring(split+1);
                }
            var next = Copy();
            if (Raw("Schema") != "3" && Raw("Schema")!="4" && Raw("Schema")!="5")
            {
                if (Raw("Schema") != "2") next.Migrate();
                next.AddNetwork();
            }
            if (Raw("Schema")!="4" && Raw("Schema")!="5") next.AddDisks();
            if (Raw("Schema")!="5") next.AddWireless();
            next.MigrateHover();
            next.saved.Remove("EditWidgets");
            next.saved.Remove("OpenEditor");
            Commit(next.saved);
        }

        private Settings() {}
        public Settings Copy()
        {
            return new Settings {saved = new SortedDictionary<string,string>(saved,StringComparer.Ordinal), Values = Values};
        }
        public string Raw(string name)
        {
            string s;
            return saved.TryGetValue(name,out s) ? s : "";
        }
        public int this[string key]
        {
            get {
                int n;
                if (int.TryParse(Raw(key),out n)) return n;
                return key=="Show" ? 1 : 0;
            }
        }
        public int Get(int id,string field)
        {
            int[] allowed = Options.Allowed[field];
            int value;
            if (int.TryParse(Raw(Options.Key(id,field)),out value) && allowed.Contains(value)) return value;
            return field=="Color" ? id+2 : allowed[0];
        }
        public string FontName(int id)
        {
            string name=Raw(Options.Key(id,"Font"));
            return name=="" ? "Segoe UI" : name;
        }

        // A draft has no path. Editing one cannot persist anything, including host positions.
        public void Edit(int id,string field,int value)
        {
            if (path!=null || !Options.Allowed[field].Contains(value)) throw new ArgumentException(field);
            saved[Options.Key(id,field)] = value.ToString();
        }
        public void EditFont(int id,string font)
        {
            if (path!=null || !Fonts.Has(font)) throw new ArgumentException("Font");
            saved[Options.Key(id,"Font")] = font;
        }
        public bool Apply(Settings original, Settings draft, bool positioned=false)
        {
            var next=Copy();
            foreach (int i in Enumerable.Range(0,Devices.Keys.Length))
            foreach (string field in Options.Allowed.Keys.Concat(new[]{"Font"}))
            {
                string key=Options.Key(i,field);
                if (draft.Raw(key)!=original.Raw(key)) next.saved[key]=draft.Raw(key);
            }
            next.ApplyArrays(original,draft);
            next.ApplySelection(original,draft);
            next.ApplyVolumeHover(original,draft);
            next.ApplyWireless(original,draft);
            if(original.Adapter!=draft.Adapter) next.PickGpu(draft.Adapter);
            bool moved=next.Layout(original,draft,positioned);
            Commit(next.saved);
            return moved;
        }

        public Metrics ForWidget(string key)
        {
            int i=Devices.Index(key);
            if (i<0 || this["Show"]==0 || this[Devices.Switches[i]]!=1) return Metrics.None;
            return Fields(i);
        }
        public Metrics Fields(int i) { return (Metrics)(Get(i,"Fields") << (2*i)); }
        public Metrics Visible
        {
            get { return ForWidget("cpu") | ForWidget("gpu") | ForWidget("ram") | ForWidget("net") | ForWidget("disks") | ForWidget("wireless"); }
        }

        private int Old(string key,int fallback)
        {
            int n;
            return int.TryParse(Raw(key),out n) ? n : fallback;
        }

        private void AddNetwork()
        {
            // Copy the most common look once. Later each of the four tabs is independent.
            foreach (string field in new[]{"Rows","Theme","Size","IconSize","Gap","RowGap","Weight","Marks","IconGap","Label","Font"})
            {
                var choice=Enumerable.Range(0,3).Select(i=>field=="Font"?FontName(i):Get(i,field).ToString())
                    .GroupBy(n=>n).OrderByDescending(group=>group.Count()).First().Key;
                saved["net."+field]=choice;
            }
            Edit(3,"Fields",3);
            Edit(3,"Color",4);
            if(!saved.ContainsKey("ShowNet"))
                saved["ShowNet"]=Devices.Switches.Take(3).Any(k=>this[k]==1)?"1":"0";
            saved["Schema"]="3";
        }

        private void AddDisks()
        {
            foreach(string field in new[]{"Rows","Theme","Size","IconSize","Gap","RowGap","Weight","IconGap","Font"})
            {
                saved["disks."+field]=Enumerable.Range(0,4).Select(i=>field=="Font"?FontName(i):Get(i,field).ToString())
                    .GroupBy(n=>n).OrderByDescending(group=>group.Count()).First().Key;
            }
            Edit(4,"Fields",3);
            Edit(4,"Color",7);
            Edit(4,"Marks",1);
            Edit(4,"Label",0);
            if(!saved.ContainsKey("ShowDisks")) saved["ShowDisks"]=Devices.Switches.Take(4).Any(k=>this[k]==1)?"1":"0";
            var old=Raw(OrderKey).Split(',');
            if(old.Length!=4 || !Devices.Keys.Take(4).All(old.Contains)) old=Order.Where(k=>Devices.Index(k)<4).ToArray();
            // The empty side of a row anchored at the clock is its left edge.
            // Set a position ONLY for the new group. No changes to existing keys.
            if(old.All(k=>Coordinate(k,"WidgetLeft")==4 && Anchor(k)==0) && Raw(Place+"disks.WidgetLeft")=="")
            {
                string edge=old.OrderByDescending(Distance).First();
                float scale=TaskbarOrder.Scale();
                using(var frame=Renderer.Preview(this,new Sample(),(int)(48*scale),scale,false,edge))
                {
                    int x=Coordinate(edge,"WidgetFreeX")-(int)Math.Ceiling(frame.Width/scale);
                    saved[Place+"disks.WidgetFreeX"]=unchecked((uint)x).ToString();
                    saved[Place+"disks.WidgetLeft"]="4";
                    saved[Place+"disks.WidgetDock"]="0";
                }
                saved[OrderKey]="disks,"+string.Join(",",old);
            }
            else if(Raw(OrderKey)!="") saved[OrderKey]=string.Join(",",old)+",disks";
            saved["Schema"]="4";
        }

        private void Migrate()
        {
            bool fresh=saved.Count==0;
            bool together=Old("Grouping",0)==0 && saved.ContainsKey("ShowPair");
            int palette=Old("Palette",0);
            if (palette<0 || palette>3) palette=0;
            int[,] colors={{2,3,4},{1,1,1},{5,4,3},{6,7,5}};
            for(int i=0;i<3;i++)
            {
                string show=Devices.Switches[i];
                bool shown=fresh || (i<2 && together ? this["ShowPair"]==1 : this[show]==1);
                int fields;
                if(i==2) fields=this["RamFormat"]==1?1:this["RamFormat"]==2?2:3;
                else
                {
                    string p=i==0?"Cpu":"Gpu";
                    fields=(Old(p+"Load",1)==1?1:0) | (Old(p+"Temp",1)==1?2:0);
                }
                saved[show]=shown && fields!=0?"1":"0";
                Edit(i,"Fields",fields==0?3:fields);
                int mark=i==2?this["RamMarks"]:0;
                foreach(string field in new[]{"Rows","Theme","Size","IconSize","Gap","RowGap","Weight","Marks","IconGap"})
                {
                    int n=Old(field,Options.Allowed[field][0]);
                    if(field=="Marks" && mark>0) n=mark==1?0:mark<4?1:2;
                    if(field=="IconGap" && i==2 && Old("RamGap",99)!=99) n=this["RamGap"];
                    if(Options.Allowed[field].Contains(n)) Edit(i,field,n);
                }
                int color=i==2?this["RamColor"]:0;
                Edit(i,"Color",color>=1 && color<=7?color:colors[palette,i]);
                Edit(i,"Label",mark==2 || mark==4 ? 1 : 0);
                saved[Options.Key(i,"Font")]=Raw("Font")==""?"Segoe UI":Raw("Font");
            }
            // Only rename the retired slot when its former position has no successor.
            // Separate slots already placed by the user always take priority.
            string target=this["ShowCpu"]==0 && this["ShowGpu"]==1?"gpu":"cpu";
            foreach(string k in saved.Keys.Where(k=>k.StartsWith("place.") && k.Contains("/corepair:corepair.")).ToArray())
            {
                string to=k.Replace("/corepair:corepair.","/corepair:"+target+".");
                if(together && !saved.ContainsKey(to)) saved[to]=saved[k];
                saved.Remove(k);
            }
            if(Raw("floats").Contains("corepair:corepair"))
            {
                var parts=new List<string>();
                string targetKey="corepair:"+target;
                bool moved=!together || Raw("floats").Contains(targetKey+"=") || Raw("floats").Contains(targetKey+"\u001f");
                foreach(string part in Raw("floats").Split(';'))
                {
                    int eq=part.LastIndexOf('=');
                    if(eq<0) { parts.Add(part); continue; }
                    var keys=part.Substring(0,eq).Split('\u001f').ToList();
                    if(keys.Remove("corepair:corepair") && !moved) { keys.Add(targetKey); moved=true; }
                    if(keys.Count!=0) parts.Add(string.Join("\u001f",keys)+part.Substring(eq));
                }
                saved["floats"]=string.Join(";",parts);
            }
            foreach(string key in ("Grouping ShowPair Font FontGroup Palette Marks Size Weight Gap IconGap RowGap "+
                "Rows Theme IconSize CpuLoad CpuTemp GpuLoad GpuTemp RamFormat RamMarks RamColor RamGap").Split(' '))
                saved.Remove(key);
            saved["Schema"]="2";
        }

        // Host commands and UI commits are serialized by Program. Preserve opaque host data.
        public void Set(string key,string value)
        {
            if(key.Length==0 || key.Contains('=') || key.Any(char.IsWhiteSpace) ||
                key==SelectionKey || key.StartsWith("VolumeHover.") || key.StartsWith("Battery.") || key.StartsWith("Array.") || key==OrderKey || key.StartsWith(Backup,StringComparison.Ordinal) ||
                key=="Grouping" || key=="ShowPair" || key=="Schema" || key=="EditWidgets" || key=="OpenEditor" ||
                key.Contains("/corepair:corepair.") || Devices.Keys.Any(k=>key.StartsWith(k+"."))) return;
            var next=Copy();
            if(value.Length==0) next.saved.Remove(key);
            else next.saved[key]=value;
            Commit(next.saved);
        }
        private void Commit(SortedDictionary<string,string> next)
        {
            if(next.SequenceEqual(saved)) return;
            if(path==null) {saved=next; return;}
            string tmp=path+".tmp";
            for(int attempt=0;;++attempt)
            try
            {
                File.WriteAllLines(tmp,next.Select(p=>p.Key+"="+p.Value),new UTF8Encoding(false));
                if(File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
                saved=next;
                return;
            }
            catch(IOException ex)
            {
                int error=ex.HResult & 0xffff;
                // Rapid place.* replies may leave ReplaceFile reporting
                // ERROR_UNABLE_TO_REMOVE_REPLACED while both files still exist.
                bool retryReplace=error==1175 && File.Exists(path) && File.Exists(tmp);
                if((error!=32 && error!=33 && !retryReplace) || attempt>=5) throw;
                Thread.Sleep(10 << attempt);
            }
        }
    }
}
