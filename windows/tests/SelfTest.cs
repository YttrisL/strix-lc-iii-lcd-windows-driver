#if WITH_TESTS
using System;
using System.IO;
using System.Text;

namespace StrixLcd
{
    // Port of testing/unit/{packets,config}.cpp. The packet vectors are byte-for-byte copies of what
    // Armoury Crate sent in the USB captures, so passing them means the Windows build speaks the same protocol.
    // Run with: strix-lcd-cli.exe --selftest
    static class SelfTest
    {
        static int passed;
        static int failed;

        public static int Run()
        {
            Log.Disabled = true;

            Console.WriteLine("Protocol");
            Case("sensor text matches Armoury Crate capture", delegate
            {
                string captured = "ec5f000043505520436f72652030" + new string('0', 16) + "332e353933e38e93";
                Equal(Packets.SensorTextReport(Text("CPU Core 0", "3.593", "㎓", 0)), captured);
            });
            Case("second slot sensor text matches capture", delegate
            {
                Equal(Packets.SensorTextReport(Text("Core #1", "3.592", "㎓", 1)), "ec5f0001436f72652023310000000000000000000000332e353932e38e93");
            });
            Case("status request", delegate { Equal(Packets.StatusRequest(), "ec99"); });
            Case("settings request", delegate { Equal(Packets.SettingsRequest(), "ecdc"); });
            Case("celsius unit is UTF-8", delegate
            {
                byte[] report = Packets.SensorTextReport(Text("CPU", "71.8", "°C", 0));
                Equal(Slice(report, 22, 7), "37312e38c2b043", 7);
            });
            Case("name longer than the field is rejected", delegate
            {
                Throws<ArgumentException>(delegate { Packets.SensorTextReport(Text(new string('X', 19), "1", "C", 0)); });
            });
            Case("text overflowing the report is rejected", delegate
            {
                Packets.SensorTextReport(Text("CPU", new string('9', 40), "°C", 0));
                Throws<ArgumentException>(delegate { Packets.SensorTextReport(Text("CPU", new string('9', 41), "°C", 0)); });
            });
            Case("clock matches capture", delegate
            {
                Equal(Packets.Clock(new DateTime(2026, 12, 6, 3, 35, 25)), "ec11c612060700033525");
            });
            Case("default style matches capture", delegate
            {
                Equal(Packets.Style(new Config()), "ec5e000000000201ffffff00ffffff01ffffff00ffffff01ffffff00ffffff");
            });
            Case("coloured title style matches capture", delegate
            {
                Config config = new Config();
                config.Style.TitleColor = "#00ff00";
                Equal(Packets.Style(config), "ec5e00000000020100ff0000ffffff0100ff0000ffffff0100ff0000ffffff");
            });
            Case("dual sensor style matches capture", delegate
            {
                Config config = new Config();
                config.Background = 0;
                config.Sensors.Add(new SensorSlot());
                config.Style.TitleColor = "#57c2fe";
                Equal(Packets.Style(config), "ec5e00000100000157c2fe00ffffff0157c2fe00ffffff0157c2fe00ffffff");
            });
            Case("display modes match captures", delegate
            {
                Config config = new Config();
                Equal(Packets.Display(config), "ec5d0001210002000005");
                config.Mode = Mode.Animation;
                Equal(Packets.Display(config), "ec5d0001140000000001");
                config.Mode = Mode.Clock;
                Equal(Packets.Display(config), "ec5d0001220000000005");
                config.ClockFace = 3;
                Equal(Packets.Display(config), "ec5d0001080101000005");
            });
            Case("background 3 is accepted and sent in both reports; 4 is refused (it crashes the display)", delegate
            {
                Config config = Config.Parse("{ \"background\": 3 }");
                Check(config.Background == 3, "parsed");
                Check(Packets.Style(config)[6] == 3, "style background byte");
                Check(Packets.Display(config)[6] == 3, "display background byte");
                Throws<ConfigException>(delegate { Config.Parse("{ \"background\": 4 }"); });
            });
            Case("stored-picture reports match Armoury Crate's captured 5e and 5d byte for byte", delegate
            {
                string style = "\"style\": { \"titleColor\": \"#57c2fe\", \"titleFont\": 1, \"valueColor\": \"#ffffff\", \"valueFont\": 0 }";
                // capture 2, right after Armoury Crate uploaded a picture: two sensors, picture/background 1
                Config two = Config.Parse("{ \"customPicture\": true, \"background\": 1, \"sensors\": [{ \"label\": \"CPU\" }, { \"label\": \"GPU\" }], " + style + " }");
                Equal(Packets.Style(two), "ec5e00010101010157c2fe00ffffff0157c2fe00ffffff0157c2fe00ffffff00");
                Equal(Packets.Display(two), "ec5d0001210101000005");
                // capture 1, Armoury Crate's start-up state: one sensor, picture/background 0
                Config one = Config.Parse("{ \"customPicture\": true, \"background\": 0, \"sensors\": [{ \"label\": \"CPU\" }], " + style + " }");
                Equal(Packets.Style(one), "ec5e00010001000157c2fe00ffffff0157c2fe00ffffff0157c2fe00ffffff00");
                Equal(Packets.Display(one), "ec5d0001210100000005");
            });
            Case("customPicture is off by default and needs mode monitor and background 0 or 1", delegate
            {
                Check(!Config.Parse("{ \"background\": 3 }").CustomPicture, "off by default");
                Equal(Packets.Display(Config.Parse("{ \"background\": 1 }")), "ec5d0001210001000005");
                Throws<ConfigException>(delegate { Config.Parse("{ \"customPicture\": true, \"background\": 2 }"); });
                Throws<ConfigException>(delegate { Config.Parse("{ \"customPicture\": true, \"background\": 1, \"mode\": \"clock\" }"); });
                Throws<ConfigException>(delegate { Config.Parse("{ \"customPicture\": 1 }"); });
            });
            Case("the storage query is a plain ec f1", delegate
            {
                Equal(Packets.StorageInfoRequest(), "ecf100");
            });
            Case("upload reports follow the documented sequence", delegate
            {
                Equal(Packets.UploadPrepare(Protocol.CmdUploadPrepareA), "ec710101");
                Equal(Packets.UploadPrepare(Protocol.CmdUploadPrepareB), "ec72010101");
                Equal(Packets.UploadOpen(), "ec7301");
                Equal(Packets.UploadSize(0x1234), "ec7f023412");
                Equal(Packets.UploadClose(), "ec73ff");
                Throws<ArgumentException>(delegate { Packets.UploadSize(0); });
                Throws<ArgumentException>(delegate { Packets.UploadSize(65536); });
            });
            Case("bulk chunks are 4096 bytes, the last one zero-padded", delegate
            {
                byte[] image = new byte[5000];
                for (int index = 0; index < image.Length; index++) image[index] = 0xAB;
                System.Collections.Generic.List<byte[]> chunks = Packets.BulkChunks(image);
                Check(chunks.Count == 2, "two chunks");
                Check(chunks[0].Length == 4096 && chunks[1].Length == 4096, "chunk size");
                Check(chunks[1][903] == 0xAB && chunks[1][904] == 0, "padding starts after the data");
                Check(Packets.BulkChunks(new byte[4096]).Count == 1, "exact multiple is not padded again");
            });
            Case("the black background is a real 480x480 JPEG that fits the size field", delegate
            {
                byte[] jpeg = BackgroundImage.Black();
                Check(jpeg.Length > 100 && jpeg.Length <= Protocol.MaxImageBytes, "size " + jpeg.Length);
                Check(jpeg[0] == 0xFF && jpeg[1] == 0xD8 && jpeg[jpeg.Length - 2] == 0xFF && jpeg[jpeg.Length - 1] == 0xD9, "JPEG markers");
                using (System.IO.MemoryStream stream = new System.IO.MemoryStream(jpeg))
                using (System.Drawing.Bitmap decoded = new System.Drawing.Bitmap(stream))
                {
                    Check(decoded.Width == 480 && decoded.Height == 480, "dimensions");
                    Check(decoded.RawFormat.Equals(System.Drawing.Imaging.ImageFormat.Jpeg), "format");
                    int brightest = 0;
                    for (int y = 0; y < 480; y += 37)
                        for (int x = 0; x < 480; x += 37)
                        {
                            System.Drawing.Color pixel = decoded.GetPixel(x, y);
                            brightest = Math.Max(brightest, Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)));
                        }
                    Check(brightest <= 2, "pixels are black, brightest channel " + brightest);
                }
            });
            Case("finish depends on mode", delegate
            {
                Equal(Packets.Finish(Mode.Monitor), "ec511f");
                Equal(Packets.Finish(Mode.Animation), "ec5114");
            });
            Case("settings keep unknown bytes, write rotation and brightness", delegate
            {
                Config config = new Config();
                config.Rotation = 90;
                config.Brightness = 30;
                Equal(Packets.Settings(FromHex("ec5c00b4003200000032080001000032080001"), config), "ec5c015a001e0000001e08000100001e080001");
            });

