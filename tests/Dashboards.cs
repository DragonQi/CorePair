using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;

namespace CorePair
{
    internal static partial class Tests
    {
        private static void DashboardTests()
        {
            int[] ids={9,4};
            var ranges=new byte[56];
            long size=512L*1024*1024;
            BitConverter.GetBytes(2).CopyTo(ranges,0);
            for(int i=0;i<2;++i)
            {
                BitConverter.GetBytes(ids[i]).CopyTo(ranges,8+i*24);
                BitConverter.GetBytes(size).CopyTo(ranges,24+i*24);
            }
            Check(Storage.Extents(ranges).SequenceEqual(new[]{4,9}) && Storage.Extents(ranges.Take(55).ToArray()).Length==0,"extents");
            Check(VolumeLayout.Identify(new[]{1},ranges,x=>null)=="" &&
                VolumeLayout.Identify(ids,ranges,x=>null)==VolumeLayout.Multi,"single / unavailable");
            Check(VolumeLayout.Identify(ids,ranges,x=>new Dictionary<int,long>{{9,x},{4,x+16384}})=="RAID 1","mirrored");
            Check(VolumeLayout.Identify(ids,ranges,x=>new Dictionary<int,long>{{x<size?9:4,x%size}})==VolumeLayout.Span,"spanned");
            foreach(long unit in new long[]{4096,32768,65536,262144,4194304})
            {
                Func<long,Dictionary<int,long>> stripe=x=>new Dictionary<int,long>{{ids[x/unit%2],x/(unit*2)*unit+x%unit}};
                Check(VolumeLayout.Identify(ids,ranges,stripe)=="RAID 0","stripe "+unit);
                Check(VolumeLayout.Identify(ids,ranges,x=>x==unit*3?null:stripe(x))==VolumeLayout.Multi,"incomplete evidence");
            }
            Check(VolumeLayout.Identify(new[]{0,1,2},ranges,x=>{
                long row=x/131072;
                return new Dictionary<int,long>{{(int)((row+x/65536%2)%3),row*65536+x%65536}};
            })=="RAID 5","rotating parity");
            Check(Storage.Provider(new byte[0],"RAID")=="RAID" && Storage.Provider(new byte[0],"Spaces")=="Spaces","unknown levels");
            var temp=new byte[64];temp[12]=1;temp[26]=35;
            Check(Storage.DecodeTemp(temp)==35,"temp");
            temp[27]=128;
            Check(Storage.DecodeTemp(temp)==null && Storage.DecodeTemp(new byte[2])==null,"no reading");
            var pool=new[]{new DriveSensor{Number=3,Identity="a",Degrees=32,Type="SSD",Bus="NVMe"},
                new DriveSensor{Number=4,Identity="b",Degrees=28,Type="HDD",Bus="SATA"},
                new DriveSensor{Number=9,Identity="c",Degrees=null,Type="HDD",Bus="SATA"}};
            var v=new Volume{Identity="vol",Letter="Z:",Layout=VolumeLayout.Multi,Drives=pool.Skip(1).ToArray(),
                Candidates=pool,Total=1000,Free=191};
            var other=new Volume{Letter="A:",Identity="one",Drives=pool.Take(1).ToArray(),Candidates=pool};
            Check(v.Temperature==28 && v.Percent==81 && !v.Expire().Temperature.HasValue && !other.Percent.HasValue,"one sensor unavailable");
            Write("Schema=3\nWidgetOrder=net,cpu,gpu,ram\nShowNet=1\nShowCpu=1\nShowRam=1\nShowGpu=1\n");
            var cfg=new Settings(Run);
            Check(cfg.Order.SequenceEqual(new[]{"net","cpu","gpu","ram","disks","wireless"}) && cfg.Get(4,"Hover")==350,"migration");
            var draft=cfg.Copy();
            draft.Associate(v,"RAID 0",v.Drives);
            draft.Edit(4,"Hover",700);draft.Edit(0,"HoverEnabled",0);
            Check(draft.Resolve(v).Manual && !cfg.Resolve(v).Manual,"preview only");
            cfg.Apply(cfg.Copy(),draft);
            cfg=new Settings(Run);
            v.Letter="G:";
            Check(cfg.Get(4,"Hover")==700 && cfg.CardDelay(0,null)==0 && cfg.Get(3,"Hover")==350 &&
                cfg.Resolve(v).Layout=="RAID 0" && !cfg.Resolve(other).Manual,"rename volume, restart");
            pool[1].Identity="new";
            Check(!cfg.Resolve(v).Manual,"replacement cancels association");
            pool[1].Identity="b";
            draft=cfg.Copy();draft.Associate(v,"Авто",new DriveSensor[0]);cfg.Apply(cfg.Copy(),draft);
            Check(!new Settings(Run).HasArray(v),"back to auto");
            v.Layout="RAID 0";
            var data=Example;data.Volumes=new[]{other,v};
            foreach(float scale in new[]{1f,1.5f,2f,3f})
            foreach(int rows in new[]{1,2})
            foreach(int fields in new[]{1,2,3})
            foreach(bool day in new[]{false,true})
            {
                draft.Edit(4,"Fields",fields);draft.Edit(4,"Rows",rows);
                using(var strip=Renderer.Draw(draft,data,(int)(48*scale),scale,day,0,"disks"))
                using(var raw=Renderer.Draw(draft,new Sample{Volumes=data.Volumes.Select(t=>t.Expire()).ToArray()},(int)(48*scale),scale,day,0,"disks"))
                {
                    Check(strip.Width%2==0 && raw.Size==strip.Size && !Changes(raw,strip).IsEmpty,"width and stale");
                    int w=strip.Width/2;
                    Check(Hover.Cell(w-1,w*2,2)==0 && Hover.Cell(w,w*2,2)==1 && Hover.Cell(w*2,w*2,2)<0,"disk boundary");
                    var target=new Hover.Target{Id=4,Bounds=new Rectangle(50,700,w*2,60)};
                    Hover.SelectVolume(target,data.Volumes,50+w);
                    Check(target.Volume==v && target.Bounds.Left==50+w && target.Bounds.Width==w,"disk anchor");
                }
            }
            var dwell=new Hover.Dwell();
            var hit=new Hover.Target{Id=4,Volume=v};
            Check(!dwell.Step(hit,0,350) && !dwell.Step(hit,200,350) && dwell.Step(hit,355,350),"delay");
            hit.Volume=other;
            Check(dwell.Step(hit,445,350) && dwell.Step(new Hover.Target{Id=1},535,350),"instant switch");
            Check(dwell.Step(null,620,350) && !dwell.Step(null,705,350),"leave");
            Check(!dwell.Step(hit,800,350) && !dwell.Step(null,870,350) && !dwell.Step(hit,1200,350),"no accidental appearance");
            Check(!dwell.Step(hit,9300,150) && dwell.Step(hit,9460,150),"resume after idle");
            dwell.Reset();
            Check(!dwell.Visible && dwell.Step(hit,9610,0),"reset and explicit preview");
            dwell.Reset();
            for(int i=0;i<8;i++)
            {
                hit.Handle=new IntPtr(200+i);
                hit.Bounds=new Rectangle(50+i%2,100,100,45);
                Check(dwell.Step(hit,10000+i*90,350)==(i>=4),"layout changes during hover");
            }
            dwell.Reset();
            Check(!dwell.Step(hit,11000,350) && dwell.Step(hit,11410,350) && dwell.Step(hit,11900,350),"coalesced timer");
            Check(!dwell.Step(hit,15500,350),"reset after long suspension");
            CardOptionTests();
            PlateTests();
            DateTime now=DateTime.UtcNow;
            Check(!Dashboard.Join(now,now.AddSeconds(6),1000) && Dashboard.Join(now,now.AddSeconds(1),1000),"gap");
            foreach(int id in Enumerable.Range(0,5))
            foreach(bool day in new[]{true,false})
            foreach(float scale in new[]{1f,1.5f,2f})
            using(var card=Dashboard.Paint(cfg,id,new Sample(),new Sample[0],id==4?v:null,day,scale,now))
            {
                var screen=new Rectangle(-1920,0,1920,1000);
                var pos=Hover.Position(new Rectangle(-125,1000,120,60),card.Size,screen,scale);
                Check(card.Width==350*scale && screen.Contains(new Rectangle(pos,card.Size)),"card dpi / monitor");
            }
            Console.WriteLine("Volumes, stripes, span, mirror, parity, missing data, overrides, charts and hit areas OK.");
        }

