using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Slot=CorePair.TaskbarOrder.Slot;

namespace CorePair
{
    internal static partial class Tests
    {
        private static string StatusRow(string key,int kind,int charge,string name,bool active=true,bool powered=false,bool asleep=false)
        {
            return string.Join("\u001f",new[]{key,name,name,kind==1?"2.4 GHz":"Bluetooth",kind.ToString(),charge.ToString(),"","",
                powered?"1":"0","0",asleep?"1":"0",active?"1":"0","0","",kind==7?"64,0,72,0":"","","0","0","",""});
        }
        private static void SavedBatteries()
        {
            var list=BatteryData.Read();
            Console.WriteLine("Read-only profile: "+list.Length+" known");
            foreach(var d in list)
            {
                Check(d.Saved && !d.Powered && (d.Connected || !d.Level.HasValue),"saved is not current");
                Console.WriteLine("Type {0}, last shown {1}, cached charge {2}, chart points {3}",d.Kind,d.Connected,
                    d.Level.HasValue?d.Level.ToString():"none",d.History.Length);
            }
        }
        private static void WirelessTests()
        {
            const long now=1777971600;
            string mouse=StatusRow("a",1,84,"Мышь"), keyboard=StatusRow("b",3,53,"Клавиатура",true,true),
                buds=StatusRow("c",7,64,"Наушники"), other=StatusRow("d",1,18,"Мышь",false);
            string rows=string.Join("\n",new[]{mouse,keyboard,buds,other,mouse,StatusRow("sys:io",1,44,"I/O"),"bad"});
            Check(BatteryChannel.Exchange(rows),"isolated WM_COPYDATA across processes");
            Check(BatteryData.MaxAge(1)==1200 && BatteryData.MaxAge(60)>3600 && BatteryData.MaxAge(-1)==1200,"poll frequency");
            Check(!BatteryData.Live(now+1,now,1) && !BatteryData.Live(now-180,now,1) &&
                BatteryData.Live(now-60,now,1) && BatteryData.Live(now-3600,now,60),"expire charging according to polling interval");
            var items=BatteryData.Snapshot(rows,now);
            Check(items.Length==4 && items[0].Level==84 && items[1].Powered && items[2].Left==64 && items[2].Right==72,"status snapshot");
            Check(!items[3].Connected && items[3].Id!=items[0].Id && BatteryData.Decode(StatusRow("a",1,25,"Renamed"),now).Id==items[0].Id,"stable independent IDs");
            Check(BatteryData.Decode(StatusRow("0",2,0,"Headset"),now).Level==0 &&
                BatteryData.Decode(StatusRow("1",3,100,"Keyboard"),now).Level==100,"battery boundary");
            foreach(int n in new[]{-1,101,255}) Check(!BatteryData.Decode(StatusRow("unknown",5,n,""),now).Level.HasValue,"unknown charge");
            var sender=new IntPtr(120);
            Check(BatteryChannel.Valid(sender,sender,1,160) && !BatteryChannel.Valid(IntPtr.Zero,sender,1,160) &&
                !BatteryChannel.Valid(sender,new IntPtr(119),1,160) && !BatteryChannel.Valid(sender,sender,0,160) &&
                !BatteryChannel.Valid(sender,sender,1,1024*1024+1),"message gate");
            byte[] data;
            using(var bytes=new MemoryStream())
            using(var writer=new BinaryWriter(bytes))
            {
                writer.Write(Encoding.ASCII.GetBytes("BHH2"));
                writer.Write((byte)1); writer.Write((byte)'a');writer.Write(6);
                foreach(int age in new[]{86500,1500,1400,1410,900,-50})
                {
                    writer.Write((uint)(now-age)); writer.Write((byte)82); writer.Write((byte)1);
                }
                data=bytes.ToArray();
            }
            var series=BatteryData.DecodeHistory(data,now);
            Check(series[items[0].Id].Length==3,"battery history 24h and timestamps");
            for(int len=0;len<data.Length;len++)
                Check(BatteryData.DecodeHistory(data.Take(len).ToArray(),now).Count==0,"truncated history");
            var cached=BatteryData.Decode(mouse,now);
            BatteryData.Attach(cached,series[cached.Id],now,true);
            Check(cached.Saved && !cached.Powered && cached.Level==82 && cached.Status=="Последний замер","cached startup");
            BatteryData.Attach(cached,cached.History,now+400,true);
            Check(cached.Level==null,"stale percentage removed");
            BatteryData.Attach(items[3],series[items[0].Id],now,false);
            Check(items[3].Level==null && items[3].Status=="Не подключено","offline");
            Write("Schema=4\nWidgetOrder=disks,net,cpu,gpu,ram\nShowCpu=1\nShowGpu=1\nShowNet=1\nShowRam=1\nShowDisks=1\n"+
                "WidgetGap=4\nInterval=1500\nplace.Sensors/corepair:cpu.WidgetFreeX=4294967000\n"+
                string.Join("",Devices.Keys.Take(5).Select(k=>k+".Font=Bahnschrift\n"+k+".Weight=400\n"+k+".Size=14\n"+k+".IconSize=16\n")));
            const int id=Devices.Wireless;
            var cfg=new Settings(Run);
            Check(cfg.Order.SequenceEqual("disks,net,cpu,gpu,ram,wireless".Split(',')) && cfg.ForWidget("wireless")==Metrics.None &&
                cfg.FontName(id)=="Bahnschrift" && cfg.Get(id,"Weight")==400 && cfg.Get(id,"Size")==14 && cfg.Get(0,"Interval")==1500 &&
                cfg.Raw("place.Sensors/corepair:cpu.WidgetFreeX")=="4294967000","in-place upgrade and opt-in");
            cfg.Set("ShowWireless","1");
            Check(cfg.Visible==Metrics.All && cfg.PanelDevices(items).Length==3 && cfg.DeviceDelay(items[1])==350,"automatic list");
            var test=Example;
            test.Batteries=items;
            var draft=cfg.Copy();
            draft.SetIncludeOffline(true);
            draft.EditBattery(items[0],false,true,0);
            draft.EditBattery(items[1],true,false,700);
            draft.EditBattery(items[2],true,true,150);
            Check(draft.PanelDevices(items).SequenceEqual(items.Skip(1)) && cfg.BatterySelected(items[0]),"draft isolation");
            cfg.Apply(cfg.Copy(),draft);
            var reloaded=new Settings(Run);
            Check(reloaded.IncludeOffline && !reloaded.BatterySelected(items[0]) && reloaded.DeviceDelay(items[1])==0 &&
                reloaded.BatteryDelay(items[1])==700 && reloaded.DeviceDelay(items[2])==150 && reloaded.DeviceDelay(items[3])==350,
                "device settings persist separately");
            draft=reloaded.Copy();
            draft.EditBattery(items[1],true,true,draft.BatteryDelay(items[1]));
            Check(draft.DeviceDelay(items[1])==700,"delay restored");
            draft.Edit(id,"HoverEnabled",0);
            Check(draft.DeviceDelay(items[1])==0 && draft.DeviceDelay(items[2])==0 && draft.Get(0,"HoverEnabled")==1,"master hover");
            draft.SetIncludeOffline(false);
            draft.EditBattery(items[0],true,true,0);
            draft.EditBattery(items[1],true,true,0);
            draft.EditBattery(items[2],true,true,0);
            draft.Edit(id,"HoverEnabled",1);
            cfg.Apply(cfg.Copy(),draft);
            var dwell=new Hover.Dwell();
            var target=new Hover.Target{Id=id,Bounds=new Rectangle(-300,10,300,72)};
            Hover.SelectDevice(target,cfg.PanelDevices(items),-150);
            Check(target.Device==items[1] && target.Key==items[1].HotKey && target.Bounds.Left==-200 &&
                !dwell.Step(target,0,350) && dwell.Step(target,350,350),"cell identity and dwell");
            var next=new Hover.Target{Id=id,Bounds=new Rectangle(-300,10,300,72)};
            Hover.SelectDevice(next,cfg.PanelDevices(items),-1);
            Check(dwell.Step(next,410,350) && next.Device==items[2] && !dwell.Step(null,700,350),"switch and close");
            foreach(float scale in new[]{1f,1.5f,2f,3f})
            foreach(bool day in new[]{false,true})
            foreach(int fields in new[]{1,2,3})
            foreach(int rowsCount in new[]{1,2})
            foreach(int mark in new[]{0,1,2})
            {
                draft=cfg.Copy();
                draft.Edit(id,"Fields",fields);draft.Edit(id,"Rows",rowsCount);draft.Edit(id,"Marks",mark);
                draft.Edit(id,"Label",mark%2);
                int h=(int)(48*scale);
                Rectangle a,b;
                using(var strip=Renderer.Draw(draft,test,h,scale,day,0,"wireless",out a))
                using(var lit=Renderer.Draw(draft,test,h,scale,day,0,"wireless",out b,items[1].HotKey))
                {
                    Check(a==b && lit.Width%3==0 && a.Right<lit.Width/3 && a.Width>0,"stable cells");
                    if(scale==1.5f)
                    {
                        var diff=Changes(strip,lit);
                        Check(!diff.IsEmpty && diff.Left>=strip.Width/3 && diff.Right<=strip.Width*2/3,"single device highlight");
                    }
                    draft.EditBattery(items[1],true,false,0);
                    using(var muted=Renderer.Draw(draft,test,h,scale,day,0,"wireless",out b,items[1].HotKey))
                        Check(muted.Size==strip.Size && (scale!=1 || Changes(strip,muted).IsEmpty),"muted device");
                }
            }
            foreach(int kind in Enumerable.Range(0,9))
            {
                var one=BatteryData.Decode(StatusRow("abc",kind,59,"Модель "+kind),now);
                using(var icon=new Bitmap(24,24))
                using(var g=Graphics.FromImage(icon))
                using(var blank=new Bitmap(24,24))
                {
                    BatteryArt.Icon(g,kind,0,0,24,Color.Blue);
                    Check(!Changes(icon,blank).IsEmpty,"device glyph");
                }
                using(var card=Dashboard.Paint(cfg,id,test,new Sample[0],null,true,1.5f,DateTime.UtcNow,one))
                    Check(card.Width==525 && card.Height>=285,"dashboard");
            }
            var panel=new EditorPanel(cfg.Copy(),()=>test,id,true);
            var list=(StackPanel)panel.Root.FindName("BatteryList");
            Check(list.Children.Count==4,"one device per row");
            var second=(DockPanel)list.Children[1];
            var checkbox=(CheckBox)second.Children[1];
            ((ComboBox)second.Children[0]).SelectedIndex=3;
            checkbox.IsChecked=false;
            checkbox.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
            Check(panel.Draft.DeviceDelay(items[1])==0 && panel.Draft.BatteryDelay(items[1])==700 && cfg.DeviceDelay(items[1])==350,"UI hover toggle");
            var visible=(CheckBox)second.Children[3];
            visible.IsChecked=false;visible.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
            Check(panel.Draft.PanelDevices(items).Length==2 && panel.Draft.BatterySelected(items[0]) && !panel.Draft.BatterySelected(items[1]),"UI selection");
            SleepTests(cfg,test,now);
            BatteryPreview(cfg,test,now);
            WirelessPlacement(items);
            Console.WriteLine("Wireless: status, history, stale/offline, selection, battery art, single highlight, cards and settings OK.");
        }

