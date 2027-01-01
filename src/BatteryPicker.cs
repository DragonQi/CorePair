using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace CorePair
{
    internal sealed partial class EditorPanel
    {
        private BatteryDevice[] cachedBatteries;
        private bool loadingBatteries;
        private DateTime batteryRetry;
        private string deviceSignature;
        private async void LoadBatteries()
        {
            if(DateTime.UtcNow<batteryRetry) return;
            loadingBatteries=true;
            try {cachedBatteries=await System.Threading.Tasks.Task.Run(()=>BatteryData.Read());}
            catch(Exception e) {Console.Error.WriteLine("Battery list: "+e.GetType().Name);}
            finally {loadingBatteries=false;batteryRetry=DateTime.UtcNow.AddSeconds(30);}
            if(Root.IsLoaded && Current==Devices.Wireless) Preview();
        }

        private void ListBatteries(BatteryDevice[] devices)
        {
            bool cards=Draft.Get(Devices.Wireless,"HoverEnabled")==1;
            var list=Find<Panel>("BatteryList");
            string signature=cards+"|"+string.Join("|",devices.Select(d=>d.Id+" "+d.Name+" "+d.Via+" "+d.Connected+" "+d.Asleep));
            if(deviceSignature==signature) return;
            deviceSignature=signature;
            list.Children.Clear();
            if(devices.Length==0)
            {
                list.Children.Add(new TextBlock{Text="BatteryHub пока не передал данные об устройствах.",Foreground=Brush("#526580"),Margin=new Thickness(0,5,0,3)});
                return;
            }
            var delays=new[]{0}.Concat(Choices("Hover")).ToArray();
            foreach(var d in devices)
            {
                var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
                var delay=new ComboBox{ItemsSource=delays.Select(n=>n==0?"Общая":n+" мс").ToArray(),
                    Width=109,SelectedIndex=Array.IndexOf(delays,Draft.BatteryDelay(d)),ToolTip="Задержка карточки"};
                var enabled=new CheckBox{Content="Наведение",IsChecked=Draft.BatteryCard(d),Padding=new Thickness(5,0,0,0),
                    Width=120,VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
                var label=new TextBlock{Text=d.Name,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold,
                    MaxWidth=255,Foreground=Brush("#203654")};
                var show=new CheckBox{Content=label,IsChecked=Draft.BatterySelected(d),VerticalAlignment=VerticalAlignment.Center,
                    VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(6,0,0,0),ToolTip=d.Type+" · "+d.Name+" · "+d.Via};
                string state=!d.Connected?"Отключено":d.Asleep?"Спящий режим":d.Via==""?d.Type:d.Via;
                var via=new TextBlock{Text=state,VerticalAlignment=VerticalAlignment.Center,Width=155,Margin=new Thickness(8,0,8,0),
                    TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brush("#526580"),FontSize=12};
                AutomationProperties.SetName(show,"Показывать на панели "+d.Name);
                AutomationProperties.SetName(enabled,"Подсветка и карточка "+d.Name);
                AutomationProperties.SetName(delay,"Задержка карточки "+d.Name);
                Action update=()=>{
                    enabled.IsEnabled=cards && show.IsChecked==true;
                    delay.IsEnabled=enabled.IsEnabled && enabled.IsChecked==true;
                };
                Action changed=()=>{
                    if(delay.SelectedIndex<0) return;
                    Draft.EditBattery(d,show.IsChecked==true,enabled.IsChecked==true,delays[delay.SelectedIndex]);
                    update();
                    cancelCard();
                    Preview();
                };
                update();
                show.Click+=delegate{changed();};
                enabled.Click+=delegate{changed();};
                delay.SelectionChanged+=delegate{changed();};
                foreach(FrameworkElement element in new FrameworkElement[]{delay,enabled,via})
                {
                    DockPanel.SetDock(element,Dock.Right);
                    row.Children.Add(element);
                }
                row.Children.Add(show);
                list.Children.Add(row);
            }
        }
    }
}
