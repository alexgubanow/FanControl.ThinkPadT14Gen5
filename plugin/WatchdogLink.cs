using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace ThinkPadT14Gen5
{
    /// <summary>Plugin side of T14FanWatchdog.exe, which restores auto if this process dies or hangs.</summary>
    sealed class WatchdogLink : IDisposable
    {
        public const string FileName = "T14FanWatchdog.exe";

        readonly EventWaitHandle _heartbeat, _quit;
        readonly Process _process;

        public WatchdogLink()
        {
            string exe = Path.Combine(Path.GetDirectoryName(typeof(WatchdogLink).Assembly.Location), FileName);
            if (!File.Exists(exe)) throw new FileNotFoundException(FileName + " is not next to the plugin");

            string id = "T14Fan-" + Guid.NewGuid().ToString("N");
            _heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-beat");
            _quit = new EventWaitHandle(false, EventResetMode.ManualReset, id + "-quit");
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, id + "-ready"))
            using (var self = Process.GetCurrentProcess())
            {
                try
                {
                    _process = Process.Start(new ProcessStartInfo(exe, self.Id + " " + id)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    });
                    if (!ready.WaitOne(5000)) throw new TimeoutException(FileName + " did not start properly");
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }
        }

        public bool Alive => !_process.HasExited;

        public void Beat() => _heartbeat.Set();

        public void Dispose()
        {
            _quit.Set(); // it confirms auto on the way out
            if (_process != null)
            {
                _process.WaitForExit(3000);
                _process.Dispose();
            }
            _heartbeat.Dispose();
            _quit.Dispose();
        }
    }
}
