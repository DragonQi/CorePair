using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace CorePair
{
    internal sealed class GraphicsAdapter
    {
        public string Name="",Pci="";
        public uint Vendor,Device,Subsystem,Flags,KmtFlags;
        public ulong Luid,Dedicated;
        public bool Display,Linked;
        // A LUID is only stable until reboot. Use the hardware tuple and bus
        // location for a saved choice, the LUID for measurements in this session.
        public string Id {get{return Vendor.ToString("X4")+"-"+Device.ToString("X4")+"-"+Subsystem.ToString("X8")+"-"+Pci;}}
        public string Caption {get{return Name+(Pci==""?"":"  ·  PCI "+Pci);}}
        public bool Hardware {get{return Luid!=0 && (Flags&3)==0 && Vendor!=0x1414 && (KmtFlags==0 || ((KmtFlags&1)!=0 && (KmtFlags&0x8c4)==0));}}
    }

    internal static class GraphicsAdapters
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct Desc
        {
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
            public uint Vendor,Device,Subsystem,Revision;
            public ulong Dedicated,System,Shared,Luid;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Open {public ulong Luid;public uint Handle;}
        [StructLayout(LayoutKind.Sequential)]
        private struct Request {public uint Handle,Type;public IntPtr Data;public uint Size;}
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid,out IntPtr factory);
        [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref Open adapter);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Request request);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int Enumerate(IntPtr factory,uint index,out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int Description(IntPtr adapter,out Desc value);
        private static Delegate Method(IntPtr obj,int slot,Type type)
        {
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size),type);
        }
        private static byte[] Query(ulong luid,uint kind,int size)
        {
            var a=new Open{Luid=luid};
            if(D3DKMTOpenAdapterFromLuid(ref a)!=0) return null;
            try
            {
                var bytes=new byte[size];
                var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);
                try
                {
                    var q=new Request{Handle=a.Handle,Type=kind,Data=pinned.AddrOfPinnedObject(),Size=(uint)size};
                    return D3DKMTQueryAdapterInfo(ref q)==0 ? bytes : null;
                }
                finally {pinned.Free();}
            }
            finally {D3DKMTCloseAdapter(ref a.Handle);}
        }
        private static void Address(GraphicsAdapter adapter)
        {
            try
            {
                var type=Query(adapter.Luid,15,4);
                if(type!=null) adapter.KmtFlags=BitConverter.ToUInt32(type,0);
                var linked=Query(adapter.Luid,30,4);
                adapter.Linked=linked!=null && BitConverter.ToUInt32(linked,0)>1;
                if(adapter.Linked) return;
                var addr=Query(adapter.Luid,6,12);
                if(addr==null) return;
                uint bus=BitConverter.ToUInt32(addr,0),slot=BitConverter.ToUInt32(addr,4),fn=BitConverter.ToUInt32(addr,8);
                if(bus<=255 && slot<=31 && fn<=7 && (bus+slot+fn)>0)
                    adapter.Pci=bus.ToString("X2")+":"+slot.ToString("X2")+"."+fn;
            }
            catch(EntryPointNotFoundException) {}
        }
        public static int? Temperature(GraphicsAdapter adapter)
        {
            if(adapter.Linked) return null;
            try
            {
                var info=Query(adapter.Luid,62,64);
                // ADAPTER_PERFDATA.Temperature in tenths of a degree. Power is
                // a percentage of a budget, never report that number as watts.
                if(info==null) return null;
                uint n=BitConverter.ToUInt32(info,56);
                return n>=10 && n<=1500?(int?)((n+5)/10):null;
            }
            catch(EntryPointNotFoundException) {return null;}
        }

        public static GraphicsAdapter[] Normalize(IEnumerable<GraphicsAdapter> all)
        {
            return all.Where(a=>a.Hardware).GroupBy(a=>a.Luid).Select(g=>g.First())
                .OrderBy(a=>a.Linked).ThenByDescending(a=>a.Display).ThenByDescending(a=>a.Dedicated)
                .ThenBy(a=>a.Id,StringComparer.Ordinal).ToArray();
        }
        public static GraphicsAdapter Choose(GraphicsAdapter[] list,string saved)
        {
            if(string.IsNullOrEmpty(saved)) return list.FirstOrDefault();
            var matches=list.Where(a=>a.Id==saved).ToArray();
            return matches.Length==1?matches[0]:null;
        }
        public static GraphicsAdapter[] List()
        {
            var cards=new List<GraphicsAdapter>();
            IntPtr factory=IntPtr.Zero;
            try
            {
                var iid=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                if(CreateDXGIFactory1(ref iid,out factory)!=0) return cards.ToArray();
                var next=(Enumerate)Method(factory,12,typeof(Enumerate)); // IDXGIFactory1.EnumAdapters1
                for(uint i=0;i<64;i++)
                {
                    IntPtr p;
                    if(next(factory,i,out p)!=0 || p==IntPtr.Zero) break;
                    try
                    {
                        Desc d;
                        if(((Description)Method(p,10,typeof(Description)))(p,out d)!=0) continue;
                        var card=new GraphicsAdapter{Name=d.Name,Vendor=d.Vendor,Device=d.Device,Subsystem=d.Subsystem,
                            Dedicated=d.Dedicated,Luid=d.Luid,Flags=d.Flags};
                        if(!card.Hardware) continue;
                        IntPtr output;
                        if(((Enumerate)Method(p,7,typeof(Enumerate)))(p,0,out output)==0 && output!=IntPtr.Zero)
                        {card.Display=true;Marshal.Release(output);}
                        Address(card);
                        cards.Add(card);
                    }
                    finally {Marshal.Release(p);}
                }
            }
            catch(Exception e) {Console.Error.WriteLine("DXGI: "+e.GetType().Name);}
            finally { if(factory!=IntPtr.Zero) Marshal.Release(factory); }
            return Normalize(cards);
        }
    }
}
