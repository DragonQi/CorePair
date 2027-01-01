using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CorePair
{
    internal static partial class Tests
    {
        private static void CardOptionTests()
        {
            Write("Schema=4\nShowCpu=1\nShowGpu=1\nShowRam=1\nShowNet=1\nShowDisks=1\ncpu.Hover=0\ngpu.Hover=700\nnet.Hover=broken\n");
            var cfg=new Settings(Run);
            Check(cfg.CardDelay(0,null)==0 && cfg.Get(0,"Hover")==350 && cfg.CardDelay(1,null)==700 &&
                  cfg.CardDelay(2,null)==350 && cfg.CardDelay(3,null)==350,"legacy off, missing and malformed");
            var before=File.ReadAllText(Ini);
            var volumes=Enumerable.Range(0,3).Select(i=>new Volume{Identity=(22+i).ToString("X32"),
                Letter=((char)('R'+i))+":",Total=100,Free=12}).ToArray();
            var data=new Sample{Volumes=volumes};
            var panel=new EditorPanel(cfg.Copy(),()=>data,4,true);
            var size=new System.Windows.Size(818,760);
            panel.Root.Measure(size); panel.Root.Arrange(new Rect(size));panel.Root.UpdateLayout();
            Check(((ScrollViewer)panel.Root.FindName("Area")).ScrollableHeight==0,"card controls fit at 150%");
            var list=(WrapPanel)panel.Root.FindName("VolumeCards");
            Check(list.Children.Count==3,"each volume has a card");
            Action<CheckBox> toggle=box=>{
                box.IsChecked=!box.IsChecked;
                box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            };
            var box2=(CheckBox)((StackPanel)list.Children[1]).Children[0];
            var delay2=(ComboBox)((StackPanel)list.Children[1]).Children[1];
            delay2.SelectedIndex=4;
            toggle(box2);
            Check(!delay2.IsEnabled && panel.Draft.VolumeDelay(volumes[1])==1000 &&
                panel.Draft.CardDelay(4,volumes[1])==0 && panel.Draft.CardDelay(4,volumes[2])==350 &&
                panel.Draft.PanelVolumes(volumes).Length==3,"independent delays and switches");
            toggle((CheckBox)panel.Root.FindName("CardEnabled"));
            Check(panel.Draft.CardDelay(4,volumes[2])==0,"disk master off");
            toggle((CheckBox)panel.Root.FindName("CardEnabled"));
            Check(panel.Draft.CardDelay(4,volumes[1])==0 && panel.Draft.CardDelay(4,volumes[0])==350,"master does not overwrite choices");
            panel.Select(1);
            toggle((CheckBox)panel.Root.FindName("CardEnabled"));
            Check(panel.Draft.Get(1,"Hover")==700 && panel.Draft.CardDelay(1,null)==0,"keep GPU delay");
            ((Button)panel.Root.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(before==File.ReadAllText(Ini),"discard card draft");
            cfg.Apply(panel.Original,panel.Draft);
            cfg=new Settings(Run);
            var moved=new Volume{Identity=volumes[1].Identity,Letter="X:"};
            var replacement=new Volume{Identity=999.ToString("X32"),Letter=volumes[1].Letter};
            Check(cfg.CardDelay(4,moved)==0 && cfg.VolumeDelay(moved)==1000 && cfg.CardDelay(4,replacement)==350 &&
                cfg.Visible==(Metrics.All & ~Metrics.Wireless) && cfg.AllVolumes,"restart and remount");
            var d=cfg.Copy();
            d.Edit(1,"HoverEnabled",1);
            d.SetVolumeCard(moved,true,d.VolumeDelay(moved));
            cfg.Apply(cfg.Copy(),d);
            cfg=new Settings(Run);
            Check(cfg.CardDelay(1,null)==700 && cfg.CardDelay(4,moved)==1000 && cfg.CardDelay(0,null)==0 &&
                cfg.CardDelay(4,volumes[0])==350,"restore independent delays");
            for(int id=0;id<Devices.Keys.Length;id++)
            {
                d=cfg.Copy();
                int original=d.Get(id,"Hover");
                d.Edit(id,"HoverEnabled",0);
                Check(d.CardDelay(id,null)==0 && d.Visible==cfg.Visible,"disable only card");
                d.Edit(id,"HoverEnabled",1);
                Check(d.CardDelay(id,null)==original,"enable only card");
            }
        }
        private static void SelectionTests()
        {
            Write("Schema=4\nWidgetOrder=disks,net,cpu,gpu,ram\nShowDisks=1\nShowCpu=1\ndisks.Marks=1\n");
            var cfg=new Settings(Run);
            var volumes=Enumerable.Range(0,9).Select(i=>new Volume{
                Identity=(i+11).ToString("X32"),Letter=((char)('J'+i))+":",Total=100,Free=(ulong)(i+11),
                Layout=i==2?"RAID 0":"",Drives=new[]{new DriveSensor{Number=20+i,Type="SSD",Degrees=38+i}}}).ToArray();
            Check(cfg.AllVolumes && cfg.PanelVolumes(null).Length==0 && cfg.PanelVolumes(volumes).Length==9,"all dynamic");
            foreach(int count in new[]{0,1,2,4,9})
            {
                var data=new Sample{Volumes=volumes.Take(count).ToArray()};
                var ui=new EditorPanel(cfg.Copy(),()=>data,4,true);
                var list=(WrapPanel)ui.Root.FindName("VolumeList");
                var size=new System.Windows.Size(818,666);
                ui.Root.Measure(size); ui.Root.Arrange(new Rect(size));ui.Root.UpdateLayout();
                Check(list.Children.OfType<CheckBox>().Count()==count,"volume checkboxes");
                Check(list.Children.OfType<CheckBox>().All(c=>c.ActualWidth>40 && c.ActualWidth<list.ActualWidth),"wrapped list");
                using(var strip=Renderer.Draw(cfg,data,72,1.5f,true,0,"disks"))
                using(var preview=Renderer.Preview(cfg,data,72,1.5f,true,"disks"))
                    Check(strip.Size==preview.Size && strip.Width>0,"dynamic size");
            }
            var subset=volumes.Take(3).ToArray();
            var before=File.ReadAllText(Ini);
            var panel=new EditorPanel(cfg.Copy(),()=>new Sample{Volumes=subset},4,true);
            Action<int> click=index=>{
                var box=(CheckBox)((WrapPanel)panel.Root.FindName("VolumeList")).Children[index];
                box.IsChecked=!box.IsChecked;
                box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            };
            click(1);
            Check(panel.Draft.PanelVolumes(subset).SequenceEqual(new[]{subset[0],subset[2]}) && cfg.AllVolumes,"draft subset");
            using(var pair=Renderer.Preview(panel.Draft,new Sample{Volumes=subset},72,1.5f,true,"disks"))
            {
                click(0);
                using(var single=Renderer.Preview(panel.Draft,new Sample{Volumes=subset},72,1.5f,true,"disks"))
                    Check(pair.Width==single.Width*2,"no reserved space");
            }
            click(2);
            Check(panel.Draft.PanelVolumes(subset).Single()==subset[2],"reject empty selection");
            ((Button)panel.Root.FindName("Cancel")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(File.ReadAllText(Ini)==before,"cancel selection");
            cfg.Apply(panel.Original,panel.Draft);
            cfg.Set("ShowDisks","0");cfg=new Settings(Run);
            Check(cfg.ForWidget("disks")==Metrics.None && cfg.PanelVolumes(volumes).Single()==subset[2],"off and restart");
            cfg.Set("ShowDisks","1");
            var replacement=new Volume{Letter=subset[2].Letter,Identity="FF".PadLeft(32,'0')};
            subset[2].Letter="Z:";
            Check(cfg.PanelVolumes(new[]{replacement}).Length==0,"letter reused by another device");
            Check(cfg.PanelVolumes(volumes.Concat(new[]{replacement}).ToArray()).Single().Letter=="Z:","letter changed");
            var absent=new EditorPanel(cfg.Copy(),()=>new Sample{Volumes=new[]{replacement}},4,true);
            var boxes=((WrapPanel)absent.Root.FindName("VolumeList")).Children.OfType<CheckBox>().ToArray();
            Check(boxes.Length==2 && boxes[1].IsChecked==true && boxes[1].Content.ToString().Contains("недоступен"),"missing");
            var draft=cfg.Copy();
            Check(draft.ToggleVolume(subset[0].Identity,true,subset) && draft.ToggleVolume(subset[1].Identity,true,subset) &&
                !draft.AllVolumes && draft.PanelVolumes(volumes).Length==3,"explicit list ignores new media");
            draft.SelectAllVolumes();
            cfg.Apply(cfg.Copy(),draft);
            Check(new Settings(Run).PanelVolumes(volumes).Length==9,"restore auto");
            foreach(int count in new[]{1,2,3,5,9})
            {
                var available=volumes.Take(count).ToArray();
                for(int mask=1;mask<(1<<count);mask++)
                {
                    draft=cfg.Copy();
                    for(int i=0;i<count;i++) if((mask&(1<<i))==0) draft.ToggleVolume(available[i].Identity,false,available);
                    var selected=draft.PanelVolumes(available);
                    Check(selected.SequenceEqual(available.Where((v,k)=>(mask&(1<<k))!=0)),"filter");
                    for(int i=0;i<selected.Length;i++)
                    {
                        var target=new Hover.Target{Id=4,Bounds=new Rectangle(-500,1000,selected.Length*97,72)};
                        Hover.SelectVolume(target,selected,-500+97*i+48);
                        Check(target.Volume==selected[i],"no wrong card after selection");
                    }
                }
            }
            Console.WriteLine("Selection, 0 to 9 volumes, drive letter changes, replacement, hidden group, restart and hit tests OK.");
        }
    }
}
