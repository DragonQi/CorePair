using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CorePair
{
    // NVML from the installed x64 NVIDIA driver. No nvidia-smi subprocesses.
    internal sealed class Nvidia : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Utilization { public uint Gpu, Memory; }
        private const string Dll = "nvml.dll";
        [DllImport(Dll)] private static extern int nvmlInit_v2();
        [DllImport(Dll)] private static extern int nvmlShutdown();
        [DllImport(Dll,CharSet=CharSet.Ansi,ExactSpelling=true)]
        private static extern int nvmlDeviceGetHandleByPciBusId_v2(string busId,out IntPtr device);
        [StructLayout(LayoutKind.Sequential,Size=68)]
        private struct Pci
        {
            public ulong LegacyA,LegacyB;
            public uint Domain,Bus,Slot,DeviceId,Subsystem;
        }
        [DllImport(Dll)] private static extern int nvmlDeviceGetPciInfo_v3(IntPtr device,out Pci pci);
        [DllImport(Dll)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);
        [DllImport(Dll)] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint degrees);

        [StructLayout(LayoutKind.Sequential)]
        private struct Memory { public ulong Total,Free,Used; }
        [DllImport(Dll)] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device,out Memory memory);
        [DllImport(Dll)] private static extern int nvmlDeviceGetPowerUsage(IntPtr device,out uint mw);

        public void Details(ref Sample sample)
        {
            if(device==IntPtr.Zero) return;
            try
            {
                Memory m;
                if(nvmlDeviceGetMemoryInfo(device,out m)==0 && m.Total>0 && m.Used<=m.Total)
                {sample.VramUsed=m.Used; sample.VramTotal=m.Total;}
            }
            catch(EntryPointNotFoundException) {}
            try
            {
                uint mw;
                if(nvmlDeviceGetPowerUsage(device,out mw)==0 && mw<5000000)
                    sample.Watts=(int)Math.Round(mw/1000.0);
            }
            catch(EntryPointNotFoundException) {}
        }

        private readonly GraphicsAdapter adapter;
        public Nvidia(GraphicsAdapter adapter) {this.adapter=adapter;}
        private IntPtr device;
        private bool initialized;
        private readonly Stopwatch retry = new Stopwatch();

        private bool Connect()
        {
            if(adapter==null || adapter.Vendor!=0x10de || adapter.Linked || adapter.Pci=="") return false;
            if (device != IntPtr.Zero) return true;
            if (retry.IsRunning && retry.ElapsedMilliseconds < 15000) return false;
            retry.Restart();
            initialized = nvmlInit_v2() == 0;
            if (!initialized) return false;
            Pci address;
            if(nvmlDeviceGetHandleByPciBusId_v2("0000:"+adapter.Pci,out device)==0 && device!=IntPtr.Zero &&
                nvmlDeviceGetPciInfo_v3(device,out address)==0 && address.Domain==0 &&
                (address.DeviceId&65535)==adapter.Vendor && (address.DeviceId>>16)==adapter.Device &&
                adapter.Pci.StartsWith(address.Bus.ToString("X2")+":"+address.Slot.ToString("X2")+".",StringComparison.Ordinal))
                return true;
            Dispose();
            return false;
        }

        public void Read(Metrics want, out int? load, out int? temperature)
        {
            load = temperature = null;
            try
            {
                if (!Connect()) return;
                Utilization util;
                uint degrees;
                if ((want & Metrics.GpuLoad) != 0 && nvmlDeviceGetUtilizationRates(device, out util) == 0 && util.Gpu <= 100)
                    load = (int)util.Gpu;
                if ((want & Metrics.GpuTemp) != 0 && nvmlDeviceGetTemperature(device, 0, out degrees) == 0 &&
                    degrees > 0 && degrees <= 125) temperature = (int)degrees;
                if (!load.HasValue && !temperature.HasValue) Dispose();
            }
            catch (DllNotFoundException) { Dispose(); }
            catch (EntryPointNotFoundException) { Dispose(); }
            catch (BadImageFormatException) { Dispose(); }
        }

        public void Dispose()
        {
            device = IntPtr.Zero;
            if (initialized) try {nvmlShutdown();} catch(EntryPointNotFoundException) {}
            initialized = false;
        }
    }
}
