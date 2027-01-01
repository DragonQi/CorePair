using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace CorePair
{
    // Optional integration check on BatteryHub v3.1, with CorePair as its only external
    // renderer. No window capture. Read just the selected drawing buffer, read-only.
    // Dimensions live on stdout, not in the map: identify them by matching the fixed
    // icon pixels at common taskbar heights and DPI settings. Never export other frames.
    internal static class HostFrame
    {
        // The labels and changing measurements need not be known. Identify each
        // write by the position and colour of an opaque pixel in its fixed icon.
        private sealed class Slot
        {
            internal string Key;
            internal Bitmap Icon;
            internal int Offset, Colour, Count;
            internal int[] Pixels, Copy;

            internal int Margin(bool left)
            {
                for (int x=0; x<Icon.Width; ++x)
                for (int y=0; y<Icon.Height; ++y)
                    if ((uint)Pixels[y*Icon.Width+(left ? x : Icon.Width-1-x)] >> 24 >= 16) return x;
                throw new Exception("No ink in " + Key);
            }
        }

        private static int CheckSplit(Settings cfg, MemoryMappedViewAccessor view, int height, float scale, bool light,int pid)
        {
            var slots = new System.Collections.Generic.List<Slot>();
            var volumes=Storage.Read(new Volume[0]);
            var devices=PanelBatteries.Read(cfg,pid);
            foreach (string key in cfg.Order)
            {
                var image = Renderer.Draw(cfg, new Sample{Volumes=volumes,Batteries=devices}, height, scale, light, 0, key);
                if (image == null) continue;
                int length = image.Width * height;
                var slot = new Slot { Key=key, Icon=image, Pixels=new int[length], Copy=new int[length], Offset=-1 };
                for (int x=0; x < Math.Min(image.Width,(int)(36 * scale)) && slot.Offset < 0; ++x)
                for (int y=0; y < height; ++y)
                {
                    Color c = image.GetPixel(x,y);
                    if (c.A != 255) continue;
                    slot.Offset = y*image.Width+x;
                    slot.Colour = c.ToArgb();
                    break;
                }
                if (slot.Offset < 0) throw new Exception("Select symbols and a colour palette.");
                Console.WriteLine("{0}: {1}px",key,image.Width);
                slots.Add(slot);
            }
            if (slots.Count == 0) return 1;
            var timer = Stopwatch.StartNew();
            Slot previous = null;
            while (timer.ElapsedMilliseconds < 5 * cfg.Get(0,"Interval") + 2000)
            {
                foreach (var slot in slots)
                {
                    if (previous == slot || view.ReadInt32(slot.Offset * 4) != slot.Colour) continue;
                    int len = slot.Pixels.Length;
                    view.ReadArray(0,slot.Copy,0,len);
                    if (slot.Copy[slot.Offset] != slot.Colour) continue;
                    var check = new int[len];
                    view.ReadArray(0,check,0,len);
                    if (!slot.Copy.SequenceEqual(check) || !Matches(slot.Icon,check,scale)) continue;
                    slot.Pixels = check;
                    ++slot.Count;
                    previous=slot;
                }
                if (slots.All(t=>t.Count >= (slots.Count==1 ? 1 : 2))) break;
                Thread.SpinWait(1000);
            }
            Console.WriteLine("Matches in {0} ms: {1}",timer.ElapsedMilliseconds,string.Join(", ",slots.Select(t=>t.Key+"="+t.Count)));
            if (slots.Any(t=>t.Count==0)) return 1;
            int width = slots.Sum(t=>t.Icon.Width), offset=0;
            int[] joined = new int[width*height];
            var version=typeof(Program).Assembly.GetName().Version;
            string suffix="-"+version.Major+version.Minor+version.Build+"-"+string.Join("-",slots.Select(t=>t.Key))+"-"+string.Join("",cfg.PanelVolumes(volumes).Select(v=>v.Letter.Substring(0,1)))+".png";
            previous=null;
            foreach (var slot in slots)
            {
                if (previous!=null) Console.WriteLine("Adjacent ink gap {0}/{1}: {2} px", previous.Key,slot.Key,
                    previous.Margin(false)+slot.Margin(true));
                for (int y=0; y<height; ++y)
                    Array.Copy(slot.Pixels,y*slot.Icon.Width,joined,y*width+offset,slot.Icon.Width);
                offset+=slot.Icon.Width;
                previous=slot;
            }
            Save(joined,width,height,light,"batteryhub-frames"+suffix);
            foreach (var slot in slots) slot.Icon.Dispose();
            return 0;
        }

        [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);

        // Watch only the known CorePair buffer. Read when the cursor actually
        // changes cells. Confirm both the icon and the alpha in every cell.
        private static int Watch(Settings cfg,MemoryMappedViewAccessor view,int pid,int height,float scale,bool light,int seconds)
        {
            var data=new Sample{Volumes=Storage.Read(new Volume[0]),Batteries=PanelBatteries.Read(cfg,pid)};
            var devices=cfg.PanelDevices(data.Batteries);
            var volumes=cfg.PanelVolumes(data.Volumes);
            string hot=null;
            var duration=Stopwatch.StartNew();
            int found=0;
            while(duration.Elapsed.TotalSeconds<seconds)
            {
                Thread.Sleep(12);
                Point pos;
                if(!GetPhysicalCursorPos(out pos)) continue;
                var hit=Hover.Hit(pos,pid);
                if(hit!=null) Hover.SelectVolume(hit,volumes,pos.X);
                if(hit!=null) Hover.SelectDevice(hit,devices,pos.X);
                string now=hit==null?null:hit.Key;
                if(now==hot) continue;
                string target=now??hot;
                hot=now;
                var started=Stopwatch.StartNew();
                string key=target.Split(' ')[0];
                int id=Devices.Index(key);
                if(id<0) continue;
                Rectangle area;
                using(var expected=Renderer.Draw(cfg,data,height,scale,light,0,key,out area,hot))
                {
                    if(expected==null) continue;
                    int width=expected.Width,count=id==4?Math.Max(1,volumes.Length):id==Devices.Wireless?Math.Max(1,devices.Length):1;
                    int[] copy=new int[width*height], again=new int[width*height];
                    int x=Math.Max(0,area.Left-2);
                    var required=Enumerable.Range(0,count).Select(i=>height/2*width+i*width/count+x).ToArray();
                    var alpha=required.Select(o=>expected.GetPixel(o%width,o/width).A).ToArray();
                    if(hot!=null && alpha.Count(a=>a==(light?14:21))!=1) continue;
                    bool matched=false;
                    while(started.ElapsedMilliseconds<440)
                    {
                        bool ready=true;
                        for(int i=0;i<required.Length;i++)
                            if(view.ReadByte(required[i]*4+3)!=alpha[i]) {ready=false;break;}
                        if(ready)
                        {
                            view.ReadArray(0,copy,0,copy.Length);
                            view.ReadArray(0,again,0,again.Length);
                            if(copy.SequenceEqual(again) && Matches(expected,copy,scale) &&
                                required.Select((p,i)=>(uint)copy[p]>>24==alpha[i]).All(v=>v))
                            {
                                Console.WriteLine("{0} ms: {1} {2} in {3}ms, cell alpha {4}",duration.ElapsedMilliseconds,
                                    hot==null?"off":"lit",target,started.ElapsedMilliseconds,string.Join(",",alpha));
                                if(hot!=null)
                                {
                                    found++;
                                    string safe=target.Replace(":","").Replace(" ","-");
                                    Save(copy,width,height,light,"batteryhub-lit-"+safe+".png");
                                }
                                matched=true;
                                break;
                            }
                        }
                        if(started.ElapsedMilliseconds<75) Thread.SpinWait(2000);
                        else Thread.Sleep(2);
                    }
                    if(!matched) Console.WriteLine("No confirmed buffer sample on transition: "+target);
                }
            }
            return found>0?0:1;
        }

        private static bool Matches(Bitmap sample, int[] pixels, float scale)
        {
            int solid = 0;
            int limit = Math.Min(sample.Width,(int)((sample.Width>200*scale?36:20) * scale));
            for (int y = 0; y < sample.Height; ++y)
            for (int x = 0; x < limit; ++x)
            {
                var c = sample.GetPixel(x, y);
                int p = pixels[y * sample.Width + x];
                if (c.A != (uint)p >> 24) return false;
                if (c.A == 255)
                {
                    if (c.ToArgb() != p) return false;
                    solid++;
                }
            }
            return solid > 12;
        }

        private static void Save(int[] pixels, int w, int h, bool light, string name)
        {
            using (var raw = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var sheet = new Bitmap(w, h))
            using (var g = Graphics.FromImage(sheet))
            {
                var bits = raw.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, raw.PixelFormat);
                Marshal.Copy(pixels, 0, bits.Scan0, w * h);
                raw.UnlockBits(bits);
                g.Clear(light ? Color.FromArgb(241, 244, 248) : Color.FromArgb(24, 32, 44));
                g.DrawImageUnscaled(raw, 0, 0);
                sheet.Save(name, ImageFormat.Png);
                Console.WriteLine("{0}x{1} -> {2}", w, h, name);
            }
        }

        private static int Main(string[] args)
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                           @"BatteryHub\Addons\corepair");
                string ini = Path.Combine(path, "settings.ini");
                if (!File.Exists(ini)) throw new Exception("CorePair is not active.");
                string copy = Path.GetFullPath(@"build\host-check");
                Directory.CreateDirectory(copy);
                File.Copy(ini, Path.Combine(copy, "settings.ini"), true);
                File.Copy(Path.Combine(path, "addon.json"), Path.Combine(copy, "addon.json"), true);
                var cfg = new Settings(copy);
                int pid = Process.GetProcessesByName("batteryhub-taskbar").Single(p => p.MainWindowHandle == IntPtr.Zero).Id;
                using(var host=Process.GetProcessById(pid))
                    Console.WriteLine("Taskbar {0}, version {1} PID {2} main={3} slots={4}",host.ProcessName,
                        host.MainModule.FileVersionInfo.ProductVersion,pid,TaskbarOrder.MainWindow(pid),string.Join(",",TaskbarOrder.Visible(pid)));
                int[] pixels = new int[1048576];
                int index = args.Length == 0 ? 0 : int.Parse(args[0]);
                using (var map = MemoryMappedFile.OpenExisting(@"Local\BatteryHub.draw." + pid + "." + index, MemoryMappedFileRights.Read))
                using (var view = map.CreateViewAccessor(0, 4 << 20, MemoryMappedFileAccess.Read))
                {
                    if (args.Length == 5) return Watch(cfg,view,pid,int.Parse(args[1]),int.Parse(args[2])/100f,args[3]=="1",int.Parse(args[4]));
                    if (args.Length == 4) return CheckSplit(cfg, view, int.Parse(args[1]), int.Parse(args[2]) / 100f, args[3] == "1",pid);
                    view.ReadArray(0, pixels, 0, pixels.Length);
                }
                var data=new Sample{Batteries=PanelBatteries.Read(cfg,pid)};
                foreach (float scale in new[] { 1.5f, 1f, 1.25f, 1.75f, 2f, 2.25f, 2.5f, 3f })
                foreach (bool light in new[] { true, false })
                foreach (int h in new[] { 48, 40, 32, 44, 36, 56, 64 }.Select(n => (int)(n * scale))
                    .Concat(Enumerable.Range((int)(24 * scale), (int)(40 * scale))))
                foreach (string key in cfg.Order)
                using (var sample = Renderer.Draw(cfg, data, h, scale, light, 0, key))
                {
                    if (sample == null || !Matches(sample, pixels, scale)) continue;
                    string name = "batteryhub-22-" + key + ".png";
                    Save(pixels, sample.Width, h, light, name);
                    return 0;
                }
                throw new Exception("No matching CorePair frame. Check visibility, default symbols, scale and mapping index.");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }
}
