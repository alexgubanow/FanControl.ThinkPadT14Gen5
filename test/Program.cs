using System;
using System.Collections.Generic;
using System.Linq;

namespace ThinkPadT14Gen5
{
    /// <summary>Tests the EC protocol and the control logic against a simulated EC. No hardware needed.</summary>
    static class Program
    {
        static int _failed, _passed;

        static int Main()
        {
            EcProtocol();
            Registers();
            Levels();
            BackToAuto();
            Trouble();
            Machines();
            Console.WriteLine(_passed + " passed, " + _failed + " failed");
            return _failed;
        }

        static void Check(string name, bool ok)
        {
            if (ok) { _passed++; return; }
            _failed++;
            Console.WriteLine("FAILED: " + name);
        }

        /// <summary>A governor on a simulated EC, asked for the given percentage.</summary>
        sealed class Rig
        {
            public readonly SimulatedEc Ec = new SimulatedEc();
            public readonly List<string> Log = new List<string>();
            public readonly Governor Governor;
            public string Veto;

            public Rig(float? percent = null)
            {
                Governor = new Governor(new FanRegisters(new Ec(Ec)), () => Veto, Log.Add);
                if (percent != null) Ask(percent.Value);
            }

            public byte Ask(float percent) { Governor.Request(percent); return Tick(); }

            public byte Tick(int times = 1)
            {
                for (int i = 0; i < times; i++) Governor.Tick();
                return Ec.Level;
            }
        }

        static void EcProtocol()
        {
            var ec = new SimulatedEc { OutputFull = true };
            Check("a leftover byte is dropped, then the read works", new Ec(ec).TryRead(FanRegisters.RpmLow, out byte low) && low == (2183 & 0xFF));

            Check("a dead EC times out", !new Ec(new SimulatedEc { Dead = true }).TryRead(FanRegisters.RpmLow, out _));
        }

        static void Registers()
        {
            var ec = new SimulatedEc();
            var fan = new FanRegisters(new Ec(ec));
            Check("rpm", fan.TryReadRpm(out int rpm) && rpm == 2183);

            ec.SetRpm(0x0BFF);
            ec.AfterRead = reads => { if (reads == 5) ec.SetRpm(0x0C00); }; // between low and second high byte
            Check("rpm changing during the read is read again", fan.TryReadRpm(out rpm) && rpm == 0x0C00);

            ec.SetRpm(0xFFFF);
            Check("implausible rpm is rejected", !fan.TryReadRpm(out _));

            Check("good registers look right", new FanRegisters(new Ec(new SimulatedEc())).LooksRight(out _));
            Check("a bad temperature does not", !new FanRegisters(new Ec(new SimulatedEc { Temperature = 0xFF })).LooksRight(out _));

            ec = new SimulatedEc();
            fan = new FanRegisters(new Ec(ec));
            var accepted = Enumerable.Range(0, 256).Where(level => fan.TrySetLevel((byte)level)).ToArray();
            Check("only levels 1-7, full speed and auto can be written", accepted.SequenceEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 0x40, 0x80 }));
            Check("refused levels never reach the EC", ec.Writes.Count == accepted.Length);

