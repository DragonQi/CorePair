using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;

namespace CorePair
{
    // One renderer for the transient window, the editor and PNG checks.
    internal sealed partial class Dashboard
    {
        internal const int Width=350;
        private const int X=18,R=Width-X,W=R-X;
        private readonly Color ink,muted,accent,warm,back,line;
        private readonly Graphics g;
        private readonly Sample[] points;
        private readonly DateTime now;
        private readonly int period;
        private readonly double span;
        private readonly static CultureInfo ru=CultureInfo.GetCultureInfo("ru-RU");

        internal static Bitmap Paint(Settings cfg,int id,Sample data,Sample[] past,Volume disk,bool day,float scale,DateTime now,BatteryDevice device=null)
        {
            if(cfg.Get(id,"Theme")!=0) day=cfg.Get(id,"Theme")==2;
            if(disk!=null) disk=cfg.Resolve(disk);
            int height=id==Devices.Wireless ? BatteryHeight(device):Height(id,data,disk);
            var image=new Bitmap((int)Math.Ceiling(Width*scale),(int)Math.Ceiling(height*scale),PixelFormat.Format32bppPArgb);
            using(var g=Graphics.FromImage(image))
            {
                g.ScaleTransform(scale,scale);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                if(id==1) past=past.Select(p=>p.GpuKey==data.GpuKey?p:new Sample{Started=p.Started}).ToArray();
                var card=new Dashboard(cfg,id,day,past,now,g);
                if(id==Devices.Wireless) card.Battery(device,image.Height/scale,cfg.SleepIndicator);
                else card.Draw(id,data,disk,image.Height/scale);
            }
            return image;
        }

        private static int Height(int id,Sample s,Volume v)
        {
            if(id==4) return v==null?112:191+Math.Max(1,Math.Min(8,v.Drives.Length))*28+(v.Drives.Length>8?22:0);
            if(id==3) return 245;
            if(id==2) return 271;
            return 225+(id==1 && s.VramTotal>0?56:0);
        }

