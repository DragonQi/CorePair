using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CorePair
{
    // Test build only. A private settings copy, draw surface and protocol
    // streams. The host strips belong to the real, running BatteryHub.
    // The test changes no system input and sends no commands to BatteryHub.
    internal static class HoverHost
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder name,int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
        static readonly int self=Process.GetCurrentProcess().Id;
        static readonly object gate=new object();
        static Point cursor=new Point(-30000,-30000);
        static int paints,ticks;
        internal static bool Cursor(out Point p)
        {
            Interlocked.Increment(ref ticks);
            lock(gate) p=cursor;
            return true;
        }
        internal static void Painted() {Interlocked.Increment(ref paints);}
        sealed class Feed:StreamReader
        {
            internal readonly BlockingCollection<string> Lines=new BlockingCollection<string>();
            internal Feed():base(Stream.Null){}
            public override string ReadLine() {string s;return Lines.TryTake(out s,-1)?s:null;}
        }
        sealed class Replies:StreamWriter
        {
            internal readonly BlockingCollection<string> Lines=new BlockingCollection<string>();
            internal Replies():base(Stream.Null){}
            public override void WriteLine(string line) {Lines.Add(line);}
            public string Next()
            {
                string s;
                if(!Lines.TryTake(out s,6000)) throw new Exception("No protocol reply");
                return s;
            }
        }
        sealed class Cell
        {
            public string Name;
            public Rectangle Bounds;
            public int Delay;
            public Volume Volume;
            public BatteryDevice Device;
        }
        static Rectangle Bounds(IntPtr h)
        {
            Rect r;
            if(!GetWindowRect(h,out r)) throw new Exception("No window bounds");
            return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        }
        static List<Cell> Regions(int pid,Settings cfg)
        {
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            var cells=new List<Cell>();
            var volumes=cfg.PanelVolumes(Storage.Read(new Volume[0]));
            var devices=cfg.PanelDevices(PanelBatteries.Read(cfg,pid));
            foreach(string k in TaskbarOrder.Visible(pid))
            {
                IntPtr h=FindWindowEx(bar,IntPtr.Zero,"BatteryHub.Taskbar.Strip","bh:corepair:"+k);
                if(h==IntPtr.Zero) h=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Strip","bh:corepair:"+k);
                var b=Bounds(h);
                int count=k=="disks"?volumes.Length:k=="wireless"?devices.Length:1;
                for(int i=0;i<count;i++)
                {
                    var r=Rectangle.FromLTRB(b.Left+i*b.Width/count,b.Top,b.Left+(i+1)*b.Width/count,b.Bottom);
                    cells.Add(new Cell{Name=k=="wireless"?devices[i].HotKey:k+(k=="disks"?" "+volumes[i].Letter:""),Bounds=r,
                        Volume=k=="disks"?volumes[i]:null,Device=k=="wireless"?devices[i]:null,Delay=cfg.Get(Devices.Index(k),"Hover")});
                }
            }
            if(cells.Count==0) throw new Exception("No visible strips");
            return cells;
        }
        static string Visible(Cell expected)
        {
            IntPtr h=IntPtr.Zero;
            while((h=FindWindowEx(IntPtr.Zero,h,null,null))!=IntPtr.Zero)
            {
                int owner;
                if(GetWindowThreadProcessId(h,out owner)==0 || owner!=self || !IsWindowVisible(h)) continue;
                var text=new StringBuilder(70);
                GetWindowText(h,text,text.Capacity);
                if(!text.ToString().StartsWith("CorePair · ")) continue;
                int cloak;
                if(DwmGetWindowAttribute(h,14,out cloak,4)==0 && cloak!=0) continue;
                var name=text.ToString().Substring("CorePair · ".Length);
                if(expected!=null && expected.Name==name)
                {
                    var rect=Bounds(h);
                    int style=GetWindowLong(h,-20);
                    if(rect.Width<200 || rect.Height<100 || (style&0x08000008)!=0x08000008 ||
                       rect.IntersectsWith(expected.Bounds) || rect.Right<=expected.Bounds.Left ||
                       rect.Left>=expected.Bounds.Right || GetForegroundWindow()==h)
                        throw new Exception("Invalid popup "+rect+" style "+style.ToString("X"));
                }
                return name;
            }
            return null;
        }
        static void Set(Cell cell,int percent=50,int height=50)
        {
            lock(gate) cursor=cell==null?new Point(-30000,-30000):
                new Point(cell.Bounds.Left+cell.Bounds.Width*percent/100,cell.Bounds.Top+cell.Bounds.Height*height/100);
        }
        static void Wait(Cell target,int maximum,int minimum=0)
        {
            int before=paints;
            var watch=Stopwatch.StartNew();
            string wanted=target==null?null:target.Name;
            while(watch.ElapsedMilliseconds<maximum)
            {
                if(Visible(target)==wanted && (target==null || before!=paints))
                {
                    Console.WriteLine("{0}: {1} ms, paints={2}, timer={3}",wanted??"hidden",watch.ElapsedMilliseconds,paints,ticks);
                    if(watch.ElapsedMilliseconds<minimum) throw new Exception("Before delay");
                    return;
                }
                Thread.Sleep(15);
            }
            throw new Exception("Expected "+(wanted??"hidden")+" actual "+(Visible(null)??"none")+" paints="+paints+" timer="+ticks);
        }
        static void Run(int host,List<Cell> regions,Settings cfg)
        {
            string name=@"Local\BatteryHub.draw."+host+"."+(1000000000+self);
            using(var memory=MemoryMappedFile.CreateNew(name,4*1024*1024))
            using(var sensor=new Collector())
            using(var input=new Feed())
            using(var output=new Replies())
            {
                var app=new Thread(()=>typeof(Program).GetMethod("Run",BindingFlags.Static|BindingFlags.NonPublic)
                    .Invoke(null,new object[]{input,output,sensor})){IsBackground=true};
                app.Start();
                try
                {
                    output.Next();
                    var first=regions.FirstOrDefault(c=>c.Name=="cpu")??regions.Last();
                    Set(first);
                    Thread.Sleep(350);
                    if(Visible(null)!=null) throw new Exception("No draw yet");
                    string draw="draw "+first.Name.Split(' ')[0]+" 0 "+first.Bounds.Height+" "+
                        TaskbarOrder.Scale().ToString(System.Globalization.CultureInfo.InvariantCulture)+" 1 4000 "+name+"  ";
                    input.Lines.Add(draw);
                    var reply=output.Next();
                    if(!reply.Contains("\"w\":")) throw new Exception("Draw not acknowledged");
                    var time=Stopwatch.StartNew();
                    if(output.Next()!="{\"redraw\":true}") throw new Exception("No immediate redraw");
                    input.Lines.Add(draw);
                    if(!output.Next().Contains("\"w\":")) throw new Exception("No highlighted frame");
                    int dt=(int)time.ElapsedMilliseconds;
                    if(dt>=first.Delay || Visible(null)!=null) throw new Exception("Late plate "+dt);
                    Console.WriteLine("Redraw and first lit frame before popup: "+dt+"ms");
                    Wait(first,first.Delay+1800,first.Delay-dt-40);
                    Wait(first,3200);
                    foreach(var next in regions.Where(r=>r!=first).Concat(new[]{first}))
                    {
                        Set(next,12,30);
                        Wait(next,700);
                        Set(next,88,75);
                        Thread.Sleep(210);
                        if(Visible(next)!=next.Name) throw new Exception("Lost over numbers");
                    }
                    Set(null);
                    Wait(null,550);
                    if(output.Lines.Count!=regions.Count+1 || output.Lines.Any(s=>s!="{\"redraw\":true}"))
                        throw new Exception("Expected one redraw per change, including exit: "+output.Lines.Count);
                }
                finally
                {
                    Set(null);
                    input.Lines.CompleteAdding();
                    if(!app.Join(3000)) throw new Exception("Stop timed out");
                }
            }
        }
        static void Transitions(int host,List<Cell> cells,Settings settings)
        {
            var sync=new object();
            var first=cells.FirstOrDefault(c=>c.Name=="net")??cells.First();
            var second=cells.FirstOrDefault(c=>c.Volume!=null && c.Volume.Identity.Length==32 && c!=first)??
                cells.FirstOrDefault(c=>c!=first);
            if(second==null) return;
            var neighbor=cells.FirstOrDefault(c=>c.Volume!=null && c.Volume!=second.Volume)??first;
            int id=Devices.Index(first.Name.Split(' ')[0]);
            Action<Cell,bool,int> change=(cell,enabled,ms)=>{
                lock(sync)
                {
                    var orig=settings.Copy();
                    var draft=orig.Copy();
                    if(cell.Volume!=null && cell.Volume.Identity.Length==32) draft.SetVolumeCard(cell.Volume,enabled,ms);
                    else if(cell.Device!=null) draft.EditBattery(cell.Device,true,enabled,ms);
                    else
                    {
                        int key=Devices.Index(cell.Name.Split(' ')[0]);
                        draft.Edit(key,"Hover",ms);
                        draft.Edit(key,"HoverEnabled",enabled?1:0);
                    }
                    settings.Apply(orig,draft);
                }
            };
            change(first,true,150);
            change(second,false,700);
            settings=new Settings(AppDomain.CurrentDomain.BaseDirectory);
            if((first.Device==null?settings.CardDelay(id,first.Volume):settings.DeviceDelay(first.Device))!=150) throw new Exception("Test profile restart");
            using(var sensors=new Collector())
            using(var hover=new Hover(()=>{lock(sync) return settings.Copy();},sensors,()=>host,()=>false))
            {
                sensors.Update(settings.Visible,500,settings.Adapter);
                Thread.Sleep(650);
                Set(first,2,8);
                Wait(first,1400,130);
                if(hover.Hot!=first.Name) throw new Exception("Missing highlight");
                Set(second);
                Wait(null,440);
                Thread.Sleep(900);
                if(Visible(null)!=null || hover.Hot!=null) throw new Exception("Disabled hover appeared");
                Set(neighbor);
                Wait(neighbor,1800);
                Set(second);
                Wait(null,450);
                change(second,true,700);
                Thread.Sleep(125);
                if(hover.Hot!=second.Name || Visible(null)!=null) throw new Exception("Hover delay applied to highlight");
                Wait(second,1550,490);
                change(second,false,700);
                Wait(null,450);
                Set(first);
                Wait(first,950,130);
                change(first,false,150);
                Wait(null,450);
                if(hover.Hot!=null) throw new Exception("Disabled card still highlighted");
                change(first,true,1000);
                Wait(first,1850,980);
                Set(null);
                Wait(null,550);
            }
        }
        public static int Main()
        {
            try
            {
                int pid;
                GetWindowThreadProcessId(FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Main",null),out pid);
                if(TaskbarOrder.MainWindow(pid)==IntPtr.Zero) throw new Exception("Start BatteryHub 3.1");
                string root=AppDomain.CurrentDomain.BaseDirectory;
                var profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"BatteryHub\Addons\corepair\settings.ini");
                File.Copy(profile,Path.Combine(root,"settings.ini"),true);
                var cfg=new Settings(root);
                // Reset only the private copy to test all visible regions,
                // including cards actually disabled by the user.
                var draft=cfg.Copy();
                for(int id=0;id<Devices.Keys.Length;id++) draft.Edit(id,"HoverEnabled",1);
                var regions=Regions(pid,cfg);
                foreach(var c in regions.Where(c=>c.Volume!=null && c.Volume.Identity.Length==32))
                    draft.SetVolumeCard(c.Volume,true,0);
                foreach(var c in regions.Where(c=>c.Device!=null)) draft.EditBattery(c.Device,true,true,0);
                cfg.Apply(cfg.Copy(),draft);
                Console.WriteLine("CorePair "+typeof(Program).Assembly.GetName().Version+" PID host "+pid+" cells "+regions.Count);
                Run(pid,regions,cfg);
                Console.WriteLine("Restart without editor, second draw handshake");
                Run(pid,Regions(pid,cfg),cfg);
                Console.WriteLine("Settings changes on private copy; no host writes");
                Transitions(pid,Regions(pid,cfg),cfg);
                return 0;
            }
            catch(Exception e) {Console.WriteLine(e.GetBaseException());return 1;}
        }
    }
}
