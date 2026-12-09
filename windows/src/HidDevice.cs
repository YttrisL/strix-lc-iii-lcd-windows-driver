using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace StrixLcd
{
    // The cooler is missing or an I/O call failed. The daemon closes the device and retries.
    sealed class DeviceException : Exception
    {
        public DeviceException(string message) : base(message) { }
    }

    // One HID top-level collection of a device, as reported by Windows.
    sealed class HidInterface
    {
        public string Path = "";
        public ushort VendorId;
        public ushort ProductId;
        public ushort UsagePage;
        public ushort Usage;
        public ushort InputLength;
        public ushort OutputLength;
        public ushort FeatureLength;
        public string Product = "";
        public int Error; // Win32 error when the interface could not be queried, 0 otherwise
    }

    // Raw HID access through SetupAPI and hid.dll: the Windows counterpart of the hidraw
    // code in src/hardware/cooler.cppm. Reports are 65 bytes: report ID 0xEC + 64 bytes.
    sealed class HidDevice : IDisposable
    {
        const uint DigcfPresent = 0x02;
        const uint DigcfDeviceInterface = 0x10;
        const int HidpStatusSuccess = 0x110000;
        const uint WaitObject0 = 0;

        public static readonly string CoolerFilter =
            string.Format("vid_{0:x4}&pid_{1:x4}", Protocol.VendorId, Protocol.ProductId);

        readonly SafeFileHandle handle;
        readonly IntPtr completion;
        public readonly HidInterface Info;

        HidDevice(SafeFileHandle handle, IntPtr completion, HidInterface info)
        {
            this.handle = handle;
            this.completion = completion;
            Info = info;
        }

        // Lists the HID interfaces whose device path contains `filter` (case-insensitive) and
        // reads their report sizes. Only the matching devices are ever opened.
        public static List<HidInterface> FindInterfaces(string filter)
        {
            List<HidInterface> found = new List<HidInterface>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (set == new IntPtr(-1)) throw new DeviceException("SetupDiGetClassDevs failed: " + Native.LastError());

            try
            {
                for (uint index = 0; ; index++)
                {
                    SpDeviceInterfaceData data = new SpDeviceInterfaceData();
                    data.Size = Marshal.SizeOf(typeof(SpDeviceInterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data)) break;

                    string path = DevicePath(set, ref data);
                    if (path == null || path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    found.Add(Inspect(path));
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }

            return found;
        }

        // The interface to talk to: usable, with 65-byte output reports (vendor-defined usage page first).
        public static HidInterface Choose(List<HidInterface> interfaces)
        {
            HidInterface best = null;
            foreach (HidInterface candidate in interfaces)
            {
                if (candidate.Error != 0 || candidate.OutputLength != Protocol.ReportSize) continue;
                if (best == null || (candidate.UsagePage >= 0xFF00 && best.UsagePage < 0xFF00)) best = candidate;
            }
            return best;
        }

        public static HidDevice Open(HidInterface info)
        {
            SafeFileHandle handle = Native.CreateFile(info.Path, Native.GenericRead | Native.GenericWrite,
                Native.FileShareRead | Native.FileShareWrite, IntPtr.Zero, Native.OpenExisting,
                Native.FileFlagOverlapped, IntPtr.Zero);
            if (handle.IsInvalid) throw new DeviceException("cannot open the cooler: " + Native.LastError());

            IntPtr completion = Native.CreateEvent(IntPtr.Zero, true, false, null);
            if (completion == IntPtr.Zero)
            {
                handle.Dispose();
                throw new DeviceException("CreateEvent failed: " + Native.LastError());
            }

            return new HidDevice(handle, completion, info);
        }

        // Sends a report and returns the device's answer (zeros when it does not answer in time).
        public byte[] Transfer(byte[] report, int timeoutMs)
        {
            bool timedOut;
            return Transfer(report, timeoutMs, out timedOut);
        }

        public byte[] Transfer(byte[] report, int timeoutMs, out bool timedOut)
        {
            HidD_FlushQueue(handle); // drop stale answers still queued by the HID stack

            byte[] output = new byte[Info.OutputLength > 0 ? Info.OutputLength : report.Length];
            Buffer.BlockCopy(report, 0, output, 0, Math.Min(report.Length, output.Length));

            bool writeTimedOut;
            Overlapped(true, output, timeoutMs, out writeTimedOut);
            if (writeTimedOut) throw new DeviceException("hid write timed out");

            byte[] input = new byte[Info.InputLength > 0 ? Info.InputLength : Protocol.ReportSize];
            int received = Overlapped(false, input, timeoutMs, out timedOut);

            byte[] response = new byte[Protocol.ReportSize];
            if (!timedOut) Buffer.BlockCopy(input, 0, response, 0, Math.Min(Math.Min(received, input.Length), response.Length));
            return response;
        }

        // Waits for the next report the cooler sends on its own (an event), without sending anything.
        public byte[] Read(int timeoutMs, out bool timedOut)
        {
            byte[] input = new byte[Info.InputLength > 0 ? Info.InputLength : Protocol.ReportSize];
            int received = Overlapped(false, input, timeoutMs, out timedOut);

            byte[] report = new byte[Protocol.ReportSize];
            if (!timedOut) Buffer.BlockCopy(input, 0, report, 0, Math.Min(Math.Min(received, input.Length), report.Length));
            return report;
        }

        public void Dispose()
        {
            handle.Dispose();
            Native.CloseHandle(completion);
        }

        int Overlapped(bool write, byte[] buffer, int timeoutMs, out bool timedOut)
        {
            timedOut = false;
            GCHandle pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                NativeOverlapped overlapped = new NativeOverlapped();
                overlapped.EventHandle = completion;
                Native.ResetEvent(completion);

                uint transferred;
                IntPtr address = pin.AddrOfPinnedObject();
                bool done = write
                    ? Native.WriteFile(handle, address, (uint)buffer.Length, out transferred, ref overlapped)
                    : Native.ReadFile(handle, address, (uint)buffer.Length, out transferred, ref overlapped);
                if (done) return (int)transferred;

                int error = Marshal.GetLastWin32Error();
                if (error != Native.ErrorIoPending) throw Failure(write, error);

                if (Native.WaitForSingleObject(completion, (uint)timeoutMs) != WaitObject0)
                {
                    // Cancel, then wait for the kernel to let go of the buffer before unpinning it.
                    Native.CancelIoEx(handle, ref overlapped);
                    if (!Native.GetOverlappedResult(handle, ref overlapped, out transferred, true))
                    {
                        error = Marshal.GetLastWin32Error();
                        if (error != Native.ErrorOperationAborted) throw Failure(write, error);
                        timedOut = true;
                        return 0;
                    }
                    return (int)transferred; // it completed while we were cancelling
                }

                if (!Native.GetOverlappedResult(handle, ref overlapped, out transferred, false))
                    throw Failure(write, Marshal.GetLastWin32Error());
                return (int)transferred;
            }
            finally
            {
                pin.Free();
            }
        }

        static DeviceException Failure(bool write, int error)
        {
            return new DeviceException("hid " + (write ? "write" : "read") + " failed: " + Native.Describe(error));
        }

        static HidInterface Inspect(string path)
        {
            HidInterface info = new HidInterface();
            info.Path = path;

            // Access 0: enough to query attributes and capabilities, and it never disturbs other users of the device.
            using (SafeFileHandle query = Native.CreateFile(path, 0, Native.FileShareRead | Native.FileShareWrite,
                IntPtr.Zero, Native.OpenExisting, 0, IntPtr.Zero))
            {
                if (query.IsInvalid)
                {
                    info.Error = Marshal.GetLastWin32Error();
                    return info;
                }

                HiddAttributes attributes = new HiddAttributes();
                attributes.Size = Marshal.SizeOf(typeof(HiddAttributes));
                if (HidD_GetAttributes(query, ref attributes))
                {
                    info.VendorId = attributes.VendorId;
                    info.ProductId = attributes.ProductId;
                }

                StringBuilder product = new StringBuilder(126);
                if (HidD_GetProductString(query, product, (uint)(product.Capacity * 2))) info.Product = product.ToString();

                IntPtr preparsed;
                if (!HidD_GetPreparsedData(query, out preparsed))
                {
                    info.Error = Marshal.GetLastWin32Error();
                    return info;
                }

                try
                {
                    HidpCaps caps;
                    if (HidP_GetCaps(preparsed, out caps) == HidpStatusSuccess)
                    {
                        info.UsagePage = caps.UsagePage;
                        info.Usage = caps.Usage;
                        info.InputLength = caps.InputReportByteLength;
                        info.OutputLength = caps.OutputReportByteLength;
                        info.FeatureLength = caps.FeatureReportByteLength;
                    }
                }
                finally
                {
                    HidD_FreePreparsedData(preparsed);
                }
            }

            return info;
        }

        static string DevicePath(IntPtr set, ref SpDeviceInterfaceData data)
        {
            uint required;
            SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
            if (required == 0) return null;

            IntPtr detail = Marshal.AllocHGlobal((int)required);
            try
            {
                // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize is 8 on x64 and 6 on x86, then the UTF-16 path.
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, required, out required, IntPtr.Zero)) return null;
                return Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SpDeviceInterfaceData
        {
            public int Size;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HiddAttributes
        {
            public int Size;
            public ushort VendorId;
            public ushort ProductId;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HidpCaps
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll")]
        static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);

        [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool HidD_GetProductString(SafeFileHandle device, StringBuilder buffer, uint bufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsed);

        [DllImport("hid.dll")]
        static extern bool HidD_FreePreparsedData(IntPtr preparsed);

        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr preparsed, out HidpCaps caps);

        [DllImport("hid.dll")]
        static extern bool HidD_FlushQueue(SafeFileHandle device);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr deviceInfo, ref Guid interfaceClass,
            uint index, ref SpDeviceInterfaceData data);

        [DllImport("setupapi.dll", SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail,
            uint detailSize, out uint requiredSize, IntPtr deviceInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    }

    // Talks to the cooler: finds it, keeps the device open and sends report sequences.
    // Port of src/hardware/cooler.cppm.
    static class Cooler
    {
        public const int ReadTimeoutMs = 1000;
        const int UploadStepTimeoutMs = 1000;
        const int UploadEraseTimeoutMs = 6000;
        const int UploadChunkTimeoutMs = 10000;
        const int UploadWriteTimeoutMs = 10000;
        const int UploadSettleMs = 500;
        static HidDevice device;

        // Sequence Armoury Crate sends on Apply: the firmware ignores partial updates.
        public static void Apply(Config config)
        {
            Guard(delegate
            {
                byte[] settings = Transfer(Packets.SettingsRequest());
                if (settings[1] != Protocol.CmdSettings) throw new DeviceException("settings read: unexpected answer");

                Transfer(Packets.Settings(settings, config));
                Transfer(Packets.Clock(DateTime.Now));
                Transfer(Packets.Style(config));
                Transfer(Packets.Display(config));
                Transfer(Packets.Finish(config.Mode));
            });
        }

        public static void ShowSensor(SensorText text)
        {
            Guard(delegate
            {
                Transfer(Packets.StatusRequest());
                Transfer(Packets.SensorTextReport(text));
            });
        }

        public static void Ping()
        {
            Guard(delegate { Transfer(Packets.StatusRequest()); });
        }

        // Asks the cooler about the pictures it stores. Read-only; the answer is returned as it came.
        public static byte[] ReadStorageInfo()
        {
            byte[] answer = null;
            Guard(delegate { answer = Transfer(Packets.StorageInfoRequest()); });
            return answer;
        }

        // Uploads a custom background (a flash write on the cooler, so do it once, not at every start). The
        // sequence is the captured one (ec 71, 72, 73 01, 7f, bulk, 73 ff) plus the handshake that community
        // projects document for the related Ryujin coolers: the cooler reports its progress with unsolicited
        // input reports (ee 13 00 01 = slot erased, ee 14 = chunk stored, ee 13 00 ff = write finished) and the
        // host must wait for them. Every step and every event is reported through `say`.
        // The bulk interface is opened first: when it cannot be reached nothing has been sent. Returns null on
        // success or the reason; a failure on the HID side throws DeviceException like every other call.
        public static string UploadBackground(byte[] jpeg, Action<string> say)
        {
            UsbBulk bulk;
            try
            {
                bulk = UsbBulk.Open();
            }
            catch (DeviceException error)
            {
                return error.Message;
            }

            string problem = null;
            using (bulk)
            {
                say("bulk interface: WinUSB, OUT endpoint 0x" + bulk.PipeId.ToString("X2") + ", max packet " + bulk.MaxPacketSize + " bytes");
                Guard(delegate { problem = UploadSequence(jpeg, bulk, say); });
            }

            if (problem == null) Thread.Sleep(UploadSettleMs);
            return problem;
        }

        static string UploadSequence(byte[] jpeg, UsbBulk bulk, Action<string> say)
        {
            EnsureOpen();
            // Same order as Armoury Crate's capture: 71, (ee 12), f1 storage query, 72 with its extra byte, 73 01.
            Exchange(say, "begin (ec 71 01 01)", Packets.UploadPrepare(Protocol.CmdUploadPrepareA));
            Drain(say, 300);
            Exchange(say, "storage (ec f1)", Packets.StorageInfoRequest());
            Drain(say, 300);
            Exchange(say, "file type (ec 72 01 01 01)", Packets.UploadPrepare(Protocol.CmdUploadPrepareB));
            Drain(say, 300);

            // Erase the slot, and wait until the cooler says it is ready before sending any data.
            Exchange(say, "erase slot (ec 73 01)", Packets.UploadOpen());
            byte[] erased = WaitEvent(say, Protocol.EventSlot, UploadEraseTimeoutMs,
                delegate(byte[] r) { return (r[2] == 0x00 && r[3] == 0x01) || r[2] == 0x10; });
            if (erased == null)
                return AbortUpload(say, "the cooler never reported the slot as erased (no 'ee 13 00 01' within " + UploadEraseTimeoutMs / 1000 + " s)");
            if (erased[2] == 0x10)
                return AbortUpload(say, "the cooler says the storage slot is not ready ('ee 13 10 01'). Shut the PC down, switch the PSU off for 10 s, "
                    + "power on and try ONCE more: retrying in a loop makes it worse");

            byte[] accepted = Exchange(say, "size (ec 7f) " + jpeg.Length + " bytes", Packets.UploadSize(jpeg.Length));
            if (accepted[1] != Protocol.CmdUploadSize || accepted[2] != 0x00)
                return AbortUpload(say, "the cooler rejected the size (answer " + Hex(accepted, 6) + ")");

            List<byte[]> chunks = Packets.BulkChunks(jpeg);
            for (int index = 0; index < chunks.Count; index++)
            {
                bulk.Write(chunks[index]);
                say("bulk: chunk " + (index + 1) + "/" + chunks.Count + " (" + Protocol.BulkChunk + " bytes) written");
                byte[] stored = WaitEvent(say, Protocol.EventChunk, UploadChunkTimeoutMs, delegate { return true; });
                if (stored == null) return AbortUpload(say, "the cooler did not acknowledge chunk " + (index + 1) + " ('ee 14')");
            }

            Exchange(say, "end write (ec 73 ff)", Packets.UploadClose());
            byte[] done = WaitEvent(say, Protocol.EventSlot, UploadWriteTimeoutMs, delegate(byte[] r) { return r[3] == 0xFF; });
            if (done == null) return "the cooler did not confirm the write ('ee 13 00 ff' within " + UploadWriteTimeoutMs / 1000 + " s): the picture may not be stored";
            say("the cooler confirmed the write");
            return null;
        }

        // Closes an upload that cannot go on, so the cooler is not left waiting for data.
        static string AbortUpload(Action<string> say, string reason)
        {
            say("aborting: " + reason);
            Exchange(say, "end write (ec 73 ff)", Packets.UploadClose());
            Drain(say, 500);
            return reason;
        }

        // Sends a report and returns the cooler's answer, reporting it.
        static byte[] Exchange(Action<string> say, string label, byte[] report)
        {
            EnsureOpen();
            bool timedOut;
            byte[] answer = device.Transfer(report, UploadStepTimeoutMs, out timedOut);
            say(label + ": " + (timedOut ? "no answer within " + UploadStepTimeoutMs + " ms" : "answer " + Hex(answer, 8)));
            return answer;
        }

        // Reads the cooler's unsolicited reports (report ID 0xEE) until one for `code` passes `accept`, or the time is up.
        static byte[] WaitEvent(Action<string> say, byte code, int timeoutMs, Func<byte[], bool> accept)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0) return null;

                bool timedOut;
                byte[] report = device.Read(Math.Min(remaining, 500), out timedOut);
                if (timedOut) continue;

                say("event " + Hex(report, 8));
                if (report[0] == Protocol.EventId && report[1] == code && accept(report)) return report;
            }
        }

        // Reads and reports whatever the cooler sends on its own for a moment.
        static void Drain(Action<string> say, int milliseconds)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (true)
            {
                int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (remaining <= 0) return;

                bool timedOut;
                byte[] report = device.Read(remaining, out timedOut);
                if (!timedOut) say("event " + Hex(report, 8));
            }
        }

        static string Hex(byte[] data, int count)
        {
            return BitConverter.ToString(data, 0, count).Replace("-", " ").ToLowerInvariant();
        }

        public static void Close()
        {
            if (device == null) return;
            device.Dispose();
            device = null;
        }

        // Opens the cooler without sending anything (used by --diagnose).
        public static HidDevice OpenNew()
        {
            List<HidInterface> interfaces = HidDevice.FindInterfaces(HidDevice.CoolerFilter);
            if (interfaces.Count == 0) throw new DeviceException("cooler not found");

            HidInterface chosen = HidDevice.Choose(interfaces);
            if (chosen == null) throw new DeviceException("cooler found, but no HID interface accepts 65-byte reports (run strix-lcd-cli --diagnose)");
            return HidDevice.Open(chosen);
        }

        static void Guard(Action transfers)
        {
            try
            {
                transfers();
            }
            catch (DeviceException)
            {
                Close();
                throw;
            }
        }

        static void EnsureOpen()
        {
            if (device != null) return;
            device = OpenNew();
            Log.Info("hardware", "cooler opened: " + device.Info.Path);
        }

        static byte[] Transfer(byte[] report)
        {
            EnsureOpen();
            return device.Transfer(report, ReadTimeoutMs);
        }
    }
}
