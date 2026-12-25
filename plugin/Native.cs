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

    /// <summary>Calls back on sleep and resume, without needing a window or message loop.</summary>
    sealed class SleepNotifier : IDisposable
    {
        const uint Suspend = 0x04, ResumeSuspend = 0x07, ResumeAutomatic = 0x12;

        delegate uint Callback(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        struct Subscription { public Callback Function; public IntPtr Context; }

        readonly Callback _callback; // keeps the delegate alive
        IntPtr _registration;

        public SleepNotifier(Action<bool> sleeping)
        {
            _callback = (context, type, setting) =>
            {
                try
                {
                    if (type == Suspend) sleeping(true);
                    else if (type == ResumeSuspend || type == ResumeAutomatic) sleeping(false);
                }
                catch { }
                return 0;
            };
            var subscription = new Subscription { Function = _callback };
            uint error = PowerRegisterSuspendResumeNotification(2 /* DEVICE_NOTIFY_CALLBACK */, ref subscription, out _registration);
            if (error != 0) throw new Win32Exception((int)error, "Cannot subscribe to sleep notifications");
        }

        public void Dispose()
        {
            if (_registration != IntPtr.Zero) PowerUnregisterSuspendResumeNotification(_registration);
            _registration = IntPtr.Zero;
        }

        [DllImport("powrprof")]
        static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref Subscription recipient, out IntPtr registration);

        [DllImport("powrprof")]
        static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registration);
    }

    static class Machine
    {
        /// <summary>Lenovo machine type is the first four characters: 21ML / 21MM = T14 Gen 5 Intel.</summary>
        public static bool IsSupported(string manufacturer, string product) =>
            manufacturer == "LENOVO" && product != null &&
            (product.StartsWith("21ML", StringComparison.Ordinal) || product.StartsWith("21MM", StringComparison.Ordinal));

        public static bool IsSupported() => IsSupported(Bios("SystemManufacturer"), Bios("SystemProductName"));

        public static string Bios(string value)
        {
            var text = new StringBuilder(256);
            int bytes = text.Capacity * 2;
            int status = RegGetValueW(new IntPtr(unchecked((int)0x80000002)), @"HARDWARE\DESCRIPTION\System\BIOS",
                value, 2 /* RRF_RT_REG_SZ */, IntPtr.Zero, text, ref bytes);
            return status == 0 ? text.ToString() : null;
        }

        [DllImport("advapi32", CharSet = CharSet.Unicode)]
        static extern int RegGetValueW(IntPtr key, string subKey, string value, uint flags, IntPtr type, StringBuilder data, ref int size);
    }
}
