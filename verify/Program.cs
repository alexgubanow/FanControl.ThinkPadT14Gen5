using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading;

namespace ThinkPadT14Gen5
{
    /// <summary>
    /// Hardware check, run by verify.ps1. Exit code 0 means everything passed.
    /// 1. Reads the EC window as fast as possible while other threads make Windows read battery and temperature.
    /// 2. Runs the fan at full speed from a child process, kills that process, and expects the watchdog to restore auto.
    /// </summary>
    static class Program
    {
        const int WindowsReaders = 3;

        static readonly object Gate = new object();
        static readonly List<string> Failures = new List<string>();

        static int Main(string[] args)
        {
            if (!Machine.IsSupported()) { Console.WriteLine("Not a T14 Gen 5 Intel."); return 2; }
            try
            {
                using (var ecLock = new EcLock())
                using (var ports = new PawnIoEcPorts())
                {
                    var ec = new Ec(ports);
                    var fan = new FanRegisters(ec);
                    if (args.Length == 1 && args[0] == "hold") return Hold(fan, ecLock);

                    bool good = fan.WaitUntilPlausible(ecLock, out string seen);
                    Console.WriteLine("Start: " + seen);
                    if (!good) { Console.WriteLine("FAILED: unexpected register values"); return 1; }

                    Stress(ec, ecLock);
                    if (Failures.Count == 0)
                    {
                        try { Watchdog(fan, ecLock); }
                        finally { Restore(fan, ecLock); }
                    }
                    else Console.WriteLine("Fan test skipped.");
                }
            }
            catch (Exception e) { Fail(e.Message); }

            Console.WriteLine();
            foreach (string failure in Failures) Console.WriteLine("FAILED: " + failure);
            if (Failures.Count == 0) Console.WriteLine("ALL PASSED");
            return Failures.Count == 0 ? 0 : 1;
        }

        static void Stress(Ec ec, EcLock ecLock)
        {
            Console.WriteLine();
            Console.WriteLine("1. EC window reads, alone and while Windows reads the battery (about 70 s)");
            DateTime started = DateTime.Now;
            Battery first = Battery.Read();
            if (first == null) { Fail("Windows shows no battery before the test"); return; }
            Console.WriteLine("   battery: " + first);

            bool thermal = true;
            try { ReadThermalZone(); } catch (ManagementException) { thermal = false; Console.WriteLine("   (no Windows temperature query on this machine, battery only)"); }

            Sample(ec, ecLock, "alone, full rate", 15, 0);

            var stop = new ManualResetEvent(false);
            int windowsReads = 0, missing = 0, odd = 0, wmiErrors = 0;
            var readers = Enumerable.Range(0, WindowsReaders).Select(n => new Thread(() =>
            {
                while (!stop.WaitOne(0))
                {
                    try
                    {
                        Battery now = Battery.Read();
                        if (thermal) ReadThermalZone();
                        Interlocked.Increment(ref windowsReads);
                        if (now == null) Interlocked.Increment(ref missing);
                        else if (!now.IsCloseTo(first)) { Interlocked.Increment(ref odd); lock (Gate) Console.WriteLine("   odd battery reading: " + now); }
                    }
                    catch (Exception) { Interlocked.Increment(ref wmiErrors); }
                }
            }) { IsBackground = true }).ToList();
            readers.ForEach(t => t.Start());

            Sample(ec, ecLock, "with Windows, full rate", 30, 0);
            Sample(ec, ecLock, "with Windows, slower", 25, 10);
            stop.Set();
            readers.ForEach(t => t.Join(10000));

            int events = CountEcEvents(started);
            Console.WriteLine("   Windows: " + windowsReads + " rounds, battery missing " + missing + ", odd " + odd + ", query errors " + wmiErrors);
            Console.WriteLine("   ACPI event 13/15 during the test: " + events);

            if (windowsReads < 100) Fail("too few Windows battery reads to judge");
            if (missing > 0) Fail("the battery disappeared during the test");
            if (odd > 0) Fail("Windows got implausible battery values");
            if (wmiErrors > 0) Fail("Windows battery or temperature queries failed");
            if (events > 0) Fail("Windows logged EC errors");
        }

        /// <summary>Reads each register on its own and reports exactly what went wrong, by register and raw value.</summary>
        static void Sample(Ec ec, EcLock ecLock, string name, int seconds, int pauseMs)
        {
            var registers = new[] { FanRegisters.Level, FanRegisters.Temperature, FanRegisters.RpmHigh, FanRegisters.RpmLow };
            var values = registers.ToDictionary(r => r, r => new SortedDictionary<byte, int>());
            var timeouts = new SortedDictionary<string, int>();
            int reads = 0, bad = 0, badRpm = 0, lockMisses = 0, lastTemperature = -1;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                bool locked = ecLock.Run(500, () =>
                {
                    foreach (byte register in registers)
                    {
                        reads++;
                        if (!ec.TryRead(register, out byte value))
                        {
                            bad++;
                            timeouts.TryGetValue(ec.LastTimeout, out int t);
                            timeouts[ec.LastTimeout] = t + 1;
                            continue;
                        }
                        values[register].TryGetValue(value, out int seen);
                        values[register][value] = seen + 1;
                        if (register == FanRegisters.Level && !FanRegisters.IsAuto(value)) bad++;
                        if (register == FanRegisters.RpmHigh && value << 8 > FanRegisters.MaxPlausibleRpm) badRpm++;
                        if (register == FanRegisters.Temperature)
                        {
                            if (value < 5 || value > 120 || (lastTemperature >= 0 && Math.Abs(value - lastTemperature) > 25)) bad++;
                            else lastTemperature = value;
                        }
                    }
                });
                if (!locked) lockMisses++;
                if (pauseMs > 0) Thread.Sleep(pauseMs);
            }
            Console.WriteLine("   " + name + ": " + reads + " reads, " + bad + " bad, " + badRpm + " implausible RPM" + (lockMisses > 0 ? ", " + lockMisses + " lock misses" : ""));
            foreach (var t in timeouts) Console.WriteLine("      timeout " + t.Key + ": " + t.Value);
            foreach (byte register in registers)
                Console.WriteLine("      0x" + register.ToString("X2") + ": " + string.Join(" ",
                    values[register].OrderByDescending(v => v.Value).Take(24).Select(v => v.Key.ToString("X2") + "x" + v.Value)));
            if (bad > 0) Fail("bad EC window reads (" + name + ")");
            if (badRpm > 0) Fail("implausible RPM values (" + name + "). If the fan was just starting, run the test again");
        }

