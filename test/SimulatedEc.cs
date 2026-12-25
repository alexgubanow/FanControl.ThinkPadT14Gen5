using System;
using System.Collections.Generic;

namespace ThinkPadT14Gen5
{
    /// <summary>An EC behind ports 0x1600/0x1604. Throws if the caller breaks the protocol.</summary>
    sealed class SimulatedEc : IEcPorts
    {
        const ushort Data = 0x1600, Command = 0x1604;

        enum Expect { Command, Register, Value }

        public readonly byte[] Registers = new byte[256];
        public readonly List<byte> Commands = new List<byte>();
        public readonly List<(byte Register, byte Value)> Writes = new List<(byte, byte)>();

        public bool OutputFull;       // a byte is waiting to be read
        public bool Dead;             // never becomes ready
        public bool IgnoreWrites;
        public byte? NextWriteBecomes;
        public byte MaxLevel = 7;     // higher fixed levels are clamped to this
        public Action<int> AfterRead; // called with the number of register reads so far

        Expect _expect;
        byte _command, _register, _output;
        int _busyPolls, _reads;

        public SimulatedEc()
        {
            Registers[FanRegisters.Level] = FanRegisters.Auto;
            Registers[FanRegisters.Temperature] = 50;
            SetRpm(2183);
        }

        public byte Level { get => Registers[FanRegisters.Level]; set => Registers[FanRegisters.Level] = value; }
        public byte Temperature { set => Registers[FanRegisters.Temperature] = value; }

        public void SetRpm(int rpm)
        {
            Registers[FanRegisters.RpmLow] = (byte)rpm;
            Registers[FanRegisters.RpmHigh] = (byte)(rpm >> 8);
        }

        public byte Read(ushort port)
        {
            if (port == Command)
            {
                if (Dead) return 0x02;
                if (_busyPolls > 0) { _busyPolls--; return 0x02; }
                return (byte)(OutputFull ? 0x01 : 0x00);
            }
            if (port != Data) throw new InvalidOperationException("unexpected port");
            OutputFull = false;
            return _output;
        }

        public void Write(ushort port, byte value)
        {
            if (_busyPolls > 0 || OutputFull || Dead) throw new InvalidOperationException("wrote while the EC was not ready");
            _busyPolls = 3;
            if (port == Command)
            {
                if (value != 0x80 && value != 0x81) throw new InvalidOperationException("unexpected command");
                Commands.Add(value);
                _command = value;
                _expect = Expect.Register;
            }
            else if (port != Data || _expect == Expect.Command) throw new InvalidOperationException("unexpected write");
            else if (_expect == Expect.Value) { _expect = Expect.Command; Store(value); }
            else if (_command == 0x81) { _register = value; _expect = Expect.Value; }
            else
            {
                _expect = Expect.Command;
                _output = Registers[value];
                OutputFull = true;
                _reads++;
                AfterRead?.Invoke(_reads);
            }
        }

        void Store(byte value)
        {
            Writes.Add((_register, value));
            if (NextWriteBecomes is byte forced) { Registers[_register] = forced; NextWriteBecomes = null; }
            else if (!IgnoreWrites) Registers[_register] = value <= 7 ? Math.Min(value, MaxLevel) : value;
        }
    }
}
