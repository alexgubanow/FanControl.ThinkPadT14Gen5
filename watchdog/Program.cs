using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace ThinkPadT14Gen5
{
    /// <summary>
    /// Started by the plugin as "T14FanWatchdog.exe parent-pid id". The only value it can write is auto:
    /// when FanControl exits or dies, and when it stops answering for 10 seconds.
    /// </summary>
    static class Program
    {
        const int HangMs = 10000;

        static int Main(string[] args)
        {
            if (args.Length != 2 || !int.TryParse(args[0], out int pid) || !Machine.IsSupported()) return 2;
            using (var parent = Process.GetProcessById(pid))
            using (var exited = new ProcessExit(parent))
            using (var heartbeat = EventWaitHandle.OpenExisting(args[1] + "-beat"))
            using (var quit = EventWaitHandle.OpenExisting(args[1] + "-quit"))
            using (var ecLock = new EcLock())
            using (var ports = new PawnIoEcPorts())
            {
                var fan = new FanRegisters(new Ec(ports));
                using (var ready = EventWaitHandle.OpenExisting(args[1] + "-ready")) ready.Set();

                var signals = new WaitHandle[] { quit, exited, heartbeat };
                while (true)
                {
                    int signal = WaitHandle.WaitAny(signals, HangMs);
                    if (signal == 2) continue;
                    bool ok = Restore(fan, ecLock);
                    if (signal != WaitHandle.WaitTimeout) return ok ? 0 : 1;
                }
            }
        }

        static bool Restore(FanRegisters fan, EcLock ecLock)
        {
            for (int i = 0; i < 60; i++)
            {
                bool ok = false;
                try { ecLock.Run(500, () => ok = fan.RestoreAuto(5)); }
                catch (Exception) { }
                if (ok) return true;
                Thread.Sleep(500);
            }
            return false;
        }

        sealed class ProcessExit : WaitHandle
        {
            public ProcessExit(Process process) { SafeWaitHandle = new SafeWaitHandle(process.Handle, false); }
        }
    }
}
