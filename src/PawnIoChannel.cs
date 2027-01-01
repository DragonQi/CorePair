using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;

namespace CorePair
{
    // Components 3.1 helper.rs + cputemp.rs. The official helper is the ONLY driver client.
    internal sealed class PawnIoChannel : IDisposable
    {
        private const string Wanted = @"Global\BatteryHubCpuTempWanted";
        private const string Map = @"Global\BatteryHubCpuTemp";
        private const string TaskName = "BatteryHub CPU temperature";
        private Mutex signal;
        private readonly Stopwatch lastRequest = new Stopwatch();

        public bool Requested { get { return signal != null; } }

        public void SetWanted(bool enabled)
        {
            if (!enabled) Dispose();
            else if (signal == null)
            {
                // Existence signals demand. Nobody takes ownership or waits on it.
                try { signal = new Mutex(false, Wanted); }
                catch (UnauthorizedAccessException) { }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (IOException) { }
            }
        }

        public void Dispose()
        {
            if (signal != null) signal.Dispose();
            signal = null;
        }

        public static bool Fresh(long stamp, long now)
        {
            return stamp > 0 && stamp <= now && now - stamp <= 30;
        }

        public static int? Decode(byte[] block, long now, out long stamp)
        {
            stamp = 0;
            if (block.Length != 16 || BitConverter.ToUInt32(block, 0) != 0x54434842) return null;
            int degrees = BitConverter.ToInt32(block, 4);
            long time = BitConverter.ToInt64(block, 8);
            if (degrees < 1 || degrees > 125 || !Fresh(time, now)) return null;
            stamp = time;
            return degrees;
        }

        private static int? ReadMap(out long stamp)
        {
            stamp = 0;
            try
            {
                // Close after each sample: never keep a dead writer's mapping alive.
                using (var map = MemoryMappedFile.OpenExisting(Map, MemoryMappedFileRights.Read))
                using (var view = map.CreateViewAccessor(0, 16, MemoryMappedFileAccess.Read))
                {
                    var block = new byte[16];
                    if (view.ReadArray(0, block, 0, 16) != 16) return null;
                    return Decode(block, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), out stamp);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public int? Read(out long stamp)
        {
            int? degrees = ReadMap(out stamp);
            if (!degrees.HasValue && Requested && (!lastRequest.IsRunning || lastRequest.ElapsedMilliseconds >= 15000))
            {
                lastRequest.Restart();
                TryStartInstalledHelper();
            }
            return degrees??CpuTemperature.Fallback(out stamp);
        }

        // Use the local Task Scheduler COM interface: no console and no child process.
        // Refuse to start a different program even if its task has the same name.
        internal static bool TryStartInstalledHelper(bool checkOnly = false)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                       @"BatteryHub add-ons\components");
            string exe = Path.Combine(root, "batteryhub-cputemp.exe");
            if (!File.Exists(exe) || !File.Exists(Path.Combine(root, "helper-4"))) return false;
            try
            {
                dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                scheduler.Connect();
                dynamic task = scheduler.GetFolder(@"\").GetTask(TaskName);
                dynamic actions = task.Definition.Actions;
                if (actions.Count != 1) return false;
                dynamic action = actions[1];
                if (action.Type != 0 || !String.Equals((string)action.Path, exe, StringComparison.OrdinalIgnoreCase)
                    || (string)action.Arguments != "--addon-admin components helper") return false;
                if (checkOnly || task.State == 4) return true;
                if (DateTime.Now - (DateTime)task.LastRunTime < TimeSpan.FromSeconds(15)) return false;
                task.Run(null);
                return true;
            }
            catch (COMException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return false; }
        }
    }
}
