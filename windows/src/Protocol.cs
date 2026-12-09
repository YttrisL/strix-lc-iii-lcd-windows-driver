using System;
using System.Collections.Generic;
using System.Text;

namespace StrixLcd
{
    // Protocol constants. Ported from src/consts/protocol.cppm.
    // HID interface 1, report ID 0xEC, 64-byte reports (65 bytes on the wire with the report ID).
    static class Protocol
    {
        public const ushort VendorId = 0x0B05;
        public const ushort ProductId = 0x1B4F;

        public const int ReportSize = 65;
        public const byte ReportId = 0xEC;
        public const byte ReadFlag = 0x80;
        public const byte WriteFlag = 0x01;

        public const byte CmdClock = 0x11;
        public const byte CmdFinish = 0x51;
        public const byte CmdSettings = 0x5C;
        public const byte CmdDisplay = 0x5D;
        public const byte CmdStyle = 0x5E;
        public const byte CmdSensorText = 0x5F;
        public const byte CmdStatus = 0x99;
        public const byte CmdStorageInfo = 0xF1; // "GetDiskInfo" of the related Ryujin coolers: a read, not in the LC III capture

        // Custom background upload (see README): three set-up reports, the size, the image on the bulk
        // endpoint, then a closing report. Known only from one captured sequence, not from documentation.
        public const byte CmdUploadPrepareA = 0x71;
        public const byte CmdUploadPrepareB = 0x72;
        public const byte CmdUploadOpen = 0x73;
        public const byte CmdUploadSize = 0x7F;
        public const byte UploadClosing = 0xFF;
        // Unsolicited input reports during an upload (documented for the related Ryujin coolers; the answers
        // seen on the LC III match): ee 13 00 01 slot erased, ee 13 10 01 slot not ready, ee 14 chunk stored,
        // ee 13 00 ff write finished.
        public const byte EventId = 0xEE;
        public const byte EventSlot = 0x13;
        public const byte EventChunk = 0x14;
        public const int ImageSize = 480;       // the LCD is 480x480 pixels
        public const int BulkChunk = 4096;
        public const byte BulkEndpoint = 0x02;  // OUT endpoint of USB interface 0
        public const int MaxImageBytes = 0xFFFF; // the size field is 16 bits

        public const byte ClockTag = 0xC6;
        public const byte DisplayTag = 0x01;

        public const int SensorNameOffset = 4;
        public const int SensorNameSize = 18;
        public const int MaxSensors = 2;
        public const int StyleBlocks = 3;
        public const int Backgrounds = 3;
        // 0-2 are the documented built-in animated backgrounds; 3 shows a stock picture (not an uploaded one).
        // Value 4 made the display crash TWICE (it stays frozen until the cooler is fully powered off), so
        // nothing above 3 is allowed.
        public const int MaxBackground = 3;
        public const int Fonts = 2;
        public const int MaxBrightness = 100;

        public const byte ModeMonitor = 0x21;
        public const byte ModeAnimation = 0x14;

        public static readonly byte[][] ClockFaces =
        {
            new byte[] { 0x22, 0x00, 0x00 },
            new byte[] { 0x22, 0x01, 0x00 },
            new byte[] { 0x08, 0x00, 0x01 },
            new byte[] { 0x08, 0x01, 0x01 },
        };

        public const byte StaticDuration = 0x05;
        public const byte AnimationDuration = 0x01;
        public const byte FinishStatic = 0x1F;
        public const byte FinishAnimation = 0x14;
    }

    // Everything the daemon displays on the LCD for one sensor slot.
    sealed class SensorText
    {
        public string Name = "";
        public string Value = "";
        public string Unit = "";
        public byte Slot;
    }