            var starting = new SimulatedEc();
            starting.SetRpm(0xFFFF);
            starting.AfterRead = reads => { if (reads > 12) starting.SetRpm(1800); };
            using (var ecLock = new EcLock())
                Check("nonsense rpm while the fan starts is waited out", new FanRegisters(new Ec(starting)).WaitUntilPlausible(ecLock, out _));
        }

        static void Levels()
        {
            var rig = new Rig();
            rig.Tick();
            Check("nothing is written before a request", rig.Ec.Writes.Count == 0 && !rig.Governor.Active);

            Check("0 % is level 1, not off", rig.Ask(0) == 1 && rig.Governor.Active);
            rig.Tick(3);
            Check("an unchanged level is not written again", rig.Ec.Writes.Count == 1);
            Check("50 % is level 4", rig.Ask(50) == 4);
            Check("58 % stays at 4 (deadband)", rig.Ask(58) == 4);
            Check("60 % is level 5", rig.Ask(60) == 5);
            Check("100 % is full speed", rig.Ask(100) == FanRegisters.FullSpeed);
            Check("99 % stays at full speed (deadband)", rig.Ask(99) == FanRegisters.FullSpeed);
            Check("97 % is level 7", rig.Ask(97) == 7);
            Check("99 % coming from below is level 7", rig.Ask(99) == 7);
            Check("20 % is level 2", rig.Ask(20) == 2);

            rig.Ec.Level = FanRegisters.Auto;
            Check("applied again after the firmware changed it", rig.Tick() == 2);
            Check("only the level register was ever written", rig.Ec.Writes.All(w => w.Register == FanRegisters.Level));
        }

        static void BackToAuto()
        {
            var rig = new Rig(20);
            rig.Ec.Temperature = Governor.HotC;
            Check("hot: auto", rig.Tick() == FanRegisters.Auto && !rig.Governor.Active);
            rig.Ec.Temperature = 85;
            Check("still auto at 85 C", rig.Tick() == FanRegisters.Auto);
            rig.Ec.Temperature = Governor.CoolC;
            Check("control again once cool", rig.Tick() == 2);

            rig.Ec.Temperature = 0x80;
            Check("two bad temperatures are tolerated", rig.Tick(2) == 2);
            Check("the third means auto", rig.Tick() == FanRegisters.Auto);
            rig.Ec.Temperature = 50;
            Check("control again with a good temperature", rig.Tick() == 2);

            rig.Veto = "watchdog not running";
            Check("veto: auto", rig.Tick() == FanRegisters.Auto);
            rig.Veto = null;
            rig.Tick();

            rig.Governor.Suspended = true;
            Check("sleep: auto at once", rig.Governor.Release() && rig.Ec.Level == FanRegisters.Auto && !rig.Governor.Active);
            Check("no control while asleep", rig.Tick() == FanRegisters.Auto);
            rig.Governor.Suspended = false;
            Check("control again after sleep", rig.Tick() == 2);

            Check("reset: auto", rig.Governor.Reset() && rig.Ec.Level == FanRegisters.Auto && rig.Governor.Wanted == null);

            rig = new Rig { Veto = "read-only" };
            rig.Ask(100);
            rig.Tick(5);
            rig.Governor.Reset();
            Check("read-only never sends a write command", !rig.Ec.Commands.Contains(0x81));

            rig = new Rig();
            rig.Ec.Level = 3;
            rig.Governor.AdoptLeftover();
            Check("a level left by a crash is released", rig.Tick() == FanRegisters.Auto);

            rig = new Rig();
            rig.Governor.AdoptLeftover();
            rig.Tick();
            Check("nothing to release if already auto", rig.Ec.Writes.Count == 0);
        }

        static void Trouble()
        {
            var rig = new Rig();
            rig.Ec.Temperature = 0x80;
            rig.Governor.Request(50);
            rig.Tick(5);
            Check("no control without a temperature", rig.Ec.Writes.Count == 0);

            rig = new Rig();
            rig.Ec.IgnoreWrites = true;
            rig.Governor.Request(50);
            rig.Tick(5);
            int writes = rig.Ec.Writes.Count;
            rig.Tick();
            Check("gives up when writes do not stick", rig.Log.Any(line => line.Contains("giving up")) && rig.Ec.Writes.Count == writes);

            rig = new Rig();
            rig.Ec.MaxLevel = 5;
            rig.Governor.Request(98);
            rig.Tick(3);
            Check("a level clamped by the firmware is accepted", rig.Ec.Level == 5 && rig.Ec.Writes.Count == 1);

            rig = new Rig();
            rig.Ec.NextWriteBecomes = 0x90;
            Check("0x90 counts as auto, so it is retried", rig.Ask(50) == 0x90 && rig.Tick() == 4);

            rig = new Rig(30);
            rig.Ec.Dead = true;
            rig.Tick(4);
            rig.Ec.Dead = false;
            Check("control again after a short outage", rig.Tick() == 3);
            rig.Ec.Dead = true;
            Check("a failed release is reported", !rig.Governor.Reset());
            rig.Ec.Dead = false;
            Check("and retried", rig.Tick() == FanRegisters.Auto);
        }

        static void Machines()
        {
            Check("21MM is supported", Machine.IsSupported("LENOVO", "21MMS42N00"));
            Check("21ML is supported", Machine.IsSupported("LENOVO", "21MLS00000"));
            Check("T14 Gen 2 AMD is not", !Machine.IsSupported("LENOVO", "20XLS0911R"));
            Check("another maker is not", !Machine.IsSupported("OTHER", "21MMS42N00"));
            Check("an unknown product is not", !Machine.IsSupported("LENOVO", null));
        }
    }
}