        private static void PlateTests()
        {
            Write("");
            var cfg=new Settings(Run).Copy();
            cfg.Set("ShowWireless","1");
            var data=Example;
            data.Batteries=new[]{new BatteryDevice{Kind=1,Id=BatteryData.Identity("test"),Name="Mouse",Connected=true,Level=83}};
            data.Volumes=Enumerable.Range(0,4).Select(n=>new Volume{Letter=((char)('R'+n))+":",Identity=(100+n).ToString("X32"),
                Total=100,Free=20,Drives=new[]{new DriveSensor{Type="SSD",Degrees=32}}}).ToArray();
            foreach(bool light in new[]{true,false})
            foreach(float scale in new[]{1f,1.5f,2f})
            foreach(int gap in new[]{0,4,24})
            foreach(int rows in new[]{1,2})
            foreach(string k in Devices.Keys)
            {
                int id=Devices.Index(k),h=(int)(48*scale);
                cfg.Edit(id,"Rows",rows);
                cfg.Edit(id,"WidgetGap",gap);
                string hot=k=="disks"?"disks S:":k=="wireless"?data.Batteries[0].HotKey:k;
                Rectangle a,b;
                using(var off=Renderer.Draw(cfg,data,h,scale,light,0,k,out a))
                using(var on=Renderer.Draw(cfg,data,h,scale,light,0,k,out b,hot))
                {
                    int w=k=="disks"?off.Width/4:off.Width, x=k=="disks"?w:0;
                    Check(a==b && off.Size==on.Size,"unchanged click area and dimensions");
                    var diff=Changes(off,on);
                    Check(!diff.IsEmpty && diff.Left>=x && diff.Right<=x+w && diff.Top>0 && diff.Bottom<h,
                        "only active cell changes "+k);
                    int mid=h/2;
                    var bg=on.GetPixel(x+(int)(gap*scale)/2+1,mid);
                    Check(bg.A==(light?14:21) && Math.Abs(bg.R-(light?0:255))<=1,"host plate opacity "+k+" "+bg+" "+light+" "+gap+" "+scale);
                    int opaque=0;
                    for(int i=0;i<off.Height;i+=2)
                    for(int j=x;j<x+w;j+=2)
                    {
                        var ink=off.GetPixel(j,i);
                        if(ink.A!=255) continue;
                        if(on.GetPixel(j,i)!=ink) throw new Exception("Covered ink "+k);
                        opaque++;
                    }
                    Check(opaque>0,"visible content "+k);
                    var disabled=cfg.Copy();
                    if(id==4) disabled.SetVolumeCard(data.Volumes[1],false,0);
                    else disabled.Edit(id,"HoverEnabled",0);
                    using(var none=Renderer.Draw(disabled,data,h,scale,light,0,k,out b,hot))
                    using(var other=Renderer.Draw(cfg,data,h,scale,light,0,k,out b,"unrelated"))
                        Check(Changes(off,none).IsEmpty && Changes(off,other).IsEmpty,"no leak");
                }
            }
            Console.WriteLine("Highlight: light/dark, one cell, DPI/gaps, ink and active areas unchanged.");
        }

