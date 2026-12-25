using System.Diagnostics;

namespace ThinkPadT14Gen5
{
    /// <summary>Port access to the ThinkPad EC window at 0x1600.</summary>
    interface IEcPorts
    {
        byte Read(ushort port);
        void Write(ushort port, byte value);
    }

    /// <summary>
    /// EC register access through the ThinkPad window: the ACPI EC command set on 0x1600 (data) and
    /// 0x1604 (status, command). Windows uses the separate pair 0x62/0x66, which is never touched here.
    /// coreboot uses this pair for the same reason (src/mainboard/lenovo/x230/smihandler.c).
    /// </summary>
    sealed class Ec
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

        /// <summary>Only FanRegisters.TrySetLevel should call this: it limits what can be written.</summary>
        public bool TryWrite(byte register, byte value)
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
}
