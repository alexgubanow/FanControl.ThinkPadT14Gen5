using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ThinkPadT14Gen5
{
    /// <summary>
    /// Reports when the laptop is asleep or about to be: on the suspend message, and whenever the display is off.
    /// In Modern Standby, Windows freezes this process and the watchdog, so the fan must be handed back before that.
    /// The display goes off first, which covers systems where the suspend message is late or missing.
    /// </summary>
    sealed class SleepNotifier : IDisposable
    {
        const uint Suspend = 0x04, ResumeSuspend = 0x07, ResumeAutomatic = 0x12, PowerSettingChange = 0x8013;
        const uint UseCallback = 2; // DEVICE_NOTIFY_CALLBACK
        const int SettingDataOffset = 20; // POWERBROADCAST_SETTING: GUID, length, data

        static readonly Guid ConsoleDisplayState = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");

        delegate uint Callback(IntPtr context, uint type, IntPtr setting);

        [StructLayout(LayoutKind.Sequential)]
        struct Subscription { public Callback Function; public IntPtr Context; }

        readonly Callback _callback; // keeps the delegate alive
        readonly Action<bool> _changed;
        IntPtr _suspendRegistration, _displayRegistration;
        volatile bool _suspended, _displayOff;

        public SleepNotifier(Action<bool> changed)
        {
            _changed = changed;
            _callback = OnPowerEvent;
            var subscription = new Subscription { Function = _callback };
            uint error = PowerRegisterSuspendResumeNotification(UseCallback, ref subscription, out _suspendRegistration);
            if (error == 0)
            {
                Guid setting = ConsoleDisplayState;
                error = PowerSettingRegisterNotification(ref setting, UseCallback, ref subscription, out _displayRegistration);
            }
            if (error != 0)
            {
                Dispose();
                throw new Win32Exception((int)error, "Cannot subscribe to sleep notifications");
            }
        }

        uint OnPowerEvent(IntPtr context, uint type, IntPtr setting)
        {
            try
            {
                if (type == Suspend) _suspended = true;
                else if (type == ResumeSuspend || type == ResumeAutomatic) _suspended = false;
                else if (type == PowerSettingChange && setting != IntPtr.Zero)
                    _displayOff = Marshal.ReadInt32(setting, SettingDataOffset) == 0; // 0 off, 1 on, 2 dimmed
                else return 0;
                _changed(_suspended || _displayOff);
            }
            catch (Exception) { } // must not escape into native code
            return 0;
        }

        public void Dispose()
        {
            if (_suspendRegistration != IntPtr.Zero) PowerUnregisterSuspendResumeNotification(_suspendRegistration);
            if (_displayRegistration != IntPtr.Zero) PowerSettingUnregisterNotification(_displayRegistration);
            _suspendRegistration = _displayRegistration = IntPtr.Zero;
        }

        [DllImport("powrprof")]
        static extern uint PowerRegisterSuspendResumeNotification(uint flags, ref Subscription recipient, out IntPtr registration);

        [DllImport("powrprof")]
        static extern uint PowerUnregisterSuspendResumeNotification(IntPtr registration);

        [DllImport("powrprof")]
        static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref Subscription recipient, out IntPtr registration);

        [DllImport("powrprof")]
        static extern uint PowerSettingUnregisterNotification(IntPtr registration);
    }
}
