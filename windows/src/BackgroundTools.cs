#if CONSOLE_APP
using System;
using System.Globalization;
using System.Threading;

namespace StrixLcd
{
    // Console commands for the custom background: one flash write on the cooler, then a comparison of backgrounds.
    // The daemon never uploads by itself.
    static class BackgroundTools
    {
        // `--upload-background [image]`
        public static int Upload(string imagePath)
        {
            byte[] jpeg;
            try
            {
                jpeg = imagePath == null ? BackgroundImage.Black() : BackgroundImage.FromFile(imagePath);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("cannot prepare the image: " + error.Message);
                return 1;
            }
            Console.WriteLine("Image:  " + (imagePath ?? "solid black") + " -> " + Protocol.ImageSize + "x" + Protocol.ImageSize
                + " JPEG, " + jpeg.Length + " bytes");

            string problem;
            try
            {
                problem = Cooler.UploadBackground(jpeg, delegate(string line) { Console.WriteLine("  " + line); });
            }
            catch (DeviceException error)
            {
                Console.Error.WriteLine("Upload failed: " + error.Message);
                return 1;
            }
            finally
            {
                Cooler.Close();
            }

            if (problem != null)
            {
                Console.Error.WriteLine("Cannot reach the cooler's bulk interface: " + problem);
                return 1;
            }

            Console.WriteLine();
            Console.WriteLine("Done. The picture is stored in the cooler. Armoury Crate displays a picture it has just uploaded");
            Console.WriteLine("with background 1, so see whether that shows it: strix-lcd-cli.exe --scan-backgrounds 1 1 10");
            Console.WriteLine("This was a flash write: do not repeat it needlessly.");
            return 0;
        }

        // `--storage`: asks the cooler what it has stored (one read, nothing is changed).
        public static int Storage()
        {
            byte[] answer;
            try
            {
                answer = Cooler.ReadStorageInfo();
            }
            catch (DeviceException error)
            {
                Console.Error.WriteLine("Cooler error: " + error.Message);
                return 1;
            }
            finally
            {
                Cooler.Close();
            }

            Console.WriteLine("ec f1 answer: " + BitConverter.ToString(answer, 0, 32).Replace("-", " ").ToLowerInvariant());
            if (answer[0] == 0 && answer[1] == 0)
            {
                Console.WriteLine("The cooler did not answer: this command may not exist on this model.");
                return 0;
            }

            if (answer[1] == 0x71)
            {
                // Layout of the related Ryujin coolers (ec 71 00 01, total KB, free KB, ...): unverified for this model.
                uint total = BitConverter.ToUInt32(answer, 4);
                uint free = BitConverter.ToUInt32(answer, 8);
                Console.WriteLine("If this model follows the Ryujin layout: total {0} KB, free {1} KB.", total, free);
            }
            return 0;
        }

        // `--scan-backgrounds [from [to [seconds]]]`: shows every background value in turn, the value on screen,
        // so backgrounds can be compared and the configured one chosen.
        public static int Scan(int from, int to, int seconds, bool picture)
        {
            Config config = ConfigFile.Current;
            int original = config.Background;
            bool originalPicture = config.CustomPicture;
            config.CustomPicture = picture;
            Console.WriteLine("Showing {0} {1} to {2}, {3} s each. Watch the LCD: it prints the value it is testing.",
                picture ? "stored picture" : "background", from, to, seconds);
            Console.WriteLine("Ctrl+C stops; your configured {0} ({1}) is restored at the end.", originalPicture ? "stored picture" : "background", original);

            bool cancelled = false;
            ConsoleCancelEventHandler stop = delegate(object sender, ConsoleCancelEventArgs cancel)
            {
                cancel.Cancel = true;
                cancelled = true;
            };
            Console.CancelKeyPress += stop;

            try
            {
                for (int value = from; value <= to && !cancelled; value++)
                {
                    config.Background = value;
                    Cooler.Apply(config);
                    Console.WriteLine("  background {0}", value);

                    DateTime until = DateTime.UtcNow.AddSeconds(seconds);
                    while (DateTime.UtcNow < until && !cancelled)
                    {
                        for (int slot = 0; slot < config.Sensors.Count; slot++)
                        {
                            SensorText text = new SensorText();
                            text.Name = "BG";
                            text.Value = value.ToString(CultureInfo.InvariantCulture);
                            text.Slot = (byte)slot;
                            Cooler.ShowSensor(text);
                        }
                        Thread.Sleep(1000);
                    }
                }
            }
            catch (DeviceException error)
            {
                Console.Error.WriteLine("Cooler error: " + error.Message);
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= stop;
                config.Background = original;
                config.CustomPicture = originalPicture;
                try
                {
                    Cooler.Apply(config);
                }
                catch (DeviceException)
                {
                }
                Cooler.Close();
            }

            Console.WriteLine("Done.");
            return 0;
        }
    }
}
#endif
