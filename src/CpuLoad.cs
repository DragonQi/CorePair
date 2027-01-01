using System;
using System.Runtime.InteropServices;

namespace CorePair
{
    // PdhAddEnglishCounter works on localized Windows. Utility takes frequency into account.
    internal sealed class CpuLoad : IDisposable
    {
        private IntPtr query, counter;
        private long idle, total;
        private bool haveTimes;

        [StructLayout(LayoutKind.Sequential)]
        private struct Value { public uint Status; public double Number; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value value);
        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        public CpuLoad()
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) == 0 &&
                PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Utility",
                                      IntPtr.Zero, out counter) != 0) Dispose();
        }

        public bool UsingUtility { get; private set; }

        public int? Read()
        {
            long i, k, u;
            int? fallback = null;
            if (GetSystemTimes(out i, out k, out u))
            {
                long dt = k + u - total, di = i - idle;
                if (haveTimes && dt > 0 && di >= 0 && di <= dt)
                    fallback = (int)Math.Round(100.0 * (dt - di) / dt);
                idle = i;
                total = k + u;
                haveTimes = true;
            }
            else haveTimes = false;
            Value value;
            UsingUtility = query != IntPtr.Zero && PdhCollectQueryData(query) == 0;
            if (UsingUtility && PdhGetFormattedCounterValue(counter, 0x200, IntPtr.Zero, out value) == 0 &&
                value.Status <= 1 && value.Number >= 0 && !double.IsInfinity(value.Number))
                return (int)Math.Round(Math.Min(100.0, value.Number));
            UsingUtility = false;
            return fallback;
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = IntPtr.Zero;
        }
    }
}