        static void Watchdog(FanRegisters fan, EcLock ecLock)
        {
            Console.WriteLine();
            Console.WriteLine("2. Full speed, then kill the controlling process");
            int before = Rpm(fan, ecLock);
            using (var child = Process.Start(new ProcessStartInfo(typeof(Program).Assembly.Location, "hold") { UseShellExecute = false }))
            {
                try
                {
                    bool loud = WaitFor(25, () => Level(fan, ecLock) == FanRegisters.FullSpeed && Rpm(fan, ecLock) > before + 800);
                    Console.WriteLine("   " + before + " rpm -> " + Rpm(fan, ecLock) + " rpm at full speed");
                    if (!loud) { Fail("the fan did not reach full speed"); return; }
                }
                finally { if (!child.HasExited) child.Kill(); }
                child.WaitForExit();
            }
            var clock = Stopwatch.StartNew();
            bool auto = WaitFor(15, () => Level(fan, ecLock) is byte level && FanRegisters.IsAuto(level));
            if (!auto) { Fail("the watchdog did not restore firmware auto"); return; }
            Console.WriteLine("   watchdog restored auto after " + clock.Elapsed.TotalSeconds.ToString("0.0") + " s");
            WaitFor(20, () => Rpm(fan, ecLock) < before + 800);
            Console.WriteLine("   fan now at " + Rpm(fan, ecLock) + " rpm");
            if (Battery.Read() == null) Fail("the battery disappeared during the fan test");
        }

        /// <summary>Child process: controls the fan with the plugin's own code until it is killed.</summary>
        static int Hold(FanRegisters fan, EcLock ecLock)
        {
            using (var watchdog = new WatchdogLink())
            {
                var governor = new Governor(fan, () => watchdog.Alive ? null : "watchdog not running", s => Console.WriteLine("   " + s));
                governor.Request(100);
                for (int i = 0; i < 60; i++) // gives up on its own if nobody kills it
                {
                    if (ecLock.Run(500, governor.Tick)) watchdog.Beat();
                    Thread.Sleep(500);
                }
                ecLock.Run(1000, () => governor.Reset());
            }
            return 0;
        }

        static void Restore(FanRegisters fan, EcLock ecLock)
        {
            bool ok = false;
            for (int i = 0; i < 10 && !ok; i++) ecLock.Run(500, () => ok = fan.RestoreAuto(5));
            if (!ok) Fail("could not confirm firmware auto. Shut the laptop down to reset the fan");
        }

        static int Rpm(FanRegisters fan, EcLock ecLock)
        {
            int rpm = 0;
            ecLock.Run(500, () => fan.TryReadRpm(out rpm));
            return rpm;
        }

        static byte? Level(FanRegisters fan, EcLock ecLock)
        {
            byte? result = null;
            ecLock.Run(500, () => { if (fan.TryReadLevel(out byte level)) result = level; });
            return result;
        }

        static bool WaitFor(int seconds, Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (condition()) return true;
                Thread.Sleep(200);
            }
            return false;
        }

        static void Fail(string why) { lock (Gate) Failures.Add(why); }

        /// <summary>Evaluates the ACPI _TMP method, which reads the EC through Windows' driver.</summary>
        static void ReadThermalZone()
        {
            using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
            using (var results = search.Get())
                foreach (ManagementBaseObject zone in results) zone.Dispose();
        }

        static int CountEcEvents(DateTime since)
        {
            using (var log = new EventLog("System"))
            {
                int count = 0;
                for (int i = log.Entries.Count - 1; i >= 0; i--)
                {
                    EventLogEntry entry = log.Entries[i];
                    if (entry.TimeGenerated < since.AddSeconds(-1)) break;
                    long id = entry.InstanceId & 0xFFFF;
                    if (entry.Source == "ACPI" && (id == 13 || id == 15)) count++;
                }
                return count;
            }
        }

        sealed class Battery
        {
            uint _capacity, _voltage;

            /// <summary>Null when Windows reports no battery.</summary>
            public static Battery Read()
            {
                using (var search = new ManagementObjectSearcher(@"root\WMI", "SELECT RemainingCapacity, Voltage FROM BatteryStatus"))
                using (var results = search.Get())
                    foreach (ManagementBaseObject status in results)
                        using (status)
                            return new Battery
                            {
                                _capacity = Convert.ToUInt32(status["RemainingCapacity"]),
                                _voltage = Convert.ToUInt32(status["Voltage"]),
                            };
                return null;
            }

            public bool IsCloseTo(Battery other) =>
                Math.Abs((long)_capacity - other._capacity) < 3000 && Math.Abs((long)_voltage - other._voltage) < 2000;

            public override string ToString() => _capacity + " mWh, " + _voltage + " mV";
        }
    }
}
