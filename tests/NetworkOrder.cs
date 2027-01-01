using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;

namespace CorePair
{
    internal static partial class Tests
    {
        private static void NetworkTests()
        {
            var net=new Network();
            var s=new Sample();
            long clock=0;
            Action<double,ulong,ulong,ulong> tick=(seconds,id,rx,tx)=>{
                clock+=(long)(seconds*Stopwatch.Frequency);
                var table=new Dictionary<ulong,Network.Row>();
                if(id!=0) table[id]=new Network.Row{Luid=id,Received=rx,Sent=tx};
                net.Update(table,clock,1500,ref s);
            };
            tick(1,1,1,100); Check(s.Down==null && s.Up==null,"network warmup");
            tick(1.5,1,301,160); Check(s.Down==200 && s.Up==40,"actual elapsed time");
            tick(.5,1,301,160); Check(s.Down==0 && s.Up==0,"idle");
            tick(1,2,40000,72000); Check(s.Down==null,"new LUID");
            tick(1,2,30,0); Check(s.Down==null,"reset");
            tick(1,2,50,10); Check(s.Down==20 && s.Up==10,"reset recovered");
            tick(0,2,90,90); Check(s.Down==null,"no elapsed time");
            tick(10,2,1000,1000); Check(s.Down==null,"suspend");
            net.Reset(); tick(1,2,2000,2000); Check(s.Down==null,"resume");
            tick(1,0,0,0); Check(s.Up==null,"offline");
            tick(1,2,5000,5000); Check(s.Down==null,"reconnect");
            net.Update(null,clock,1500,ref s); tick(1,2,5500,5600); Check(s.Down==null,"missing table");
            net.Update(new Dictionary<ulong,Network.Row>{{2,new Network.Row{Received=5550,Sent=5650}},
                {3,new Network.Row{Received=1200,Sent=100}}},clock+=Stopwatch.Frequency,1500,ref s);
            Check(s.Down==50 && s.Up==50,"new adapter baseline");
            net.Update(new Dictionary<ulong,Network.Row>{{2,new Network.Row{Received=5600,Sent=5680}},
                {3,new Network.Row{Received=1300,Sent=200}}},clock+=Stopwatch.Frequency,1500,ref s);
            Check(s.Down==150 && s.Up==130,"physical sum");
            foreach(byte flags in new byte[]{0,1,2,3,5})
            foreach(uint type in new uint[]{6,24,71,131})
            foreach(uint status in new uint[]{1,2})
                Check(new Network.Row{Flags=flags,Type=type,Status=status}.Active==
                    ((flags==1 || flags==5) && (type==6 || type==71) && status==1),"hardware filter");
            string unit;
            double?[] rates={null,0,1023,1024,56320,971776,1258291,117440512,5368709120,double.PositiveInfinity};
            string[] texts={"—","0Б/с","1023Б/с","1,0КБ/с","55,0КБ/с","949КБ/с","1,2МБ/с","112МБ/с","5,0ГБ/с","—"};
            for(int i=0;i<rates.Length;i++) Check(Network.Format(rates[i],out unit)+unit==texts[i],"rate "+rates[i]);
            Write(Legacy);
            var cfg=new Settings(Run).Copy();
            foreach(string font in Fonts.Names())
            foreach(int weight in new[]{400,600,700})
            {
                cfg.EditFont(3,font);cfg.Edit(3,"Weight",weight);
                cfg.Edit(3,"Rows",weight==600?1:2);
                using(var a=Renderer.Draw(cfg,Example,72,1.5f,true,0,"net"))
                using(var b=Renderer.Draw(cfg,new Sample{Down=1023,Up=1048575},72,1.5f,true,0,"net"))
                {
                    Check(a.Size==b.Size && !Changes(a,b).IsEmpty,"network font "+font);
                    Check(Enumerable.Range(0,72).All(y=>a.GetPixel(a.Width-1,y).A==0 && b.GetPixel(b.Width-1,y).A==0),"right edge "+font);
                }
            }
            Console.WriteLine("Network: counters, elapsed time, adapters, filters, disconnection, formatting, widths OK.");
        }

        private static void LiveNetwork()
        {
            var net=new Network();
            var s=new Sample();
            var rows=Network.Counters();
            if(rows==null || rows.Count==0) {Console.WriteLine("Network: no active physical adapter");return;}
            Console.WriteLine("Physical network adapters: "+rows.Count);
            net.Read(ref s,1000);
            Check(s.Down==null,"real baseline");
            for(int i=0;i<3;i++)
            {
                Thread.Sleep(1000);
                net.Read(ref s,1000);
                Check((s.Down==null && s.Up==null) || (s.Down>=0 && s.Up>=0),"Windows network");
                Console.WriteLine("RX {0}, TX {1} B/s",s.Down,s.Up);
            }
        }

