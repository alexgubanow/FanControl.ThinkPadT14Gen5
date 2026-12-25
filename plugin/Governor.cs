using System;

namespace ThinkPadT14Gen5
{
    /// <summary>
    /// Decides once per tick what the fan level should be. Any doubt means firmware auto.
    /// The veto returns a reason not to control the fan, or null.
    /// While nothing is requested it never writes to the EC.
    /// </summary>
    sealed class Governor
    {
        public const int HotC = 92, CoolC = 82;
        const int MaxMisses = 3;
        const float Deadband = 2f;

        readonly FanRegisters _fan;
        readonly Func<string> _veto;
        readonly Action<string> _log;

        int _tempMisses = MaxMisses; // no control until a first good temperature
        int _levelMisses, _writeFailures;
        bool _hot, _faulted, _owned;
        byte _lastLevel;             // last level chosen, for the deadband
        byte _heldFor, _held;        // what the firmware kept after we asked for _heldFor
        string _reason;

        public Governor(FanRegisters fan, Func<string> veto, Action<string> log)
        {
            _fan = fan;
            _veto = veto;
            _log = log;
        }

        public float? Wanted { get; private set; }
        public int? Temperature { get; private set; }
        public bool Suspended { get; set; }

        /// <summary>True while the request is really applied, false while the firmware is in charge.</summary>
        public bool Active { get; private set; }

        /// <summary>Take responsibility for a fixed level left behind by an earlier crash, so the next tick releases it.</summary>
        public void AdoptLeftover()
        {
            if (!_fan.TryReadLevel(out byte level) || FanRegisters.IsAuto(level)) return;
            _log("found the fan at fixed level 0x" + level.ToString("X2") + ", taking over");
            _owned = true;
        }

        public void Request(float percent)
        {
            if (float.IsNaN(percent)) return;
            Wanted = Math.Max(0, Math.Min(100, percent));
        }

        public void Tick()
        {
            if (_fan.TryReadTemperature(out int celsius))
            {
                Temperature = celsius;
                _tempMisses = 0;
                if (celsius >= HotC) _hot = true;
                else if (celsius <= CoolC) _hot = false;
            }
            else if (++_tempMisses >= MaxMisses) Temperature = null;

            string blocked =
                Wanted == null ? "" :
                _faulted ? "EC errors" :
                Suspended ? "sleep or display off" :
                _hot ? "CPU at " + HotC + " C or more" :
                _tempMisses >= MaxMisses ? "no temperature reading" :
                _veto();

            if (blocked != _reason)
            {
                if (!string.IsNullOrEmpty(blocked)) _log("firmware auto: " + blocked);
                else if (blocked == null && !string.IsNullOrEmpty(_reason)) _log("control resumed");
                _reason = blocked;
            }

            Active = blocked == null;
            if (blocked != null)
            {
                if (_owned) Release();
                return;
            }
            Apply(LevelFor(Wanted.Value));
        }

        /// <summary>Hands the fan back now. Returns false if auto could not be confirmed.</summary>
        public bool Release()
        {
            if (!_owned) return true;
            bool ok = _fan.RestoreAuto(5);
            if (ok) { _owned = Active = false; _lastLevel = 0; _heldFor = 0; }
            return ok;
        }

        public bool Reset()
        {
            Wanted = null;
            Active = false;
            return Release();
        }

        void Apply(byte target)
        {
            if (!_fan.TryReadLevel(out byte current))
            {
                if (++_levelMisses >= MaxMisses) Fault("cannot read the fan level");
                return;
            }
            _levelMisses = 0;
            if (current == target || (_heldFor == target && current == _held)) { _owned = true; return; }

            _owned = true; // set first, so a half-finished write is still cleaned up
            _fan.TrySetLevel(target);
            if (_fan.TryReadLevel(out byte after))
            {
                if (after == target) { _writeFailures = 0; return; }
                if (after != current && !FanRegisters.IsAuto(after) && after != 0)
                {
                    _heldFor = target;
                    _held = after;
                    _writeFailures = 0;
                    _log("asked for level 0x" + target.ToString("X2") + ", firmware kept 0x" + after.ToString("X2"));
                    return;
                }
            }
            if (++_writeFailures >= MaxMisses) Fault("fan level writes do not stick");
        }

        void Fault(string why)
        {
            _faulted = true;
            _log("giving up until refresh: " + why);
            Release();
        }

        /// <summary>100 % is full speed, below that seven equal steps. The deadband stops flapping between neighbours.</summary>
        byte LevelFor(float percent)
        {
            if (percent >= 99.5f || (_lastLevel == FanRegisters.FullSpeed && percent > 100 - Deadband))
                return _lastLevel = FanRegisters.FullSpeed;
            const float step = 100f / 7;
            if (_lastLevel != 0 && _lastLevel != FanRegisters.FullSpeed && percent > (_lastLevel - 1) * step - Deadband && percent < _lastLevel * step + Deadband)
                return _lastLevel;
            _lastLevel = (byte)Math.Max(1, Math.Min(7, 1 + (int)(percent / step)));
            return _lastLevel;
        }
    }
}
