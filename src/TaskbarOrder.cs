using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Interop;

namespace CorePair
{
    // BatteryHub v3.1 src/widget_overview.rs -> float.rs::command/move_on.
    // The JSON widgets array announces availability, not physical coordinates.
    // Use the same typed IPC as My taskbar, exclusively for CorePair neighbours
    // on the primary monitor. No input simulation or writes to other processes.
    internal static class TaskbarOrder
    {
        private const int CopyWidgets=41;
        private const string Prefix="bh:corepair:";
        private const string Unavailable="Порядок не применён. Перетащите виджеты в «Моей панели».";
        private const string Separated="Соберите виджеты CorePair рядом в «Моей панели».";
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct CopyData { public IntPtr Kind; public int Size; public IntPtr Data; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prev,string type,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder title,int size);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect bounds);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr SendMessageTimeout(IntPtr window,uint msg,IntPtr sender,ref CopyData data,uint flags,uint timeout,out IntPtr result);

        internal sealed class Slot
        {
            public string Key;
            public int Left,Right,Y;
            public int Width { get {return Right-Left;} }
        }

        // Match the source of the draw buffer. A standalone/test copy must
        // never move the user's taskbar, nor assume another version's protocol.
        internal static IntPtr MainWindow(int pid)
        {
            if(pid<=0) return IntPtr.Zero;
            var window=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Main",null);
            int owner;
            if(window==IntPtr.Zero || GetWindowThreadProcessId(window,out owner)==0 || owner!=pid) return IntPtr.Zero;
            try
            {
                using(var p=Process.GetProcessById(pid))
                    if(p.ProcessName.Equals("batteryhub-taskbar",StringComparison.OrdinalIgnoreCase) &&
                        p.MainModule.FileVersionInfo.ProductVersion.StartsWith("3.1.",StringComparison.Ordinal)) return window;
            }
            catch(ArgumentException) {}
            catch(InvalidOperationException) {}
            catch(System.ComponentModel.Win32Exception) {}
            return IntPtr.Zero;
        }

        internal static float Scale()
        {
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            return bar==IntPtr.Zero?1:Math.Max(96,GetDpiForWindow(bar))/96f;
        }

        internal static bool Idle(IntPtr window,int pid)
        {
            int owner;
            return GetWindowThreadProcessId(window,out owner)!=0 && owner==pid &&
                GetAsyncKeyState(1)>=0 && GetAsyncKeyState(2)>=0;
        }

