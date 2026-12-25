using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ThinkPadT14Gen5
{
    /// <summary>EC ports through PawnIO's signed LpcThinkpadEC module (only allows 0x1600-0x161F, only loads on ThinkPads).</summary>
    sealed class PawnIoEcPorts : IEcPorts, IDisposable
    {
        const uint LoadBinary = 0xA1B22084, Execute = 0xA1B22104;
        const int NameLength = 32;

        readonly SafeFileHandle _device;
        readonly byte[] _readIn = Request("ioctl_pio_read", 1);
        readonly byte[] _writeIn = Request("ioctl_pio_write", 2);
        readonly byte[] _out = new byte[8];

        public PawnIoEcPorts()
        {
            _device = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO", 3, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            if (_device.IsInvalid)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot open PawnIO (installed? running as administrator?)");
            byte[] module = LoadModule();
            if (!DeviceIoControl(_device, LoadBinary, module, module.Length, null, 0, out _, IntPtr.Zero))
            {
                int error = Marshal.GetLastWin32Error();
                _device.Dispose();
                throw new Win32Exception(error, "PawnIO refused the LpcThinkpadEC module");
            }
        }

        public byte Read(ushort port)
        {
            SetPort(_readIn, port);
            Call(_readIn, _out, 8);
            return _out[0];
        }

        public void Write(ushort port, byte value)
        {
            SetPort(_writeIn, port);
            _writeIn[NameLength + 8] = value;
            Call(_writeIn, null, 0);
        }

        public void Dispose() => _device.Dispose();

        void Call(byte[] input, byte[] output, int expected)
        {
            if (!DeviceIoControl(_device, Execute, input, input.Length, output, expected, out int got, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "EC port access failed");
            if (got < expected) throw new IOException("Short reply from PawnIO");
        }

        static void SetPort(byte[] request, ushort port)
        {
            request[NameLength] = (byte)port;
            request[NameLength + 1] = (byte)(port >> 8);
        }

        static byte[] Request(string function, int cells)
        {
            var buffer = new byte[NameLength + cells * 8];
            Encoding.ASCII.GetBytes(function, 0, function.Length, buffer, 0);
            return buffer;
        }

        static byte[] LoadModule()
        {
            using (var stream = typeof(PawnIoEcPorts).Assembly.GetManifestResourceStream("LpcThinkpadEC.bin"))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
    }
}
