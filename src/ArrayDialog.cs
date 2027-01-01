using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CorePair
{
    // An editor for display overrides only. No disk handle is opened by this UI.
    internal static class ArrayDialog
    {
        private static TextBlock Label(string s,int size=14,bool strong=false)
        {
            return new TextBlock{Text=s,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,6),
                Foreground=new SolidColorBrush(strong?Color.FromRgb(25,41,62):Color.FromRgb(76,93,113))};
        }

        public static void Open(Window owner,Settings draft,Volume[] volumes)
        {
            var dialog=new Window {Owner=owner,Title="CorePair  ·  Тома и RAID",Width=470,
                MaxHeight=Math.Min(670,SystemParameters.WorkArea.Height),SizeToContent=SizeToContent.Height,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Brushes.White,UseLayoutRounding=true,FontFamily=new FontFamily("Segoe UI"),FontSize=14};
            var panel=new StackPanel{Margin=new Thickness(22,16,22,18)};
            dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            panel.Children.Add(Label("Состав тома",20,true));
            panel.Children.Add(Label("Здесь меняется только подпись и набор датчиков в CorePair. Заполнение всегда берётся у выбранного тома.",13));
            panel.Children.Add(Label("Локальный том",14,true));
            var pick=new ComboBox{Height=34,VerticalContentAlignment=VerticalAlignment.Center,
                ItemsSource=volumes.Select(v=>v.Letter+"    "+(v.Layout==""?v.Type:v.Layout)+"    "+
                    (v.Percent.HasValue?v.Percent+"% занято":"")).ToArray()};
            panel.Children.Add(pick);
            var detected=Label("",13);
            panel.Children.Add(detected);
            panel.Children.Add(Label("Тип массива",14,true));
            var mode=new ComboBox{ItemsSource=Settings.LayoutNames,Height=34,VerticalContentAlignment=VerticalAlignment.Center};
            panel.Children.Add(mode);
            var heading=Label("Накопители",14,true);
            panel.Children.Add(heading);
            var list=new StackPanel();
            panel.Children.Add(list);
            var info=Label("",13);
            panel.Children.Add(info);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
            var ok=new Button{Content="Применить",IsDefault=true,Height=34,Width=120,Background=new SolidColorBrush(Color.FromRgb(25,93,184)),
                BorderThickness=new Thickness(0),Foreground=Brushes.White,FontWeight=FontWeights.SemiBold};
            buttons.Children.Add(new Button{Content="Отмена",IsCancel=true,Width=100,Height=34,Margin=new Thickness(0,0,8,0)});
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            var boxes=new Dictionary<DriveSensor,CheckBox>();
            bool loading=false;
            Action refresh=()=>{
                var v=volumes[pick.SelectedIndex];
                bool auto=mode.SelectedIndex==0;
                foreach(var pair in boxes)
                {
                    if(auto) pair.Value.IsChecked=v.Drives.Contains(pair.Key);
                    pair.Value.IsEnabled=!auto && pair.Key.Identity!="";
                }
                heading.Text=auto?"Определено Windows":"Объединить показания в одном виджете";
                info.Text=v.Identity==""?"Windows не сообщает идентификатор тома. Доступно только автоопределение.":
                    draft.HasArray(v) && !draft.Resolve(v).Manual?"Состав изменился. Прежняя привязка отключена.":
                    auto?"Выберите тип вручную, если Windows скрывает состав или уровень массива.":
                    "На панели будет самая высокая доступная температура. В карточке — показания каждого диска.";
                ok.IsEnabled=v.Identity!="";
                mode.IsEnabled=v.Identity!="";
            };
            pick.SelectionChanged+=delegate{
                var v=volumes[pick.SelectedIndex];
                var shown=draft.Resolve(v);
                detected.Text=v.Drives.Length==0?"Состав недоступен":
                    "Авто  ·  "+string.Join("  +  ",v.Drives.Select(d=>"Диск "+d.Number+"  "+d.Kind));
                loading=true;
                mode.SelectedItem=shown.Manual?shown.Layout:Settings.LayoutNames[0];
                boxes.Clear();list.Children.Clear();
                foreach(var d in v.Candidates)
                {
                    var box=new CheckBox{Content="Диск "+d.Number+"    "+d.Kind+"    "+(d.Degrees.HasValue?d.Degrees+" °C":"—"),
                        IsChecked=shown.Drives.Contains(d),Margin=new Thickness(0,4,0,6),VerticalContentAlignment=VerticalAlignment.Center};
                    boxes[d]=box;
                    list.Children.Add(box);
                }
                loading=false;refresh();
            };
            mode.SelectionChanged+=delegate{if(!loading)refresh();};
            ok.Click+=delegate{
                try
                {
                    draft.Associate(volumes[pick.SelectedIndex],(string)mode.SelectedItem,
                        boxes.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray());
                    dialog.DialogResult=true;
                }
                catch(InvalidOperationException ex) {info.Text=ex.Message;}
            };
            pick.SelectedIndex=Math.Max(0,Array.FindIndex(volumes,v=>v.Drives.Length>1 || draft.HasArray(v)));
            dialog.ShowDialog();
        }
    }
}
