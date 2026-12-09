using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace StrixLcd
{
    enum Mode { Monitor, Clock, Animation }
    enum SensorSource { Cpu, Gpu, Nvme }

    sealed class ConfigException : Exception
    {
        public ConfigException(string message) : base(message) { }
    }

    sealed class SensorSlot
    {
        public string Label = "CPU";
        public SensorSource Source = SensorSource.Cpu;
        // Windows only: GPU index (NVML) or physical drive number (NVMe). -1 = automatic.
        public int Device = -1;
    }

    sealed class StyleConfig
    {
        public string TitleColor = "#ffffff";
        public int TitleFont = 1;
        public string ValueColor = "#ffffff";
        public int ValueFont = 0;
    }

    // Same schema and validation as the Linux daemon (include/config.hh, src/config.cppm),
    // plus the optional per-sensor "device" key.
    sealed class Config
    {
        public Mode Mode = Mode.Monitor;
        public int ClockFace = 0;
        public int Background = 2;
        // Armoury Crate's reports carry three extra flags (5e bytes 3 and 5, 5d byte 5) when it shows a stored
        // picture; with them, "background" would then be the picture number. Only values seen in its captures (0, 1).
        public bool CustomPicture = false;
        public int Brightness = 30;
        public int Rotation = 0;
        public List<SensorSlot> Sensors = new List<SensorSlot> { new SensorSlot() };
        public StyleConfig Style = new StyleConfig();

        static readonly Regex Color = new Regex("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);

        // One line for the log: what this configuration will make the LCD do.
        public string Summary()
        {
            List<string> sensors = new List<string>();
            foreach (SensorSlot slot in Sensors) sensors.Add(slot.Label + "=" + slot.Source.ToString().ToLowerInvariant());
            return "mode " + Mode.ToString().ToLowerInvariant() + ", sensors [" + string.Join(", ", sensors.ToArray())
                + "], " + (CustomPicture ? "stored picture " : "background ") + Background + ", clockFace " + ClockFace + ", rotation " + Rotation + ", brightness " + Brightness;
        }

        public static Config Parse(string raw)
        {
            object root;
            try
            {
                root = new JavaScriptSerializer().DeserializeObject(raw);
            }
            catch (ArgumentException error)
            {
                throw new ConfigException(error.Message);
            }
            catch (InvalidOperationException error)
            {
                throw new ConfigException(error.Message);
            }

            IDictionary<string, object> obj = root as IDictionary<string, object>;
            if (obj == null) throw new ConfigException("the config must be a JSON object");

            Config config = new Config();
            if (obj.ContainsKey("mode")) config.Mode = ParseMode(GetString(obj, "mode"));
            config.ClockFace = GetInt(obj, "clockFace", config.ClockFace);
            config.Background = GetInt(obj, "background", config.Background);
            config.CustomPicture = GetBool(obj, "customPicture", config.CustomPicture);
            config.Brightness = GetInt(obj, "brightness", config.Brightness);
            config.Rotation = GetInt(obj, "rotation", config.Rotation);

            if (obj.ContainsKey("sensors")) config.Sensors = ParseSensors(obj["sensors"]);
            if (obj.ContainsKey("style")) config.Style = ParseStyle(obj["style"]);

            config.Validate();
            return config;
        }

        static Mode ParseMode(string value)
        {
            switch (value)
            {
                case "monitor": return Mode.Monitor;
                case "clock": return Mode.Clock;
                case "animation": return Mode.Animation;
                default: throw new ConfigException("mode must be monitor, clock or animation");
            }
        }

        static SensorSource ParseSource(string value)
        {
            switch (value)
            {
                case "cpu": return SensorSource.Cpu;
                case "gpu": return SensorSource.Gpu;
                case "nvme": return SensorSource.Nvme;
                default: throw new ConfigException("source must be cpu, gpu or nvme");
            }
        }

        static List<SensorSlot> ParseSensors(object value)
        {
            IEnumerable items = value as IEnumerable;
            if (value is string || items == null) throw new ConfigException("sensors must be an array");

            List<SensorSlot> slots = new List<SensorSlot>();
            foreach (object item in items)
            {
                IDictionary<string, object> entry = item as IDictionary<string, object>;
                if (entry == null) throw new ConfigException("every sensor must be an object");

                SensorSlot slot = new SensorSlot();
                slot.Label = GetString(entry, "label", slot.Label);
                if (entry.ContainsKey("source")) slot.Source = ParseSource(GetString(entry, "source"));
                slot.Device = GetInt(entry, "device", slot.Device);
                slots.Add(slot);
            }
            return slots;
        }

        static StyleConfig ParseStyle(object value)
        {
            IDictionary<string, object> entry = value as IDictionary<string, object>;
            if (entry == null) throw new ConfigException("style must be an object");

            StyleConfig style = new StyleConfig();
            style.TitleColor = GetString(entry, "titleColor", style.TitleColor);
            style.TitleFont = GetInt(entry, "titleFont", style.TitleFont);
            style.ValueColor = GetString(entry, "valueColor", style.ValueColor);
            style.ValueFont = GetInt(entry, "valueFont", style.ValueFont);
            return style;
        }

        static string GetString(IDictionary<string, object> obj, string key)
        {
            return GetString(obj, key, null);
        }

        static string GetString(IDictionary<string, object> obj, string key, string fallback)
        {
            object value;
            if (!obj.TryGetValue(key, out value)) return fallback;
            string text = value as string;
            if (text == null) throw new ConfigException(key + " must be a string");
            return text;
        }

        static bool GetBool(IDictionary<string, object> obj, string key, bool fallback)
        {
            object value;
            if (!obj.TryGetValue(key, out value)) return fallback;
            if (!(value is bool)) throw new ConfigException(key + " must be true or false");
            return (bool)value;
        }

        static int GetInt(IDictionary<string, object> obj, string key, int fallback)
        {
            object value;
            if (!obj.TryGetValue(key, out value)) return fallback;

            if (value is int) return (int)value;
            if (value is long)
            {
                long wide = (long)value;
                if (wide >= int.MinValue && wide <= int.MaxValue) return (int)wide;
            }
            else if (value is decimal || value is double)
            {
                double number = Convert.ToDouble(value);
                if (number == Math.Floor(number) && Math.Abs(number) < int.MaxValue) return (int)number;
            }

            throw new ConfigException(key + " must be an integer");
        }

        void Validate()
        {
            Require(ClockFace >= 0 && ClockFace < Protocol.ClockFaces.Length, "clockFace must be between 0 and 3");
            Require(Background >= 0 && Background <= Protocol.MaxBackground, "background must be between 0 and 3 (0-2 are the built-in ones; 4 and above crash the display)");
            Require(!CustomPicture || Mode == Mode.Monitor, "customPicture needs mode monitor");
            Require(!CustomPicture || Background <= 1, "with customPicture, background must be 0 or 1 (the only picture numbers seen from Armoury Crate)");
            Require(Brightness >= 0 && Brightness <= Protocol.MaxBrightness, "brightness must be between 0 and 100");
            Require(Rotation >= 0 && Rotation < 360 && Rotation % 90 == 0, "rotation must be 0, 90, 180 or 270");
            Require(Sensors.Count >= 1 && Sensors.Count <= Protocol.MaxSensors, "sensors must have 1 or 2 entries");
            foreach (SensorSlot sensor in Sensors)
            {
                Require(Encoding.UTF8.GetByteCount(sensor.Label) <= Protocol.SensorNameSize, "sensor labels must be at most 18 bytes");
                Require(sensor.Device >= -1, "sensor device must be 0 or greater");
            }
            Require(Color.IsMatch(Style.TitleColor) && Color.IsMatch(Style.ValueColor), "colors must be #rrggbb");
            Require(IsFont(Style.TitleFont) && IsFont(Style.ValueFont), "fonts must be 0 or 1");
        }

        static bool IsFont(int font)
        {
            return font >= 0 && font < Protocol.Fonts;
        }

        static void Require(bool valid, string message)
        {
            if (!valid) throw new ConfigException(message);
        }
    }

    // Loads the config file and reloads it when it changes (src/config.cppm).
    static class ConfigFile
    {
        public const string Sample =
            "{\r\n" +
            "  \"mode\": \"monitor\",\r\n" +
            "  \"sensors\": [{ \"label\": \"CPU\", \"source\": \"cpu\" }, { \"label\": \"GPU\", \"source\": \"gpu\" }],\r\n" +
            "  \"style\": { \"titleColor\": \"#ffffff\", \"titleFont\": 1, \"valueColor\": \"#ffffff\", \"valueFont\": 0 },\r\n" +
            "  \"background\": 2,\r\n" +
            "  \"clockFace\": 0,\r\n" +
            "  \"brightness\": 30,\r\n" +
            "  \"rotation\": 0\r\n" +
            "}\r\n";

        public static Config Current = new Config();

        static string file;
        static DateTime loadedAt = DateTime.MinValue;

        public static string FilePath { get { return file; } }

        public static string DefaultPath()
        {
            return AppPaths.ConfigFile;
        }

        // Throws ConfigException when the file exists but is invalid.
        public static void Initialize(string path)
        {
            file = path;
            loadedAt = DateTime.MinValue;
            Current = new Config();
            if (!File.Exists(file))
            {
                Log.Info("config", file + " not found, using defaults");
                return;
            }

            try
            {
                Load();
            }
            catch (IOException error)
            {
                throw new ConfigException("cannot read " + file + ": " + error.Message);
            }
        }

        // Returns true when the config changed and must be applied again.
        public static bool Refresh()
        {
            if (!File.Exists(file)) return Reset();

            DateTime modified = File.GetLastWriteTimeUtc(file);
            if (modified == loadedAt) return false;

            try
            {
                Load();
                return true;
            }
            catch (ConfigException error)
            {
                Log.Warn("config", "keeping previous config, invalid " + file + ": " + error.Message);
                return false;
            }
            catch (IOException)
            {
                return false; // the editor still holds the file: try again on the next tick
            }
        }

        static void Load()
        {
            DateTime modified = File.GetLastWriteTimeUtc(file);
            string raw = Read();
            loadedAt = modified;
            Current = Config.Parse(raw);
            Log.Info("config", "loaded " + file);
        }

        static bool Reset()
        {
            if (loadedAt == DateTime.MinValue) return false;

            loadedAt = DateTime.MinValue;
            Current = new Config();
            Log.Info("config", file + " removed, using defaults");
            return true;
        }

        static string Read()
        {
            using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                return reader.ReadToEnd();
        }
    }
}
