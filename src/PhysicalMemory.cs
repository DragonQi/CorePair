using System;
using System.Runtime.InteropServices;

namespace CorePair
{
    internal static class PhysicalMemory
    {
        private static readonly Lazy<int> Digits = new Lazy<int>(() => {
            var status = new Status { Length = (uint)Marshal.SizeOf(typeof(Status)) };
            if (!GlobalMemoryStatusEx(ref status)) return 3;
            return Math.Max(2, Math.Ceiling(status.Total / (double)(1L << 30)).ToString("0").Length);
        });
        public static int WholeDigits { get { return Digits.Value; } }

        [StructLayout(LayoutKind.Sequential)]
        private struct Status
        {
            public uint Length, Load;
            public ulong Total, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
        }

        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref Status status);

        public static void Read(ref Sample sample)
        {
            var status = new Status { Length = (uint)Marshal.SizeOf(typeof(Status)) };
            if (GlobalMemoryStatusEx(ref status)) Decode(ref sample, status.Total, status.Available);
            else Decode(ref sample, 0, 0);
        }

        public static void Decode(ref Sample sample, ulong total, ulong available)
        {
            sample.RamLoad = sample.RamTenths = null;
            sample.RamTotal=sample.RamFree=0;
            if (total == 0 || available > total) return;
            sample.RamTotal=total; sample.RamFree=available;
            double used = total - available;
            double tenths = Math.Round(used * 10 / (1L << 30), MidpointRounding.AwayFromZero);
            if (tenths > int.MaxValue) return;
            sample.RamLoad = (int)Math.Round(used * 100 / total, MidpointRounding.AwayFromZero);
            sample.RamTenths = (int)tenths;
        }
    }
}
