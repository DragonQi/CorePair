using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

[assembly: AssemblyTitle("CorePair")]
[assembly: AssemblyDescription("CPU, GPU, ОЗУ, сеть, диски и заряд устройств для BatteryHub")]
[assembly: AssemblyVersion("2.4.2.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace CorePair
{
    internal static class Program
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static void Publish(StreamWriter output, Collector sensors, Settings settings)
        {
            Metrics visible = settings.Visible;
            sensors.Update(settings.Values ? visible : visible & Metrics.Wireless, settings.Get(0,"Interval"),settings.Adapter);
            var widgets = new List<string>();
            foreach (string key in settings.Order)
            {
                if (settings.ForWidget(key) != Metrics.None)
                {
                    string name = Devices.Titles[Devices.Index(key)];
                    widgets.Add("{\"key\":\"" + key + "\",\"name\":\"" + name + "\"}");
                }
            }
            output.WriteLine("{\"widgets\":[" + string.Join(",", widgets) + "],\"redraw\":true," +
                "\"menu\":[{\"command\":\"configure\",\"name\":\"Оформление виджетов…\",\"glyph\":\"E790\"}]}");
        }

        // Navigation is not a setting. Consume it before the state/visibility
        // handler, without writing settings.ini or publishing another widget list.
        internal static bool Navigate(string line, Action<int> open)
        {
            if(line=="configure") { open(-1); return true; }
            if(line.StartsWith("press ",StringComparison.Ordinal))
            {
                var p=line.Split(' ');
                int id=Devices.Index(p[1]);
                if(p.Length==7 && id>=0 && (p[2]=="0" || p[2]=="1")) open(id);
                return true;
            }
            if(!line.StartsWith("set ",StringComparison.Ordinal)) return false;
            string[] pair=line.Split(new[]{' '},3);
            if(pair[1]=="EditWidgets") return true; // retired toggle, including cached commands
            if(pair[1]!="OpenEditor") return false;
            int target;
            if(pair.Length==3 && int.TryParse(pair[2],NumberStyles.None,Inv,out target)
                && target>=0 && target<=Devices.Keys.Length) open(target-1);
            return true;
        }

        private static void Transfer(string name, Bitmap picture)
        {
            int length = checked(4 * picture.Width * picture.Height);
            byte[] data = new byte[length];
            var rect = new Rectangle(0, 0, picture.Width, picture.Height);
            var bits = picture.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (bits.Stride != 4 * picture.Width) throw new InvalidDataException("stride");
                Marshal.Copy(bits.Scan0, data, 0, length);
            }
            finally { picture.UnlockBits(bits); }
            using (var map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Write))
            using (var target = map.CreateViewAccessor(0, length, MemoryMappedFileAccess.Write))
                target.WriteArray(0, data, 0, length);
        }

        private static string Draw(string[] p, string key, Settings settings, Sample sample, string hot,
                                   WirelessLayout layout, Action schedule)
        {
            // Host: draw <id> <view> <h> <scale> <light> <room> <memory> <colours> <name...>
            // Empty colours, empty names and names with spaces are all legal in v3.1.
            string empty = "{\"drawn\":\"" + key + "\"}";
            int view, height;
            float scale;
            if (p.Length < 8 || p[1] != key ||
                !int.TryParse(p[2], out view) || (view != 0 && view != 1) ||
                !int.TryParse(p[3], out height) ||
                !float.TryParse(p[4], NumberStyles.Float, Inv, out scale) || !(scale >= .5f && scale <= 8) ||
                !Regex.IsMatch(p[7], @"^Local\\BatteryHub\.draw\.[0-9]+\.[0-9]+$")) return empty;
            Rectangle active;
            using (var frame = Renderer.Draw(settings, sample, height, scale, p[5] == "1", view, key, out active, hot))
            {
                if (frame == null) return empty;
                int devices=key=="wireless" ? settings.PanelDevices(sample.Batteries).Length : 0;
                int pad=0;
                if(view==0 && devices>0 && settings.Values && Math.Abs(scale-TaskbarOrder.Scale())<.01f)
                    pad=layout.Observe(frame.Width,frame.Height,scale,devices,settings.HiddenDevices,schedule);
                int width=frame.Width+Math.Abs(pad);
                if(pad==0) Transfer(p[7],frame);
                else using(var transition=new Bitmap(width,frame.Height,PixelFormat.Format32bppPArgb))
                {
                    active.Offset(Math.Max(0,pad),0);
                    using(var g=Graphics.FromImage(transition)) g.DrawImageUnscaled(frame,Math.Max(0,pad),0);
                    Transfer(p[7],transition);
                }
                int next = settings.Values || key=="wireless" ? settings.Get(0,"Interval") : 0;
                if (sample.Started == default(DateTime) || (sample.CpuLoad == null &&
                    (settings.Visible & Metrics.CpuLoad) != 0 && (DateTime.UtcNow - sample.Started).TotalMilliseconds < 450))
                    next = Math.Min(500, next);
                int cells=key=="disks" ? Math.Max(1,settings.PanelVolumes(sample.Volumes).Length) :
                    Math.Max(1,devices);
                string areas=string.Join(",",Enumerable.Range(0,cells).Select(i=>"["+(active.Left+i*frame.Width/cells)+",0,"+
                    (active.Right+i*frame.Width/cells)+","+active.Bottom+"]"));
                return "{\"drawn\":\"" + key + "\",\"w\":" + width + ",\"h\":" + frame.Height +
                       ",\"next\":" + next + ",\"look\":" + settings.Get(Devices.Index(key),"Rows") +
                       ",\"areas\":[" + areas + "],\"backed\":false}";
            }
        }

        private static void Run(StreamReader input, StreamWriter output, Collector sensors)
        {
            var settings = new Settings(AppDomain.CurrentDomain.BaseDirectory);
            var gate = new object();
            bool done=false, light=true;
            int host=0;
            var layout=new WirelessLayout();
            var positioning=new object();
            Action publish = () => Publish(output, sensors, settings);
            // Changes to the hover background invalidate cached draw frames only.
            // Do not republish widgets, restart sensors or change the animation key.
            Action redraw = () => {
                lock(gate)
                {
                    if(done) return;
                    try { output.WriteLine("{\"redraw\":true}"); }
                    catch(IOException) { /* closed host pipe */ }
                }
            };
            Func<Settings> snapshot = () => { lock(gate) return settings.Copy(); };
            // Serialise user drags, saves and re-showing hidden widgets. stdin
            // stays available to process the native place.* replies throughout.
            bool reveal=false;
            Action sync=()=>{
                lock(positioning)
                {
                    bool align;
                    Settings state;
                    lock(gate)
                    {
                        if(done) return;
                        state=settings.Copy();
                        align=reveal && state.Raw("WidgetOrder")!="" && state.OrderHint=="";
                        reveal=false;
                    }
                    int pid=Volatile.Read(ref host);
                    var keys=TaskbarOrder.Visible(pid);
                    if(align)
                    {
                        var wanted=state.Order.Where(k=>state.ForWidget(k)!=Metrics.None).ToArray();
                        if(!keys.SequenceEqual(wanted) && keys.Length==wanted.Length)
                            TaskbarOrder.Apply(pid,wanted);
                    }
                    else lock(gate) { if(!done) settings.FollowPanel(keys); }
                }
            };
            Action<Settings,Settings> save=(before,after)=>{
                lock(positioning)
                {
                    bool move=!before.Order.SequenceEqual(after.Order);
                    if(move)
                    {
                        string[] wanted;
                        lock(gate)
                        {
                            if(done) return;
                            settings.ValidateMove(before);
                            wanted=after.Order.Where(k=>settings.ForWidget(k)!=Metrics.None).ToArray();
                        }
                        TaskbarOrder.Apply(Volatile.Read(ref host),wanted);
                    }
                    lock(gate)
                    {
                        if(done) return;
                        settings.Apply(before,after,move);
                        publish();
                    }
                }
            };
            using(var settle=new Timer(_=>{
                try { sync(); }
                catch(Exception ex) { Console.Error.WriteLine("Position: "+ex.Message); }
            },null,Timeout.Infinite,Timeout.Infinite))
            using(var resize=new Timer(_=>{
                try
                {
                    lock(positioning) layout.Compact(Volatile.Read(ref host),snapshot(),redraw);
                }
                catch(Exception ex) { Console.Error.WriteLine("Wireless layout: "+ex.Message); }
            },null,Timeout.Infinite,Timeout.Infinite))
            using (var hover=new Hover(snapshot,sensors,()=>Volatile.Read(ref host),()=>Volatile.Read(ref light),redraw,layout))
            using (var editor = new Editor(snapshot,sensors.Read,save,hover.Preview,hover.CancelPreview))
            {
                Action<int> open=tab=>{hover.Reset();editor.Request(tab,light);};
                publish();
                string line;
                while ((line=input.ReadLine())!=null)
                {
                    if(Navigate(line,open)) continue;
                    if (line.StartsWith("draw ", StringComparison.Ordinal))
                    {
                        var parts = line.Split(new[] { ' ' }, 10, StringSplitOptions.None);
                        string key = parts[1];
                        if (Devices.Index(key)<0)
                        {
                            if(!Regex.IsMatch(key, @"^[A-Za-z0-9._-]{1,48}$")) key="";
                            lock(gate) output.WriteLine("{\"drawn\":\""+key+"\"}");
                            continue;
                        }
                        if(parts.Length>5 && parts[2]=="0") light=parts[5]=="1";
                        string reply;
                        int pid=0;
                        try
                        {
                            reply=Draw(parts,key,snapshot(),sensors.Read(),hover.Hot,layout,
                                ()=>resize.Change(500,Timeout.Infinite));
                            if(reply.Contains("\"w\":")) int.TryParse(parts[7].Split('.')[2],out pid);
                        }
                        catch(Exception ex)
                        {
                            Console.Error.WriteLine("Draw: "+ex.GetType().Name);
                            reply="{\"drawn\":\""+key+"\"}";
                        }
                        lock(gate)
                        {
                            output.WriteLine(reply);
                            if(pid>0 && Interlocked.Exchange(ref host,pid)!=pid) hover.Reset();
                        }
                    }
                    else if (line.StartsWith("set ",StringComparison.Ordinal))
                    {
                        string[] pair=line.Split(new[]{' '},3);
                        lock(gate)
                        {
                            try { settings.Set(pair[1],pair.Length==3 ? pair[2] : ""); }
                            catch(IOException) { Console.Error.WriteLine("Cannot save settings.ini"); }
                            catch(UnauthorizedAccessException) { Console.Error.WriteLine("Access denied to settings.ini"); }
                            if(Settings.IsPosition(pair[1]))
                                settle.Change(450,Timeout.Infinite);
                            if(pair[1].StartsWith("place.",StringComparison.Ordinal)) continue;
                            if(pair[1]=="ShowWireless" || pair[1]=="Lock" || pair[1]=="Monitor" ||
                               pair[1]=="floats") layout.Reset();
                            if(Devices.Switches.Contains(pair[1]) && pair.Length==3 && pair[2]=="1")
                            {
                                reveal=true;
                                settle.Change(550,Timeout.Infinite);
                            }
                            publish();
                        }
                    }
                    else if (line=="values 0" || line=="values 1")
                    {
                        lock(gate) { settings.Values=line=="values 1"; publish(); }
                    }
                }
                lock(gate) {done=true; layout.Reset();}
            }
        }

        public static int Main()
        {
            try
            {
                var utf8=new UTF8Encoding(false);
                Console.SetError(new StreamWriter(Console.OpenStandardError(),utf8){AutoFlush=true});
                using (var input=new StreamReader(Console.OpenStandardInput(),utf8))
                using (var output=new StreamWriter(Console.OpenStandardOutput(),utf8){AutoFlush=true})
                using (var sensors=new Collector()) Run(input,output,sensors);
                return 0;
            }
            catch(Exception ex)
            {
                Console.Error.WriteLine("CorePair: "+ex.GetType().Name+" "+ex.Message);
                return 1;
            }
        }
    }
}