        private static void PlacementTests()
        {
            const string v2="Schema=2\nShowCpu=1\nShowGpu=1\nShowRam=1\nWidgetGap=4\nInterval=1500\n"+
                "gpu.Weight=400\nram.Weight=400\ncpu.Font=Bahnschrift\ngpu.Font=Bahnschrift\nram.Font=Consolas\n"+
                "place.Sensors/corepair:cpu.TaskbarOffsetY=4294967294\nplace.Widgets/#2/Sensors/corepair:ram.WidgetLeft=2\n";
            Write(v2);
            var cfg=new Settings(Run);
            Check(cfg.Get(3,"Weight")==400 && cfg.FontName(3)=="Bahnschrift" && cfg.FontName(2)=="Consolas" &&
                cfg["ShowNet"]==1 && cfg["Schema"]==5,"schema 2 upgrade");
            var initial=File.ReadAllText(Ini);
            var panel=new EditorPanel(cfg.Copy(),()=>Example,3,true);
            Action<string> click=name=>((Button)panel.Root.FindName(name)).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            click("Earlier");
            Check(panel.Draft.Order[2]=="net" && panel.Current==3 && !panel.Draft.Order.SequenceEqual(cfg.Order),"preview order");
            Check(((Panel)panel.Root.FindName("Strip")).Children[2].GetValue(System.Windows.FrameworkElement.ToolTipProperty).ToString()==Devices.Names[3],"preview image moved");
            click("Later"); Check(panel.Draft.Order.SequenceEqual(cfg.Order),"reverse");
            click("Earlier"); click("Cancel");
            Check(File.ReadAllText(Ini)==initial,"cancel order");
            int count=0;
            foreach(string a in Devices.Keys)
            foreach(string b in Devices.Keys.Where(k=>k!=a))
            foreach(string c in Devices.Keys.Where(k=>k!=a && k!=b))
            foreach(string d in Devices.Keys.Where(k=>k!=a && k!=b && k!=c))
            foreach(string e in Devices.Keys.Where(k=>k!=a && k!=b && k!=c && k!=d))
            {
                var wanted=new[]{a,b,c,d,e,Devices.Keys.Single(k=>k!=a && k!=b && k!=c && k!=d && k!=e)};
                cfg=new Settings(Run);
                var baseline=cfg.Copy();
                var draft=cfg.Copy();
                for(int i=0;i<5;i++)
                    while(Array.IndexOf(draft.Order,wanted[i])>i)
                        Check(draft.Move(Devices.Index(wanted[i]),-1),"left");
                bool changed=cfg.Apply(cfg.Copy(),draft);
                var loaded=new Settings(Run);
                Check(changed==!wanted.SequenceEqual(Devices.Keys) && loaded.Order.SequenceEqual(wanted),"saved order");
                Check(loaded.Raw("place.Widgets/#2/Sensors/corepair:ram.WidgetLeft")=="2" &&
                    loaded.Raw("place.Sensors/corepair:cpu.TaskbarOffsetY")=="4294967294","height/secondary monitor");
                if(changed)
                {
                    Check(!File.ReadAllText(Ini).Contains("TaskbarOffset="),"no synthetic host coordinates");
                    loaded.Set("ShowNet","0");
                    Check(loaded.Visible==(Metrics.Cpu|Metrics.Gpu|Metrics.Ram|Metrics.Disks) && loaded.Order.SequenceEqual(wanted),"hide by key");
                    loaded.Set("ShowNet","1");
                    Check(loaded.Apply(loaded.Copy(),baseline) && new Settings(Run).Order.SequenceEqual(baseline.Order),"return to original");
                }
                foreach(int mask in Enumerable.Range(0,64))
                foreach(double dpi in new[]{1.0,1.25,1.5,2.0,3.0})
                {
                    var visible=Devices.Keys.Where(k=>(mask & (1<<Devices.Index(k)))!=0).ToList();
                    var target=wanted.Where(visible.Contains).ToArray();
                    for(int step=0;step<=15;step++)
                    {
                        int x=0;
                        var slots=visible.Select(k=>{
                            int w=(int)(dpi*(k=="net"?95:k=="ram"?70:63));
                            var slot=new TaskbarOrder.Slot{Key=k,Left=x,Right=x+w};
                            x+=w+1;
                            return slot;
                        }).ToArray();
                        var key=TaskbarOrder.Next(slots,target,(int)(10*dpi));
                        if(key==null) break;
                        int index=visible.IndexOf(key);
                        Check(index>0,"adjacent move by key");
                        visible.RemoveAt(index); visible.Insert(index-1,key);
                    }
                    Check(visible.SequenceEqual(target),"visible permutation at DPI");
                }
                count++;
            }
            Check(count==720,"permutations");
            var guarded=new[]{
                new TaskbarOrder.Slot{Key="ram",Left=0,Right=104},
                new TaskbarOrder.Slot{Key="",Left=105,Right=170},
                new TaskbarOrder.Slot{Key="net",Left=171,Right=313}
            };
            bool refused=false;
            try {TaskbarOrder.Next(guarded,new[]{"net","ram"},15);}
            catch(InvalidOperationException) {refused=true;}
            Check(refused,"foreign neighbour protected");
            Write(v2);
            cfg=new Settings(Run);
            var move=cfg.Copy();
            move.Move(0,1);
            cfg.Set("place.Sensors/corepair:cpu.WidgetLeft","4");
            bool conflict=false;
            try { cfg.Apply(move.Copy(),move); } catch(InvalidOperationException) { conflict=true; }
            Check(!conflict && cfg["place.Sensors/corepair:cpu.WidgetLeft"]==4,"unchanged draft");
            Write(v2);
            cfg=new Settings(Run);
            var orig=cfg.Copy();
            cfg.Set("place.Sensors/corepair:cpu.WidgetLeft","4");
            try { cfg.Apply(orig,move); } catch(InvalidOperationException) { conflict=true; }
            Check(conflict && cfg["place.Sensors/corepair:cpu.WidgetLeft"]==4,"concurrent drag");
            cfg.Set("Lock","1"); Check(!cfg.Copy().Move(3,-1),"locked");
            cfg.Set("Lock","0"); cfg.Set("floats","corepair:net=1,2");
            Check(!cfg.Copy().Move(3,-1),"floating");
            Console.WriteLine("All 720 orders, stable switches, host position round trip and conflicts OK.");
        }
    }
}
