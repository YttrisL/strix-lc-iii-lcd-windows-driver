using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Security.Principal;
using System.Text;

namespace StrixLcd
{
    // `strix-lcd-cli --diagnose`: read-only report of everything the daemon depends on.
    // It never writes anything to the cooler: only status, settings and version reads.
    static class Diagnose
    {
        public static int Run(string configPath)
        {
            Console.WriteLine("strix-lcd Windows diagnostics");
            Console.WriteLine("=============================");
            Environment();
            Config(configPath);
            Competing();
            Cooler();
            Gpu();
            Drives();
            Cpu();
            ThermalZones();
            UsbDrivers();
            Console.WriteLine();
            Console.WriteLine("Done. Paste this whole output when reporting a problem.");
            return 0;
        }

        static void Environment()
        {
            Section("Environment");
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            Console.WriteLine("OS:        " + System.Environment.OSVersion.VersionString + (System.Environment.Is64BitOperatingSystem ? " (64-bit)" : ""));
            Console.WriteLine("Process:   " + (System.Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", " + (admin ? "ELEVATED (administrator)" : "not elevated"));
            Console.WriteLine("Log file:  " + StrixLcd.Log.FilePath);
        }

        static void Config(string configPath)
        {
            Section("Config");
            // The same lookup as a plain run: --config, else config.json next to the exe, else the default folder.
            string path = Program.ResolveConfigPath(configPath, false);
            Console.WriteLine("Path:      " + path);
            if (!File.Exists(path))
            {
                Console.WriteLine("Status:    not found, defaults apply");
                return;
            }

            try
            {
                StrixLcd.Config config = StrixLcd.Config.Parse(File.ReadAllText(path, Encoding.UTF8));
                Console.WriteLine("Status:    valid (mode " + config.Mode + ", " + config.Sensors.Count + " sensor(s))");
            }
            catch (ConfigException error)
            {
                Console.WriteLine("Status:    INVALID - " + error.Message);
            }
        }

        static void Competing()
        {
            Section("Software that also drives the LCD");
            bool any = false;
            int self = Process.GetCurrentProcess().Id;
            foreach (Process process in Process.GetProcesses())
            {
                string name = process.ProcessName;
                bool match = name.IndexOf("armoury", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("asus", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("lightingservice", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.Equals("strix-lcd", StringComparison.OrdinalIgnoreCase);
                if (match && process.Id != self)
                {
                    Console.WriteLine("running:   " + name + " (pid " + process.Id + ")");
                    any = true;
                }
                process.Dispose();
            }
            if (!any) Console.WriteLine("none found");
        }

        static void Cooler()
        {
            Section("Cooler (USB " + Protocol.VendorId.ToString("X4") + ":" + Protocol.ProductId.ToString("X4") + ")");

            List<HidInterface> asus = HidDevice.FindInterfaces("vid_0b05");
            Console.WriteLine("ASUS (VID 0B05) HID interfaces: " + asus.Count);
            foreach (HidInterface info in asus)
            {
                Console.WriteLine("  " + info.Path);
                if (info.Error != 0)
                {
                    Console.WriteLine("    not queryable: " + Native.Describe(info.Error));
                    continue;
                }
                Console.WriteLine("    vid:pid {0:x4}:{1:x4}  product '{2}'", info.VendorId, info.ProductId, info.Product);
                Console.WriteLine("    usage page 0x{0:X4} usage 0x{1:X4}  report bytes: in {2}, out {3}, feature {4}",
                    info.UsagePage, info.Usage, info.InputLength, info.OutputLength, info.FeatureLength);
            }

            List<HidInterface> cooler = HidDevice.FindInterfaces(HidDevice.CoolerFilter);
            HidInterface chosen = HidDevice.Choose(cooler);
            if (cooler.Count == 0)
            {
                Console.WriteLine("RESULT:    cooler NOT found as a HID device");
                return;
            }
            if (chosen == null)
            {
                Console.WriteLine("RESULT:    cooler found, but no interface has 65-byte output reports");
                return;
            }
            Console.WriteLine("Using:     " + chosen.Path);

            try
            {
                using (HidDevice device = HidDevice.Open(chosen))
                {
                    Probe(device, "status        (ec 99)", Packets.StatusRequest());
                    byte[] settings = Probe(device, "settings read (ec dc)", Packets.SettingsRequest());
                    Probe(device, "firmware      (ec 82)", Request(0x82));
                    Probe(device, "info          (ec d0)", Request(0xD0));

                    if (settings[1] == Protocol.CmdSettings)
                        Console.WriteLine("RESULT:    the cooler answers: LCD control should work");
                    else
                        Console.WriteLine("RESULT:    opened, but the settings answer was not the expected 'ec 5c'");
                }
            }
            catch (DeviceException error)
            {
                Console.WriteLine("RESULT:    FAILED - " + error.Message);
            }
        }

        static byte[] Request(byte command)
        {
            byte[] report = new byte[Protocol.ReportSize];
            report[0] = Protocol.ReportId;
            report[1] = command;
            return report;
        }

        static byte[] Probe(HidDevice device, string label, byte[] report)
        {
            Stopwatch clock = Stopwatch.StartNew();
            bool timedOut;
            byte[] answer = device.Transfer(report, Cooler_ReadTimeout, out timedOut);
            clock.Stop();

            if (timedOut)
            {
                Console.WriteLine("  {0}: no answer within {1} ms", label, clock.ElapsedMilliseconds);
                return answer;
            }

            int shown = 24;
            Console.WriteLine("  {0}: {1} ms  {2}{3}", label, clock.ElapsedMilliseconds,
                BitConverter.ToString(answer, 0, shown).Replace("-", " ").ToLowerInvariant(), " ...");
            string text = Printable(answer, 2);
            if (text.Length >= 4) Console.WriteLine("      text: " + text);
            return answer;
        }

        const int Cooler_ReadTimeout = 1000;

        static string Printable(byte[] data, int from)
        {
            StringBuilder text = new StringBuilder();
            for (int index = from; index < data.Length; index++)
            {
                byte value = data[index];
                if (value >= 0x20 && value < 0x7F) text.Append((char)value);
                else if (text.Length > 0) break;
            }
            return text.ToString();
        }

        static void Gpu()
        {
            Section("GPU (NVML)");
            Console.WriteLine("nvml.dll:  " + (Nvml.LibraryPath() ?? "not found"));
            Try("temperature", () => Nvml.ReadCelsius(0).ToString("0.0", CultureInfo.InvariantCulture) + " C");
        }

        static void Drives()
        {
            Section("Drives (storage temperature query)");
            foreach (Nvme.DriveInfo drive in Nvme.Inspect())
            {
                string bus = drive.BusType == 17 ? "NVMe" : "bus type " + drive.BusType;
                Console.WriteLine("PhysicalDrive{0}: {1}  {2}", drive.Index, bus,
                    drive.Error.Length > 0 ? "ERROR " + drive.Error : "temperature sensors: " + drive.Temperatures);
            }
            Try("nvme sensor (auto)", () => Nvme.ReadCelsius(-1).ToString("0.0", CultureInfo.InvariantCulture) + " C");
        }

        static void Cpu()
        {
            Section("CPU (AMD, through PawnIO)");
            Console.WriteLine("Processor: " + AmdCpu.ProcessorName());
            Console.WriteLine("Driver:    " + PawnIoModule.DriverStatus());
            string module = AmdCpu.FindModule();
            Console.WriteLine(AmdCpu.ModuleFile + ": " + (module ?? "NOT FOUND, searched:"));
            if (module == null)
                foreach (string path in AmdCpu.ModuleSearchPaths()) Console.WriteLine("             " + path);
            Try("temperature", () => AmdCpu.ReadCelsius().ToString("0.0", CultureInfo.InvariantCulture) + " C");
        }

        // Windows' own ACPI thermal zones: readable by any user, no driver. On most desktop boards they are
        // not the CPU die (often a constant), so this only tells whether they could replace PawnIO.
        static void ThermalZones()
        {
            Section("CPU without admin? Windows ACPI thermal zones (no driver)");
            const string category = "Thermal Zone Information";
            try
            {
                if (!PerformanceCounterCategory.Exists(category))
                {
                    Console.WriteLine("counter set '" + category + "' not present");
                    return;
                }

                string[] zones = new PerformanceCounterCategory(category).GetInstanceNames();
                if (zones.Length == 0) Console.WriteLine("no thermal zone exposed by the firmware");
                foreach (string zone in zones)
                {
                    using (PerformanceCounter counter = new PerformanceCounter(category, "Temperature", zone, true))
                    {
                        float kelvin = counter.NextValue();
                        Console.WriteLine("{0}: {1} C", zone.PadRight(24),
                            (kelvin - 273.15f).ToString("0.0", CultureInfo.InvariantCulture));
                    }
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("FAILED - " + error.Message);
            }
        }

        // Which Windows driver owns each USB interface of the cooler. Interface 0 is the bulk one used for
        // custom images: it can only be reached from here if a generic driver such as WinUSB is bound to it.
        static void UsbDrivers()
        {
            Section("Windows drivers bound to the cooler's USB interfaces");
            string query = "SELECT DeviceID, Name, Service, Status, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE DeviceID LIKE '%VID_0B05&PID_1B4F%'";
            try
            {
                List<string> lines = new List<string>();
                using (ManagementObjectSearcher search = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection found = search.Get())
                {
                    foreach (ManagementBaseObject item in found)
                    {
                        lines.Add(string.Format("{0}\n    name '{1}', driver service '{2}', status {3}, problem code {4}",
                            item["DeviceID"], item["Name"], item["Service"] ?? "(none)", item["Status"], item["ConfigManagerErrorCode"]));
                        item.Dispose();
                    }
                }
                lines.Sort(StringComparer.OrdinalIgnoreCase);
                if (lines.Count == 0) Console.WriteLine("no device found for USB 0B05:1B4F");
                foreach (string line in lines) Console.WriteLine(line);
            }
            catch (Exception error)
            {
                Console.WriteLine("FAILED - " + error.Message);
            }

            // Opening the bulk interface only attaches to it; nothing is sent.
            try
            {
                using (UsbBulk bulk = UsbBulk.Open())
                    Console.WriteLine("Interface 0 through WinUSB: reachable, bulk OUT endpoint 0x{0:X2}, max packet {1} bytes (custom background upload is possible)",
                        bulk.PipeId, bulk.MaxPacketSize);
            }
            catch (DeviceException error)
            {
                Console.WriteLine("Interface 0 through WinUSB: NOT reachable - " + error.Message);
            }
        }

        static void Try(string label, Func<string> read)
        {
            try
            {
                Console.WriteLine("{0}: {1}", label.PadRight(10), read());
            }
            catch (Exception error)
            {
                Console.WriteLine("{0}: FAILED - {1}", label.PadRight(10), error.Message);
            }
        }

        static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("-- " + title);
        }
    }
}