        private static void WirelessPlacement(BatteryDevice[] items)
        {
            var keys="net,disks,cpu,gpu,ram,wireless".Split(',');
            int[] widths={142,375,94,94,104,89};
            int[] distance={565,315,253,190,121,2};
            Write("Schema=5\nWidgetOrder="+string.Join(",",keys)+"\nWidgetGap=4\nInterval=5000\n"+
                string.Join("",Devices.Switches.Select(k=>k+"=1\n"))+
                string.Join("",keys.Select((k,i)=>{
                    var name="place.Sensors/corepair:"+k+".Widget";
                    return name+"Left=4\n"+name+"Dock=0\n"+name+"FreeX="+unchecked((uint)(-1-distance[i]))+"\n";
                })));
            var settings=new Settings(Run);
            var draft=settings.Copy();
            draft.EditBattery(items[1],false,true,0);
            settings.Apply(settings.Copy(),draft);
            settings=new Settings(Run);
            var two=items.Take(2).ToArray();
            Check(settings.HiddenDevices==1 && settings.PanelDevices(two).Single()==two[0],"mouse without keyboard");
            draft=settings.Copy();
            draft.EditBattery(items[1],true,true,0);
            foreach(float scale in new[]{1f,1.25f,1.5f,2f,3f})
            {
                var sample=new Sample{Batteries=two};
                int height=(int)(48*scale);
                using(var one=Renderer.Draw(settings,sample,height,scale,true,0,"wireless"))
                using(var both=Renderer.Draw(draft,sample,height,scale,true,0,"wireless"))
                    Check(both.Width==2*one.Width,"keyboard restores one device width");
            }

            // Recreate a clock-anchored row before and after the strip
            // shrank from 178 to 89 px. No actual taskbar IPC in this test.
            Func<int,int,Slot[]> panel=(w,hole)=>{
                int x=3457;
                var result=new Slot[keys.Length];
                for(int i=keys.Length-1;i>=0;i--)
                {
                    int width=i==keys.Length-1?w:widths[i];
                    result[i]=new Slot{Key=keys[i],Left=x-width,Right=x};
                    x-=width+(i==keys.Length-1?hole:0);
                }
                return result;
            };
            var before=panel(89,89);
            bool right;
            Check(settings.DeviceRow(before,1.5f,out right) && right,"right origin");
            Check(WirelessLayout.Hole(before,true,89,1,1,0,3)==89,"stale 2.4.1 gap");
            Check(WirelessLayout.Hole(before,true,89,1,0,0,3)==0 &&
                  WirelessLayout.Hole(before,false,89,1,1,0,3)==0 &&
                  WirelessLayout.Hole(panel(89,46),true,89,1,1,0,3)==0 &&
                  WirelessLayout.Hole(panel(89,178),true,89,1,1,0,3)==0 &&
                  WirelessLayout.Hole(panel(89,178),true,89,1,2,0,3)==178 &&
                  WirelessLayout.Hole(panel(89,123),true,89,1,1,123,3)==123,"manual gap, side, multiple devices, long label");
            var left=before.Reverse().Select(s=>new Slot{Key=s.Key,Left=3500-s.Right,Right=3500-s.Left}).ToArray();
            Check(WirelessLayout.Hole(left,false,89,1,1,89,3)==89,"left anchor");
            var foreign=panel(89,89);
            foreign[2].Key="";
            Check(!settings.DeviceRow(foreign,1.5f,out right),"other add-on");
            foreach(string k in new[]{"Lock","Monitor","floats"})
            {
                var copy=settings.Copy();
                copy.Set(k,k=="Lock"?"1":k=="Monitor"?"secondary":"corepair:ram=1,2");
                Check(!copy.DeviceRow(before,1.5f,out right),"respect "+k);
            }
            foreach(bool upgrade in new[]{false,true})
            {
                var layout=new WirelessLayout();
                int scheduled=0,confirmed=0,span=178;
                var row=before;
                var saved=distance.ToArray();
                Action queue=()=>scheduled++;
                if(!upgrade) layout.Observe(178,72,1.5f,2,0,queue);
                layout.Observe(89,72,1.5f,1,1,queue);
                Action resize=()=>{
                    int width=89+layout.Observe(89,72,1.5f,1,1,queue);
                    Check(width<span && span-width<=15,"respect snap distance");
                    var bounds=layout.Content(new Rectangle(3457-width,0,width,72),1.5f);
                    Check(bounds.Left==3368 && bounds.Right==3457,"mouse hover stays over visible device");
                    var empty=new Hover.Target{Id=Devices.Wireless,Bounds=bounds};
                    Hover.SelectDevice(empty,settings.PanelDevices(two),3367);
                    Check(empty.Device==null,"no hover on removed key");
                    // Reconstruct free_x at 150%, including rounding to DIPs.
                    // Only close spaces inside the host's 10-DIP tolerance.
                    row=new Slot[keys.Length];
                    int edge=3457;
                    for(int i=keys.Length-1;i>=0;i--)
                    {
                        int w=i==keys.Length-1?width:widths[i];
                        int want=3460-(int)Math.Round(saved[i]*1.5,MidpointRounding.AwayFromZero);
                        int end=edge-want<=15?edge:want;
                        row[i]=new Slot{Key=keys[i],Left=end-w,Right=end};
                        edge=end-w;
                    }
                };
                Action<Slot> confirm=edge=>{
                    Check(edge.Key=="wireless" && edge.Right==3457,"clock edge unchanged");
                    saved=row.Select(s=>(int)Math.Round((3460-s.Right)/1.5,MidpointRounding.AwayFromZero)).ToArray();
                    span=edge.Width;confirmed++;
                };
                layout.Compact(settings,resize,()=>row,confirm);
                Check(scheduled==1 && span==89 && row[4].Right==row[5].Left && row[0].Left==2559 &&
                    row.Select(s=>s.Key).SequenceEqual(keys),"gap closed without changing order");
                int commits=confirmed;
                layout.Compact(settings,resize,()=>row,confirm);
                Check(confirmed==commits && layout.Observe(178,72,1.5f,2,0,queue)==0 && scheduled==1,
                    "no repeated resave or padding on re-enable");
            }
            var interrupted=new WirelessLayout();
            interrupted.Observe(89,72,1.5f,1,1,()=>{});
            int reads=0;
            interrupted.Compact(settings,()=>{},()=>reads++==0?before:new Slot[0],edge=>Check(false,"stale host"));
            Check(interrupted.Observe(89,72,1.5f,1,1,()=>{})==0,"abort clears temporary padding");
            Console.WriteLine("Wireless layout: hidden keyboard, saved gap, re-enable, lock, other strips and interruption OK.");
        }

