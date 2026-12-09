using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace StrixLcd
{
    // Loop: applies the config on start, reconnect or change, then sends the sensors every second
    // (the Linux daemon uses 2 s, Armoury Crate 5 s). Port of src/core/daemon.cppm.
    sealed class Daemon
    {
        public const int UpdateIntervalMs = 1000;
        const string SensorUnit = "°C"; // °C
        const string UnavailableValue = "--";

        // Ticks are 1 s apart: a much longer gap means the PC was asleep (the SYSTEM task has no
        // window to receive power events), and the cooler needs the full configuration again.
        const double ResumeGapMs = 15000;

        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread thread;
        DateTime lastTick = DateTime.UtcNow;
        bool logNextUpdate;
        volatile bool applied;
        bool? connected;
        string sensorError = "";

        // What the tray tooltip shows.
        public volatile string Status = "starting";

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "strix-lcd";
            thread.Start();
        }

        public void Stop()
        {
            stop.Set();
            if (thread != null) thread.Join(3000);
            Cooler.Close();
        }

        void Run()
        {
            do
            {
                try
                {
                    Tick();
                }
                catch (Exception error)
                {
                    // The daemon must outlive any surprise: log it and try again on the next tick.
                    applied = false;
                    Log.Error("system", "unexpected " + error.GetType().Name + ": " + error.Message);
                }
            }
            while (!stop.WaitOne(UpdateIntervalMs));
        }

        void Tick()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - lastTick).TotalMilliseconds > ResumeGapMs)
            {
                Log.Info("system", "long gap since the last update (sleep?): applying the configuration again");
                applied = false;
            }
            lastTick = now;

            if (ConfigFile.Refresh()) applied = false;
            Config config = ConfigFile.Current;

            try
            {
                if (!applied)
                {
                    Cooler.Ping(); // fails here, before anything else, when the cooler is absent
                    if (connected != false) Log.Info("hardware", "applying: " + config.Summary());
                    Cooler.Apply(config);
                    logNextUpdate = true;
                }
                applied = true;
                Update(config);
                if (connected != true) Log.Info("hardware", "updating cooler every " + UpdateIntervalMs / 1000 + " s");
                connected = true;
                Status = "connected";
            }
            catch (DeviceException error)
            {
                applied = false;
                if (connected != false) Log.Warn("hardware", "cooler unavailable: " + error.Message);
                connected = false;
                Status = "cooler unavailable";
            }
        }

        void Update(Config config)
        {
            if (config.Mode != Mode.Monitor)
            {
                Cooler.Ping();
                logNextUpdate = false;
                return;
            }

            // After every Apply, log once what is sent, so the log shows what the LCD should display.
            List<string> shown = logNextUpdate ? new List<string>() : null;
            for (int slot = 0; slot < config.Sensors.Count; slot++)
            {
                SensorSlot sensor = config.Sensors[slot];
                SensorText text = new SensorText();
                text.Name = sensor.Label;
                text.Value = Value(sensor);
                text.Unit = SensorUnit;
                text.Slot = (byte)slot;
                Cooler.ShowSensor(text);
                if (shown != null) shown.Add("slot " + slot + " '" + text.Name + "' = " + text.Value + text.Unit);
            }

            if (shown != null)
            {
                Log.Info("hardware", "showing " + string.Join("; ", shown.ToArray()));
                logNextUpdate = false;
            }
        }

        string Value(SensorSlot sensor)
        {
            try
            {
                return Sensors.ReadCelsius(sensor).ToString("0.0", CultureInfo.InvariantCulture);
            }
            catch (Exception error)
            {
                if (error is DeviceException) throw;
                if (sensorError != error.Message) Log.Warn("hardware", "sensor unavailable: " + error.Message);
                sensorError = error.Message;
                return UnavailableValue;
            }
        }
    }
}
