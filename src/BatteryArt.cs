using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace CorePair
{
    internal static class BatteryArt
    {
        public static void Icon(Graphics g,int kind,float x,float y,float side,Color color)
        {
            var state=g.Save();
            g.TranslateTransform(x,y);
            g.ScaleTransform(side/24,side/24);
            using(var pen=new Pen(color,1.9f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var ink=new SolidBrush(color))
            {
                switch(kind)
                {
                    case 1:
                        g.DrawArc(pen,5,2,14,14,180,180);
                        g.DrawLine(pen,5,9,5,15);
                        g.DrawLine(pen,19,9,19,15);
                        g.DrawArc(pen,5,8,14,14,0,180);
                        g.DrawLine(pen,12,6,12,9);
                        break;
                    case 2:
                        g.DrawArc(pen,2,3,20,20,180,180);
                        g.DrawLine(pen,2,13,2,17);
                        g.DrawLine(pen,22,13,22,17);
                        g.DrawRectangle(pen,3,12,4,8);
                        g.DrawRectangle(pen,17,12,4,8);
                        g.DrawLines(pen,new[]{new Point(18,20),new Point(15,22),new Point(12,22)});
                        break;
                    case 3:
                        g.DrawRectangle(pen,1,5,22,14);
                        for(int row=0;row<2;row++)
                        for(int i=0;i<5;i++) g.FillRectangle(ink,4+i*3.6f,8+row*3.4f,1.8f,1.8f);
                        g.DrawLine(pen,8,16,16,16);
                        break;
                    case 4:
                        using(var path=new GraphicsPath())
                        {
                            path.AddBezier(6,5,2,5,-2,25,5,19);
                            path.AddLine(5,19,9,15);
                            path.AddLine(9,15,15,15);
                            path.AddLine(15,15,19,19);
                            path.AddBezier(19,19,26,25,22,5,18,5);
                            path.CloseFigure();
                            g.DrawPath(pen,path);
                        }
                        g.DrawLine(pen,7,8,7,12); g.DrawLine(pen,5,10,9,10);
                        g.FillEllipse(ink,14,10,2.4f,2.4f);g.FillEllipse(ink,17,7,2.4f,2.4f);
                        break;
                    case 5:
                        g.DrawRectangle(pen,6,2,12,20);
                        g.DrawLine(pen,11,19,13,19);
                        break;
                    case 6:
                        g.DrawEllipse(pen,8,2,8,12);
                        g.DrawArc(pen,5,3,14,14,0,180);
                        g.DrawLine(pen,12,17,12,22);g.DrawLine(pen,9,22,15,22);
                        break;
                    case 7:
                        g.DrawEllipse(pen,2,4,8,8);g.DrawEllipse(pen,14,4,8,8);
                        g.DrawLine(pen,8,12,8,20);g.DrawLine(pen,16,12,16,20);
                        break;
                    case 8:
                        g.DrawRectangle(pen,5,2,14,20);g.DrawEllipse(pen,8,11,8,8);g.FillEllipse(ink,10,5,4,4);
                        break;
                    default:
                        g.DrawRectangle(pen,2,6,18,12);g.DrawLine(pen,23,10,23,14);
                        g.FillRectangle(ink,5,9,8,6);
                        break;
                }
            }
            g.Restore(state);
        }

        // Draw the mark in the current accent, independent of the installed font.
        // The crescent is a single path so the cutout also works over hover plates.
        public static void SleepMark(Graphics g,SleepStyle style,float x,float y,float side,Color accent)
        {
            if(style==SleepStyle.Dim || side<=0) return;
            var state=g.Save();
            g.TranslateTransform(x,y-side/2);
            g.ScaleTransform(side/16,side/16);
            if(style==SleepStyle.Zz)
            {
                using(var pen=new Pen(accent,1.9f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round})
                {
                    g.DrawLines(pen,new[]{new Point(1,7),new Point(7,7),new Point(1,14),new Point(7,14)});
                    g.DrawLines(pen,new[]{new Point(10,2),new Point(15,2),new Point(10,7),new Point(15,7)});
                }
            }
            else
            {
                using(var path=new GraphicsPath())
                using(var ink=new SolidBrush(accent))
                {
                    path.AddBezier(7,1,3.6f,1.5f,1,4.4f,1,8);
                    path.AddBezier(1,8,1,12,4,15,8,15);
                    path.AddBezier(8,15,11.6f,15,14.5f,12.4f,15,9);
                    path.AddBezier(15,9,9,11.3f,4.7f,7,7,1);
                    path.CloseFigure();
                    g.FillPath(ink,path);
                }
            }
            g.Restore(state);
        }

        public static void Gauge(Graphics g,BatteryDevice d,float x,float y,float width,float size,Color accent,Color text,SleepStyle style)
        {
            float h=Math.Max(2,size*.29f), start=x+h*.5f, end=x+width-h*.5f;
            if(d.Sleeping && style!=SleepStyle.Dim)
            {
                float side=Math.Min(size*.88f,width*.4f);
                SleepMark(g,style,x,y,side,accent);
                start+=side+size*.14f;
            }
            else if(d.Powered)
            {
                float bolt=size*.65f;
                using(var brush=new SolidBrush(accent))
                    g.FillPolygon(brush,new[]{new PointF(x+bolt*.67f,y-size*.5f),new PointF(x,y+size*.06f),
                        new PointF(x+bolt*.42f,y+size*.06f),new PointF(x+bolt*.26f,y+size*.48f),
                        new PointF(x+bolt,y-size*.1f),new PointF(x+bolt*.56f,y-size*.1f)});
                start+=bolt+size*.19f;
            }
            using(var track=new Pen(Color.FromArgb(48,text),h){StartCap=LineCap.Round,EndCap=LineCap.Round})
            using(var fill=new Pen(d.Saved || d.Asleep ? Color.FromArgb(158,accent):accent,h){StartCap=LineCap.Round,EndCap=LineCap.Round})
            {
                g.DrawLine(track,start,y,end,y);
                if(d.Connected && d.Level>0) g.DrawLine(fill,start,y,start+(end-start)*d.Level.Value/100f,y);
            }
        }
    }
}