        private static void SleepTests(Settings cfg,Sample sample,long now)
        {
            const int id=Devices.Wireless;
            var asleep=BatteryData.Decode(StatusRow("a",1,84,"Мышь",true,true,true),now);
            var offline=BatteryData.Decode(StatusRow("a",1,84,"Мышь",false,true,true),now);
            var cached=BatteryData.Decode(StatusRow("a",1,84,"Мышь",true,true,true),now);
            BatteryData.Attach(cached,new[]{new BatteryPoint{Time=now-20,Level=84}},now,true);
            Check(asleep.Sleeping && !asleep.Powered && asleep.Status=="Спящий режим" && asleep.Level==84,"sleep takes priority over charging");
            Check(!offline.Sleeping && !offline.Powered && offline.Status=="Не подключено" &&
                !cached.Sleeping && cached.Saved && !cached.Powered,"offline and cached reports are not asleep");
            var awake=sample.Batteries[0];
            sample.Batteries=new[]{asleep,sample.Batteries[1]};
            var panel=new EditorPanel(cfg.Copy(),()=>sample,id,true);
            var pick=(ComboBox)panel.Root.FindName("SleepMark");
            var row=(DockPanel)panel.Root.FindName("SleepRow");
            Check(row.Visibility==System.Windows.Visibility.Visible && pick.SelectedIndex==0,"moon is the default");
            pick.SelectedIndex=1;
            panel.Select(0);
            Check(row.Visibility==System.Windows.Visibility.Collapsed && cfg.SleepIndicator==SleepStyle.Moon &&
                panel.Draft.SleepIndicator==SleepStyle.Zz,"wireless sleep choice is draft-only and confined to devices");
            panel.Select(id);
            foreach(var style in new[]{SleepStyle.Zz,SleepStyle.Dim,SleepStyle.Moon})
            {
                pick.SelectedIndex=(int)style;
                cfg.Apply(cfg.Copy(),panel.Draft);
                Check(new Settings(Run).SleepIndicator==style && cfg.DeviceDelay(asleep)==350,"sleep style survives restart");
            }
            foreach(float scale in new[]{1f,1.5f,2f})
            foreach(bool light in new[]{true,false})
            foreach(int fields in new[]{0,1,2,3})
            foreach(int rows in new[]{1,2})
            foreach(int marks in new[]{0,1,2})
            {
                var draft=cfg.Copy();
                draft.Values=fields!=0;
                draft.Edit(id,"Fields",Math.Max(1,fields));
                draft.Edit(id,"Marks",marks);
                draft.Edit(id,"Rows",rows);
                int height=(int)(48*scale);
                Rectangle a,b;
                using(var moon=Renderer.Draw(draft,sample,height,scale,light,0,"wireless",out a))
                {
                    draft.SetSleepIndicator(SleepStyle.Zz);
                    using(var z=Renderer.Draw(draft,sample,height,scale,light,0,"wireless",out b))
                    {
                        var diff=Changes(moon,z);
                        Check(a==b && !diff.IsEmpty && diff.Right<=moon.Width/2 && diff.Top>0 && diff.Bottom<height,
                            "sleep mark stays inside the sleeping cell");
                        Check(fields>=2 ? diff.Left>=a.Right : diff.Right<=a.Right,"mark belongs to gauge or header");
                    }
                    draft.SetSleepIndicator(SleepStyle.Dim);
                    using(var dim=Renderer.Draw(draft,sample,height,scale,light,0,"wireless"))
                        Check(!Changes(moon,dim).IsEmpty,"optional dim only");
                    sample.Batteries[0]=awake;
                    using(var woken=Renderer.Draw(draft,sample,height,scale,light,0,"wireless",out b))
                    {
                        draft.SetSleepIndicator(SleepStyle.Moon);
                        using(var normal=Renderer.Draw(draft,sample,height,scale,light,0,"wireless"))
                            Check(a==b && woken.Size==moon.Size && Changes(woken,normal).IsEmpty,"wake restores original tile without moving peers");
                    }
                    sample.Batteries[0]=asleep;
                }
            }
            var when=DateTimeOffset.FromUnixTimeSeconds(now).UtcDateTime;
            var dimmed=cfg.Copy();dimmed.SetSleepIndicator(SleepStyle.Dim);
            foreach(var d in new[]{asleep,awake,offline,cached})
            using(var normal=Dashboard.Paint(cfg,id,sample,new Sample[0],null,true,1.5f,when,d))
            using(var dim=Dashboard.Paint(dimmed,id,sample,new Sample[0],null,true,1.5f,when,d))
                Check(Changes(normal,dim).IsEmpty!=d.Sleeping,"only a sleeping device gets a dashboard mark");
            using(var sheet=new Bitmap(600,180))
            using(var g=Graphics.FromImage(sheet))
            {
                var draft=cfg.Copy();
                draft.Edit(id,"Gap",2);
                foreach(var style in new[]{SleepStyle.Moon,SleepStyle.Zz,SleepStyle.Dim})
                {
                    draft.SetSleepIndicator(style);
                    foreach(bool day in new[]{true,false})
                    {
                        int x=200*(int)style,y=day?0:90;
                        using(var bg=new SolidBrush(day?Color.FromArgb(241,244,248):Color.FromArgb(24,32,44)))
                            g.FillRectangle(bg,x,y,200,90);
                        using(var strip=Renderer.Draw(draft,sample,72,1.5f,day,0,"wireless"))
                            g.DrawImageUnscaled(strip,x+(200-strip.Width)/2,y+9);
                    }
                }
                sheet.Save("corepair-sleep.png",ImageFormat.Png);
            }
            Console.WriteLine("Sleep: status precedence, themes, gauge, compact modes, settings and wake OK.");
        }

