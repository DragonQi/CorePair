using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CorePair
{
    // In v3.1 a native "card" changes a draw widget into a readings widget.
    // Only track our host's named strips. No hooks, input injection or activation.
    internal sealed class Hover : IDisposable
    {
        private const string Strip="BatteryHub.Taskbar.Strip", Prefix="bh:corepair:";
        [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
#if HOVER_TEST
        private static bool CursorPoint(out Point point) {return HoverHost.Cursor(out point);}
#else
        [DllImport("user32.dll")] static extern bool GetPhysicalCursorPos(out Point point);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        private static bool CursorPoint(out Point point)
        {
            // The thread and GetWindowRect operate in per-monitor physical pixels.
            return GetPhysicalCursorPos(out point) || GetCursorPos(out point);
        }
#endif
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,int flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder name,int n);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
        internal sealed class Target
        {
            public int Id;
            public IntPtr Handle;
            public Rectangle Bounds;
            public float Scale;
            public Volume Volume;
            public BatteryDevice Device;
            public string Key {get{return Device!=null ? Device.HotKey:Devices.Keys[Id]+(Volume==null?"":" "+Volume.Letter);}}
        }
        private static string Class(IntPtr h)
        {
            var name=new StringBuilder(70);
            GetClassName(h,name,name.Capacity);
            return name.ToString();
        }
        internal static int Cell(int x,int width,int count)
        {
            if(x<0 || width<=0 || x>=width || count<1) return -1;
            return (int)((long)x*count/width);
        }
        private static Target Match(IntPtr h,Point point,int pid)
        {
            Rect r;
            int owner;
            if(h==IntPtr.Zero || GetWindowThreadProcessId(h,out owner)==0 || owner!=pid ||
                !IsWindowVisible(h) || !GetWindowRect(h,out r)) return null;
            var bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            if(!bounds.Contains(point) || Class(h)!=Strip) return null;
            var text=new StringBuilder(80);
            GetWindowText(h,text,text.Capacity);
            string title=text.ToString();
            if(!title.StartsWith(Prefix,StringComparison.Ordinal)) return null;
            int id=Devices.Index(title.Substring(Prefix.Length).Split('\t')[0]);
            return id<0?null:new Target{Id=id,Bounds=bounds,Handle=h,Scale=Math.Max(96,GetDpiForWindow(h))/96f};
        }
        internal static Target Hit(Point point,int pid)
        {
            if(pid<=0) return null;
            IntPtr h=WindowFromPoint(point);
            if(h==IntPtr.Zero) return null;
            // Some taskbar controls have a child under the pointer. Only accept
            // the strip itself or its descendants, never an unrelated popup owner.
            IntPtr child=h;
            for(int i=0;i<5 && child!=IntPtr.Zero;i++)
            {
                var direct=Match(child,point,pid);
                if(direct!=null) return direct;
                if(child==GetAncestor(child,2)) break;
                child=GetParent(child);
            }
            // Windows can return the taskbar on a transparent pixel between
            // glyphs. Do not look through menus or unrelated covering windows.
            IntPtr root=GetAncestor(h,2);
            string type=Class(root);
            if(type!="Shell_TrayWnd" && type!="Shell_SecondaryTrayWnd") return null;
            foreach(var parent in new[]{root,IntPtr.Zero})
            {
                IntPtr strip=IntPtr.Zero;
                while((strip=FindWindowEx(parent,strip,Strip,null))!=IntPtr.Zero)
                {
                    var t=Match(strip,point,pid);
                    if(t!=null) return t;
                }
            }
            return null;
        }
        internal static void SelectVolume(Target t,Volume[] volumes,int x)
        {
            if(t.Id!=4 || volumes==null || volumes.Length==0) return;
            int index=SelectCell(t,x,volumes.Length);
            if(index>=0) t.Volume=volumes[index];
        }
        internal static void SelectDevice(Target t,BatteryDevice[] devices,int x)
        {
            if(t.Id!=Devices.Wireless || devices==null || devices.Length==0) return;
            int index=SelectCell(t,x,devices.Length);
            if(index>=0) t.Device=devices[index];
        }
        private static int SelectCell(Target t,int x,int count)
        {
            var b=t.Bounds;
            int index=Cell(x-b.Left,b.Width,count);
            if(index>=0) t.Bounds=Rectangle.FromLTRB(b.Left+index*b.Width/count,b.Top,
                b.Left+(index+1)*b.Width/count,b.Bottom);
            return index;
        }
        internal static Point Position(Rectangle b,Size size,Rectangle work,float scale)
        {
            int gap=(int)(8*scale);
            int x=b.Left+(b.Width-size.Width)/2;
            int y=b.Top-size.Height-gap;
            if(y<work.Top) y=b.Bottom+gap;
            return new Point(Math.Max(work.Left,Math.Min(work.Right-size.Width,x)),Math.Max(work.Top,Math.Min(work.Bottom-size.Height,y)));
        }

        internal sealed class Popup : Form
        {
            private Bitmap frame;
            [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x,int y,int r,int b,int w,int h);
            [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
            public Popup()
            {
                FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false;
                AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.Manual;
                TopMost=true; DoubleBuffered=true; Opacity=.999;
            }
            protected override bool ShowWithoutActivation {get{return true;}}
            protected override CreateParams CreateParams
            {
                get {var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20;return p;}
            }
            public void Present(Bitmap image,Target t)
            {
                var old=frame;
                frame=image;
                if(old!=null) old.Dispose();
                Text="CorePair · "+t.Key;
                var area=Screen.FromRectangle(t.Bounds).WorkingArea;
                var pos=Position(t.Bounds,image.Size,area,t.Scale);
                var rect=new Rectangle(pos,image.Size);
                if(Bounds!=rect || Region==null)
                {
                    Bounds=rect;
                    int corner=(int)(22*t.Scale);
                    var handle=CreateRoundRectRgn(0,0,image.Width+1,image.Height+1,corner,corner);
                    if(handle!=IntPtr.Zero)
                    {
                        try {Region=Region.FromHrgn(handle);}
                        finally {DeleteObject(handle);}
                    }
                }
                bool opening=!Visible;
                if(opening)
                {
                    Show();
                    // HWND_TOPMOST, no movement, resize or foreground activation.
                    SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);
                }
                Invalidate();
                if(opening) Update();
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if(frame==null) return;
                e.Graphics.DrawImageUnscaled(frame,0,0);
#if HOVER_TEST
                HoverHost.Painted();
#endif
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing && frame!=null) {frame.Dispose();frame=null;}
                base.Dispose(disposing);
            }
        }

        private readonly Action redraw;
        private volatile string hot;
        internal string Hot {get{return hot;}}
        private void Highlight(string key)
        {
            if(hot==key) return;
            hot=key;
            if(redraw!=null) redraw();
        }
        private readonly Func<Settings> snapshot;
        private readonly Func<bool> day;
        private readonly Func<int> host;
        private readonly Collector sensors;
        private readonly Thread thread;
        private volatile bool stop;
        private readonly Stopwatch time=Stopwatch.StartNew();
        // Pure state for the delay and transitions. Timing uses the monotonic
        // clock even across wall clock changes and gaps after sleep.
        internal sealed class Dwell
        {
            private string key;
            private long entered,last;
            private string volumeId;
            public bool Visible {get;private set;}
            public void Reset() {key=null;Visible=false;}
            public bool Step(Target target,long ms,int delay)
            {
                if(target==null)
                {
                    if(!Visible || ms-last>110) Reset();
                    return Visible;
                }
                // Reflow or recreation of the same strip is not a departure.
                // A background timer can legitimately be coalesced beyond 350 ms.
                string identity=target.Volume==null?"":target.Volume.Identity;
                if(key!=target.Key || volumeId!=identity || ms-last>2500)
                {
                    entered=Visible && ms-last<=220?ms-delay:ms;
                    key=target.Key;
                    volumeId=identity;
                }
                last=ms;
                Visible=ms-entered>=delay;
                return Visible;
            }
        }
        private readonly Dwell dwell=new Dwell();
        private string painted;
        private Rectangle placed;
        private long rendered,blocked;
        private DateTime stamp,diskStamp;
        private int refresh;
        private sealed class Demo
        {
            public Settings Config;
            public Target Target;
            public Point Point;
            public long End;
        }
        private volatile Demo demo;
        private int previewIndex=-1;
        private string previewSet="";
        public void CancelPreview()
        {
            demo=null;
            Reset();
        }
        public bool Preview(Settings config,int id)
        {
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            foreach(var parent in new[]{bar,IntPtr.Zero})
            {
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(parent,h,Strip,Prefix+Devices.Keys[id]))!=IntPtr.Zero)
                {
                    Rect r;
                    if(!GetWindowRect(h,out r) || !IsWindowVisible(h)) continue;
                    var data=sensors.Read();
                    var volumes=config.PanelVolumes(data.Volumes);
                    var devices=config.PanelDevices(data.Batteries);
                    int count=id==4?volumes.Length:id==Devices.Wireless?devices.Length:1;
                    if(count==0) return false;
                    string selection=id==Devices.Wireless?"wireless:"+string.Join(",",devices.Select(v=>v.Id)):
                        string.Join(",",volumes.Select(v=>v.Identity+"@"+v.Letter));
                    if(previewSet!=selection) {previewIndex=-1; previewSet=selection;}
                    int index=(previewIndex+1)%count;
                    var point=new Point(r.Left+(2*index+1)*(r.Right-r.Left)/(2*count),(r.Top+r.Bottom)/2);
                    var t=Hit(point,host());
                    if(t==null || t.Handle!=h || t.Id!=id) continue;
                    if(id==4 || id==Devices.Wireless) previewIndex=index;
                    demo=new Demo{Config=config.Copy(),Point=point,Target=t,End=time.ElapsedMilliseconds+5000};
                    Reset();
                    return true;
                }
            }
            return false;
        }
        private Popup popup;
        private readonly WirelessLayout wireless;

        public Hover(Func<Settings> state,Collector sensors,Func<int> host,Func<bool> day,Action redraw=null,
                     WirelessLayout wireless=null)
        {
            this.wireless=wireless;
            this.redraw=redraw;
            snapshot=state; this.sensors=sensors; this.host=host; this.day=day;
            thread=new Thread(Run){Name="CorePair hover",IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        private void Run()
        {
            try
            {
                using(popup=new Popup())
                using(var batteries=new BatteryChannel(sensors))
                using(var clock=new System.Windows.Forms.Timer{Interval=30})
                {
                    clock.Tick+=delegate{
                        if(stop){Application.ExitThread();return;}
                        try {batteries.Sync(host(),time.ElapsedMilliseconds);Tick();}
                        catch(Exception ex)
                        {
                            Hide();
                            blocked=time.ElapsedMilliseconds+2500;
                            Console.Error.WriteLine("Hover: "+ex.GetType().Name);
                        }
                    };
                    clock.Start();
                    Application.Run();
                }
            }
            catch(Exception ex) {Console.Error.WriteLine("Hover window: "+ex.GetType().Name);}
        }
        private void Hide()
        {
            Highlight(null);
            dwell.Reset();
            if(popup.Visible) popup.Hide();
        }
        public void Reset() {Interlocked.Exchange(ref refresh,1);}
        private Point missedPoint;
        private long retryMiss;
        private void Tick()
        {
            long ms=time.ElapsedMilliseconds;
            Point point;
            int pid=host();
            if(Interlocked.Exchange(ref refresh,0)!=0) {Hide();blocked=retryMiss=0;}
            if(ms<blocked || pid<=0 || !CursorPoint(out point))
            {Hide();return;}
            var example=demo;
            bool preview=example!=null && example.End>ms;
            if(preview) point=example.Point;
            else if(example!=null) {demo=null;Hide();}
            // Avoid repeated window traversal for a stationary cursor away
            // from the panel. A moving cursor always gets an immediate hit test.
            if(!preview && point==missedPoint && ms<retryMiss && !popup.Visible) return;
            var t=Hit(point,pid);
            if(preview && (t==null || t.Id!=example.Target.Id || t.Handle!=example.Target.Handle))
                {demo=null;Hide();return;}
            if(t==null)
            {
                missedPoint=point;
                retryMiss=ms+240;
                Highlight(null);
                if(!dwell.Step(null,ms,0)) Hide();
                return;
            }
            retryMiss=0;
            // Only check the current mouse buttons over our strip. The inactive
            // WinForms queue may never receive the release after a click elsewhere.
            if(!preview && (GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0)) {Hide();return;}
            var cfg=snapshot();
            if(!cfg.Values || cfg.ForWidget(Devices.Keys[t.Id])==Metrics.None) { Hide();return; }
            if(preview) cfg=example.Config;
            var data=sensors.Read();
            if(t.Id==4)
            {
                var selected=cfg.PanelVolumes(data.Volumes);
                if(selected.Length==0) {Hide();return;}
                SelectVolume(t,selected,point.X);
            }
            if(t.Id==Devices.Wireless)
            {
                if(wireless!=null) t.Bounds=wireless.Content(t.Bounds,t.Scale);
                SelectDevice(t,cfg.PanelDevices(data.Batteries),point.X);
                if(t.Device==null) {Hide();return;}
            }
            int delay=preview?0:t.Device!=null?cfg.DeviceDelay(t.Device):cfg.CardDelay(t.Id,t.Volume);
            if(!preview && delay==0) {Hide();return;}
            // No delay for the taskbar plate. The editor preview is never a hover.
            Highlight(preview?null:t.Key);
            if(!dwell.Step(t,ms,delay)) {if(popup.Visible) popup.Hide();return;}
            if(popup.Visible && painted==t.Key && placed==t.Bounds && stamp==data.Started && diskStamp==data.DiskStamp && ms-rendered<1500) return;
            painted=t.Key;placed=t.Bounds;
            popup.Present(Dashboard.Paint(cfg,t.Id,data,sensors.History(),t.Volume,day(),t.Scale,DateTime.UtcNow,t.Device),t);
            rendered=ms;stamp=data.Started;diskStamp=data.DiskStamp;
        }
        public void Dispose() {stop=true;thread.Join(500);}
    }
}
