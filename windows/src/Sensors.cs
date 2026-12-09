using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace StrixLcd
{
    // A sensor could not be read. The LCD shows "--" and the reason is logged once.
    sealed class SensorException : Exception
    {
        public SensorException(string message) : base(message) { }
    }

    // Reads the temperature of a configured source. Port of src/core/sensors.cppm.
    static class Sensors
    {
        public static double ReadCelsius(SensorSlot slot)
        {
            switch (slot.Source)
            {
                case SensorSource.Cpu: return AmdCpu.ReadCelsius();
                case SensorSource.Gpu: return Nvml.ReadCelsius(slot.Device);
                default: return Nvme.ReadCelsius(slot.Device);
            }
        }
    }

    // NVIDIA GPU temperature through NVML (nvml.dll, shipped with the driver), loaded only
    // when a GPU sensor is configured. Port of src/hardware/nvidia.cppm.
    static class Nvml
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int InitFn();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int HandleByIndexFn(uint index, out IntPtr device);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int TemperatureFn(IntPtr device, int sensorType, out uint celsius);

        const int Success = 0;
        const int GpuSensor = 0;

        static IntPtr library;
        static HandleByIndexFn handleByIndex;
        static TemperatureFn temperature;
        static readonly Dictionary<int, IntPtr> devices = new Dictionary<int, IntPtr>();

        public static string LibraryPath()
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates =
            {
                Path.Combine(system, "nvml.dll"),
                Path.Combine(programs, "NVIDIA Corporation", "NVSMI", "nvml.dll"),
            };

            foreach (string candidate in candidates)
                if (File.Exists(candidate)) return candidate;
            return null;
        }

        public static double ReadCelsius(int index)
        {
            int gpu = index < 0 ? 0 : index;
            Open();

            IntPtr device;
            if (!devices.TryGetValue(gpu, out device))
            {
                Check(handleByIndex((uint)gpu, out device), "nvmlDeviceGetHandleByIndex_v2");
                devices[gpu] = device;
            }

            uint celsius;
            int status = temperature(device, GpuSensor, out celsius);
            if (status != Success)
            {
                devices.Clear(); // the GPU may have been reset: look the handle up again next time
                Check(status, "nvmlDeviceGetTemperature");
            }
            return celsius;
        }

        static void Open()
        {
            if (library != IntPtr.Zero) return;

            string path = LibraryPath();
            if (path == null) throw new SensorException("nvml.dll not available (NVIDIA driver not installed?)");

            // Full path only: never let the DLL search order pick another nvml.dll.
            IntPtr module = Native.LoadLibrary(path);
            if (module == IntPtr.Zero) throw new SensorException("cannot load " + path + ": " + Native.LastError());

            InitFn init = Resolve<InitFn>(module, "nvmlInit_v2");
            HandleByIndexFn byIndex = Resolve<HandleByIndexFn>(module, "nvmlDeviceGetHandleByIndex_v2");
            TemperatureFn temp = Resolve<TemperatureFn>(module, "nvmlDeviceGetTemperature");
            Check(init(), "nvmlInit_v2");

            handleByIndex = byIndex;
            temperature = temp;
            library = module;
        }

        static T Resolve<T>(IntPtr module, string symbol) where T : class
        {
            IntPtr address = Native.GetProcAddress(module, symbol);
            if (address == IntPtr.Zero) throw new SensorException(symbol + " missing in nvml.dll");
            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        static void Check(int status, string call)
        {
            if (status != Success) throw new SensorException(call + " failed with NVML error " + status);
        }
    }

    // NVMe temperature through the documented storage property IOCTL
    // (IOCTL_STORAGE_QUERY_PROPERTY / StorageDeviceTemperatureProperty, Windows 10+).
    // The Windows counterpart of the hwmon "nvme" sensor.
    static class Nvme
    {
        const uint IoctlStorageQueryProperty = 0x002D1400;
        const int StorageAdapterProperty = 1;
        const int StorageDeviceTemperatureProperty = 52;
        const byte BusTypeNvme = 17;
        const int MaxDrives = 32;
        const int TemperatureHeaderSize = 24;
        const int TemperatureInfoSize = 16;

        static int cachedDrive = -1;

        public sealed class DriveInfo
        {
            public int Index;
            public byte BusType;
            public string Temperatures = "";
            public string Error = "";
        }

        public static double ReadCelsius(int drive)
        {
            int index = drive >= 0 ? drive : (cachedDrive >= 0 ? cachedDrive : FindFirstNvme());
            double celsius = Query(index);
            cachedDrive = index;
            return celsius;
        }

        // Every physical drive with its bus type and the temperature sensors it reports (--diagnose).
        public static List<DriveInfo> Inspect()
        {
            List<DriveInfo> drives = new List<DriveInfo>();
            for (int index = 0; index < MaxDrives; index++)
            {
                using (SafeFileHandle handle = OpenDrive(index))
                {
                    if (handle.IsInvalid)
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == Native.ErrorFileNotFound) continue;
                        DriveInfo denied = new DriveInfo();
                        denied.Index = index;
                        denied.Error = "cannot open: " + Native.Describe(error);
                        drives.Add(denied);
                        continue;
                    }

                    DriveInfo info = new DriveInfo();
                    info.Index = index;
                    try
                    {
                        info.BusType = BusType(handle);
                        List<string> shown = new List<string>();
                        foreach (KeyValuePair<int, short> sensor in ParseSensors(QueryProperty(handle, StorageDeviceTemperatureProperty)))
                            shown.Add("#" + sensor.Key + " " + sensor.Value + " C");
                        info.Temperatures = string.Join(", ", shown.ToArray());
                    }
                    catch (SensorException error)
                    {
                        info.Error = error.Message;
                    }
                    drives.Add(info);
                }
            }
            return drives;
        }

        static int FindFirstNvme()
        {
            for (int index = 0; index < MaxDrives; index++)
            {
                using (SafeFileHandle handle = OpenDrive(index))
                {
                    if (handle.IsInvalid) continue;
                    try
                    {
                        if (BusType(handle) == BusTypeNvme) return index;
                    }
                    catch (SensorException)
                    {
                    }
                }
            }
            throw new SensorException("no NVMe drive found");
        }

        static double Query(int index)
        {
            using (SafeFileHandle handle = OpenDrive(index))
            {
                if (handle.IsInvalid) throw new SensorException("cannot open PhysicalDrive" + index + ": " + Native.LastError());

                List<short> sensors = ParseTemperatures(QueryProperty(handle, StorageDeviceTemperatureProperty));
                if (sensors.Count == 0 || sensors[0] <= 0) throw new SensorException("PhysicalDrive" + index + " reports no temperature");
                return sensors[0];
            }
        }

        // Access 0 is enough for property queries, so no administrator rights are needed.
        static SafeFileHandle OpenDrive(int index)
        {
            return Native.CreateFile(@"\\.\PhysicalDrive" + index, 0, Native.FileShareRead | Native.FileShareWrite,
                IntPtr.Zero, Native.OpenExisting, 0, IntPtr.Zero);
        }

        static byte BusType(SafeFileHandle handle)
        {
            byte[] descriptor = QueryProperty(handle, StorageAdapterProperty);
            return descriptor.Length > 24 ? descriptor[24] : (byte)0; // STORAGE_ADAPTER_DESCRIPTOR.BusType
        }

        static byte[] QueryProperty(SafeFileHandle handle, int propertyId)
        {
            // STORAGE_PROPERTY_QUERY { PropertyId, QueryType = PropertyStandardQuery (0), AdditionalParameters[1] }
            byte[] query = new byte[12];
            BitConverter.GetBytes(propertyId).CopyTo(query, 0);

            byte[] output = new byte[512];
            uint returned;
            if (!Native.DeviceIoControl(handle, IoctlStorageQueryProperty, query, (uint)query.Length, output, (uint)output.Length, out returned, IntPtr.Zero))
                throw new SensorException("IOCTL_STORAGE_QUERY_PROPERTY(" + propertyId + ") failed: " + Native.LastError());

            byte[] result = new byte[returned];
            Buffer.BlockCopy(output, 0, result, 0, (int)returned);
            return result;
        }

        // STORAGE_TEMPERATURE_DATA_DESCRIPTOR: 24-byte header (InfoCount at offset 12), then
        // STORAGE_TEMPERATURE_INFO entries of 16 bytes (Index: USHORT, Temperature: SHORT, ...).
        public static List<short> ParseTemperatures(byte[] descriptor)
        {
            List<short> temperatures = new List<short>();
            foreach (KeyValuePair<int, short> sensor in ParseSensors(descriptor)) temperatures.Add(sensor.Value);
            return temperatures;
        }

        // (sensor index, degrees Celsius) pairs.
        public static List<KeyValuePair<int, short>> ParseSensors(byte[] descriptor)
        {
            List<KeyValuePair<int, short>> sensors = new List<KeyValuePair<int, short>>();
            if (descriptor.Length < TemperatureHeaderSize) throw new SensorException("temperature descriptor too short");

            int count = BitConverter.ToUInt16(descriptor, 12);
            for (int info = 0; info < count; info++)
            {
                int offset = TemperatureHeaderSize + info * TemperatureInfoSize;
                if (offset + TemperatureInfoSize > descriptor.Length) break;
                sensors.Add(new KeyValuePair<int, short>(BitConverter.ToUInt16(descriptor, offset), BitConverter.ToInt16(descriptor, offset + 2)));
            }
            return sensors;
        }
    }
}