            Console.WriteLine("Config");
            Case("parses every field", delegate
            {
                Config config = Config.Parse(
                    "{ \"mode\": \"clock\", \"clockFace\": 2, \"background\": 1, \"brightness\": 80, \"rotation\": 270," +
                    "  \"sensors\": [{ \"label\": \"CPU\", \"source\": \"cpu\" }, { \"label\": \"GPU\", \"source\": \"gpu\", \"device\": 1 }]," +
                    "  \"style\": { \"titleColor\": \"#ff0000\", \"titleFont\": 0, \"valueColor\": \"#00FF00\", \"valueFont\": 1 } }");
                Check(config.Mode == Mode.Clock, "mode");
                Check(config.ClockFace == 2 && config.Background == 1 && config.Brightness == 80 && config.Rotation == 270, "numbers");
                Check(config.Sensors.Count == 2 && config.Sensors[1].Label == "GPU" && config.Sensors[1].Source == SensorSource.Gpu, "sensors");
                Check(config.Sensors[1].Device == 1 && config.Sensors[0].Device == -1, "device");
                Check(config.Style.TitleColor == "#ff0000" && config.Style.ValueFont == 1, "style");
            });
            Case("empty object uses defaults", delegate
            {
                Config config = Config.Parse("{}");
                Check(config.Mode == Mode.Monitor && config.Background == 2 && config.Brightness == 30, "defaults");
                Check(config.Sensors.Count == 1 && config.Sensors[0].Source == SensorSource.Cpu, "default sensor");
            });
            Case("rejects malformed JSON and wrong types", delegate
            {
                Throws<ConfigException>(delegate { Config.Parse("{ \"mode\": "); });
                Throws<ConfigException>(delegate { Config.Parse(""); });
                Throws<ConfigException>(delegate { Config.Parse("[1, 2]"); });
                Throws<ConfigException>(delegate { Config.Parse("{ \"brightness\": \"high\" }"); });
                Throws<ConfigException>(delegate { Config.Parse("{ \"mode\": \"disco\" }"); });
                Throws<ConfigException>(delegate { Config.Parse("{ \"sensors\": [{ \"source\": \"fan\" }] }"); });
            });
            Case("rejects out of range values", delegate
            {
                string[] invalid =
                {
                    "{ \"brightness\": 101 }", "{ \"rotation\": 45 }", "{ \"clockFace\": 4 }", "{ \"background\": 4 }", "{ \"background\": -1 }",
                    "{ \"sensors\": [] }", "{ \"sensors\": [{}, {}, {}] }",
                    "{ \"sensors\": [{ \"label\": \"A label that is too long\" }] }",
                    "{ \"style\": { \"titleColor\": \"red\" } }", "{ \"style\": { \"valueFont\": 2 } }",
                };
                foreach (string json in invalid) Throws<ConfigException>(delegate { Config.Parse(json); });
            });