        private static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000)|rgb); }
        private Dashboard(Settings cfg,int id,bool day,Sample[] past,DateTime now,Graphics g)
        {
            this.g=g;
            this.now=now;
            period=cfg.Get(0,"Interval");
            points=past.Where(p=>p.Started<=now && p.Started>=now.AddMinutes(-5)).ToArray();
            span=points.Length==0?10:Math.Min(300,Math.Max(10,Math.Ceiling((now-points[0].Started).TotalSeconds/10)*10));
            ink=C(day?0x192331:0xF5F7FB);
            muted=C(day?0x55647A:0xAFBDD0);
            back=C(day?0xFBFCFE:0x1C222C);
            line=C(day?0xDCE4EF:0x364252);
            accent=Renderer.Accent(cfg.Get(id,"Color"),day,ink);
            warm=C(day?0xA95414:0xFFB36C);
            if(Math.Abs(warm.R-accent.R)+Math.Abs(warm.G-accent.G)+Math.Abs(warm.B-accent.B)<135)
                warm=C(day?0x0669AF:0x7FCCFF);
        }

        private void Text(string s,float x,float y,float size,Color color,bool strong=false,bool right=false,float max=W)
        {
            using(var font=new Font(strong?"Segoe UI Semibold":"Segoe UI",size,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(color))
            using(var fmt=StringFormat.GenericTypographic)
            {
                fmt.FormatFlags|=StringFormatFlags.NoWrap;
                float width=g.MeasureString(s,font,4096,fmt).Width;
                var state=g.Save();
                g.TranslateTransform(x,y);
                g.ScaleTransform(Math.Min(1,max/Math.Max(1,width)),1);
                g.DrawString(s,font,brush,right?-width:0,-font.GetHeight(96)*.5f,fmt);
                g.Restore(state);
            }
        }

        private void Line(int y)
        {
            using(var pen=new Pen(line,1)) g.DrawLine(pen,X,y,R,y);
        }
        private void Bar(float y,double fraction)
        {
            using(var rail=new Pen(line,7){StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var fill=new Pen(accent,7){StartCap=LineCap.Round,EndCap=LineCap.Round})
            {
                g.DrawLine(rail,X+4,y,R-4,y);
                if(fraction>0 && fraction<=1) g.DrawLine(fill,X+4,y,(float)(X+4+(W-8)*fraction),y);
            }
        }
        private static string Bytes(ulong bytes)
        {
            double n=bytes/(double)(1L<<30);
            return n>=1024?(n/1024).ToString("0.##",ru)+" ТиБ":n.ToString("0.#",ru)+" ГиБ";
        }
        private static string Value(int? number,string unit) {return number.HasValue?number+unit:"—";}
        private static string Rate(double? rate)
        {
            string u;
            var n=Network.Format(rate,out u);
            return rate.HasValue?n+" "+u:"—";
        }
        private void Draw(int id,Sample s,Volume v,float h)
        {
            g.Clear(back);
            using(var border=new Pen(line,1)) g.DrawRectangle(border,.5f,.5f,Width-1,h-1);
            Renderer.Symbol(g,id,X,16,20,accent);
            string title=new[]{"Процессор","Видеокарта","Оперативная память","Скорость сети","Диски"}[id];
            if(v!=null) title="Том "+v.Letter;
            Text(title,X+29,25,16,ink,true);
            if(id==1 && s.Watts.HasValue) Text(s.Watts+" Вт",R,25,14,muted,true,true,105);
            if(v!=null) Text((v.Layout==""?v.Type:v.Layout=="RAID"?"RAID · уровень неизвестен":v.Layout)+(v.Manual?"  ·  вручную":""),R,25,13,accent,true,true,201);
            Line(47);
            if(id==4)
            {
                if(v==null) {Text("Нет данных о локальных томах",X,76,14,muted);return;}
                Text(Value(v.Percent,"%"),X,74,26,ink,true);
                Text("занято",X+80,76,14,muted);
                Text(Value(v.Temperature," °C"),R,74,24,warm,true,true);
                if(v.Drives.Length>1 && v.Temperature.HasValue) Text("макс.",R-85,76,12,muted,false,true);
                Bar(101,v.Percent.HasValue?(v.Total-v.Free)/(double)v.Total:0);
                Text(v.Percent.HasValue?"Свободно "+Bytes(v.Free)+" из "+Bytes(v.Total):"Объём недоступен",X,123,14,ink);
                Line(145);
                Text("Накопители",X,164,13,muted,true);
                Text("Температура",R,164,13,muted,false,true);
                if(v.Drives.Length==0) Text("Состав недоступен",X,191,14,muted);
                int y=191;
                foreach(var d in v.Drives.Take(8))
                {
                    Text("Диск "+d.Number+"   "+d.Kind,X,y,14,ink,true,false,211);
                    Text(d.Asleep?"Спящий режим":Value(d.Degrees," °C"),R,y,14,d.Degrees.HasValue?ink:muted,false,true,100);
                    y+=28;
                }
                if(v.Drives.Length>8) Text("Ещё "+(v.Drives.Length-8),X,y-4,12,muted);
                return;
            }
            Func<Sample,double?> a,b;
            if(id==3)
            {
                a=p=>p.Down;b=p=>p.Up;
                Text("↓ Приём",X,68,14,accent,true);
                Text("↑ Отдача",X+164,68,14,warm,true);
                Text(Rate(s.Down),X,93,20,ink,true,false,152);
                Text(Rate(s.Up),X+164,93,20,ink,true,false,151);
            }
            else if(id==2)
            {
                a=p=>p.RamLoad;b=p=>null;
                Text(Value(s.RamLoad,"%"),X,76,24,ink,true);
                Text(s.RamTotal>0?"Занято "+Bytes(s.RamTotal-s.RamFree)+" из "+Bytes(s.RamTotal):"Нет данных",R,76,14,ink,false,true,222);
                Bar(102,s.RamTotal==0?0:1-s.RamFree/(double)s.RamTotal);
            }
            else
            {
                a=p=>id==0?p.CpuLoad:p.GpuLoad;b=p=>id==0?p.CpuTemp:p.GpuTemp;
                Text("Загрузка",X,67,13,accent,true);
                Text("Температура",X+164,67,13,warm,true);
                Text(Value((int?)a(s),"%"),X,93,24,ink,true);
                Text(Value((int?)b(s)," °C"),X+164,93,24,ink,true);
            }
            double peakA=points.Select(a).Max()??0,peakB=points.Select(b).Max()??0;
            double range=id==3?Math.Max(1,Math.Max(peakA,peakB)):Math.Max(100,peakB);
            int top=120,bottom=181;
            for(int j=0;j<=2;j++) Line(top+(bottom-top)*j/2);
            Graph(a,range,top,bottom,accent,true);
            Graph(b,range,top,bottom,warm,false);
            string duration=span>=60 && span%60==0?(span/60)+" мин":span+" с";
            Text("−"+duration,X,198,12,muted);
            Text("Сейчас",R,198,12,muted,false,true);
            if(id==3)
            {
                Text("Пик  "+Rate(points.Select(a).Max()),X,222,13,accent,true,false,150);
                Text("Пик  "+Rate(points.Select(b).Max()),X+164,222,13,warm,true,false,150);
            }
            else
            {
                var avg=points.Select(a).Average();
                if(avg.HasValue) Text("Ср. "+Math.Round(avg.Value)+"%   ·   Макс. "+peakA+"%",Width/2+74,198,12,muted,false,true,170);
                if(id==2 || (id==1 && s.VramTotal>0))
                {
                    Line(219);
                    if(id==1)
                    {
                        Text("Видеопамять",X,239,14,muted);
                        Text(Bytes(s.VramUsed)+" из "+Bytes(s.VramTotal),R,239,14,ink,true,true,195);
                        Bar(261,s.VramUsed/(double)s.VramTotal);
                    }
                    else
                    {
                        Text("Доступно",X,243,14,muted);
                        Text(s.RamTotal>0?Bytes(s.RamFree):"—",R,243,16,ink,true,true);
                    }
                }
            }
        }

        internal static bool Join(DateTime last,DateTime next,int interval)
        {
            return next>last && (next-last).TotalMilliseconds<=Math.Max(2500,interval*2.5);
        }
        private void Graph(Func<Sample,double?> get,double max,int top,int bottom,Color color,bool fill)
        {
            var path=new List<PointF>();
            using(var stroke=new Pen(color,1.9f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var shade=new LinearGradientBrush(new Rectangle(X,top,W,bottom-top),Color.FromArgb(58,color),Color.FromArgb(4,color),90f))
            using(var dot=new SolidBrush(color))
            {
                Action finish=()=>{
                    if(path.Count==0) return;
                    PointF end=path.Last();
                    if(path.Count>1)
                    {
                        if(fill) g.FillPolygon(shade,path.Concat(new[]{new PointF(end.X,bottom),new PointF(path[0].X,bottom)}).ToArray());
                        g.DrawLines(stroke,path.ToArray());
                    }
                    g.FillEllipse(dot,end.X-2.5f,end.Y-2.5f,5,5);
                    path.Clear();
                };
                DateTime last=default(DateTime);
                foreach(var p in points)
                {
                    double? n=get(p);
                    if(!n.HasValue || !Join(last,p.Started,period)) finish();
                    if(!n.HasValue) continue;
                    float x=R-(float)((now-p.Started).TotalSeconds*W/span);
                    float y=bottom-(float)(n.Value/max*(bottom-top));
                    path.Add(new PointF(x,y));
                    last=p.Started;
                }
                finish();
            }
        }
    }
}
