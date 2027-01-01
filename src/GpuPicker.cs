using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace CorePair
{
    internal sealed partial class EditorPanel
    {
        private sealed class GpuOption
        {
            public string Key,Label;
            public override string ToString(){return Label;}
        }
        private bool gpuLoading,querying;
        private GraphicsAdapter[] offlineCards;
        private DateTime scanAgain;
        private string gpuList;

        private async void LookupGraphics()
        {
            if(querying || DateTime.UtcNow<scanAgain) return;
            querying=true;
            try {offlineCards=await System.Threading.Tasks.Task.Run(()=>GraphicsAdapters.List());}
            catch(Exception e){Console.Error.WriteLine("GPU picker: "+e.GetType().Name);}
            finally {querying=false;scanAgain=DateTime.UtcNow.AddSeconds(45);}
            if(Root.IsLoaded && Current==1) Preview();
        }
        private void ListGraphics(GraphicsAdapter[] cards)
        {
            var picker=Find<ComboBox>("GpuChoice");
            if(picker.IsDropDownOpen) return;
            if(cards==null && Root.IsLoaded) LookupGraphics();
            cards=cards??offlineCards??new GraphicsAdapter[0];
            string signature=Draft.Adapter+"|"+string.Join(",",cards.Select(a=>a.Id+a.Name));
            if(signature==gpuList) return;
            gpuList=signature;
            var options=new List<GpuOption>{new GpuOption{Key="",Label="Авто  ·  "+
                (cards.Length==0?"Нет доступных видеокарт":cards[0].Name)}};
            foreach(var a in cards.Where(a=>cards.Count(d=>d.Id==a.Id)==1))
                options.Add(new GpuOption{Key=a.Id,Label=a.Caption});
            if(!options.Any(o=>o.Key==Draft.Adapter))
                options.Add(new GpuOption{Key=Draft.Adapter,Label="Выбранная видеокарта недоступна"});
            gpuLoading=true;
            picker.ItemsSource=options;
            picker.SelectedItem=options.First(o=>o.Key==Draft.Adapter);
            gpuLoading=false;
        }
    }
}
