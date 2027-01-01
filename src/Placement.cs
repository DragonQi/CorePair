using System;
using System.Collections.Generic;
using System.Linq;

namespace CorePair
{
    // BatteryHub v3.1 keeps a separate placement for each persistent key.
    // The global sensor order and the manifest are owned by the host.
    internal sealed partial class Settings
    {
        private const string Place="place.Sensors/corepair:";
        private const string Backup="Original.";
        private const string OrderKey="WidgetOrder";
        private static readonly string[] Horizontal={"WidgetLeft","WidgetDock","WidgetFreeX","TaskbarOffset"};

        private int Coordinate(string key,string name)
        {
            uint number;
            return uint.TryParse(Raw(Place+key+"."+name),out number)?unchecked((int)number):0;
        }
        // Positive offsets count from the left. Negative ones count from the clock.
        private int Anchor(string key)
        {
            int side=Coordinate(key,"WidgetLeft");
            if(side!=4) return side>=0 && side<=3 ? side : -1;
            switch(Coordinate(key,"WidgetDock"))
            {
                case 0: return Coordinate(key,"WidgetFreeX")<0 ? 0 : 1;
                case 3: return 2;
                case 4: return 3;
                default: return -1;
            }
        }
        private int Distance(string key)
        {
            int side=Coordinate(key,"WidgetLeft");
            int x=Coordinate(key,"WidgetFreeX");
            return side==4 ? (x<0 ? -1-x : x) : side==0 ? Coordinate(key,"TaskbarOffset") : 0;
        }

        // Only a hand-placed, single row on the primary taskbar has the
        // absolute positions needed to recognise an obsolete device span.
        internal bool DeviceRow(TaskbarOrder.Slot[] row,float scale,out bool right)
        {
            right=false;
            if(row.Length<2 || OrderHint!="" || !row.Select(s=>s.Key).SequenceEqual(
                Order.Where(k=>ForWidget(k)!=Metrics.None))) return false;
            right=Anchor(row[0].Key)==0;
            long? origin=null;
            foreach(var s in row)
            {
                if(Coordinate(s.Key,"WidgetLeft")!=4 || Coordinate(s.Key,"WidgetDock")!=0 ||
                   Anchor(s.Key)!=(right?0:1) || Raw(Place+s.Key+".WidgetFreeX")=="") return false;
                long offset=(long)Math.Round(Distance(s.Key)*(double)scale);
                long reference=right ? s.Right+offset : s.Left-offset;
                if(origin.HasValue && Math.Abs(reference-origin.Value)>Math.Ceiling(2*scale)) return false;
                origin=origin??reference;
            }
            return true;
        }
        public string[] Order
        {
            get
            {
                var order=Raw(OrderKey).Split(',');
                if(order.Length==Devices.Keys.Length && Devices.Keys.All(k=>order.Contains(k))) return order;
                return Devices.Keys.OrderBy(k=>(Anchor(k)==0 || Anchor(k)==3 ? -1L:1L)*Distance(k)).ToArray();
            }
        }
        public string OrderHint
        {
            get
            {
                if(this["Lock"]!=0) return "Для перестановки снимите «Закрепить положение» в BatteryHub.";
                if(Raw("floats").Contains("corepair:")) return "Верните виджеты на панель или перемещайте их мышью.";
                if(Raw("Monitor")!="" && Raw("Monitor")!="main" && Raw("Monitor")!="all")
                    return "На отдельном мониторе перемещайте виджеты мышью.";
                var active=Order.Where(k=>ForWidget(k)!=Metrics.None).Select(Anchor).Distinct().ToArray();
                if(active.Length>1 || active.Contains(-1))
                    return "Для разных сторон панели используйте перетаскивание в BatteryHub.";
                return "";
            }
        }
        public bool Move(int id,int step)
        {
            if(path!=null || OrderHint!="" || (step!=-1 && step!=1)) return false;
            var order=Order;
            int at=Array.IndexOf(order,Devices.Keys[id]), target=at+step;
            if(target<0 || target>=order.Length) return false;
            order[at]=order[target];
            order[target]=Devices.Keys[id];
            saved[OrderKey]=string.Join(",",order);
            return true;
        }

        internal static bool IsPosition(string key)
        {
            return key.StartsWith(Place,StringComparison.Ordinal) &&
                Horizontal.Any(f=>key.EndsWith("."+f,StringComparison.Ordinal));
        }

        // Host positions are opaque. Store them exactly as BatteryHub returns them.
        // WidgetOrder also keeps the places of temporarily hidden widgets.
        internal void ValidateMove(Settings original)
        {
            if(OrderHint!="" || !Order.SequenceEqual(original.Order) ||
               !saved.Where(p=>IsPosition(p.Key)).SequenceEqual(original.saved.Where(p=>IsPosition(p.Key))))
                throw new InvalidOperationException("Позиции изменены в BatteryHub. Заново откройте редактор.");
        }

        private bool Layout(Settings original,Settings draft,bool positioned)
        {
            if(original.Order.SequenceEqual(draft.Order)) return false;
            if(!positioned) ValidateMove(original);
            RememberOrder(draft.Order);
            return true;
        }

        private void RememberOrder(string[] order)
        {
            foreach(var k in saved.Keys.Where(k=>k.StartsWith(Backup,StringComparison.Ordinal)).ToArray())
                saved.Remove(k);
            saved[OrderKey]=string.Join(",",order);
        }

        // A manual drag can change the relative order of the visible subset.
        internal void FollowPanel(string[] visible)
        {
            if(visible.Length<2 || visible.Distinct().Count()!=visible.Length ||
                visible.Any(k=>ForWidget(k)==Metrics.None)) return;
            var order=Order;
            int at=0;
            var merged=order.Select(k=>visible.Contains(k)?visible[at++]:k).ToArray();
            if(order.SequenceEqual(merged)) return;
            var next=Copy();
            next.RememberOrder(merged);
            Commit(next.saved);
        }
    }
}
