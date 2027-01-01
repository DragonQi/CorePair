using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CorePair
{
    internal sealed partial class EditorPanel
    {
        private readonly Action cancelCard;
        private string displayed;
        private Volume[] offline;
        private bool lookup;
        private DateTime retry;
        private async void LoadChoices()
        {
            if(DateTime.UtcNow<retry) return;
            lookup=true;
            try
            {
                offline=await System.Threading.Tasks.Task.Run(()=>Storage.Read(new Volume[0]));
            }
            catch(Exception e) {Console.Error.WriteLine("Volume choices: "+e.GetType().Name);}
            finally {lookup=false;retry=DateTime.UtcNow.AddSeconds(15);}
            if(Root.IsLoaded && Current==4) Preview();
        }
        private void ListVolumes(Volume[] available)
        {
            var list=Find<Panel>("VolumeList");
            var picked=Draft.PickedVolumes();
            var shown=available.Select(Draft.Resolve).ToArray();
            string signature=Draft.Raw("PanelVolumes")+"|"+string.Join(",",shown.Select(v=>v.Identity+v.Letter+v.Badge));
            if(signature==displayed) return;
            displayed=signature;
            list.Children.Clear();
            Find<Button>("AllVolumes").IsEnabled=!Draft.AllVolumes;
            foreach(var v in shown)
            {
                bool identified=v.Identity!="" && shown.Count(t=>v.Identity==t.Identity)==1;
                AddVolume(list,available,v.Identity,v.Letter+"  "+v.Badge,Draft.AllVolumes || picked.ContainsKey(v.Identity),
                    identified,false);
            }
            foreach(var item in picked.Where(p=>!shown.Any(v=>v.Identity==p.Key)))
                AddVolume(list,available,item.Key,item.Value+"  ·  недоступен",true,true,true);
            if(list.Children.Count==0)
                list.Children.Add(new TextBlock{Text="Нет доступных томов",Foreground=Brush("#526580")});
        }
        private string displayedCards;
        private void ListVolumeCards(Volume[] selected)
        {
            var list=Find<Panel>("VolumeCards");
            string signature=string.Join(",",selected.Select(v=>v.Identity+"@"+v.Letter));
            if(signature==displayedCards) return;
            displayedCards=signature;
            list.Children.Clear();
            if(selected.Length==0)
            {
                list.Children.Add(new TextBlock{Text="Нет доступных выбранных томов",Foreground=Brush("#526580")});
                return;
            }
            var delays=new[]{0}.Concat(Choices("Hover")).ToArray();
            foreach(var v in selected)
            {
                bool identified=v.Identity.Length==32 && v.Identity.All(Uri.IsHexDigit) && selected.Count(t=>v.Identity==t.Identity)==1;
                var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,2,16,2),IsEnabled=identified};
                var box=new CheckBox{Content=v.Letter,IsChecked=Draft.VolumeCardEnabled(v),
                    VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                    FontWeight=FontWeights.SemiBold,Foreground=Brush("#203654"),Padding=new Thickness(4,1,8,1)};
                var delay=new ComboBox{Width=104,ItemsSource=delays.Select(n=>n==0?"Общая":n+" мс").ToArray(),
                    SelectedIndex=Array.IndexOf(delays,Draft.VolumeDelay(v)),IsEnabled=box.IsChecked==true};
                System.Windows.Automation.AutomationProperties.SetName(box,"Карточка при наведении "+v.Letter);
                System.Windows.Automation.AutomationProperties.SetName(delay,"Задержка карточки "+v.Letter);
                row.ToolTip=identified?"Подсветка и карточка "+v.Letter+". Видимость на панели задаётся выше.":
                    "Нет уникального идентификатора. Для этого тома действуют общие настройки наведения.";
                ToolTipService.SetShowOnDisabled(row,true);
                box.Click+=delegate{
                    bool enabled=box.IsChecked==true;
                    Draft.SetVolumeCard(v,enabled,Draft.VolumeDelay(v));
                    delay.IsEnabled=enabled;
                    cancelCard();
                };
                delay.SelectionChanged+=delegate{
                    if(delay.SelectedIndex>=0) Draft.SetVolumeCard(v,box.IsChecked==true,delays[delay.SelectedIndex]);
                };
                row.Children.Add(box);
                row.Children.Add(delay);
                list.Children.Add(row);
            }
        }
        private void AddVolume(Panel panel,Volume[] available,string identity,string title,bool selected,bool enabled,bool missing)
        {
            var box=new CheckBox{Content=title,IsChecked=selected,IsEnabled=enabled,
                Foreground=Brush(missing?"#925214":"#203654"),FontWeight=FontWeights.SemiBold,
                VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(5,2,6,2),MinHeight=30,
                Margin=new Thickness(0,0,10,0),
                ToolTip=missing?"Последняя известная буква. При подключении том вернётся в список.":
                    !enabled?"Windows не сообщает уникальный идентификатор. Доступен в режиме «Показать все».":
                    "Показывать на панели  ·  "+title};
            ToolTipService.SetShowOnDisabled(box,true);
            box.Click+=delegate{
                if(!Draft.ToggleVolume(identity,box.IsChecked==true,available))
                {
                    box.IsChecked=selected;
                    Find<TextBlock>("Status").Text="Оставьте хотя бы один том. Для скрытия всех выключите «Диски» в BatteryHub.";
                    return;
                }
                cancelCard();
                Update();
            };
            panel.Children.Add(box);
        }
    }
}
