using System;
using System.IO;
using System.Threading;

namespace StrixLcd
{
    // Entry point. Two executables are built from the same sources:
    //   strix-lcd.exe      no console window; tray icon, or --headless for the SYSTEM task
    //   strix-lcd-cli.exe  console: runs in the foreground, --diagnose, --selftest
    static class Program
    {
        const string Version = "0.2.0";

        // Global: the SYSTEM task and a manual run in a user session must never write to the LCD at once.
        const string InstanceName = @"Global\StrixLcdDaemon";

        const string Usage =
            "strix-lcd " + Version + " - ASUS ROG Strix LC III LCD daemon for Windows\r\n" +
            "\r\n" +
            "  strix-lcd-cli.exe [--config <path>]   run in the foreground (Ctrl+C stops it)\r\n" +
            "  strix-lcd-cli.exe --diagnose          read-only hardware and sensor report\r\n" +
            "  strix-lcd-cli.exe --selftest          check the protocol against Armoury Crate captures\r\n" +
            "  strix-lcd-cli.exe --upload-background [image]   experimental: upload a custom background (black by default)\r\n" +
            "  strix-lcd-cli.exe --scan-backgrounds [from [to [seconds]]]   experimental: show backgrounds 0..3 in turn\r\n" +
            "      add --picture to show stored pictures 0..1 instead (Armoury Crate's picture flags)\r\n" +
            "  strix-lcd-cli.exe --storage           experimental: ask the cooler what pictures it has stored (one read)\r\n" +
            "  strix-lcd.exe [--config <path>]       run in the system tray\r\n" +
            "\r\n" +
            "  --headless   no tray icon; config and log in %ProgramData%\\strix-lcd (what the SYSTEM task uses)\r\n" +
            "  --config     use this config file instead of the default\r\n";

        [STAThread]
        static int Main(string[] args)
        {
#if CONSOLE_APP
            Log.ToConsole = true;
#endif
            string configPath = null;
            string command = "run";
            bool headless = false;
            string imagePath = null;
            int[] scan = { 0, Protocol.MaxBackground, 6 }; // from, to, seconds per value
            bool scanPicture = false;
            for (int index = 0; index < args.Length; index++)
            {
                switch (args[index])
                {
                    case "--storage":
                        command = "storage";
                        break;
                    case "--picture":
                        scanPicture = true;
                        break;
                    case "--upload-background":
                        command = "upload";
                        if (index + 1 < args.Length && !args[index + 1].StartsWith("--")) imagePath = args[++index];
                        break;
                    case "--scan-backgrounds":
                        command = "scan";
                        for (int field = 0; field < scan.Length && index + 1 < args.Length; field++)
                        {
                            int number;
                            if (!int.TryParse(args[index + 1], out number)) break;
                            scan[field] = number;
                            index++;
                        }
                        break;
                    case "--config":
                        if (index + 1 >= args.Length) return Fail("--config needs a path");
                        configPath = args[++index];
                        break;
                    case "--headless":
                        headless = true;
                        AppPaths.Shared = true;
                        break;
                    case "--diagnose":
                        command = "diagnose";
                        break;
                    case "--selftest":
                        command = "selftest";
                        break;
                    case "--version":
                        Say(Version);
                        return 0;
                    case "--help":
                    case "-h":
                    case "/?":
                        Say(Usage);
                        return 0;
                    default:
                        return Fail("unknown option " + args[index]);
                }
            }

            switch (command)
            {
                case "diagnose":
#if CONSOLE_APP
                    return Diagnose.Run(configPath);
#else
                    return Fail("--diagnose needs strix-lcd-cli.exe");
#endif
                case "selftest":
#if WITH_TESTS
                    return SelfTest.Run();
#else
                    return Fail("--selftest needs strix-lcd-cli.exe");
#endif
                case "upload":
                case "scan":
                case "storage":
#if CONSOLE_APP
                    return RunLab(command, configPath, headless, imagePath, scan, scanPicture);
#else
                    return Fail("--upload-background, --scan-backgrounds and --storage need strix-lcd-cli.exe");
#endif
                default:
                    return RunDaemon(configPath, headless);
            }
        }

        // The mutex that keeps two programs from writing to the LCD at once; null when someone else holds it.
        static Mutex AcquireInstance()
        {
            bool first = false;
            Mutex instance = null;
            try
            {
                instance = new Mutex(true, InstanceName, out first);
            }
            catch (UnauthorizedAccessException)
            {
                // Created by another account (the SYSTEM task): it is running.
            }

            if (first) return instance;
            if (instance != null) instance.Dispose();
            return null;
        }