    // Builds HID reports (pure functions). Ported from src/utils/packets.cppm;
    // the unit tests in tests/SelfTest.cs check them byte for byte against Armoury Crate captures.
    static class Packets
    {
        const int ArgumentOffset = 2;
        const int SlotOffset = 3;
        const int ValueOffset = Protocol.SensorNameOffset + Protocol.SensorNameSize;
        const int ClockOffset = 3;
        const int LayoutOffset = 4;
        const int StylePictureOffsetA = 3; // 01 in every Armoury Crate 5e report, 00 here unless a stored picture is shown
        const int StylePictureOffsetB = 5;
        const int BackgroundOffset = 6;
        const int StyleOffset = 7;
        const int StyleBlockSize = 8;
        const int DisplayTagOffset = 3;
        const int SceneOffset = 4;
        const int DurationOffset = 9;
        const int RotationOffset = 3;
        static readonly int[] BrightnessOffsets = { 5, 9, 15 };
        const int IsoSunday = 7;

        public static byte[] StatusRequest()
        {
            return Build(Protocol.CmdStatus);
        }

        public static byte[] SettingsRequest()
        {
            return Build((byte)(Protocol.CmdSettings | Protocol.ReadFlag));
        }

        public static byte[] SensorTextReport(SensorText text)
        {
            byte[] report = Build(Protocol.CmdSensorText);
            byte[] name = Encoding.UTF8.GetBytes(text.Name);
            byte[] value = Encoding.UTF8.GetBytes(text.Value);
            byte[] unit = Encoding.UTF8.GetBytes(text.Unit);
            int unitOffset = ValueOffset + value.Length;
            if (name.Length > Protocol.SensorNameSize || unitOffset + unit.Length > report.Length)
                throw new ArgumentException("sensor text does not fit in a report");

            report[SlotOffset] = text.Slot;
            Buffer.BlockCopy(name, 0, report, Protocol.SensorNameOffset, name.Length);
            Buffer.BlockCopy(value, 0, report, ValueOffset, value.Length);
            Buffer.BlockCopy(unit, 0, report, unitOffset, unit.Length);
            return report;
        }

        public static byte[] Clock(DateTime time)
        {
            byte[] report = Build(Protocol.CmdClock);
            report[ArgumentOffset] = Protocol.ClockTag;

            int weekday = time.DayOfWeek == DayOfWeek.Sunday ? IsoSunday : (int)time.DayOfWeek;
            int[] fields = { time.Month, time.Day, weekday, 0, time.Hour, time.Minute, time.Second };
            for (int index = 0; index < fields.Length; index++)
                report[ClockOffset + index] = DecimalAsHex(fields[index]);
            return report;
        }

        public static byte[] Style(Config config)
        {
            byte[] report = Build(Protocol.CmdStyle);
            report[LayoutOffset] = (byte)(config.Sensors.Count > 1 ? 1 : 0);
            report[BackgroundOffset] = (byte)config.Background;
            if (config.CustomPicture)
            {
                report[StylePictureOffsetA] = 0x01;
                report[StylePictureOffsetB] = 0x01;
            }

            for (int block = 0; block < Protocol.StyleBlocks; block++)
            {
                int offset = StyleOffset + block * StyleBlockSize;
                report[offset] = (byte)config.Style.TitleFont;
                WriteColor(report, offset + 1, config.Style.TitleColor);
                report[offset + 4] = (byte)config.Style.ValueFont;
                WriteColor(report, offset + 5, config.Style.ValueColor);
            }

            return report;
        }

        public static byte[] Display(Config config)
        {
            byte[] report = Build(Protocol.CmdDisplay);
            report[DisplayTagOffset] = Protocol.DisplayTag;
            byte[] scene = Scene(config);
            Buffer.BlockCopy(scene, 0, report, SceneOffset, scene.Length);
            report[DurationOffset] = config.Mode == Mode.Animation ? Protocol.AnimationDuration : Protocol.StaticDuration;
            return report;
        }

        public static byte[] Finish(Mode mode)
        {
            byte[] report = Build(Protocol.CmdFinish);
            report[ArgumentOffset] = mode == Mode.Animation ? Protocol.FinishAnimation : Protocol.FinishStatic;
            return report;
        }

