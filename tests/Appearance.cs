using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace CorePair
{
    internal static partial class Tests
    {
        private const string Legacy="CpuTemp=1\nFont=Bahnschrift\nGap=2\nGrouping=1\nIconSize=16\nInterval=1500\n"+
            "Marks=0\nPalette=0\nRamColor=5\nRamGap=99\nRamMarks=0\nRowGap=0\nRows=2\nShowCpu=1\nShowGpu=1\n"+
            "ShowPair=0\nShowRam=1\nSize=14\nWeight=400\nWidgetGap=4\n";
        private static void Write(string ini) {File.WriteAllText(Ini,ini,new UTF8Encoding(false));}
        private static Rectangle Changes(Bitmap first, Bitmap second)
        {
            if (first.Size != second.Size) throw new Exception("Variable width between samples");
            int l = first.Width, t = first.Height, r = -1, b = -1;
            for (int y = 0; y < first.Height; ++y)
            for (int x = 0; x < first.Width; ++x)
            {
                if (first.GetPixel(x, y) == second.GetPixel(x, y)) continue;
                l = Math.Min(l, x); t = Math.Min(t, y);
                r = Math.Max(r, x); b = Math.Max(b, y);
            }
            return r < 0 ? Rectangle.Empty : Rectangle.FromLTRB(l, t, r+1, b+1);
        }

        private static int InkGap(Bitmap a, Bitmap b)
        {
            Func<Bitmap, bool, int> margin = (image, left) => {
                for (int x = 0; x < image.Width; ++x)
                for (int y = 0; y < image.Height; ++y)
                    if (image.GetPixel(left ? x : image.Width - 1 - x, y).A >= 16) return x;
                throw new Exception("No visible content");
            };
            return margin(a, false) + margin(b, true);
        }

        private static void Migration()
        {
            var fresh=new Settings(Run);
            Check(fresh.Visible==(Metrics.All & ~Metrics.Wireless),"initial visibility");
            Write(Legacy+"place.Sensors/corepair:gpu.WidgetLeft=90\nLock=1\nfloats=corepair:ram=2,3,locked\n");
            var cfg=new Settings(Run);
            Check(cfg.Visible==(Metrics.All & ~Metrics.Wireless) && cfg.Raw("Grouping")=="" && cfg.Raw("ShowPair")=="","remove pair");
            Check(cfg.Get(0,"Interval")==1500 && cfg.Get(2,"WidgetGap")==4 && cfg.Get(2,"Color")==5,"memory override");
            for(int i=0;i<4;i++)
                Check(cfg.FontName(i)=="Bahnschrift" && cfg.Get(i,"Weight")==400 && cfg.Get(i,"Gap")==2 &&
                    cfg.Get(i,"Size")==14 && cfg.Get(i,"IconSize")==16 && cfg.Get(i,"Rows")==2,"migration");
            var before=File.ReadAllText(Ini);
            cfg=new Settings(Run);
            Check(File.ReadAllText(Ini)==before && cfg["Lock"]==1 && cfg.Raw("floats")=="corepair:ram=2,3,locked" &&
                cfg.Raw("place.Sensors/corepair:gpu.WidgetLeft")=="90","idempotent and position preserved");
            Write("ShowPair=1\nShowCpu=0\nShowGpu=0\nCpuTemp=0\nRamFormat=2\nShowRam=1\nRamMarks=4\n"+
                  "floats=corepair:corepair=10,20,locked;corepair:ram=40,50\nplace.Sensors/corepair:corepair.WidgetLeft=41\n");
            cfg=new Settings(Run);
            Check(cfg.Visible==(Metrics.CpuLoad|Metrics.Gpu|Metrics.RamUsed|Metrics.Net|Metrics.Disks) && cfg.Get(2,"Label")==1 &&
                  cfg.Get(2,"Marks")==2 && cfg["place.Sensors/corepair:cpu.WidgetLeft"]==41 &&
                  cfg.Raw("floats")=="corepair:cpu=10,20,locked;corepair:ram=40,50","combined migration");
            Write("Grouping=1\nShowCpu=0\nShowGpu=1\nShowRam=0\nShowPair=0\n"+
                  "floats=corepair:corepair=10,20;corepair:gpu=20,50\nplace.Sensors/corepair:corepair.WidgetLeft=1\n");
            cfg=new Settings(Run);
            Check(cfg.Visible==(Metrics.Gpu|Metrics.Net|Metrics.Disks) && !File.ReadAllText(Ini).Contains("corepair:corepair"),"no phantom widget");
            Write(Legacy+"EditWidgets=1\n");
            cfg=new Settings(Run);
            Check(cfg.Raw("EditWidgets")=="","no automatic window");
            Console.WriteLine("Migration and existing positions OK.");
        }

        private static void Geometry()
        {
            var sample=Example;
            PhysicalMemory.Decode(ref sample,32UL<<30,20UL<<30);
            Check(sample.RamLoad==38 && sample.RamTenths==120,"memory");
            PhysicalMemory.Decode(ref sample,1,2);
            Check(sample.RamLoad==null && sample.RamTenths==null,"invalid memory");
            PhysicalMemory.Decode(ref sample,0,0);
            Check(sample.RamLoad==null && sample.RamTenths==null,"missing memory");
            Check(Example.Current(DateTime.UtcNow,1000).RamLoad==null,"stale memory");
            var cfg=new Settings(Run).Copy();
            foreach(int i in Enumerable.Range(0,4))
            {
                string key=Devices.Keys[i];
                foreach(float dpi in new[]{1f,1.25f,1.5f,1.75f,2f,3f})
                foreach(int view in new[]{0,1})
                foreach(int marks in new[]{0,1,2})
                foreach(int rows in new[]{1,2})
                {
                    cfg.Edit(i,"Rows",rows);
                    cfg.Edit(i,"Marks",marks);
                    cfg.Edit(i,"Fields",3);
                    int h=(int)(48*dpi);
                    Func<Sample,Bitmap> frame=d=>Renderer.Draw(cfg,d,h,dpi,true,view,key);
                    var load=Example; load.CpuLoad=load.GpuLoad=load.RamLoad=99; load.Down=50;
                    var other=Example; other.CpuTemp=other.GpuTemp=99; other.RamTenths=199; other.Up=129;
                    using(var normal=frame(Example))
                    using(var a=frame(load))
                    using(var b=frame(other))
                    using(var blank=frame(new Sample()))
                    using(var dark=Renderer.Draw(cfg,Example,h,dpi,false,view,key))
                    {
                        var first=Changes(normal,a); var second=Changes(normal,b);
                        Check(!first.IsEmpty && !second.IsEmpty && (rows==1 ? first.Right<second.Left :
                            first.Bottom<=normal.Height/2 && second.Top>=normal.Height/2),key+" layout");
                        Check(blank.Size==normal.Size && !Changes(normal,dark).IsEmpty &&
                            normal.GetPixel(0,0).A==0 && normal.Width*normal.Height<=1048576,"DPI and themes");
                    }
                    cfg.Edit(i,"Fields",rows);
                    using(var single=frame(Example))
                    {
                        cfg.Edit(i,"Rows",3-rows);
                        using(var same=frame(Example)) Check(Changes(single,same).IsEmpty,"no blank line");
                    }
                }
            }
            cfg=new Settings(Run).Copy();
            foreach(float dpi in new[]{1f,1.25f,1.5f,2f})
            foreach(int gap in new[]{4,8,12,16,24})
            for(int i=0;i<4;i++)
            {
                Func<int,Bitmap> render=id=>Renderer.Draw(cfg,Example,(int)(48*dpi),dpi,true,0,Devices.Keys[id%4]);
                cfg.Edit(0,"WidgetGap",0);
                using(var a=render(i))
                using(var b=render(i+1))
                {
                    cfg.Edit(0,"WidgetGap",gap);
                    using(var x=render(i))
                    using(var y=render(i+1))
                    {
                        Check(InkGap(x,y)-InkGap(a,b)==gap*dpi && InkGap(y,x)-InkGap(b,a)==gap*dpi,"actual edge gap");
                    }
                }
            }
            cfg.Edit(0,"Marks",2);
            foreach(string font in Fonts.Names())
            foreach(int weight in new[]{400,600,700})
            {
                cfg.Edit(0,"Weight",weight);
                cfg.EditFont(0,font);
                using(var a=Renderer.Draw(cfg,Example,72,1.5f,false,0,"cpu"))
                using(var b=Renderer.Draw(cfg,new Sample(),72,1.5f,true,0,"cpu"))
                    Check(a.Size==b.Size && a.Width>60,"font bounds "+font);
            }
            Check(Fonts.Resolve("missing!",400).Name=="Segoe UI","removed font");
            Console.WriteLine("4 independent layouts at 100–300%, "+Fonts.Names().Length+" system fonts OK.");
        }

        private static void EditorTests()
        {
            Write(Legacy);
            var cfg=new Settings(Run);
            var panel=new EditorPanel(cfg.Copy(),()=>Example,3,true);
            var root=panel.Root;
            var size=new System.Windows.Size(818,760);
            root.Measure(size);root.Arrange(new System.Windows.Rect(size));root.UpdateLayout();
            Check(((ScrollViewer)root.FindName("Area")).ScrollableHeight==0,"all controls fit");
            var image=new RenderTargetBitmap(1227,1140,144,144,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(root);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var output=File.Create("editor-appearance.png")) encoder.Save(output);
            panel.Select(2);
            var rows=((Grid)((StackPanel)root.FindName("Left")).Children[2]).Children[1] as ComboBox;
            rows.SelectedIndex=0;
            Check(panel.Draft.Get(2,"Rows")==1 && cfg.Get(2,"Rows")==2,"preview only");
            bool cancel=false;
            panel.Dismiss=()=>cancel=true;
            ((Button)root.FindName("Cancel")).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Check(cancel && new Settings(Run).Get(2,"Rows")==2,"cancel");
            cfg.Set("ShowWireless","1");
            foreach(int i in Enumerable.Range(0,Devices.Keys.Length))
            {
                panel=new EditorPanel(cfg.Copy(),()=>Example,i,false);
                var draft=panel.Draft;
                foreach(string name in Options.Allowed.Keys.Except(new[]{"Interval","WidgetGap"}))
                {
                    int old=draft.Get(i,name);
                    draft.Edit(i,name,Options.Allowed[name].First(v=>v!=old));
                }
                draft.EditFont(i,"Consolas");
                int adjacent=(i+1)%Devices.Keys.Length;
                panel.Select(adjacent); panel.Select(i);
                foreach(int j in Enumerable.Range(0,Devices.Keys.Length).Where(j=>j!=i))
                {
                    using(var before=Renderer.Draw(cfg,Example,72,1.5f,true,0,Devices.Keys[j]))
                    using(var after=Renderer.Draw(draft,Example,72,1.5f,true,0,Devices.Keys[j]))
                        Check(Changes(before,after).IsEmpty,"other tab pixels identical");
                }
                cfg.Set(Devices.Switches[adjacent],"0");
                cfg.Set("place.Sensors/corepair:ram.WidgetLeft","72");
                panel.Accept=()=>cfg.Apply(panel.Original,panel.Draft);
                ((Button)panel.Root.FindName("Save")).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                var reload=new Settings(Run);
                Check(reload[Devices.Switches[adjacent]]==0 && reload["place.Sensors/corepair:ram.WidgetLeft"]==72,
                    "live host changes preserved");
                Check(reload.FontName(i)=="Consolas" && reload.FontName(adjacent)=="Bahnschrift","font independence");
                foreach(var name in Options.Allowed.Keys)
                    Check(reload.Get(i,name)==draft.Get(i,name) && reload.Get(adjacent,name)==panel.Original.Get(adjacent,name),
                        "independent "+name);
                Write(Legacy+"ShowWireless=1\n"); cfg=new Settings(Run);
            }
            Console.WriteLine("Editor: six tabs, preview, discard, merge in-flight positions/visibility and restart OK.");
        }
    }
}
