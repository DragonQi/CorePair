using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using Slot=CorePair.TaskbarOrder.Slot;

namespace CorePair
{
    // BatteryHub 3.1 keeps a free position per widget, not per device.
    // A redraw can shrink a strip without updating any of its neighbours.
    internal sealed class WirelessLayout
    {
        private sealed class Size
        {
            public int Width,Height,Count,Hidden,Removed,Pending;
            public float Scale;
            public volatile int Padding;
        }
        private volatile Size current;
        internal void Reset() {current=null;}

        // The intermediate transparent band is not part of any hover target.
        internal Rectangle Content(Rectangle bounds,float scale)
        {
            var size=current;
            if(size==null || size.Scale!=scale || size.Height!=bounds.Height) return bounds;
            int pad=size.Padding;
            if(pad==0 || size.Width+Math.Abs(pad)!=bounds.Width) return bounds;
            return new Rectangle(bounds.Left+Math.Max(0,pad),bounds.Top,size.Width,bounds.Height);
        }

        // Called from the draw pipe. Only a change of device geometry needs
        // inspection. A placeholder while the collector starts is not a change.
        internal int Observe(int width,int height,float scale,int count,int hidden,Action schedule)
        {
            if(count==0) return 0;
            var old=current;
            if(old!=null && old.Width==width && old.Height==height && old.Scale==scale &&
                old.Count==count && old.Hidden==hidden) return old.Padding;
            var size=new Size{Width=width,Height=height,Scale=scale,Count=count,Hidden=hidden};
            if(old!=null && old.Scale==scale && old.Height==height && old.Count>count)
                size.Removed=old.Width-width;
            if(size.Removed>0 || (old==null && hidden>0)) size.Pending=1;
            current=size;
            if(size.Pending!=0) schedule();
            return 0;
        }

        // The hole must be on the shrinking side, and match the actual change.
        // For an already saved 2.4.1 layout, require whole hidden cells.
        internal static int Hole(Slot[] row,bool right,int width,int count,int hidden,int removed,int tolerance)
        {
            int at=Array.FindIndex(row,s=>s.Key=="wireless");
            int seam=right ? at : at+1;
            if(at<0 || seam<=0 || seam>=row.Length || row[at].Width!=width ||
               count<=0 || width<count || width%count!=0) return 0;
            int gap=row[seam].Left-row[seam-1].Right;
            if(gap<=tolerance) return 0;
            for(int i=1;i<row.Length;i++)
                if(i!=seam && Math.Abs(row[i].Left-row[i-1].Right)>1) return 0;
            if(removed>0) return Math.Abs(removed-gap)<=tolerance ? gap : 0;
            int tile=width/count;
            int missing=(gap+tile/2)/tile;
            return missing>0 && missing<=hidden && Math.Abs(missing*tile-gap)<=tolerance ? gap : 0;
        }

        // Each step is inside the host's 10-DIP snap radius. Let BatteryHub
        // bring the entire row together, then confirm that exact position.
        // No guessed coordinates are written to settings.ini.
        internal static bool Joined(Slot[] before,Slot[] now,bool right,int width)
        {
            if(before.Length!=now.Length || now.Length<2) return false;
            int last=now.Length-1;
            if(right ? now[last].Right!=before[last].Right : now[0].Left!=before[0].Left) return false;
            for(int i=0;i<now.Length;i++)
                if(now[i].Key!=before[i].Key || now[i].Y!=before[i].Y ||
                   now[i].Width!=(now[i].Key=="wireless"?width:before[i].Width) ||
                   (i>0 && Math.Abs(now[i].Left-now[i-1].Right)>1)) return false;
            return true;
        }

        // Runs on the placement timer, never on stdin. The host can keep
        // requesting frames and returning place.* while the row settles.
        internal void Compact(int pid,Settings settings,Action redraw)
        {
            var size=current;
            if(size==null || Volatile.Read(ref size.Pending)==0) return;
            var window=TaskbarOrder.MainWindow(pid);
            if(window==IntPtr.Zero) return;
            Compact(settings,redraw,()=>{
                int snap;
                var row=TaskbarOrder.Inspect(pid,out snap);
                return snap==(int)(10*size.Scale) && size==current && TaskbarOrder.Idle(window,pid) ? row : new Slot[0];
            },edge=>TaskbarOrder.Keep(window,edge));
        }

        internal void Compact(Settings settings,Action redraw,Func<Slot[]> inspect,Action<Slot> keep)
        {
            var size=current;
            if(size==null || Interlocked.Exchange(ref size.Pending,0)==0) return;
            int snap=(int)(10*size.Scale);
            var row=inspect();
            bool right;
            if(!settings.DeviceRow(row,size.Scale,out right)) return;
            int tolerance=(int)Math.Ceiling(2*size.Scale);
            int extra=Hole(row,right,size.Width,size.Count,size.Hidden,size.Removed,tolerance);
            int step=snap-tolerance;
            if(extra<=snap || step<=0 || (long)(size.Width+extra)*size.Height>1048576) return;
            var elapsed=Stopwatch.StartNew();
            try
            {
                while(extra>0 && size==current && elapsed.ElapsedMilliseconds<4000)
                {
                    extra=Math.Max(0,extra-step);
                    size.Padding=right?extra:-extra;
                    redraw();
                    long until=elapsed.ElapsedMilliseconds+650;
                    while(true)
                    {
                        Thread.Sleep(15);
                        var now=inspect();
                        if(size!=current || row.Length!=now.Length || elapsed.ElapsedMilliseconds>until) return;
                        if(!Joined(row,now,right,size.Width+extra)) continue;
                        keep(now[right?now.Length-1:0]);
                        break;
                    }
                }
            }
            finally
            {
                if(size.Padding!=0) {size.Padding=0; redraw();}
            }
        }
    }
}
