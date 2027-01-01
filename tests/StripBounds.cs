using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;

namespace CorePair
{
    // Geometry assertions only. The integration test never sends input or reads the desktop.
    internal static class StripBounds
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left,Top,Right,Bottom; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr prev, string type, string name);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect bounds);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,System.Text.StringBuilder text,int max);
        public static int Main(string[] args)
        {
            var bars=Process.GetProcessesByName("batteryhub-taskbar").Select(p=>p.Id).ToArray();
            IntPtr taskbar=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
            if(taskbar==IntPtr.Zero) return 1;
            int mainPid;
            var main=FindWindowEx(IntPtr.Zero,IntPtr.Zero,"BatteryHub.Taskbar.Main",null);
            GetWindowThreadProcessId(main,out mainPid);
            Console.WriteLine("Main {0} PID {1}",main,mainPid);
            Rect tray;
            if(GetWindowRect(FindWindowEx(taskbar,IntPtr.Zero,"TrayNotifyWnd",null),out tray)) Console.WriteLine("Tray left: "+tray.Left);
            var xs=new SortedDictionary<int,int>();
            foreach(var parent in new[]{taskbar,IntPtr.Zero})
            {
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(parent,h,"BatteryHub.Taskbar.Strip",null))!=IntPtr.Zero)
                {
                    int pid; Rect r;
                    GetWindowThreadProcessId(h,out pid);
                    if(!bars.Contains(pid) || !IsWindowVisible(h) || !GetWindowRect(h,out r) || r.Right-r.Left<=1) continue;
                    var name=new System.Text.StringBuilder(128);
                    GetWindowText(h,name,128);
                    string key=name.ToString().StartsWith("bh:corepair:")?name.ToString():"other";
                    Console.WriteLine(key+" strip {0:x}: x={1}..{2}, {3}x{4}",h.ToInt64(),r.Left,r.Right,r.Right-r.Left,r.Bottom-r.Top);
                    xs[r.Left]=r.Right-r.Left;
                }
            }
            Console.WriteLine("Left to right: "+string.Join(" ",xs.Values));
            if(args.Length==0) return xs.Count>0?0:1;
            var expected=args.Select(int.Parse).ToArray();
            return Enumerable.Range(0,xs.Count).Any(i=>xs.Values.Skip(i).Take(expected.Length).SequenceEqual(expected))?0:2;
        }
    }
}
