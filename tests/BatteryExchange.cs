using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CorePair
{
    // Both endpoints are message-only handles in two test processes. Neither
    // endpoint can be discovered as a desktop window by the running host.
    internal sealed partial class BatteryChannel
    {
        private static readonly IntPtr MessageOnly=new IntPtr(-3);
        private const string TestPrefix="CorePair.Test.Batteries.";
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string type,string title);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr w,uint msg,IntPtr from,ref Payload data,uint flags,uint timeout,out IntPtr result);

        internal static int FixtureSend(string token)
        {
            Guid nonce;
            if(!Guid.TryParseExact(token,"N",out nonce)) return 1;
            var sender=CreateWindowEx(0,"STATIC","",0,0,0,0,0,MessageOnly,IntPtr.Zero,GetModuleHandle(null),IntPtr.Zero);
            if(sender==IntPtr.Zero) return 2;
            try
            {
                Console.WriteLine(sender.ToInt64());
                var content=Console.ReadLine();
                if(content==null) return 3;
                var receiver=FindWindowEx(MessageOnly,IntPtr.Zero,TestPrefix+nonce.ToString("N"),"CorePair");
                if(receiver==IntPtr.Zero) return 4;
                var bytes=Convert.FromBase64String(content);
                var p=new Payload{Kind=new IntPtr(1),Size=bytes.Length,Data=Marshal.AllocHGlobal(bytes.Length)};
                try
                {
                    Marshal.Copy(bytes,0,p.Data,p.Size);
                    IntPtr result;
                    if(SendMessageTimeout(receiver,CopyData,IntPtr.Zero,ref p,2,2000,out result)==IntPtr.Zero ||
                        result!=IntPtr.Zero) return 5;
                    if(SendMessageTimeout(receiver,CopyData,sender,ref p,2,2000,out result)==IntPtr.Zero ||
                        result!=new IntPtr(1)) return 6;
                    return 0;
                }
                finally {Marshal.FreeHGlobal(p.Data);}
            }
            finally {DestroyWindow(sender);}
        }

        internal static bool Exchange(string message)
        {
            string token=Guid.NewGuid().ToString("N");
            var start=new ProcessStartInfo(typeof(Tests).Assembly.Location,"battery-sender "+token)
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            };
            using(var sensors=new Collector())
            using(var channel=new BatteryChannel(sensors))
            using(var source=Process.Start(start))
            {
                sensors.Update(Metrics.Wireless,500);
                var greeting=source.StandardOutput.ReadLineAsync();
                if(!greeting.Wait(3000) || greeting.Result==null) throw new Exception("Test sender did not start");
                channel.main=new IntPtr(long.Parse(greeting.Result));
                channel.Open(TestPrefix+token,MessageOnly);
                if(channel.listener==IntPtr.Zero) throw new Exception("Message-only registration failed");
                source.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(message)));
                source.StandardInput.Close();
                var clock=Stopwatch.StartNew();
                while(clock.ElapsedMilliseconds<5000)
                {
                    System.Windows.Forms.Application.DoEvents();
                    if(source.HasExited)
                    {
                        if(source.ExitCode!=0) throw new Exception("Test sender failure "+source.ExitCode);
                        var data=sensors.Read().Batteries;
                        if(data!=null && data.Length==4 && data[0].Name=="Мышь" && data[1].Powered &&
                           data[2].Left==64 && data[3].Level==null)
                        {
                            sensors.Update(Metrics.None,500);
                            channel.Sync(0,0);
                            return channel.listener==IntPtr.Zero && sensors.Read().Batteries==null;
                        }
                    }
                    Thread.Sleep(10);
                }
                throw new TimeoutException("Test battery message did not reach Collector");
            }
        }
    }
}