        // ec f1 00
        public static byte[] StorageInfoRequest()
        {
            return Build(Protocol.CmdStorageInfo);
        }

        // ec 71 01 01 / ec 72 01 01 01. Armoury Crate's capture has one more byte on ec 72 than the community notes
        // of the related coolers say. It is consistent with the picture number (Armoury Crate sent 01 and the
        // picture then shows as picture 1) but was never seen with another value: it is sent exactly as captured.
        // See docs/custom-background.md.
        public static byte[] UploadPrepare(byte command)
        {
            if (command != Protocol.CmdUploadPrepareA && command != Protocol.CmdUploadPrepareB)
                throw new ArgumentException("not an upload set-up command");
            byte[] report = Build(command);
            report[2] = 0x01;
            report[3] = 0x01;
            if (command == Protocol.CmdUploadPrepareB) report[4] = 0x01;
            return report;
        }

        // ec 73 01
        public static byte[] UploadOpen()
        {
            byte[] report = Build(Protocol.CmdUploadOpen);
            report[2] = 0x01;
            return report;
        }

        // ec 7f 02 <size LE16>
        public static byte[] UploadSize(int length)
        {
            if (length <= 0 || length > Protocol.MaxImageBytes) throw new ArgumentException("image size must be 1 to 65535 bytes");
            byte[] report = Build(Protocol.CmdUploadSize);
            report[2] = 0x02;
            report[3] = (byte)(length & 0xFF);
            report[4] = (byte)(length >> 8);
            return report;
        }

        // ec 73 ff
        public static byte[] UploadClose()
        {
            byte[] report = Build(Protocol.CmdUploadOpen);
            report[2] = Protocol.UploadClosing;
            return report;
        }

        // The image as the bulk endpoint receives it: 4096-byte chunks, the last one zero-padded.
        public static List<byte[]> BulkChunks(byte[] image)
        {
            List<byte[]> chunks = new List<byte[]>();
            for (int offset = 0; offset < image.Length; offset += Protocol.BulkChunk)
            {
                byte[] chunk = new byte[Protocol.BulkChunk];
                Buffer.BlockCopy(image, offset, chunk, 0, Math.Min(Protocol.BulkChunk, image.Length - offset));
                chunks.Add(chunk);
            }
            return chunks;
        }

        // Writes rotation and brightness into the settings report read from the device,
        // keeping every byte we do not understand.
        public static byte[] Settings(byte[] current, Config config)
        {
            byte[] report = (byte[])current.Clone();
            report[ArgumentOffset] = Protocol.WriteFlag;
            report[RotationOffset] = (byte)(config.Rotation & 0xFF);
            report[RotationOffset + 1] = (byte)(config.Rotation >> 8);
            foreach (int offset in BrightnessOffsets) report[offset] = (byte)config.Brightness;
            return report;
        }

        static byte[] Scene(Config config)
        {
            switch (config.Mode)
            {
                case Mode.Monitor: return new byte[] { Protocol.ModeMonitor, (byte)(config.CustomPicture ? 0x01 : 0x00), (byte)config.Background };
                case Mode.Clock: return Protocol.ClockFaces[config.ClockFace];
                default: return new byte[] { Protocol.ModeAnimation, 0x00, 0x00 };
            }
        }

        static byte[] Build(byte command)
        {
            byte[] report = new byte[Protocol.ReportSize];
            report[0] = Protocol.ReportId;
            report[1] = command;
            return report;
        }

        static void WriteColor(byte[] report, int offset, string hex)
        {
            for (int channel = 0; channel < 3; channel++)
                report[offset + channel] = Convert.ToByte(hex.Substring(1 + channel * 2, 2), 16);
        }

        // Decimal digits written as hex: 12 -> 0x12.
        static byte DecimalAsHex(int value)
        {
            return (byte)(((value / 10) << 4) | (value % 10));
        }
    }
}
