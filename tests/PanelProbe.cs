using System;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;

namespace CorePair
{
    // Never sends input. Match real, visible BatteryHub rectangles to their
    // hover targets, or observe visibility changes of CorePair's own windows.
    internal static class PanelProbe
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder name,int n);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern bool GetPhysicalCursorPos(out Point point);
        private static string OnPanel(int pid,Volume[] volumes,BatteryDevice[] devices)
        {
            Point p;
            if(!GetPhysicalCursorPos(out p) && !GetCursorPos(out p)) return "";
            var t=Hover.Hit(p,pid);
            if(t==null) return "";
            Hover.SelectVolume(t,volumes,p.X);
            Hover.SelectDevice(t,devices,p.X);
            return " over="+t.Key;
        }
        private static string Current()
        {
            var processes=Process.GetProcessesByName("CorePair").Select(p=>p.Id).ToArray();
            IntPtr h=IntPtr.Zero;
            while((h=FindWindowEx(IntPtr.Zero,h,null,null))!=IntPtr.Zero)
            {
                int owner; Rect r;
                if(GetWindowThreadProcessId(h,out owner)==0 || !processes.Contains(owner) || !IsWindowVisible(h) ||
                    !GetWindowRect(h,out r)) continue;
                var text=new StringBuilder(60);
                GetWindowText(h,text,text.Capacity);
                if(text.ToString().StartsWith("CorePair · "))
                    return text+" "+r.Left+","+r.Top+" "+(r.Right-r.Left)+"x"+(r.Bottom-r.Top)+" pid="+owner;
            }
            return "-";
        }
        public static int Main(string[] args)
        {
            int pid;
            GetWindowThreadProcessId(FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Main",null),out pid);
            if(args.Length>0)
            {
                bool watch=args.Length>1 && args[1]=="watch";
                Volume[] active=null;
                BatteryDevice[] radios=null;
                if(watch)
                {
                    var path=Path.GetFullPath(@"build\hover-watch");
                    Directory.CreateDirectory(path);
                    File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"BatteryHub\Addons\corepair\settings.ini"),Path.Combine(path,"settings.ini"),true);
                    var state=new Settings(path);
                    active=state.PanelVolumes(Storage.Read(new Volume[0]));
                    radios=state.PanelDevices(PanelBatteries.Read(state,pid));
                }
                var timer=Stopwatch.StartNew();
                string last="";
                while(timer.Elapsed.TotalSeconds<int.Parse(args[0]))
                {
                    string value=Current()+(watch?OnPanel(pid,active,radios):"");
                    if(value!=last) Console.WriteLine(timer.ElapsedMilliseconds+" ms "+value);
                    last=value;
                    Thread.Sleep(125);
                }
                return 0;
            }
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"BatteryHub\Addons\corepair\settings.ini");
            string copy=Path.GetFullPath(@"build\probe-check");
            Directory.CreateDirectory(copy);
            File.Copy(installed,Path.Combine(copy,"settings.ini"),true);
            var cfg=new Settings(copy);
            var volumes=cfg.PanelVolumes(Storage.Read(new Volume[0]));
            var devices=cfg.PanelDevices(PanelBatteries.Read(cfg,pid));
            int snap;
            bool right;
            var row=TaskbarOrder.Inspect(pid,out snap);
            float scale=TaskbarOrder.Scale();
            if(devices.Length>0 && cfg.DeviceRow(row,scale,out right))
            {
                var strip=row.Single(s=>s.Key=="wireless");
                int gap=WirelessLayout.Hole(row,right,strip.Width,devices.Length,cfg.HiddenDevices,0,(int)Math.Ceiling(2*scale));
                Console.WriteLine("Wireless: {0} px, {1} visible, recognised gap {2} px, snap {3} px.",
                    strip.Width,devices.Length,gap,snap);
            }
            int total=0;
            foreach(string k in TaskbarOrder.Visible(pid))
            {
                IntPtr h=FindWindowEx(bar,IntPtr.Zero,"BatteryHub.Taskbar.Strip","bh:corepair:"+k);
                if(h==IntPtr.Zero) h=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Strip","bh:corepair:"+k);
                Rect r;
                if(!GetWindowRect(h,out r)) return 3;
                int count=k=="disks"?volumes.Length:k=="wireless"?devices.Length:1;
                for(int n=0;n<count;n++)
                {
                    int hit=0;
                    for(int i=1;i<=9;i++)
                    {
                        var point=new Point(r.Left+(10*n+i)*(r.Right-r.Left)/(10*count),(r.Top+r.Bottom)/2);
                        var t=Hover.Hit(point,pid);
                        if(t==null || t.Handle!=h || t.Id!=Devices.Index(k)) continue;
                        Hover.SelectVolume(t,volumes,point.X);
                        Hover.SelectDevice(t,devices,point.X);
                        if(k=="disks" && t.Volume!=volumes[n]) return 2;
                        if(k=="wireless" && t.Device!=devices[n]) return 2;
                        hit++;total++;
                    }
                    if(hit!=9) return 4;
                    Console.WriteLine(k+(k=="disks"?" "+volumes[n].Letter:k=="wireless"?" #"+(n+1):"")+" "+hit+"/9");
                }
            }
            Console.WriteLine(total+" hit samples");
            return total==0?1:0;
        }
    }
}
