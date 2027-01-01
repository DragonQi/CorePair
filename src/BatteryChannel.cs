using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CorePair
{
    // Read-only dashboard receiver for BatteryHub 3.1. The host enumerates
    // top-level Dashboard windows and sends each the same UTF-8 snapshot.
    // No KEY_PROP, no selection acknowledgement, no activation or requests.
    // Created on the existing message loop only while the widget is enabled.
    internal sealed partial class BatteryChannel : IDisposable
    {
        private const string ClassName="BatteryHub.Dashboard";
        private const int CopyData=0x4a, MaxBytes=1024*1024;
        private const uint Popup=0x80000000, ToolNoActivate=0x08000080;
        private delegate IntPtr Procedure(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Style;
            public Procedure Proc;
            public int ClassBytes,WindowBytes;
            public IntPtr Instance,Icon,Cursor,Brush,Menu;
            public string Name;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Payload { public IntPtr Kind; public int Size; public IntPtr Data; }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern ushort RegisterClass(ref WindowClass wc);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool UnregisterClass(string name,IntPtr module);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex,string type,string title,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr module,IntPtr param);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
        private readonly Collector sensors;
        private readonly Procedure handler;
        private readonly IntPtr module=GetModuleHandle(null);
        private IntPtr listener, main;
        private int owner;
        private long retry;
        private string registration;

        internal BatteryChannel(Collector sensors)
        {
            this.sensors=sensors;
            handler=Receive;
        }

        internal void Sync(int pid,long ms)
        {
            if(pid!=owner || !sensors.WirelessEnabled)
            {
                if(listener!=IntPtr.Zero) Stop();
                owner=pid;
                retry=0;
            }
            if(pid<=0 || !sensors.WirelessEnabled || listener!=IntPtr.Zero || ms<retry) return;
            retry=ms+30000;
            main=TaskbarOrder.MainWindow(pid);
            if(main==IntPtr.Zero) return;
            Open(ClassName,IntPtr.Zero);
        }

        private void Open(string name,IntPtr parent)
        {
            if(registration==null)
            {
                var wc=new WindowClass{Instance=module,Name=name,Proc=handler};
                if(RegisterClass(ref wc)==0) return;
                registration=name;
            }
            listener=CreateWindowEx(ToolNoActivate,registration,"CorePair",Popup,0,0,0,0,
                parent,IntPtr.Zero,module,IntPtr.Zero);
        }

        internal static bool Valid(IntPtr sender,IntPtr expected,long kind,int bytes)
        {
            return sender!=IntPtr.Zero && sender==expected && kind==1 && bytes>=0 && bytes<=MaxBytes;
        }
        private IntPtr Receive(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp)
        {
            // Always return zero for WM_DASH_TAB so BatteryHub can open or
            // focus its real settings window. Processing happens off this loop.
            if(msg==CopyData)
            {
                if(lp==IntPtr.Zero || wp!=main || main==IntPtr.Zero) return IntPtr.Zero;
                try
                {
                    var p=(Payload)Marshal.PtrToStructure(lp,typeof(Payload));
                    if(!Valid(wp,main,p.Kind.ToInt64(),p.Size) || (p.Size>0 && p.Data==IntPtr.Zero)) return IntPtr.Zero;
                    var bytes=new byte[p.Size];
                    if(p.Size!=0) Marshal.Copy(p.Data,bytes,0,p.Size);
                    sensors.ReceiveBatteries(new UTF8Encoding(false,true).GetString(bytes));
                    return new IntPtr(1);
                }
                catch(Exception) {return IntPtr.Zero;}
            }
            if(msg==0x10) { Stop();return IntPtr.Zero; }
            if(msg>=0x8000) return IntPtr.Zero;
            return DefWindowProc(hwnd,msg,wp,lp);
        }
        private void Stop()
        {
            var h=listener;
            listener=main=IntPtr.Zero;
            if(h!=IntPtr.Zero) DestroyWindow(h);
        }
        public void Dispose()
        {
            Stop();
            if(registration!=null) UnregisterClass(registration,module);
            GC.KeepAlive(handler);
        }
    }
}
