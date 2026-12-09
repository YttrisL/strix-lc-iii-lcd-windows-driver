// Reads a USBPcap capture (.pcap or .pcapng) and prints the traffic of the cooler as a timeline.
//
//   csc /nologo /out:UsbCaptureDecode.exe UsbCaptureDecode.cs
//   UsbCaptureDecode.exe capture.pcap [--device N] [--all] [--full] [--dump folder]
//
// By default it looks for the device(s) that exchange report-ID 0xEC reports (the cooler), and prints HID
// reports, class requests and bulk transfers for them. --all prints every transfer with data of every device,
// --full prints whole payloads instead of the first 32 bytes, --dump writes every bulk OUT payload to a file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

static class UsbCaptureDecode
{
    sealed class Record
    {
        public double Time;
        public int Device, Endpoint, Transfer, Stage, Info, Function;
        public uint Status, DataLength;
        public byte[] Data = new byte[0];
        public bool In { get { return (Endpoint & 0x80) != 0; } }
        public bool Completion { get { return (Info & 1) != 0; } }
    }

    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("usage: UsbCaptureDecode <capture.pcap|pcapng> [--device N] [--all] [--full] [--dump folder]");
            return 2;
        }

        string path = args[0];
        int onlyDevice = -1;
        bool all = false, full = false, summary = false;
        string dump = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--summary") summary = true;
            else if (args[i] == "--device") onlyDevice = int.Parse(args[++i], CultureInfo.InvariantCulture);
            else if (args[i] == "--all") all = true;
            else if (args[i] == "--full") full = true;
            else if (args[i] == "--dump") dump = args[++i];
        }

        List<Record> records;
        try
        {
            records = Read(File.ReadAllBytes(path));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("cannot read the capture: " + error.Message);
            return 1;
        }
        Console.WriteLine("{0} USB records in {1}", records.Count, path);

        if (summary)
        {
            // Counts and times only, never payloads: safe to print for devices that are not the cooler.
            SortedDictionary<int, string> lines = new SortedDictionary<int, string>();
            Dictionary<int, int[]> counts = new Dictionary<int, int[]>(); // records, ctrl, bulk, intr, isoc, ec/ee-reports
            Dictionary<int, double[]> times = new Dictionary<int, double[]>();
            Dictionary<int, long> bulkOut = new Dictionary<int, long>();
            foreach (Record r in records)
            {
                if (!counts.ContainsKey(r.Device)) { counts[r.Device] = new int[6]; times[r.Device] = new double[] { r.Time, r.Time }; bulkOut[r.Device] = 0; }
                int[] c = counts[r.Device];
                c[0]++;
                if (r.Transfer == 2) c[1]++; else if (r.Transfer == 3) c[2]++; else if (r.Transfer == 1) c[3]++; else if (r.Transfer == 0) c[4]++;
                if (r.Data.Length >= 2 && (r.Data[0] == 0xEC || r.Data[0] == 0xEE)) c[5]++;
                if (r.Transfer == 3 && !r.In && !r.Completion) bulkOut[r.Device] += r.Data.Length;
                times[r.Device][1] = r.Time;
            }
            Console.WriteLine("device: records, ctrl, bulk, intr, isoc, ec/ee reports, bulk OUT bytes, first..last time");
            foreach (KeyValuePair<int, int[]> pair in counts)
            {
                int[] c = pair.Value;
                Console.WriteLine("dev {0,3}: {1,6} {2,6} {3,6} {4,6} {5,6} {6,6} {7,9}   {8:0.0}..{9:0.0} s", pair.Key, c[0], c[1], c[2], c[3], c[4], c[5],
                    bulkOut[pair.Key], times[pair.Key][0], times[pair.Key][1]);
            }
            return 0;
        }

        // The cooler is the device that exchanges 0xEC reports.
        HashSet<int> coolers = new HashSet<int>();
        foreach (Record r in records)
            if (r.Data.Length >= 2 && r.Data[0] == 0xEC && r.Transfer != 3 && r.Transfer != 2 || IsClassOutWithEc(r))
                coolers.Add(r.Device);
        Console.WriteLine("devices exchanging 0xEC reports: " + (coolers.Count == 0 ? "none found" : string.Join(", ", ToStrings(coolers))));
        if (onlyDevice >= 0) { coolers.Clear(); coolers.Add(onlyDevice); }

        if (dump != null) Directory.CreateDirectory(dump);
        int bulkIndex = 0;
        int shown = 0;
        foreach (Record r in records)
        {
            if (!all && !coolers.Contains(r.Device)) continue;
            string line = Describe(r, full);
            if (line == null) continue;

            if (r.Transfer == 3 && !r.In && !r.Completion && r.Data.Length > 0 && dump != null)
            {
                string file = Path.Combine(dump, string.Format("bulk-{0:000}.bin", ++bulkIndex));
                File.WriteAllBytes(file, r.Data);
                line += "  -> " + file;
            }
            Console.WriteLine(line);
            shown++;
        }
        Console.WriteLine("{0} lines shown.", shown);
        return 0;
    }

    static IEnumerable<string> ToStrings(IEnumerable<int> numbers)
    {
        foreach (int n in numbers) yield return n.ToString(CultureInfo.InvariantCulture);
    }

    // A HID SET_REPORT control transfer whose data stage starts with 0xEC.
    static bool IsClassOutWithEc(Record r)
    {
        return r.Transfer == 2 && r.Stage == 1 && !r.In && r.Data.Length > 0 && r.Data[0] == 0xEC;
    }

    static string Describe(Record r, bool full)
    {
        string who = "t=" + r.Time.ToString("0.000000", CultureInfo.InvariantCulture).PadLeft(10) + "  dev " + r.Device + " ep " + r.Endpoint.ToString("X2");
        string[] kinds = { "isoc", "intr", "ctrl", "bulk" };
        string kind = r.Transfer >= 0 && r.Transfer < 4 ? kinds[r.Transfer] : "?";

        if (r.Transfer == 2)
        {
            if (r.Stage == 0 && !r.Completion && r.Data.Length >= 8)
            {
                int type = r.Data[0], request = r.Data[1], value = r.Data[2] | (r.Data[3] << 8), index = r.Data[4] | (r.Data[5] << 8), length = r.Data[6] | (r.Data[7] << 8);
                return string.Format("{0}  SETUP type {1:x2} req {2:x2} value {3:x4} index {4:x4} len {5}{6}", who, type, request, value, index, length,
                    (type & 0x60) == 0x20 ? "  (class request: HID " + (request == 0x09 ? "SET_REPORT" : request == 0x01 ? "GET_REPORT" : "request") + ")" : "");
            }
            if (r.Stage == 1 && r.Data.Length > 0 && (r.In == r.Completion))
                return who + "  ctrl " + (r.In ? "IN " : "OUT") + " len " + r.Data.Length + "  " + Hex(r.Data, full);
            return null;
        }

        if (r.Data.Length == 0) return null;
        // OUT data is in the request, IN data in the completion.
        if (r.In != r.Completion) return null;
        string direction = r.In ? "IN " : "OUT";
        string note = "";
        if (r.Transfer == 3 && r.Data.Length >= 2 && r.Data[0] == 0xFF && r.Data[1] == 0xD8) note = "  [JPEG start]";
        return who + "  " + kind + " " + direction + " len " + r.Data.Length + "  " + Hex(r.Data, full) + note;
    }

    static string Hex(byte[] data, bool full)
    {
        int count = full ? data.Length : Math.Min(32, data.Length);
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < count; i++) text.Append(data[i].ToString("x2")).Append(' ');
        if (count < data.Length) text.Append("...");
        return text.ToString().TrimEnd();
    }

    static List<Record> Read(byte[] file)
    {
        if (file.Length < 24) throw new InvalidDataException("file too short");
        uint magic = BitConverter.ToUInt32(file, 0);
        if (magic == 0xA1B2C3D4 || magic == 0xA1B23C4D) return ReadClassic(file, magic == 0xA1B23C4D);
        if (magic == 0x0A0D0D0A) return ReadPcapNg(file);
        throw new InvalidDataException("not a little-endian pcap or pcapng file (magic " + magic.ToString("x8") + ")");
    }

    static List<Record> ReadClassic(byte[] file, bool nanoseconds)
    {
        List<Record> records = new List<Record>();
        int offset = 24;
        double first = double.NaN;
        while (offset + 16 <= file.Length)
        {
            uint seconds = BitConverter.ToUInt32(file, offset);
            uint fraction = BitConverter.ToUInt32(file, offset + 4);
            int length = (int)BitConverter.ToUInt32(file, offset + 8);
            offset += 16;
            if (length < 0 || offset + length > file.Length) break;

            double time = seconds + fraction / (nanoseconds ? 1e9 : 1e6);
            if (double.IsNaN(first)) first = time;
            Record record = Parse(file, offset, length, time - first);
            if (record != null) records.Add(record);
            offset += length;
        }
        return records;
    }

    static List<Record> ReadPcapNg(byte[] file)
    {
        List<Record> records = new List<Record>();
        int offset = 0;
        double resolution = 1e-6;
        double first = double.NaN;
        while (offset + 12 <= file.Length)
        {
            uint type = BitConverter.ToUInt32(file, offset);
            int length = (int)BitConverter.ToUInt32(file, offset + 4);
            if (length < 12 || offset + length > file.Length) break;

            if (type == 1) // interface description: look for if_tsresol
            {
                int option = offset + 16;
                while (option + 4 <= offset + length - 4)
                {
                    int code = BitConverter.ToUInt16(file, option);
                    int size = BitConverter.ToUInt16(file, option + 2);
                    if (code == 0) break;
                    if (code == 9 && size >= 1)
                    {
                        byte value = file[option + 4];
                        resolution = (value & 0x80) == 0 ? Math.Pow(10, -(value & 0x7F)) : Math.Pow(2, -(value & 0x7F));
                    }
                    option += 4 + ((size + 3) & ~3);
                }
            }
            else if (type == 6) // enhanced packet
            {
                ulong ticks = ((ulong)BitConverter.ToUInt32(file, offset + 12) << 32) | BitConverter.ToUInt32(file, offset + 16);
                int captured = (int)BitConverter.ToUInt32(file, offset + 20);
                double time = ticks * resolution;
                if (double.IsNaN(first)) first = time;
                Record record = Parse(file, offset + 28, captured, time - first);
                if (record != null) records.Add(record);
            }
            offset += length;
        }
        return records;
    }

    // USBPCAP_BUFFER_PACKET_HEADER: headerLen u16, irpId u64, status u32, function u16, info u8, bus u16,
    // device u16, endpoint u8, transfer u8, dataLength u32 (27 bytes), then for control transfers a stage u8.
    static Record Parse(byte[] file, int offset, int length, double time)
    {
        if (length < 27) return null;
        int headerLength = BitConverter.ToUInt16(file, offset);
        if (headerLength < 27 || headerLength > length) return null;

        Record record = new Record();
        record.Time = time;
        record.Status = BitConverter.ToUInt32(file, offset + 10);
        record.Function = BitConverter.ToUInt16(file, offset + 14);
        record.Info = file[offset + 16];
        record.Device = BitConverter.ToUInt16(file, offset + 19);
        record.Endpoint = file[offset + 21];
        record.Transfer = file[offset + 22];
        record.DataLength = BitConverter.ToUInt32(file, offset + 23);
        record.Stage = record.Transfer == 2 && headerLength >= 28 ? file[offset + 27] : 0;

        int dataLength = length - headerLength;
        if (dataLength > 0)
        {
            record.Data = new byte[dataLength];
            Buffer.BlockCopy(file, offset + headerLength, record.Data, 0, dataLength);
        }
        return record;
    }
}
