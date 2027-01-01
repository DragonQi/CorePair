using System;
using System.Drawing;
using System.Linq;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace CorePair
{
    // All layout coordinates are device pixels. The optional hover plate never changes layout.
    internal static class Renderer
    {
        private static readonly int[,] Accents = {
            {0x73C8FF, 0x62E4B0, 0x006BB0, 0x007653},
            {0, 0, 0, 0},
            {0xFFCA72, 0xCDB2FF, 0x955300, 0x7643BB},
            {0xFF948A, 0x58DEDE, 0xB63631, 0x007077}
        };

        private static Color Rgb(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }
        private static int Px(float n) { return Math.Max(1, (int)Math.Round(n)); }

        // A pinned chip with a solid die, and a PCIe card with bracket, fan and vents.
        internal static void Symbol(Graphics g, int part, float x, float y, float side, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(side / 24, side / 24);
            using (var ink = new SolidBrush(color))
            using (var pen = new Pen(color, 1.85f) {
                LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (part == 4)
                {
                    g.DrawPolygon(pen,new[]{new PointF(2,13),new PointF(5,4),new PointF(19,4),new PointF(22,13),
                        new PointF(22,20),new PointF(2,20)});
                    g.DrawLine(pen,2,13,22,13);
                    g.FillEllipse(ink,5,15,3,3);
                    g.DrawLine(pen,14,16.5f,18,16.5f);
                }
                else if (part == 3)
                {
                    g.DrawEllipse(pen, 2, 2, 20, 20);
                    g.DrawEllipse(pen, 7.5f, 2, 9, 20);
                    g.DrawLine(pen, 2, 12, 22, 12);
                }
                else if (part == 2)
                {
                    g.DrawRectangle(pen, 1.5f, 5.5f, 21, 12);
                    for (int chip = 4; chip <= 16; chip += 6)
                        g.FillRectangle(ink, chip, 8, 4, 6);
                    for (int pin = 3; pin <= 20; pin += 3)
                        if (pin != 9) g.FillRectangle(ink, pin, 18, 2, 2.8f);
                }
                else if (part == 0)
                {
                    for (int p = 7; p <= 17; p += 5)
                    {
                        g.DrawLine(pen, p, 1.7f, p, 4.5f);
                        g.DrawLine(pen, p, 19.5f, p, 22.3f);
                        g.DrawLine(pen, 1.7f, p, 4.5f, p);
                        g.DrawLine(pen, 19.5f, p, 22.3f, p);
                    }
                    g.DrawRectangle(pen, 4.5f, 4.5f, 15, 15);
                    g.FillRectangle(ink, 8, 8, 8, 8);
                }
                else
                {
                    g.DrawLine(pen, 1.1f, 3.5f, 3, 3.5f);
                    g.DrawLine(pen, 3, 3.5f, 3, 20.7f);
                    g.DrawRectangle(pen, 3, 5.5f, 19.8f, 12.5f);
                    g.DrawEllipse(pen, 6, 8, 7.5f, 7.5f);
                    g.FillEllipse(ink, 8.5f, 10.5f, 2.5f, 2.5f);
                    g.DrawLine(pen, 17, 10, 19.3f, 10);
                    g.DrawLine(pen, 17, 13.5f, 19.3f, 13.5f);
                    g.FillRectangle(ink, 7, 18, 8, 3.5f);
                    g.FillRectangle(ink, 16.5f, 18, 2.3f, 3.5f);
                }
            }
            g.Restore(state);
        }

        private static int Width(Graphics g, Font f, string text, StringFormat format)
        {
            return (int)Math.Ceiling(g.MeasureString(text, f, 4096, format).Width);
        }

        // Cache the ink bounds, including ascenders and descenders. Some installed
        // faces have unusually large leading. Never push a glyph into the other row.
        private sealed class Bounds
        {
            public int Top, Bottom;
            public Bounds(Font font, string test)
            {
                int margin = (int)font.Size;
                using (var image = new Bitmap(24 * margin, 5 * margin))
                using (var g = Graphics.FromImage(image))
                using (var format = StringFormat.GenericTypographic)
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(test, font, Brushes.White, margin, margin, format);
                    var rect = new Rectangle(0, 0, image.Width, image.Height);
                    var bits = image.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    var row = new int[rect.Width];
                    Top = rect.Height;
                    for (int y = 0; y < rect.Height; ++y)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, row.Length);
                        if (Array.Exists(row, p => p != 0)) { Top = Math.Min(Top, y - margin); Bottom = y + 1 - margin; }
                    }
                    image.UnlockBits(bits);
                    if (Top >= Bottom) { Top = 0; Bottom = margin; }
                }
            }
        }

        // Editor preview and host render on different threads.
        [ThreadStatic]
        private static System.Collections.Generic.Dictionary<string, Bounds> Ink;

        private static Bounds MeasureInk(Font font, string test)
        {
            if (Ink==null) Ink=new System.Collections.Generic.Dictionary<string, Bounds>();
            string key = font.Name + "/" + font.Style + "/" + font.Size + "/" + test;
            Bounds bounds;
            if (!Ink.TryGetValue(key, out bounds))
            {
                if (Ink.Count >= 48) Ink.Clear();
                Ink[key] = bounds = new Bounds(font, test);
            }
            return bounds;
        }

        private static void Text(Graphics g, string text, Font font, Color ink, int x, float center,
                                 float height, float offset, string test, StringFormat fmt)
        {
            var bounds = MeasureInk(font, test);
            int top = (int)Math.Ceiling(center - height / 2);
            int bottom = (int)Math.Floor(center + height / 2);
            int y = (int)Math.Round(center + offset - font.GetHeight(g) * .5f);
            int span = bounds.Bottom - bounds.Top;
            int space = Math.Max(1, bottom - top);
            using (var b = new SolidBrush(ink))
            {
                if (span <= space)
                {
                    y = Math.Max(top - bounds.Top, Math.Min(bottom - bounds.Bottom, y));
                    g.DrawString(text, font, b, x, y, fmt);
                }
                else
                {
                    var state = g.Save();
                    g.TranslateTransform(x, top);
                    g.ScaleTransform(1, space / (float)span);
                    g.DrawString(text, font, b, 0, -bounds.Top, fmt);
                    g.Restore(state);
                }
            }
        }

        internal static Color Accent(int color, bool light, Color text)
        {
            int side = light ? 2 : 0;
            if (color == 1) return text;
            int index = new[] {0, 0, 0, 1, 5, 4, 6, 7}[color];
            return Rgb(Accents[index / 2, side + index % 2]);
        }

        private static string Number(int? n, bool volume)
        {
            if (!n.HasValue) return "—";
            if (!volume) return n.Value.ToString(CultureInfo.InvariantCulture);
            return (n.Value / 10).ToString(CultureInfo.InvariantCulture) + "," + (n.Value % 10);
        }

        public static Bitmap Draw(Settings settings, Sample values, int height, float scale, bool light, int view,
                                  string key)
        {
            Rectangle active;
            return Draw(settings, values, height, scale, light, view, key, out active);
        }

        public static Bitmap Draw(Settings settings, Sample values, int height, float scale, bool light, int view,
                                  string key, out Rectangle active,string hot=null)
        {
            return Render(settings,values,height,scale,light,view,key,false,out active,hot);
        }

        // Preview uses the requested fields directly, even for a hidden widget.
        // Never construct a set of "all visible" switches, even on a draft.
        public static Bitmap Preview(Settings settings,Sample values,int height,float scale,bool light,string key)
        {
            Rectangle unused;
            return Render(settings,values,height,scale,light,0,key,true,out unused);
        }

        private static Bitmap Render(Settings settings, Sample values, int height, float scale, bool light, int view,
                                     string key, bool preview, out Rectangle active,string hot=null)
        {
            if(preview || view!=0 || !settings.Values) hot=null;
            if(key!="disks" && key!="wireless") return Tile(settings,values,height,scale,light,view,key,preview,null,null,null,null,out active,hot);
            Volume[] volumes=null;
            BatteryDevice[] devices=null;
            if(key=="disks")
            {
                var selected=settings.PanelVolumes(values.Volumes);
                volumes=selected.Length==0 ? new[]{new Volume{Letter=settings.AllVolumes?"Диск":"Нет тома",Layout="—"}} :
                    selected.Select(settings.Resolve).ToArray();
            }
            else
            {
                devices=settings.PanelDevices(values.Batteries);
                if(devices.Length==0) devices=new[]{new BatteryDevice{Name="Нет устройств"}};
            }
            int count=devices==null ? volumes.Length:devices.Length;
            active=Rectangle.Empty;
            Bitmap strip=null;
            try
            {
                for(int i=0;i<count;i++)
                using(var tile=Tile(settings,values,height,scale,light,view,key,preview,volumes==null?null:volumes[i],volumes,
                                    devices==null?null:devices[i],devices,out active,hot))
                {
                    if(tile==null || (long)tile.Width*count*tile.Height>1048576) return null;
                    if(strip==null) strip=new Bitmap(tile.Width*count,tile.Height,PixelFormat.Format32bppPArgb);
                    using(var g=Graphics.FromImage(strip)) g.DrawImageUnscaled(tile,i*tile.Width,0);
                }
                var result=strip;strip=null;
                return result;
            }
            finally { if(strip!=null) strip.Dispose(); }
        }

        // Match BatteryHub 3.1 taskbar.rs lit_pixels: a 4-DIP top/bottom
        // inset and radius, dark ink on light surfaces and vice versa.
        private static void Plate(Graphics g,int w,int h,float scale,bool light,int gap)
        {
            int y=Math.Min(Px(4*scale),h/5), x=gap/2;
            int width=w-gap, height=h-2*y;
            int d=Math.Min(Math.Min(width,height),2*Px(4*scale));
            if(d<=0) return;
            using(var path=new GraphicsPath())
            using(var fill=new SolidBrush(light?Color.FromArgb(14,0,0,0):Color.FromArgb(21,255,255,255)))
            {
                path.AddArc(x,y,d,d,180,90);
                path.AddArc(x+width-d,y,d,d,270,90);
                path.AddArc(x+width-d,y+height-d,d,d,0,90);
                path.AddArc(x,y+height-d,d,d,90,90);
                path.CloseFigure();
                g.FillPath(fill,path);
            }
        }

        private static Bitmap Tile(Settings settings, Sample values,int height,float scale,bool light,int view,
                                   string key,bool preview,Volume disk,Volume[] peersOnDisk,BatteryDevice device,BatteryDevice[] devices,
                                   out Rectangle active,string hot)
        {
            active = Rectangle.Empty;
            int part = Devices.Index(key);
            if(part<0) return null;
            Metrics mask = preview ? settings.Fields(part) : settings.ForWidget(key);
            if (mask == Metrics.None) return null;
            bool numbers=preview || settings.Values;
            bool ram = part==2, card = part==1, net = part==3;
            bool stackValues = settings.Get(part,"Rows")==2 && numbers && settings.Get(part,"Fields")==3;
            int mark = settings.Get(part,"Marks");
            bool symbols = mark!=1, labels = mark!=0 || disk!=null;
            bool showType=disk!=null && mark!=0 && settings.Get(part,"Label")==0;
            bool split=showType && stackValues;
            string caption = Devices.Labels[part][settings.Get(part,"Label")];
            bool barLight=light;
            if (settings.Get(part,"Theme") != 0) light = settings.Get(part,"Theme") == 2;
            Color text = Rgb(light ? 0x18202B : 0xF6F9FF);
            Color secondary = Color.FromArgb(215, text);
            int rowCount = stackValues ? 2 : 1;
            int iconHeight = symbols ? settings.Get(part,"IconSize") + 2 : 0;
            int preferred = Math.Max(settings.Get(part,"Size") + 5, stackValues ? (iconHeight + 1) / 2 : iconHeight);
            int requested = stackValues ? (int)Math.Round(settings.Get(part,"RowGap") * scale) : 0;
            int h = view == 1 ? Px((preferred * rowCount + 4) * scale) + requested : height;
            if (h < 6 || h > 2048) return null;
            float row = Math.Min((float)h / rowCount, preferred * scale);
            float pitch = row + Math.Min(requested, Math.Max(0, h - 2 * row));
            int size = Px(Math.Min(settings.Get(part,"Size") * scale, row * .84f));
            int side = Px(Math.Min(settings.Get(part,"IconSize") * scale, (stackValues ? h : row) * .96f));
            int gap = Px(settings.Get(part,"Gap") * scale), pad = Px(2 * scale), join = Px(scale);
            int iconGap = settings.Get(part,"IconGap");
            int toText = iconGap == 99 ? (labels && symbols ? pad * 2 : gap) : (int)Math.Round(iconGap * scale);
            int toDigits = labels && symbols ? gap : toText;
            // Each touching pair contributes exactly one extra gap, including odd pixel counts.
            bool peers = preview || (disk!=null && peersOnDisk.Length>1) || (devices!=null && devices.Length>1) || (settings.Visible & ~mask) != 0;
            int outer = peers && view == 0 ? (int)Math.Round(settings.Get(part,"WidgetGap") * scale, MidpointRounding.AwayFromZero) : 0;
            Typeface face = Fonts.Resolve(settings.FontName(part), settings.Get(part,"Weight"));
            using (var scratch = new Bitmap(1, 1))
            using (var measure = Graphics.FromImage(scratch))
            using (var number = face.Create(size))
            using (var unit = face.Create(Px(size * .82f)))
            using (var label = face.Create(Px(size * .88f)))
            using (var fmt = StringFormat.GenericTypographic)
            {
                measure.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                int labelWidth = labels ? Width(measure, label, caption, fmt) : 0;
                if(disk!=null)
                {
                    Func<Volume,string> name=v=>v.Letter+(!split && showType?" "+v.Badge:"");
                    caption=name(disk);
                    labelWidth=peersOnDisk.Max(v=>Math.Max(Width(measure,label,name(v),fmt),split?Width(measure,label,v.Badge,fmt):0));
                }
                if(device!=null && labels)
                {
                    bool model=settings.Get(part,"Label")==1;
                    var names=devices.Select(d=>d.ShortName(model)).ToArray();
                    var titles=names.Select((s,i)=>names.Count(t=>t==s)>1?s+" "+names.Take(i+1).Count(t=>t==s):s).ToArray();
                    caption=titles[Array.IndexOf(devices,device)];
                    labelWidth=titles.Max(s=>Width(measure,label,s,fmt));
                }
                int head = (symbols ? side : 0) + labelWidth + (symbols && labels ? toText : 0);
                int digits = Width(measure, number, "—", fmt);
                int volume = digits;
                for (int n = 0; n <= 9; ++n)
                {
                    char c = (char)('0' + n);
                    digits = Math.Max(digits, Width(measure, number, new string(c, 3), fmt));
                    if(net)
                    {
                        digits=Math.Max(digits,Width(measure,number,new string(c,4),fmt));
                        digits=Math.Max(digits,Width(measure,number,new string(c,2)+","+c,fmt));
                    }
                    if (ram) volume = Math.Max(volume, Width(measure, number, new string(c, PhysicalMemory.WholeDigits) + "," + c, fmt));
                }
                string suffix = ram ? "GB" : "°C";
                int percent = Width(measure, unit, "%", fmt), second = Width(measure, unit, suffix, fmt);
                int firstDigits = stackValues && ram ? Math.Max(digits, volume) : digits;
                int lastDigits = ram && !stackValues ? volume : firstDigits;
                int loadWidth = firstDigits + join + percent, nextWidth = lastDigits + join + second;
                int arrow=0;
                if(net)
                {
                    arrow=Px(size*.55f)+join;
                    percent=0;
                    foreach(string u in Network.Units) percent=Math.Max(percent,Width(measure,unit,u,fmt));
                    nextWidth=loadWidth=arrow+digits+join+percent;
                }
                if(device!=null) nextWidth=loadWidth;
                bool load = (mask & (Metrics.CpuLoad | Metrics.GpuLoad | Metrics.RamLoad | Metrics.Down | Metrics.Space | Metrics.Charge)) != 0;
                bool extra = (mask & (Metrics.CpuTemp | Metrics.GpuTemp | Metrics.RamUsed | Metrics.Up | Metrics.DriveTemp | Metrics.Gauge)) != 0;
                int content = head + (!numbers ? 0 : toDigits + (stackValues ? Math.Max(loadWidth, nextWidth) :
                    (load ? loadWidth : 0) + (extra ? nextWidth : 0) + (load && extra ? gap : 0)));
                int w = outer + 2 * pad + content;
                active = new Rectangle(pad + outer / 2, 0, head, h);
                if ((long)w * h > 1048576) return null;
                var frame = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(frame))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    if(hot!=null && (device!=null ? hot==device.HotKey && settings.DeviceDelay(device)>0 :
                        hot==key+(disk==null?"":" "+disk.Letter) && settings.CardDelay(part,disk)>0))
                        Plate(g,w,h,scale,barLight,outer);
                    int x = active.Left;
                    float y = h * .5f;
                    Color accent = Accent(settings.Get(part,"Color"), light, text);
                    if(device!=null && device.Id!="" && !device.Connected) accent=Color.FromArgb(155,accent);
                    float headY=y, headHeight=stackValues?h:row, iconSide=side;
                    // Without a gauge, stack the mark over the icon or caption inside
                    // the existing hot area. Neither sleeping nor waking resizes a tile.
                    if(device!=null && device.Sleeping && (!numbers || !extra))
                    {
                        if(settings.SleepIndicator!=SleepStyle.Dim)
                        {
                            float badge=Math.Min(head,Math.Min(size*.88f,h*.34f));
                            float space=badge+Math.Min(join,h*.06f);
                            headHeight=Math.Min(headHeight,h-space);
                            iconSide=Math.Min(side,headHeight*.96f);
                            float body=Math.Min(headHeight,Math.Max(symbols?iconSide:0,labels?label.Size:0));
                            headY+=space*.5f;
                            BatteryArt.SleepMark(g,settings.SleepIndicator,x+(head-badge)*.5f,
                                y-(body+space-badge)*.5f,badge,accent);
                        }
                        else if(!numbers) accent=Color.FromArgb(158,accent);
                    }
                    if(symbols && device!=null)
                        BatteryArt.Icon(g,device.Kind,x+(side-iconSide)*.5f,
                            (float)Math.Round(headY-iconSide*.5f),iconSide,accent);
                    else if (symbols) Symbol(g, part, x, (float)Math.Round(y - side * .5f), side, accent);
                    if(disk!=null)
                    {
                        int left=x+head-labelWidth;
                        Text(g,caption,label,accent,left+(labelWidth-Width(measure,label,caption,fmt))/2,
                             y-(split?.5f*pitch:0),row,0,caption,fmt);
                        if(split) Text(g,disk.Badge,label,accent,left+(labelWidth-Width(measure,label,disk.Badge,fmt))/2,
                             y+.5f*pitch,row,0,disk.Badge,fmt);
                    }
                    else if(labels && device!=null)
                        Text(g,caption,label,accent,x+head-labelWidth+(labelWidth-Width(measure,label,caption,fmt))/2,
                            headY,headHeight,0,caption,fmt);
                    else if (labels) Text(g, caption, label, accent, x + head - labelWidth,
                                     y, stackValues ? h : row, 0, net?"NETСеть":"CPUGRAMОЗУЦПГ", fmt);
                    x += head + toDigits;
                    if (numbers)
                    for (int field = 0; field < 2; ++field)
                    {
                        bool other = field == 1;
                        if ((mask & (Metrics)(1 << (part * 2 + field))) == 0) continue;
                        int? n = disk!=null ? (other?disk.Temperature:disk.Percent) : ram ? (other ? values.RamTenths : values.RamLoad) :
                            card ? (other ? values.GpuTemp : values.GpuLoad) : (other ? values.CpuTemp : values.CpuLoad);
                        if(device!=null) n=device.Connected?device.Level:null;
                        string s = Number(n, ram && other);
                        string units=other ? suffix : "%";
                        if(net) s=Network.Format(other?values.Up:values.Down,out units);
                        int edge = x + arrow + (other ? lastDigits : firstDigits);
                        float baseline = y + (stackValues ? (other ? .5f : -.5f) * pitch : 0);
                        if(device!=null && other)
                        {
                            BatteryArt.Gauge(g,device,x,baseline,nextWidth,size,accent,text,settings.SleepIndicator);
                            continue;
                        }
                        if(net)
                        {
                            float mid=x+(arrow-join)*.5f;
                            float length=size*.285f*(other?-1:1);
                            using(var pen=new Pen(accent,Math.Max(1.25f,size*.084f)) {
                                StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round })
                            {
                                g.DrawLine(pen,mid,baseline-length,mid,baseline+length);
                                g.DrawLines(pen,new[]{new PointF(mid-size*.19f,baseline+length*.28f),
                                    new PointF(mid,baseline+length),new PointF(mid+size*.19f,baseline+length*.28f)});
                            }
                        }
                        Color valueColor=s=="—" || (device!=null && (device.Saved || device.Asleep))?secondary:text;
                        if(device!=null && !extra && device.Powered) valueColor=accent;
                        Text(g, s, number, valueColor, edge - Width(measure, number, s, fmt),
                             baseline, row, 0, "0123456789,—", fmt);
                        if(units.Length!=0) Text(g, units, unit, secondary, edge + join, baseline, row,
                             (size - unit.Size) * .36f, net?"БКМГТПЭ/с":"%°CGB", fmt);
                        if (!stackValues) x = edge + join + percent + gap;
                    }
                }
                return frame;
            }
        }
    }
}
