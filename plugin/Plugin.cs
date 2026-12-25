using System;
using System.IO;
using FanControl.Plugins;

namespace ThinkPadT14Gen5
{
    public sealed class ThinkPadPlugin : IPlugin2
    {
        const int MissesBeforeBlank = 5;
        const string EnableFile = "T14Fan.enable-control";

        readonly object _gate = new object(); // FanControl's thread, the UI and sleep callbacks
        readonly IPluginLogger _logger;
        readonly Sensor _rpm = new Sensor("fan/rpm", "ThinkPad fan");
        readonly Sensor _temperature = new Sensor("ec/temp", "ThinkPad EC CPU");
        readonly Control _control;

        PawnIoEcPorts _ports;
        FanRegisters _fan;
        EcLock _lock;
        Governor _governor;
        WatchdogLink _watchdog;
        SleepNotifier _sleep;
        int _misses;
        bool _errorLogged;

        public ThinkPadPlugin(IPluginLogger logger)
        {
            _logger = logger;
            _control = new Control(this);
        }

        public string Name => "ThinkPad T14 Gen 5";

        public void Initialize()
        {
            Close();
            string product = Machine.Bios("SystemProductName");
            if (!Machine.IsSupported())
            {
                Log("not a T14 Gen 5 Intel (" + product + "), staying off");
                return;
            }
            try
            {
                _lock = new EcLock();
                _ports = new PawnIoEcPorts();
                var fan = new FanRegisters(new Ec(_ports));
                if (!fan.WaitUntilPlausible(_lock, out string seen)) throw new InvalidOperationException("unexpected register values: " + seen);
                _fan = fan;
                Log("EC window 0x1600: " + seen);
            }
            catch (Exception e)
            {
                Log("could not start: " + e.Message);
                Close();
                return;
            }
            try
            {
                string folder = Path.GetDirectoryName(typeof(ThinkPadPlugin).Assembly.Location);
                if (File.Exists(Path.Combine(folder, EnableFile)))
                {
                    var watchdog = _watchdog = new WatchdogLink();
                    _governor = new Governor(_fan, () => watchdog.Alive ? null : "watchdog not running", Log);
                    Guarded(1000, _governor.AdoptLeftover);
                    _sleep = new SleepNotifier(OnSleep);
                    Log("ready with control on " + product);
                }
                else
                {
                    _governor = new Governor(_fan, () => "read-only, no " + EnableFile + " next to the plugin", Log);
                    Log("ready, read-only, on " + product);
                }
            }
            catch (Exception e)
            {
                Log("RPM only, no fan control: " + e.Message);
                StopControl();
            }
        }

        public void Load(IPluginSensorsContainer container)
        {
            if (_fan == null) return;
            container.FanSensors.Add(_rpm);
            if (_governor == null) return;
            container.TempSensors.Add(_temperature);
            container.ControlSensors.Add(_control);
        }

        public void Update()
        {
            lock (_gate)
            {
                if (_fan == null) return;
                bool ok = false;
                int rpm = 0;
                Guarded(100, () =>
                {
                    ok = _fan.TryReadRpm(out rpm);
                    if (_governor == null) return;
                    _governor.Tick();
                    _temperature.Value = _governor.Temperature;
                    _watchdog?.Beat(); // only after a completed tick
                });
                if (ok) { _rpm.Value = rpm; _misses = 0; }
                else if (++_misses >= MissesBeforeBlank) _rpm.Value = null;
            }
        }

        public void Close()
        {
            StopControl();
            lock (_gate)
            {
                _fan = null;
                _ports?.Dispose();
                _ports = null;
                _lock?.Dispose();
                _lock = null;
                _rpm.Value = null;
                _misses = 0;
                _errorLogged = false;
            }
        }

        void StopControl()
        {
            // Outside the gate: unregistering waits for a running callback, which may want the gate.
            _sleep?.Dispose();
            _sleep = null;
            lock (_gate)
            {
                ReleaseFan();
                _governor = null;
                _temperature.Value = null;
                _watchdog?.Dispose();
                _watchdog = null;
            }
        }

        void ReleaseFan()
        {
            if (_governor == null) return;
            bool done = false;
            Guarded(500, () => done = _governor.Reset());
            if (!done) Log("auto not confirmed yet, retrying");
        }

        void OnSleep(bool sleeping)
        {
            lock (_gate)
            {
                if (_governor == null) return;
                _governor.Suspended = sleeping;
                if (!sleeping) return;
                bool wasActive = _governor.Active, done = false;
                Guarded(500, () => done = _governor.Release());
                // Logged here, because Windows may freeze the process before the next update.
                if (wasActive) Log("sleep or display off: " + (done ? "fan handed back to the firmware" : "hand-back NOT confirmed"));
            }
        }

        void Guarded(int timeoutMs, Action action)
        {
            try { _lock.Run(timeoutMs, action); }
            catch (Exception e)
            {
                if (!_errorLogged) Log("EC access failed: " + e.Message);
                _errorLogged = true;
            }
        }

        void Log(string message) => _logger.Log("[ThinkPadT14Gen5] " + message);

        class Sensor : IPluginSensor
        {
            public Sensor(string id, string name) { Id = "ThinkPadT14Gen5/" + id; Name = name; }
            public string Id { get; }
            public string Name { get; }
            public virtual float? Value { get; set; }
            public void Update() { }
        }

        sealed class Control : Sensor, IPluginControlSensor2
        {
            readonly ThinkPadPlugin _plugin;

            public Control(ThinkPadPlugin plugin) : base("fan/control", "ThinkPad fan control") { _plugin = plugin; }

            // FanControl looks sensors up as "<plugin name>/<sensor id>".
            public string PairedFanSensorId => _plugin.Name + "/" + _plugin._rpm.Id;

            // The request while it is applied, blank while the firmware is in charge.
            public override float? Value
            {
                get { lock (_plugin._gate) return _plugin._governor?.Active == true ? _plugin._governor.Wanted : null; }
                set { }
            }

            public void Set(float val) { lock (_plugin._gate) _plugin._governor?.Request(val); }

            public void Reset() { lock (_plugin._gate) _plugin.ReleaseFan(); }
        }
    }
}
