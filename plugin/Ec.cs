using System.Diagnostics;

namespace ThinkPadT14Gen5
{
    /// <summary>Port access to the ThinkPad EC window at 0x1600.</summary>
    public interface IEcPorts
    {
        byte Read(ushort port);
        void Write(ushort port, byte value);
    }

    /// <summary>
    /// EC register access through the ThinkPad window: the ACPI EC command set on 0x1600 (data) and
    /// 0x1604 (status, command). Windows uses the separate pair 0x62/0x66, which is never touched here.
    /// coreboot uses this pair for the same reason (src/mainboard/lenovo/x230/smihandler.c).
    /// </summary>
    public sealed class Ec
    {
        const ushort Data = 0x1600, Command = 0x1604;
        const byte OutputFull = 0x01, InputFull = 0x02;
        const byte ReadCommand = 0x80, WriteCommand = 0x81;
        const int TimeoutMs = 25;

        readonly IEcPorts _ports;

        public Ec(IEcPorts ports) { _ports = ports; }

        /// <summary>Where the last failed read gave up, with the EC status byte. For diagnostics.</summary>
        public string LastTimeout { get; private set; } = "";

        public bool TryRead(byte register, out byte value)
        {
            value = 0;
            if (!Idle()) return TimedOut("before command");
            _ports.Write(Command, ReadCommand);
            if (!Wait(InputFull, 0)) return TimedOut("after command");
            _ports.Write(Data, register);
            if (!Wait(InputFull | OutputFull, OutputFull)) return TimedOut("waiting for data");
            value = _ports.Read(Data);
            return true;
        }

        /// <summary>Internal on purpose: only FanRegisters.TrySetLevel uses it.</summary>
        internal bool TryWrite(byte register, byte value)
        {
            if (!Idle()) return false;
            _ports.Write(Command, WriteCommand);
            // An answer appearing during a write means another transaction got mixed in: abandon.
            if (!Wait(InputFull | OutputFull, 0)) return false;
            _ports.Write(Data, register);
            if (!Wait(InputFull | OutputFull, 0)) return false;
            _ports.Write(Data, value);
            return Wait(InputFull, 0);
        }

        /// <summary>
        /// Ready for a command. A byte still waiting after the timeout is left over from an abandoned
        /// transaction on this window: drop it once, or every later access would fail.
        /// </summary>
        bool Idle()
        {
            if (Wait(InputFull | OutputFull, 0)) return true;
            if ((_ports.Read(Command) & (InputFull | OutputFull)) != OutputFull) return false;
            _ports.Read(Data);
            return Wait(InputFull | OutputFull, 0);
        }

        bool TimedOut(string where)
        {
            LastTimeout = where + ", status 0x" + _ports.Read(Command).ToString("X2");
            return false;
        }

        bool Wait(int mask, int wanted)
        {
            var clock = Stopwatch.StartNew();
            do
            {
                if ((_ports.Read(Command) & mask) == wanted) return true;
            } while (clock.ElapsedMilliseconds < TimeoutMs);
            return false;
        }
    }

    /// <summary>T14 Gen 5 Intel registers, from the DSDT of 21MMS42N00, BIOS N47ET32W.</summary>
    public sealed class FanRegisters
    {
        public const byte Level = 0x2F;       // HFSP
        public const byte Temperature = 0x78; // TMP0, degrees C, what the ACPI thermal zone reports
        public const byte RpmLow = 0x84;      // HSPD, 16-bit little endian
        public const byte RpmHigh = 0x85;

        public const byte Auto = 0x80, FullSpeed = 0x40, MinLevel = 1, MaxLevel = 7;
        public const int MaxPlausibleRpm = 12000;

        /// <summary>Bit 7 is auto. The firmware was seen reporting 0x90 for a moment while in auto.</summary>
        public static bool IsAuto(byte level) => (level & 0x80) != 0;

        readonly Ec _ec;

        public FanRegisters(Ec ec) { _ec = ec; }

        /// <summary>High-low-high, so a carry between the two byte reads is noticed.</summary>
        public bool TryReadRpm(out int rpm)
        {
            rpm = 0;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!_ec.TryRead(RpmHigh, out byte high) ||
                    !_ec.TryRead(RpmLow, out byte low) ||
                    !_ec.TryRead(RpmHigh, out byte again))
                    return false;
                if (high != again) continue;
                rpm = high << 8 | low;
                return rpm <= MaxPlausibleRpm;
            }
            return false;
        }

        public bool TryReadTemperature(out int celsius)
        {
            bool ok = _ec.TryRead(Temperature, out byte raw);
            celsius = raw;
            return ok && raw >= 5 && raw <= 120; // 0x80 means "no sensor"
        }

        /// <summary>Do these offsets look like fan registers on this interface? Checked before anything else.</summary>
        public bool LooksRight(out string seen)
        {
            bool level = TryReadLevel(out byte l), temperature = TryReadTemperature(out int t), rpm = TryReadRpm(out int r);
            seen = "level " + (level ? "0x" + l.ToString("X2") : "?") + ", " + (temperature ? t + " C" : "no temperature") + ", " + (rpm ? r + " rpm" : "no rpm");
            return level && temperature && rpm && (IsAuto(l) || l == FullSpeed || l <= MaxLevel);
        }

        public bool TryReadLevel(out byte level) => _ec.TryRead(Level, out level);

        /// <summary>Refuses everything except 1-7, full speed and auto. Level 0 (fan off) is never written.</summary>
        public bool TrySetLevel(byte level)
        {
            bool allowed = level == Auto || level == FullSpeed || (level >= MinLevel && level <= MaxLevel);
            return allowed && _ec.TryWrite(Level, level);
        }

        /// <summary>Writes auto and confirms it by reading back.</summary>
        public bool RestoreAuto(int attempts)
        {
            for (int i = 0; i < attempts; i++)
            {
                if (TryReadLevel(out byte level) && IsAuto(level)) return true;
                TrySetLevel(Auto);
            }
            return TryReadLevel(out byte last) && IsAuto(last);
        }
    }
}
