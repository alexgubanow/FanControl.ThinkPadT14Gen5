using System.Threading;

namespace ThinkPadT14Gen5
{
    /// <summary>T14 Gen 5 Intel registers, from the DSDT of 21MMS42N00, BIOS N47ET32W.</summary>
    sealed class FanRegisters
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

        /// <summary>Do level, temperature and RPM look like what they should be?</summary>
        public bool LooksRight(out string seen)
        {
            bool level = TryReadLevel(out byte l), temperature = TryReadTemperature(out int t), rpm = TryReadRpm(out int r);
            seen = "level " + (level ? "0x" + l.ToString("X2") : "?") + ", " + (temperature ? t + " C" : "no temperature") + ", " + (rpm ? r + " rpm" : "no rpm");
            return level && temperature && rpm && (IsAuto(l) || l == FullSpeed || l <= MaxLevel);
        }

        /// <summary>The RPM can be nonsense for a moment while the fan starts, so give it a few tries.</summary>
        public bool WaitUntilPlausible(EcLock ecLock, out string seen)
        {
            string last = "EC mutex busy";
            bool good = false;
            for (int i = 0; i < 10 && !good; i++)
            {
                if (i > 0) Thread.Sleep(200);
                ecLock.Run(500, () => good = LooksRight(out last));
            }
            seen = last;
            return good;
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
