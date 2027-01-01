using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CorePair
{
    internal static partial class Tests
    {
        private static readonly string Dist = Path.GetFullPath(@"dist\CorePair");
        private static readonly string Run = Path.GetFullPath(@"build\fixture-" + Guid.NewGuid().ToString("N"));
        private static readonly string Ini = Path.Combine(Run, "settings.ini");
        private static readonly string MapName = @"Local\BatteryHub.draw." + Process.GetCurrentProcess().Id + ".0";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly Sample Example = new Sample { CpuLoad = 28, CpuTemp = 64, GpuLoad = 16, GpuTemp = 41, RamLoad = 42, RamTenths = 134, Down=12945000, Up=724992 };
        private static int checks;

        private static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("FAIL: " + what);
            checks++;
        }

        private static void Package()
        {
            Directory.CreateDirectory(Run);
            foreach (string file in new[] { "addon.json", "CorePair.exe" })
                File.Copy(Path.Combine(Dist, file), Path.Combine(Run, file));
            string json = File.ReadAllText(Path.Combine(Run, "addon.json"));
            dynamic m = Json.DeserializeObject(json);
            Check(m["name"] == "CorePair" && m["kind"] == "draw", "name/kind");
            Check(m["run"].Length == 1 && m["run"][0] == "CorePair.exe" &&
                  m["files"].Length == 1 && m["files"][0] == m["run"][0], "run/files");
            foreach (string k in "show settings shortcuts scroll position lock click hover network".Split(' '))
                Check(m["offers"][k] is bool && m["offers"][k] == (" show settings position lock click ".Contains(" " + k + " ")), k);
            Check(m["widgets"].Length == 6 && m["settings"].Length==1, "six widgets, single entry");
            for (int i = 0; i < 6; i++)
                Check(m["widgets"][i]["key"] == Devices.Keys[i] && m["widgets"][i]["setting"] == Devices.Switches[i] &&
                    !m["widgets"][i].ContainsKey("card"), "stable key");
            var control=m["settings"][0];
            Check(control["key"]=="OpenEditor" && control["kind"]=="cycle" && control["default"]==0 &&
                  control["names"].Length==7 && control["values"].Length==7,"appearance dropdown");
            for(int i=0;i<7;i++)
                Check(control["values"][i]==i && (i==0 || control["names"][i].StartsWith(Devices.Titles[i-1])),"navigate by id");
            byte[] binary = File.ReadAllBytes(Path.Combine(Run, "CorePair.exe"));
            int pe = BitConverter.ToInt32(binary, 60);
            Check(BitConverter.ToUInt16(binary, pe + 4) == 0x8664 && BitConverter.ToUInt16(binary, pe + 24 + 68) == 2,
                  "x64 GUI subsystem");
            Console.WriteLine("Package: 6 independent groups, editor, 9 offers, no console.");
        }

        private static void Freshness()
        {
            var block = new byte[16];
            long stamp;
            Action<uint, int, long, int?> test = (magic, temp, time, expect) => {
                BitConverter.GetBytes(magic).CopyTo(block, 0);
                BitConverter.GetBytes(temp).CopyTo(block, 4);
                BitConverter.GetBytes(time).CopyTo(block, 8);
                Check(PawnIoChannel.Decode(block, 1000, out stamp) == expect, "helper block");
            };
            const uint ok = 0x54434842;
            test(ok, 1, 1000, 1); test(ok, 125, 970, 125); test(0, 64, 1000, null);
            test(ok, 126, 1000, null); test(ok, 0, 1000, null); test(ok, 64, 969, null);
            test(ok, 64, 1001, null); test(ok, 64, long.MinValue, null); test(ok, 64, long.MaxValue, null);
            Check(PawnIoChannel.Decode(new byte[15], 1000, out stamp) == null, "truncated");
            Sample s = Example;
            s.Started = DateTime.UtcNow;
            s.CpuStamp = new DateTimeOffset(s.Started).ToUnixTimeSeconds() - 30;
            Check(s.Current(s.Started, 1000).CpuTemp == 64, "30s inclusive");
            Check(!s.Current(s.Started.AddSeconds(1), 1000).CpuTemp.HasValue, "expires between polls");
            Check(!s.Current(s.Started.AddSeconds(4), 1000).GpuTemp.HasValue, "stalled collector");
            Check(!s.Current(s.Started.AddSeconds(-1), 1000).CpuLoad.HasValue, "clock moved back");
            Console.WriteLine("Freshness: magic, range, timestamp, stalled samples OK.");
        }

        private static dynamic Talk(Process child, string command)
        {
            if (command != null) child.StandardInput.WriteLine(command);
            var read = child.StandardOutput.ReadLineAsync();
            if (!read.Wait(4000)) throw new TimeoutException("No JSON after " + command);
            if (read.Result == null) throw new Exception("Early EOF " + child.StandardError.ReadToEnd());
            return Json.DeserializeObject(read.Result);
        }

        private static Bitmap Frame(Process child, MemoryMappedFile map, int view, int height, string scale, int light,
                                    string key)
        {
            dynamic reply = Talk(child, "draw " + key + " " + view + " " + height + " " + scale + " " + light + " 0 " + MapName + "  Widget name");
            Check(reply["drawn"] == key && !reply["backed"] && reply["areas"].Length >= 1 && (key=="disks" || key=="wireless" || reply["areas"].Length==1) && reply["areas"][0][2]>0, "drawn response");
            int w = reply["w"], h = reply["h"];
            Check(w > 0 && h > 0 && w * h <= 1048576 && (view != 0 || h == height), "dimensions");
            byte[] data = new byte[w * h * 4];
            using (var region = map.CreateViewAccessor(0, data.Length, MemoryMappedFileAccess.Read))
                region.ReadArray(0, data, 0, data.Length);
            int solid = 0, soft = 0;
            for (int i = 0; i < data.Length; i += 4)
            {
                int a = data[i + 3];
                if (data[i] > a || data[i+1] > a || data[i+2] > a) throw new Exception("Not premultiplied BGRA");
                if (a == 255) solid++;
                else if (a > 0) soft++;
            }
            Check(solid > 0 && soft > 0 && data[3] == 0, "pixels");
            Bitmap bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, bitmap.PixelFormat);
            Marshal.Copy(data, 0, bits.Scan0, data.Length);
            bitmap.UnlockBits(bits);
            return bitmap;
        }

        private static void Session(Action<Process, MemoryMappedFile> inspect, int count=5)
        {
            var startup = new ProcessStartInfo(Path.Combine(Run, "CorePair.exe")) {
                UseShellExecute = false, WorkingDirectory = Run, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false)
            };
            using (var map = MemoryMappedFile.CreateNew(MapName, 4 << 20))
            using (var child = Process.Start(startup))
            {
                try
                {
                    dynamic first = Talk(child, null);
                    Check(first["widgets"].Length==count && first["menu"][0]["command"]=="configure","startup");
                    child.StandardInput.WriteLine("lang ru");
                    inspect(child, map);
                }
                finally
                {
                    child.StandardInput.Close();
                    if (!child.WaitForExit(3000)) { child.Kill(); throw new Exception("Did not exit on EOF"); }
                }
                string error = child.StandardError.ReadToEnd();
                Check(child.ExitCode == 0 && error == "", "exit " + child.ExitCode + " " + error);
            }
        }

        private static void Protocol(bool live)
        {
            Write("Grouping=1\nShowPair=0\nShowCpu=1\nShowGpu=1\nShowRam=1\nRows=2\n"+
                  (live?"":"CpuTemp=0\nGpuTemp=0\n"));
            Session((child,map)=>{
                child.StandardInput.WriteLine("set place.Sensors/corepair:cpu.WidgetLeft 13");
                Talk(child,"set floats a b=42");
                Check(!Talk(child,"draw corepair 0 48 1 1 0 "+MapName+"  ").ContainsKey("w"), "retired key");
                Check(!Talk(child,"draw cpu 2 0 1 1 0 "+MapName+"  ").ContainsKey("w"), "unsupported");
                Check(!Talk(child,"draw cpu 0 50 NaN 0 0 "+MapName+"  ").ContainsKey("w"), "scale");
                Check(!Talk(child,"draw cpu 0 99999 1 0 0 "+MapName+"  ").ContainsKey("w"), "height");
                Check(!Talk(child,@"draw cpu 0 48 1 0 0 Global\BatteryHubCpuTemp  ").ContainsKey("w"), "invalid target");
                Talk(child,"values 0");
                using(var blank=Frame(child,map,0,72,"1.5",1,"ram"))
                {
                    Talk(child,"values 1");
                    using(var values=Frame(child,map,0,72,"1.5",1,"ram"))
                        Check(blank.Width<values.Width,"values");
                }
                for(int i=0;i<5;i++)
                {
                    Check(Talk(child,"set "+Devices.Switches[i]+" 0")["widgets"].Length==4-i,"independent hide");
                    Check(!Talk(child,"draw "+Devices.Keys[i]+" 0 48 1 1 0 "+MapName+"  ").ContainsKey("w"),"no hidden frame");
                }
            });
            var edit=new Settings(Run);
            var draft=edit.Copy();
            draft.Edit(1,"Rows",1);
            draft.Edit(2,"Marks",2);
            draft.Edit(2,"Label",1);
            draft.EditFont(1,"Consolas");
            edit.Apply(edit.Copy(),draft);
            Session((child,map)=>{
                for(int i=0;i<6;i++)
                    Check(Talk(child,"set "+Devices.Switches[i]+" 1")["widgets"].Length==i+1,"independent show");
                var settings=new Settings(Run);
                Check(settings.Raw("floats")=="a b=42" && settings.Raw("place.Sensors/corepair:cpu.WidgetLeft")=="13","host keys");
                foreach(var key in Devices.Keys)
                foreach(int view in new[]{0,1})
                using(var actual=Frame(child,map,view,72,"1.5",1,key))
                using(var expected=Renderer.Draw(settings,Example,72,1.5f,true,view,key))
                    Check(key=="disks" || key=="wireless"?actual.Width>40:expected.Size==actual.Size,"independent layout after restart");
            },0);
            Session((child,map)=>{
                Check(new Settings(Run).FontName(1)=="Consolas","font persists");
                if(live) Thread.Sleep(2100);
                foreach(var key in Devices.Keys)
                using(var image=Frame(child,map,0,72,"1.5",1,key))
                    Check(image.Width>40,"live data frame");
            },6);
            Console.WriteLine("Protocol: EXE, BGRA, active area, card, switches, EOF and restart OK.");
        }

        private static void Live()
        {
            Console.WriteLine("Installed Task Scheduler action matches helper-4: " + PawnIoChannel.TryStartInstalledHelper(true));
            using (var pawn = new PawnIoChannel())
            using (var cpu = new CpuLoad())
            using(var gpu=new GpuMonitor())
            using(var windows=new GpuMonitor(false))
            {
                pawn.SetWanted(true);
                int cpuReadings=0;
                for(int i=0;i<5;i++)
                {
                    long stamp;
                    int? temperature=pawn.Read(out stamp),load=cpu.Read();
                    var normal=new Sample();
                    var fallback=new Sample();
                    gpu.Read("",Metrics.Gpu,ref normal);
                    windows.Read("",Metrics.Gpu,ref fallback);
                    if(load.HasValue) cpuReadings++;
                    Check(normal.GpuLoad==null || normal.GpuLoad>=0 && normal.GpuLoad<=100,"live GPU range");
                    Check(fallback.GpuLoad==null || fallback.GpuLoad>=0 && fallback.GpuLoad<=100,"Windows GPU range");
                    Console.WriteLine("CPU {0}% {1} C, adapters {2}, GPU {3}% {4} C {5} W, WDDM {6}% {7} C {8}/{9} MiB",
                        load,temperature,normal.Adapters.Length,normal.GpuLoad,normal.GpuTemp,normal.Watts,
                        fallback.GpuLoad,fallback.GpuTemp,fallback.VramUsed>>20,fallback.VramTotal>>20);
                    if(i<4) Thread.Sleep(1050);
                }
                pawn.SetWanted(false);
                Check(!pawn.Requested && cpuReadings>=2,"CPU fallback independent of temperature");
            }
            Sample s=new Sample();
            PhysicalMemory.Read(ref s);
            Check(s.RamLoad.HasValue && s.RamTenths.HasValue,"physical RAM");
            Console.WriteLine("Physical memory {0}% / {1} GiB",s.RamLoad,s.RamTenths/10.0);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                if(args.Length==2 && args[0]=="battery-sender") return BatteryChannel.FixtureSend(args[1]);
                bool live=args.Contains("live");
                Package();
                if(args.Contains("saved-batteries")) {SavedBatteries(); return 0;}
                if(args.Contains("wireless")) {WirelessTests(); Console.WriteLine("Passed "+checks+" checks.");return 0;}
                if(args.Contains("gallery")) {LiveCards(); return 0;}
                Freshness();
                HardwareTests();
                WirelessTests();
                DashboardTests();
                SelectionTests();
                NetworkTests();
                PlacementTests();
                Migration();
                Geometry();
                EditorTests();
                VisibilityTests();
                Protocol(live);
                if(live) { Live(); LiveNetwork(); LiveCards(); }
                Console.WriteLine("Passed " + checks + " checks.");
                return 0;
            }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