        // A renderer demonstration, not a capture of system input or the screen.
        private static void PlatePreview(Settings cfg,Sample data)
        {
            var volumes=cfg.PanelVolumes(data.Volumes);
            string hotDisk=volumes.Length>0?"disks "+volumes[volumes.Length/2].Letter:"gpu";
            var rows=new System.Collections.Generic.List<Bitmap>();
            foreach(bool light in new[]{true,false})
            {
                string hot=light?hotDisk:"net";
                Rectangle area;
                var tiles=cfg.Order.Select(k=>Renderer.Draw(cfg,data,72,1.5f,light,0,k,out area,hot))
                    .Where(b=>b!=null).ToArray();
                if(tiles.Length==0) return;
                var row=new Bitmap(tiles.Sum(b=>b.Width),72);
                using(var g=Graphics.FromImage(row))
                {
                    g.Clear(light?Color.FromArgb(241,244,248):Color.FromArgb(24,32,44));
                    int x=0;
                    foreach(var b in tiles) {g.DrawImageUnscaled(b,x,0);x+=b.Width;b.Dispose();}
                }
                rows.Add(row);
            }
            using(var sheet=new Bitmap(rows.Max(b=>b.Width),144))
            using(var g=Graphics.FromImage(sheet))
            {
                int y=0;
                foreach(var row in rows){g.DrawImageUnscaled(row,0,y);y+=row.Height;row.Dispose();}
                sheet.Save("corepair-highlight-232.png",ImageFormat.Png);
            }
        }
        private static void LiveCards()
        {
            string source=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"BatteryHub\Addons\corepair\settings.ini");
            Write(File.Exists(source)?File.ReadAllText(source):"");
            var cfg=new Settings(Run);
            using(var collector=new Collector())
            {
                collector.Update(Metrics.All,500,cfg.Adapter);
                Thread.Sleep(16500);
                var data=collector.Read();
                PlatePreview(cfg,data);
                var history=collector.History();
                Check(history.Length>=10 && history.Length<=620,"history");
                Console.WriteLine("GPU watts {0}, VRAM {1}/{2} MiB, history {3}",data.Watts,data.VramUsed>>20,data.VramTotal>>20,history.Length);
                foreach(var v in data.Volumes??new Volume[0])
                    Console.WriteLine("{0} {1} {2}% free={3} total={4} {5}",v.Letter,v.Layout,v.Percent,v.Free,v.Total,
                        string.Join(", ",v.Drives.Select(d=>"#"+d.Number+" "+d.Kind+" "+d.Degrees+" C")));
                foreach(bool light in new[]{true,false})
                {
                    var all=cfg.Order.Where(k=>k!="disks" && k!="wireless").Select(k=>Dashboard.Paint(cfg,Devices.Index(k),data,history,null,light,1.5f,DateTime.UtcNow))
                        .Concat(cfg.PanelDevices(data.Batteries).Select(b=>Dashboard.Paint(cfg,Devices.Wireless,data,history,null,light,1.5f,DateTime.UtcNow,b)))
                        .Concat(cfg.PanelVolumes(data.Volumes).Select(v=>Dashboard.Paint(cfg,4,data,history,v,light,1.5f,DateTime.UtcNow))).ToArray();
                    var strips=cfg.Order.Select(k=>Renderer.Preview(cfg,data,72,1.5f,light,k)).ToArray();
                    int width=Math.Max(4*545+20,strips.Sum(b=>b.Width)+40);
                    var rows=all.Select((b,i)=>i/4).Distinct().ToArray();
                    using(var sheet=new Bitmap(width,116+rows.Sum(n=>all.Skip(n*4).Take(4).Max(b=>b.Height)+20)))
                    using(var g=Graphics.FromImage(sheet))
                    {
                        g.Clear(light?Color.FromArgb(230,236,245):Color.FromArgb(13,18,26));
                        int x=(width-strips.Sum(b=>b.Width))/2,y=116;
                        foreach(var strip in strips) {g.DrawImageUnscaled(strip,x,20);x+=strip.Width;strip.Dispose();}
                        foreach(int row in rows)
                        {
                            var line=all.Skip(row*4).Take(4).ToArray();
                            x=(width-line.Length*545+20)/2;
                            foreach(var b in line) {g.DrawImageUnscaled(b,x,y);x+=545;}
                            y+=line.Max(b=>b.Height)+20;
                        }
                        sheet.Save("corepair-cards-"+(light?"light":"dark")+".png",ImageFormat.Png);
                    }
                    foreach(var b in all) b.Dispose();
                }
                collector.Update(Metrics.None,1000);
                Check(collector.Read().Volumes==null && collector.History().Length==0,"stop");
            }
        }
    }
}
