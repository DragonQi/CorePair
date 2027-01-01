using System;
using System.Drawing;
using System.Linq;

namespace CorePair
{
    internal sealed partial class Dashboard
    {
        private static bool HasParts(BatteryDevice d)
        {
            return d.Left.HasValue || d.Right.HasValue || d.Dock.HasValue;
        }
        private static int BatteryHeight(BatteryDevice d)
        {
            return d==null?108:190+(HasParts(d)?29:0)+(d.History.Length>1?101:0);
        }
        private void Battery(BatteryDevice d,float height,SleepStyle style)
        {
            g.Clear(back);
            using(var border=new Pen(line,1)) g.DrawRectangle(border,.5f,.5f,Width-1,height-1);
            BatteryArt.Icon(g,d==null?0:d.Kind,X,14,22,accent);
            Text(d==null?"Устройства":d.Name,X+32,25,16,ink,true,false,W-32);
            Line(47);
            if(d==null) {Text("Нет выбранных устройств",X,76,14,muted);return;}
            Text(Value(d.Connected?d.Level:null,"%"),X,74,26,ink,true);
            bool mark=d.Sleeping && style!=SleepStyle.Dim;
            if(mark) BatteryArt.SleepMark(g,style,R-16,74,16,accent);
            Text(d.Status,mark?R-21:R,74,14,d.Powered || mark?accent:muted,true,true,mark?193:214);
            Bar(101,d.Connected && d.Level.HasValue ? d.Level.Value/100.0:0);
            Text(string.Equals(d.Name,d.Type,StringComparison.OrdinalIgnoreCase)?"Подключение":d.Type,X,126,14,ink,true,false,124);
            Text(d.Via==""?"—":d.Via,R,126,13,muted,false,true,183);
            int y=146;
            if(HasParts(d))
            {
                if(d.Left.HasValue || d.Right.HasValue)
                {
                    Text("Левый  "+Value(d.Left,"%"),X,153,13,ink,false,false,102);
                    Text("Правый  "+Value(d.Right,"%"),X+106,153,13,ink,false,false,110);
                }
                if(d.Dock.HasValue) Text("Док  "+d.Dock+"%",R,153,13,ink,false,true,91);
                y+=29;
            }
            Line(y);
            if(d.History.Length>1)
            {
                long end=new DateTimeOffset(now).ToUnixTimeSeconds();
                Text("Заряд за 24 часа",X,y+19,13,muted,true);
                Text("Сейчас",R,y+19,12,muted,false,true);
                using(var grid=new Pen(line,1))
                using(var curve=new Pen(accent,2))
                using(var dot=new SolidBrush(accent))
                {
                    for(int i=0;i<3;i++) g.DrawLine(grid,X,y+34+26*i,R,y+34+26*i);
                    PointF prev=PointF.Empty;
                    foreach(var p in d.History)
                    {
                        if(p.Time<end-86400 || p.Time>end) continue;
                        var at=new PointF(R-(end-p.Time)*W/86400f,y+86-p.Level*.52f);
                        if((p.Flags&2)==0 && !prev.IsEmpty) g.DrawLine(curve,prev,at);
                        else g.FillEllipse(dot,at.X-1.6f,at.Y-1.6f,3.2f,3.2f);
                        prev=at;
                    }
                }
                y+=101;
                Line(y);
            }
            var last=d.History.LastOrDefault();
            long time=d.Timestamp>0?d.Timestamp:last.Time;
            string stamp=time>0 ? DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().ToString("dd.MM · HH:mm",ru) : "Нет замера";
            Text(!d.Connected && last.Time>0?"Последний заряд  "+last.Level+"%":
                d.Saved || d.Asleep || d.Timestamp==0?"Последний замер":"Обновлено",X,y+21,13,muted,false,false,189);
            Text(stamp,R,y+21,13,ink,true,true,123);
        }
    }
}
