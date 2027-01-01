using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CorePair
{
    internal static partial class Tests
    {
        private static void VisibilityTests()
        {
            Write("Schema=2\nShowCpu=0\nShowGpu=0\nShowRam=0\n");
            Check(new Settings(Run).Visible==Metrics.None,"upgrade with all hidden");
            Write("Schema=2\nShowCpu=1\nShowGpu=1\nShowRam=1\nShowNet=0\n");
            Check(new Settings(Run)["ShowNet"]==0,"keep explicitly hidden");
            const string setup="Schema=3\nWidgetOrder=cpu,gpu,net,ram\nEditWidgets=1\nOpenEditor=3\n"+
                "place.Sensors/corepair:net.TaskbarOffset=193\ncpu.Fields=1\ngpu.Fields=1\n";
            for(int mask=0;mask<64;mask++)
            {
                Write(setup+string.Join("",Enumerable.Range(0,6).Select(i=>Devices.Switches[i]+"="+((mask>>i)&1)+"\n")));
                var cfg=new Settings(Run);
                string stable=File.ReadAllText(Ini);
                Check(!stable.Contains("EditWidgets") && !stable.Contains("OpenEditor"),"discard old commands");
                var panel=new EditorPanel(cfg.Copy(),()=>Example,2,true,current:cfg.Copy);
                int hits=0;
                Action<int> open=tab=>{hits++; if(tab>=0)panel.Select(tab);};
                panel.Draft.Edit(3,"Color",7);
                foreach(var command in new[]{"configure","set OpenEditor 0","set OpenEditor 0"})
                    Check(Program.Navigate(command,open) && panel.Current==2,"focus existing draft");
                for(int i=0;i<Devices.Keys.Length;i++)
                {
                    string key=Devices.Keys[i];
                    bool off=(mask&(1<<i))==0;
                    Check(Program.Navigate("set OpenEditor "+(i+1),open) && panel.Current==i,"dropdown target");
                    Check(Program.Navigate("press "+key+" 0 1 1 100 1.5",open) && panel.Current==i,"active area by key");
                    int ordinal=Array.IndexOf(cfg.Order,key);
                    var tab=(Button)((Panel)panel.Root.FindName("Tabs")).Children[ordinal];
                    var mark=(TextBlock)((Panel)tab.Content).Children[1];
                    Check(mark.Visibility==(off?Visibility.Visible:Visibility.Collapsed),"hidden indicator");
                    using(var preview=Renderer.Preview(cfg,Example,72,1.5f,true,key))
                    using(var actual=Renderer.Draw(cfg,Example,72,1.5f,true,0,key))
                        Check(preview!=null && (actual==null)==off,"preview independent of strip visibility");
                    Check(!Program.Navigate("set "+Devices.Switches[i]+" 1",open),"switch is not a navigation command");
                }
                foreach(var bad in new[]{"set EditWidgets 1","set EditWidgets 0","set OpenEditor 7","set OpenEditor -1",
                    "set OpenEditor invalid","press other 0 1 1 100 1.5","press net"})
                    Check(Program.Navigate(bad,open),"retired or invalid action consumed");
                Check(hits==15 && panel.Draft.Get(3,"Color")==7 && File.ReadAllText(Ini)==stable,"navigation without state change");
                bool cancelled=false;
                panel.Dismiss=()=>cancelled=true;
                ((Button)panel.Root.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(cancelled && File.ReadAllText(Ini)==stable,"cancel preserves state");
                panel=new EditorPanel(cfg.Copy(),()=>Example,3,true,current:cfg.Copy);
                panel.Draft.Edit(3,"Color",6);
                if(mask!=0) cfg.Set("ShowGpu",(mask&2)==0?"1":"0");
                panel.Select(1);
                var b=(Button)((Panel)panel.Root.FindName("Tabs")).Children[1];
                Check(((TextBlock)((Panel)b.Content).Children[1]).Visibility==(cfg["ShowGpu"]==1?Visibility.Collapsed:Visibility.Visible),
                    "live switch reflected on open editor");
                panel.Accept=()=>cfg.Apply(panel.Original,panel.Draft);
                ((Button)panel.Root.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var reload=new Settings(Run);
                Check(reload.Get(3,"Color")==6 && reload.Raw("WidgetOrder")=="cpu,gpu,net,ram,disks,wireless" &&
                      reload["place.Sensors/corepair:net.TaskbarOffset"]==193,"save hidden style and reload");
                for(int i=0;i<Devices.Keys.Length;i++)
                    Check(reload[Devices.Switches[i]]==((mask==0?0:mask^2)>>i&1),"concurrent visibility persisted independently");
            }

            Write(setup+"ShowCpu=1\nShowGpu=1\nShowNet=1\nShowRam=1\n");
            var user=new Settings(Run);
            for(int i=0;i<5;i++)
            {
                var old=user.Copy();
                var draft=old.Copy();
                Check(draft.Move(3,i%2==0?1:-1),"swap network");
                user.Set("place.Sensors/corepair:net.WidgetFreeX",(i%2==0?"4294967201":"4294967099"));
                Check(user.Apply(old,draft,true) && user.Order[i%2==0?3:2]=="net","native position reply during save");
                var again=new EditorPanel(user.Copy(),()=>Example,3,true);
                Check(again.Original.Order.SequenceEqual(draft.Order) && new Settings(Run).Order.SequenceEqual(draft.Order),
                    "reopen immediately and on restart");
            }
            user.Set("ShowGpu","0");
            user.FollowPanel(new[]{"net","cpu","ram"});
            Check(new Settings(Run).Raw("WidgetOrder")=="net,gpu,cpu,ram,disks,wireless","manual move preserves hidden slot");

            Write(setup+"ShowCpu=0\nShowGpu=0\nShowNet=0\nShowRam=0\n");
            Session((child,map)=>{
                child.StandardInput.WriteLine("set EditWidgets 1");
                child.StandardInput.WriteLine("set OpenEditor 9");
                Check(Talk(child,"set ShowNet 1")["widgets"][0]["key"]=="net","no output from retired or invalid actions");
                Check(Talk(child,"set ShowRam 1")["widgets"][1]["key"]=="ram","logical order in announcements");
                Check(Talk(child,"set ShowNet 0")["widgets"][0]["key"]=="ram","hide independent key");
            },0);
            Session((child,map)=>Check(Talk(child,"set ShowRam 0")["widgets"].Length==0,"restart retains switches"),1);
            Console.WriteLine("64 visibility combinations, repeat entry, cancel, host changes, hidden save, manual drag, reopen and restart OK.");
        }
    }
}