            string root = Path.Combine(Path.GetTempPath(), "strix-lcd-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string file = Path.Combine(root, "config.json");
            try
            {
                Case("missing file uses defaults", delegate
                {
                    ConfigFile.Initialize(file);
                    Check(ConfigFile.Current.Mode == Mode.Monitor, "mode");
                    Check(!ConfigFile.Refresh(), "refresh");
                });
                Case("loads the file on initialize", delegate
                {
                    Save(file, "{ \"brightness\": 80 }", 20);
                    ConfigFile.Initialize(file);
                    Check(ConfigFile.Current.Brightness == 80, "brightness");
                    Check(!ConfigFile.Refresh(), "refresh");
                });
                Case("invalid file on initialize fails", delegate
                {
                    Save(file, "{ \"brightness\": 500 }", 20);
                    Throws<ConfigException>(delegate { ConfigFile.Initialize(file); });
                });
                Case("refreshes only when the file changes", delegate
                {
                    File.Delete(file);
                    ConfigFile.Initialize(file);
                    Save(file, "{ \"brightness\": 80 }", 20);
                    Check(ConfigFile.Refresh() && ConfigFile.Current.Brightness == 80, "first change");
                    Check(!ConfigFile.Refresh(), "unchanged");
                    Save(file, "{ \"brightness\": 10 }", 10);
                    Check(ConfigFile.Refresh() && ConfigFile.Current.Brightness == 10, "second change");
                });
                Case("invalid file on refresh keeps the previous config", delegate
                {
                    Save(file, "{ \"brightness\": 80 }", 20);
                    ConfigFile.Initialize(file);
                    Save(file, "{ \"brightness\": 500 }", 10);
                    Check(!ConfigFile.Refresh() && ConfigFile.Current.Brightness == 80, "kept");
                    Check(!ConfigFile.Refresh(), "not retried");
                });
                Case("deleted file restores defaults", delegate
                {
                    Save(file, "{ \"brightness\": 80 }", 20);
                    ConfigFile.Initialize(file);
                    File.Delete(file);
                    Check(ConfigFile.Refresh() && ConfigFile.Current.Brightness == 30, "defaults");
                });
            }
            finally
            {
                Directory.Delete(root, true);
            }

            Console.WriteLine("Windows sensors");
            Case("AMD Tctl decoding", delegate
            {
                Check(AmdCpu.DecodeTctl(434u << 21) == 54.25, "54.25 C");
                Check(AmdCpu.DecodeTctl((434u << 21) | 0x80000) == 5.25, "range select bit");
                Check(AmdCpu.DecodeTctl((434u << 21) | 0x30000) == 5.25, "both TJ select bits");
                Check(AmdCpu.DecodeTctl((434u << 21) | 0x10000) == 54.25, "one TJ select bit");
            });
            Case("AMD Tctl offsets", delegate
            {
                Check(AmdCpu.OffsetFor("AMD Ryzen 7 1700X Eight-Core Processor") == -20, "1700X");
                Check(AmdCpu.OffsetFor("AMD Ryzen 7 2700X Eight-Core Processor") == -10, "2700X");
                Check(AmdCpu.OffsetFor("AMD Ryzen Threadripper 1950X 16-Core Processor") == -27, "Threadripper");
                Check(AmdCpu.OffsetFor("AMD Ryzen 9 7950X 16-Core Processor") == 0, "7950X");
            });
            Case("NVMe temperature descriptor parsing", delegate
            {
                byte[] descriptor = new byte[24 + 2 * 16];
                BitConverter.GetBytes((ushort)2).CopyTo(descriptor, 12);
                BitConverter.GetBytes((short)41).CopyTo(descriptor, 24 + 2);
                BitConverter.GetBytes((short)38).CopyTo(descriptor, 24 + 16 + 2);
                System.Collections.Generic.List<short> temperatures = Nvme.ParseTemperatures(descriptor);
                Check(temperatures.Count == 2 && temperatures[0] == 41 && temperatures[1] == 38, "two sensors");
                Throws<SensorException>(delegate { Nvme.ParseTemperatures(new byte[10]); });
            });

            Console.WriteLine();
            Console.WriteLine("{0} passed, {1} failed", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        static SensorText Text(string name, string value, string unit, byte slot)
        {
            SensorText text = new SensorText();
            text.Name = name;
            text.Value = value;
            text.Unit = unit;
            text.Slot = slot;
            return text;
        }

        static void Save(string file, string json, int ageSeconds)
        {
            File.WriteAllText(file, json);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(-ageSeconds));
        }

        static void Case(string name, Action test)
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("  ok    " + name);
            }
            catch (Exception error)
            {
                failed++;
                Console.WriteLine("  FAIL  " + name + ": " + error.Message);
            }
        }

        static void Check(bool condition, string what)
        {
            if (!condition) throw new Exception("check failed: " + what);
        }

        static void Throws<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                return;
            }
            throw new Exception("expected " + typeof(T).Name);
        }

        static byte[] FromHex(string hex)
        {
            byte[] report = new byte[Protocol.ReportSize];
            for (int index = 0; index < hex.Length / 2; index++)
                report[index] = Convert.ToByte(hex.Substring(index * 2, 2), 16);
            return report;
        }

        static byte[] Slice(byte[] data, int offset, int length)
        {
            byte[] part = new byte[length];
            Buffer.BlockCopy(data, offset, part, 0, length);
            return part;
        }

        // Compares a full report with a capture given as a hex prefix (the rest is zero padding).
        static void Equal(byte[] actual, string expectedHex)
        {
            Equal(actual, expectedHex, Protocol.ReportSize);
        }

        static void Equal(byte[] actual, string expectedHex, int length)
        {
            byte[] expected = new byte[length];
            for (int index = 0; index < expectedHex.Length / 2; index++)
                expected[index] = Convert.ToByte(expectedHex.Substring(index * 2, 2), 16);

            if (actual.Length != expected.Length || BitConverter.ToString(actual) != BitConverter.ToString(expected))
                throw new Exception("\n      expected " + Hex(expected) + "\n      actual   " + Hex(actual));
        }

        static string Hex(byte[] data)
        {
            return BitConverter.ToString(data).Replace("-", "").ToLowerInvariant();
        }
    }
}
#endif