        // Config file: --config, else a config.json next to the executable (portable use), else the
        // default folder. The log says which one was picked, because a wrong pick looks like "nothing happens".
        internal static string ResolveConfigPath(string configPath, bool headless)
        {
            if (configPath != null) return configPath;
            if (!headless)
            {
                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
                if (File.Exists(beside)) return beside;
            }
            return ConfigFile.DefaultPath();
        }

#if CONSOLE_APP
        // The experimental background commands: they own the cooler, so the daemon must not be running.
        static int RunLab(string command, string configPath, bool headless, string imagePath, int[] scan, bool scanPicture)
        {
            if (configPath != null && !File.Exists(configPath))
                return Fail("config file not found: " + Path.GetFullPath(configPath));

            Mutex instance = AcquireInstance();
            if (instance == null)
                return Fail("strix-lcd is already running and owns the LCD. Stop it first, for the installed task:\r\n"
                    + "  Stop-ScheduledTask -TaskName StrixLcd      (and Start-ScheduledTask -TaskName StrixLcd afterwards)");

            try
            {
                if (command == "upload") return BackgroundTools.Upload(imagePath);
                if (command == "storage") return BackgroundTools.Storage();

                if (scan[0] < 0 || scan[1] > Protocol.MaxBackground || scan[0] > scan[1] || scan[2] < 1)
                    return Fail("--scan-backgrounds: from and to must be within 0-" + Protocol.MaxBackground + " (from <= to), seconds >= 1");
                if (scanPicture && scan[1] > 1)
                    return Fail("--scan-backgrounds --picture: only 0 and 1 are known (the picture numbers Armoury Crate was seen to use)");
                try
                {
                    ConfigFile.Initialize(ResolveConfigPath(configPath, headless));
                }
                catch (ConfigException error)
                {
                    return Fail("Invalid config " + ConfigFile.FilePath + "\r\n" + error.Message);
                }
                return BackgroundTools.Scan(scan[0], scan[1], scan[2], scanPicture);
            }
            finally
            {
                instance.ReleaseMutex();
                instance.Dispose();
            }
        }
#endif

        static int RunDaemon(string configPath, bool headless)
        {
            // An explicit --config that does not exist is a mistake, not a request for the defaults.
            if (configPath != null && !File.Exists(configPath))
                return Fail("config file not found: " + Path.GetFullPath(configPath));

            Mutex instance = AcquireInstance();
            if (instance == null) return Fail("strix-lcd is already running (the StrixLcd task, or another copy)");

            try
            {
                string path = ResolveConfigPath(configPath, headless);

                try
                {
                    ConfigFile.Initialize(path);
                }
                catch (ConfigException error)
                {
                    Log.Error("config", "invalid " + ConfigFile.FilePath + ": " + error.Message);
                    return Fail("Invalid config " + ConfigFile.FilePath + "\r\n" + error.Message);
                }

                Daemon daemon = new Daemon();
                Log.Info("system", "strix-lcd " + Version + " started" + (headless ? " (headless)" : ""));
                daemon.Start();
#if CONSOLE_APP
                using (ManualResetEvent quit = new ManualResetEvent(false))
                {
                    Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs cancel)
                    {
                        cancel.Cancel = true;
                        quit.Set();
                    };
                    Console.Error.WriteLine("Running. Ctrl+C to stop.");
                    quit.WaitOne();
                }
#else
                if (headless) Thread.Sleep(Timeout.Infinite); // ended by Task Scheduler / Stop-Process
                else Tray.Run(daemon);
#endif
                daemon.Stop();
                Log.Info("system", "stopped");
                return 0;
            }
            finally
            {
                instance.ReleaseMutex();
                instance.Dispose();
            }
        }

        static void Say(string message)
        {
#if CONSOLE_APP
            Console.WriteLine(message);
#else
            System.Windows.Forms.MessageBox.Show(message, "strix-lcd");
#endif
        }

        static int Fail(string message)
        {
#if CONSOLE_APP
            Console.Error.WriteLine(message);
#else
            // Headless runs have no desktop: a message box would block forever, so only log.
            if (AppPaths.Shared) Log.Error("system", message);
            else System.Windows.Forms.MessageBox.Show(message, "strix-lcd", System.Windows.Forms.MessageBoxButtons.OK,
                System.Windows.Forms.MessageBoxIcon.Error);
#endif
            return 1;
        }
    }
}