        private static void BatteryPreview(Settings cfg,Sample test,long now)
        {
            var devices=test.Batteries=test.Batteries.ToArray();
            devices[0]=BatteryData.Decode(StatusRow("a",1,84,"Мышь",asleep:true),now);
            test.Volumes=new[]{new Volume{Letter="C:",Layout="SSD",Total=100,Free=47,
                Drives=new[]{new DriveSensor{Number=0,Identity="sample",Degrees=38,Type="SSD",Bus="NVMe"}}}};
            devices[0].History=Enumerable.Range(0,49).Select(i=>new BatteryPoint{Time=now-86400+1770*i,Flags=i==18?2:0,
                Level=i<15?47-i:i<22?32+(i-14)*8:97-(i-22)/2}).ToArray();
            var when=DateTimeOffset.FromUnixTimeSeconds(now).UtcDateTime;
            // Generate documentation from fixtures only, never from a user's desktop.
            int width=cfg.Order.Sum(key=>{
                using(var tile=Renderer.Preview(cfg,test,72,1.5f,true,key)) return tile.Width;
            });
            using(var banner=new Bitmap(width+32,176))
            using(var canvas=Graphics.FromImage(banner))
            {
                foreach(bool light in new[]{true,false})
                {
                    int x=16,y=light?0:88;
                    using(var brush=new SolidBrush(light?Color.FromArgb(241,244,248):Color.FromArgb(24,32,44)))
                        canvas.FillRectangle(brush,0,y,banner.Width,88);
                    foreach(var key in cfg.Order)
                    using(var tile=Renderer.Preview(cfg,test,72,1.5f,light,key))
                    {
                        canvas.DrawImageUnscaled(tile,x,y+8);
                        x+=tile.Width;
                    }
                }
                banner.Save("corepair-panel.png",ImageFormat.Png);
            }
            var editor=new EditorPanel(cfg.Copy(),()=>test,Devices.Wireless,true);
            var root=editor.Root;
            var size=new System.Windows.Size(824,905);
            root.Measure(size);root.Arrange(new System.Windows.Rect(size));root.UpdateLayout();
            var picture=new RenderTargetBitmap(824,905,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            picture.Render(root);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(picture));
            using(var file=File.Create("corepair-wireless-editor.png")) encoder.Save(file);
            using(var page=new Bitmap(1150,600))
            using(var g=Graphics.FromImage(page))
            {
                foreach(bool light in new[]{true,false})
                {
                    int x=light?0:575;
                    using(var bg=new SolidBrush(light?Color.FromArgb(229,236,245):Color.FromArgb(13,18,26)))
                        g.FillRectangle(bg,x,0,575,600);
                    Rectangle active;
                    using(var strip=Renderer.Draw(cfg,test,72,1.5f,light,0,"wireless",out active,devices[0].HotKey))
                    using(var card=Dashboard.Paint(cfg,Devices.Wireless,test,new Sample[0],null,light,1.5f,when,devices[0]))
                    {
                        g.DrawImageUnscaled(card,x+(575-card.Width)/2,25);
                        g.DrawImageUnscaled(strip,x+(575-strip.Width)/2,493);
                    }
                }
                page.Save("corepair-wireless.png",ImageFormat.Png);
            }
        }
    }
}
