using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace StrixLcd
{
    // The cooler's bulk interface (USB interface 0, endpoint 0x02 OUT), used only to upload a custom
    // background image. Windows lets a program reach it only if a generic USB driver (WinUSB) is bound to
    // that interface: the HID interface the daemon normally uses is a different one and is unaffected.
    sealed class UsbBulk : IDisposable
    {
        const uint DigcfPresent = 0x02;
        const uint DigcfAllClasses = 0x04;
        const uint DigcfDeviceInterface = 0x10;
        const uint SpdrpHardwareId = 1;
        const uint DicsFlagGlobal = 1;
        const uint DirDev = 1;
        const uint KeyRead = 0x20019;
        const uint PipeTransferTimeout = 0x03;
        const int PipeTypeBulk = 2;
        const int WriteTimeoutMs = 5000;

        // The interface GUID Microsoft's own WinUSB descriptors use; drivers installed by other tools use their own.
        static readonly Guid DefaultWinUsbGuid = new Guid("dee824ef-729b-4a0e-9c14-b7117d33a817");

        readonly SafeFileHandle file;
        IntPtr winusb;
        readonly byte pipe;
        public readonly string Path;
        public readonly int MaxPacketSize;

        UsbBulk(SafeFileHandle file, IntPtr winusb, byte pipe, int maxPacketSize, string path)
        {
            this.file = file;
            this.winusb = winusb;
            this.pipe = pipe;
            MaxPacketSize = maxPacketSize;
            Path = path;
        }

        // Opens interface 0 of the cooler. Throws a DeviceException that says what is missing.
        public static UsbBulk Open()
        {
            string problem;
            List<string> paths = FindPaths(out problem);
            if (paths.Count == 0) throw new DeviceException(problem);

            string lastError = "";
            foreach (string path in paths)
            {
                SafeFileHandle file = Native.CreateFile(path, Native.GenericRead | Native.GenericWrite,
                    Native.FileShareRead | Native.FileShareWrite, IntPtr.Zero, Native.OpenExisting,
                    Native.FileFlagOverlapped, IntPtr.Zero);
                if (file.IsInvalid)
                {
                    lastError = "cannot open " + path + ": " + Native.LastError();
                    continue;
                }

                IntPtr handle;
                if (!WinUsb_Initialize(file, out handle))
                {
                    lastError = "WinUsb_Initialize failed: " + Native.LastError();
                    file.Dispose();
                    continue;
                }

                byte pipeId;
                int packet;
                string pipeError = FindBulkOut(handle, out pipeId, out packet);
                if (pipeError != null)
                {
                    lastError = pipeError;
                    WinUsb_Free(handle);
                    file.Dispose();
                    continue;
                }

                uint timeout = WriteTimeoutMs;
                WinUsb_SetPipePolicy(handle, pipeId, PipeTransferTimeout, 4, ref timeout);
                return new UsbBulk(file, handle, pipeId, packet, path);
            }

            throw new DeviceException(lastError);
        }

        // One bulk OUT transfer; the whole buffer must be accepted.
        public void Write(byte[] data)
        {
            uint written;
            if (!WinUsb_WritePipe(winusb, pipe, data, (uint)data.Length, out written, IntPtr.Zero))
                throw new DeviceException("bulk write failed: " + Native.LastError());
            if (written != data.Length)
                throw new DeviceException("bulk write was short: " + written + " of " + data.Length + " bytes");
        }

        public int PipeId
        {
            get { return pipe; }
        }

        public void Dispose()
        {
            if (winusb != IntPtr.Zero)
            {
                WinUsb_Free(winusb);
                winusb = IntPtr.Zero;
            }
            file.Dispose();
        }

        static string FindBulkOut(IntPtr handle, out byte pipeId, out int maxPacket)
        {
            pipeId = 0;
            maxPacket = 0;

            UsbInterfaceDescriptor descriptor;
            if (!WinUsb_QueryInterfaceSettings(handle, 0, out descriptor))
                return "WinUsb_QueryInterfaceSettings failed: " + Native.LastError();

            bool found = false;
            for (byte index = 0; index < descriptor.NumEndpoints; index++)
            {
                WinUsbPipeInformation info;
                if (!WinUsb_QueryPipe(handle, 0, index, out info)) continue;
                bool bulkOut = info.PipeType == PipeTypeBulk && (info.PipeId & 0x80) == 0;
                if (!bulkOut) continue;

                // Prefer the documented endpoint 0x02, otherwise take the first bulk OUT one.
                if (!found || info.PipeId == Protocol.BulkEndpoint)
                {
                    pipeId = info.PipeId;
                    maxPacket = info.MaximumPacketSize;
                    found = true;
                }
            }

            if (!found) return "USB interface 0 has no bulk OUT endpoint (" + descriptor.NumEndpoints + " endpoints found)";
            return null;
        }

        // Device interface paths of interface 0 (MI_00) of the cooler that a WinUSB driver registered.
        // `problem` explains why the list is empty.
        static List<string> FindPaths(out string problem)
        {
            List<string> paths = new List<string>();
            List<Guid> guids = new List<Guid>();
            guids.Add(DefaultWinUsbGuid);
            bool foundNode = false;

            IntPtr set = SetupDiGetClassDevsByEnumerator(IntPtr.Zero, "USB", IntPtr.Zero, DigcfPresent | DigcfAllClasses);
            if (set == new IntPtr(-1))
            {
                problem = "SetupDiGetClassDevs failed: " + Native.LastError();
                return paths;
            }

            try
            {
                for (uint index = 0; ; index++)
                {
                    SpDevinfoData node = new SpDevinfoData();
                    node.Size = Marshal.SizeOf(typeof(SpDevinfoData));
                    if (!SetupDiEnumDeviceInfo(set, index, ref node)) break;
                    if (!IsCoolerBulkInterface(set, ref node)) continue;

                    foundNode = true;
                    foreach (Guid guid in InterfaceGuids(set, ref node))
                        if (!guids.Contains(guid)) guids.Add(guid);
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }

            if (!foundNode)
            {
                problem = "the cooler's USB interface 0 (" + HardwareIdText() + ") is not present";
                return paths;
            }

            foreach (Guid guid in guids) AddPaths(guid, paths);

            problem = paths.Count > 0 ? null
                : "USB interface 0 of the cooler has no WinUSB driver bound, so Windows gives programs no way to reach it. "
                + "Bind WinUSB to that one interface (see 'Custom background' in windows\\README.md)";
            return paths;
        }

        static string HardwareIdText()
        {
            return string.Format("USB\\VID_{0:X4}&PID_{1:X4}&MI_00", Protocol.VendorId, Protocol.ProductId);
        }

        static bool IsCoolerBulkInterface(IntPtr set, ref SpDevinfoData node)
        {
            uint type;
            uint required;
            byte[] buffer = new byte[1024];
            if (!SetupDiGetDeviceRegistryProperty(set, ref node, SpdrpHardwareId, out type, buffer, (uint)buffer.Length, out required))
                return false;

            string ids = Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(required, (uint)buffer.Length));
            string vidPid = string.Format("VID_{0:X4}&PID_{1:X4}", Protocol.VendorId, Protocol.ProductId);
            foreach (string id in ids.Split('\0'))
                if (id.IndexOf(vidPid, StringComparison.OrdinalIgnoreCase) >= 0
                    && id.IndexOf("&MI_00", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        // DeviceInterfaceGUIDs from the device's hardware key: how a WinUSB INF names its interface class.
        static List<Guid> InterfaceGuids(IntPtr set, ref SpDevinfoData node)
        {
            List<Guid> guids = new List<Guid>();
            IntPtr hkey = SetupDiOpenDevRegKey(set, ref node, DicsFlagGlobal, 0, DirDev, KeyRead);
            if (hkey == new IntPtr(-1) || hkey == IntPtr.Zero) return guids;

            using (RegistryKey key = RegistryKey.FromHandle(new SafeRegistryHandle(hkey, true)))
            {
                object value = key.GetValue("DeviceInterfaceGUIDs");
                string[] names = value as string[];
                if (names == null && value is string) names = new string[] { (string)value };
                if (names == null) return guids;

                foreach (string name in names)
                {
                    Guid guid;
                    if (name.Length > 0 && TryParseGuid(name, out guid)) guids.Add(guid);
                }
            }
            return guids;
        }

        static bool TryParseGuid(string text, out Guid guid)
        {
            try
            {
                guid = new Guid(text);
                return true;
            }
            catch (FormatException)
            {
                guid = Guid.Empty;
                return false;
            }
        }

        static void AddPaths(Guid guid, List<string> paths)
        {
            IntPtr set = SetupDiGetClassDevsByGuid(ref guid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
            if (set == new IntPtr(-1)) return;

            try
            {
                for (uint index = 0; ; index++)
                {
                    SpDeviceInterfaceData data = new SpDeviceInterfaceData();
                    data.Size = Marshal.SizeOf(typeof(SpDeviceInterfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data)) break;

                    string path = DevicePath(set, ref data);
                    if (path == null) continue;

                    // The same interface class is shared by other WinUSB devices: keep only the cooler's interface 0.
                    string lower = path.ToLowerInvariant();
                    string vidPid = string.Format("vid_{0:x4}&pid_{1:x4}", Protocol.VendorId, Protocol.ProductId);
                    if (lower.Contains(vidPid) && lower.Contains("mi_00") && !paths.Contains(path)) paths.Add(path);
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }

        static string DevicePath(IntPtr set, ref SpDeviceInterfaceData data)
        {
            uint required;
            SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
            if (required == 0) return null;

            IntPtr detail = Marshal.AllocHGlobal((int)required);
            try
            {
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
        struct SpDevinfoData
        {
            public int Size;
            public Guid ClassGuid;
            public int DevInst;
            public IntPtr Reserved;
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
        struct UsbInterfaceDescriptor
        {
            public byte Length;
            public byte DescriptorType;
            public byte InterfaceNumber;
            public byte AlternateSetting;
            public byte NumEndpoints;
            public byte InterfaceClass;
            public byte InterfaceSubClass;
            public byte InterfaceProtocol;
            public byte InterfaceIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WinUsbPipeInformation
        {
            public int PipeType;
            public byte PipeId;
            public ushort MaximumPacketSize;
            public byte Interval;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")]
        static extern IntPtr SetupDiGetClassDevsByEnumerator(IntPtr classGuid, string enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetClassDevsW")]
        static extern IntPtr SetupDiGetClassDevsByGuid(ref Guid classGuid, string enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SpDevinfoData data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceRegistryPropertyW")]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SpDevinfoData data, uint property,
            out uint type, byte[] buffer, uint size, out uint required);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern IntPtr SetupDiOpenDevRegKey(IntPtr set, ref SpDevinfoData data, uint scope, uint profile,
            uint keyType, uint access);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr deviceInfo, ref Guid interfaceClass,
            uint index, ref SpDeviceInterfaceData data);

        [DllImport("setupapi.dll", SetLastError = true, EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail,
            uint detailSize, out uint requiredSize, IntPtr deviceInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Initialize(SafeFileHandle device, out IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Free(IntPtr handle);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryInterfaceSettings(IntPtr handle, byte alternate, out UsbInterfaceDescriptor descriptor);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryPipe(IntPtr handle, byte alternate, byte index, out WinUsbPipeInformation info);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_SetPipePolicy(IntPtr handle, byte pipe, uint policy, uint size, ref uint value);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_WritePipe(IntPtr handle, byte pipe, byte[] buffer, uint length, out uint written,
            IntPtr overlapped);
    }
}