        internal static Slot[] Inspect(int pid,out int snap)
        {
            snap=0;
            var bar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            Rect r;
            if(bar==IntPtr.Zero || !GetWindowRect(bar,out r) || r.Right-r.Left<=r.Bottom-r.Top) return new Slot[0];
            snap=(int)(10*Math.Max(96,GetDpiForWindow(bar))/96);
            var row=new List<Slot>();
            foreach(var parent in new[]{bar,IntPtr.Zero})
            {
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(parent,h,"BatteryHub.Taskbar.Strip",null))!=IntPtr.Zero)
                {
                    int owner;
                    Rect bounds;
                    if(GetWindowThreadProcessId(h,out owner)==0 || owner!=pid || !IsWindowVisible(h) ||
                       !GetWindowRect(h,out bounds) || bounds.Right-bounds.Left<3 ||
                       bounds.Bottom<=r.Top || bounds.Top>=r.Bottom || bounds.Left<r.Left || bounds.Right>r.Right) continue;
                    var text=new StringBuilder(128);
                    GetWindowText(h,text,128);
                    string name=text.ToString();
                    string key=name.StartsWith(Prefix,StringComparison.Ordinal)?name.Substring(Prefix.Length):"";
                    row.Add(new Slot{Key=Devices.Index(key)<0?"":key,Left=bounds.Left,Right=bounds.Right,Y=(r.Top+r.Bottom)/2});
                }
            }
            return row.OrderBy(x=>x.Left).ToArray();
        }

        internal static string[] Visible(int pid)
        {
            int snap;
            return pid<=0?new string[0]:Inspect(pid,out snap).Where(x=>x.Key!="").Select(x=>x.Key).ToArray();
        }

        // Insertion sort by adjacent moves. Check the actual neighbour every
        // time, including non-CorePair slots. Never jump across another add-on.
        internal static string Next(Slot[] row,string[] wanted,int snap)
        {
            var keys=row.Where(x=>x.Key!="").Select(x=>x.Key).ToArray();
            if(keys.Length!=wanted.Length || !keys.OrderBy(k=>k).SequenceEqual(wanted.OrderBy(k=>k)) ||
               keys.Distinct().Count()!=keys.Length || keys.Any(k=>Devices.Index(k)<0))
                throw new InvalidOperationException("Состав панели изменился. Откройте редактор заново.");
            for(int i=0;i<keys.Length;i++)
            {
                if(keys[i]==wanted[i]) continue;
                int at=Array.FindIndex(row,x=>x.Key==wanted[i]);
                int first=Array.FindIndex(row,x=>x.Key==keys[i]);
                for(int j=at;j>first;--j)
                    if(row[j-1].Key=="" || row[j].Left-row[j-1].Right>snap || row[j].Left<row[j-1].Right-1)
                        throw new InvalidOperationException(Separated);
                return wanted[i];
            }
            return null;
        }

        // Confirm an already aligned row at its current position. This lets
        // BatteryHub save its native anchors without moving the mouse.
        internal static void Keep(IntPtr window,Slot edge)
        {
            Send(window,"drop",edge.Key,(edge.Left+edge.Width/2)+"|"+edge.Y);
        }

        private static void Send(IntPtr window,string command,string key,string args)
        {
            if(Devices.Index(key)<0) throw new InvalidOperationException(Unavailable);
            // Primary monitor origin is 0,0. "*" would move independent copies too.
            byte[] data=Encoding.UTF8.GetBytes(command+"|corepair:"+key+"|"+args);
            var buffer=GCHandle.Alloc(data,GCHandleType.Pinned);
            try
            {
                var packet=new CopyData{Kind=(IntPtr)CopyWidgets, Size=data.Length, Data=buffer.AddrOfPinnedObject()};
                IntPtr result;
                var source=HwndSource.CurrentSources.OfType<HwndSource>().FirstOrDefault(w=>w.Dispatcher.CheckAccess() && w.RootVisual is System.Windows.Window);
                IntPtr sender=source==null?IntPtr.Zero:source.Handle;
                if(SendMessageTimeout(window,0x004A,sender,ref packet,2,1000,out result)==IntPtr.Zero)
                    throw new InvalidOperationException("BatteryHub не принял запрос перемещения. Код "+Marshal.GetLastWin32Error()+".");
                if(result==IntPtr.Zero) throw new InvalidOperationException("BatteryHub отклонил запрос перемещения.");
            }
            finally { buffer.Free(); }
        }

        // Called outside the stdin lock. BatteryHub sends place.* back over
        // that pipe while processing the command. Confirm movement by keys:
        // a successful WM_COPYDATA return alone is not an acknowledgement.
        internal static void Apply(int pid,string[] wanted)
        {
            if(wanted.Length<2) return;
            var window=MainWindow(pid);
            if(window==IntPtr.Zero)
                throw new InvalidOperationException(pid<=0?"Дождитесь первого кадра на панели.":"Не найден процесс панели BatteryHub 3.1 ("+pid+").");
            int snap;
            var row=Inspect(pid,out snap);
            int moves=wanted.Length*(wanted.Length-1)/2;
            for(int count=0;count<=moves;count++)
            {
                string key=Next(row,wanted,snap);
                if(key==null) return;
                if(count==moves) break;
                var expected=row.Where(s=>s.Key!="").Select(s=>s.Key).ToList();
                int at=expected.IndexOf(key);
                expected.RemoveAt(at);
                expected.Insert(at-1,key);
                Send(window,"move",key,"0,0|-1");
                var elapsed=Stopwatch.StartNew();
                do
                {
                    row=Inspect(pid,out snap);
                    if(row.Where(s=>s.Key!="").Select(s=>s.Key).SequenceEqual(expected) &&
                       row.Zip(row.Skip(1),(l,r)=>r.Left>=l.Right-1).All(b=>b)) break;
                    if(elapsed.ElapsedMilliseconds>=600) throw new InvalidOperationException("BatteryHub не передвинул виджет. Проверьте расположение на панели.");
                    Thread.Sleep(15);
                } while(true);
            }
            throw new InvalidOperationException(Unavailable);
        }
    }
}
