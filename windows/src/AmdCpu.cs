using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace StrixLcd
{
    // A PawnIO module loaded into the PawnIO kernel driver, driven with raw IOCTLs on
    // \\?\GLOBALROOT\Device\PawnIO (the same way LibreHardwareMonitor does, so PawnIOLib.dll is not needed).
    // Needs the PawnIO driver installed (https://pawnio.eu) and the signed module blob.
    sealed class PawnIoModule : IDisposable
    {
        const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";
        const uint DeviceType = 41394u << 16;
        const uint IoctlLoadBinary = DeviceType | (0x821u << 2);
        const uint IoctlExecute = DeviceType | (0x841u << 2);
        const int NameSize = 32;
        const string ServiceName = "PawnIO";

        readonly SafeFileHandle device;

        PawnIoModule(SafeFileHandle device)
        {
            this.device = device;
        }

        public static PawnIoModule Load(byte[] blob)
        {
            SafeFileHandle device = OpenDevice();
            int error = device.IsInvalid ? Marshal.GetLastWin32Error() : 0;

            // The device only exists while the driver runs: start the service once, then retry.
            if (device.IsInvalid && error == Native.ErrorFileNotFound && TryStartService())
            {
                device = OpenDevice();
                error = device.IsInvalid ? Marshal.GetLastWin32Error() : 0;
            }

            if (device.IsInvalid)
            {
                string hint = error == Native.ErrorFileNotFound ? " - is the PawnIO driver installed and running?"
                    : error == Native.ErrorAccessDenied ? " - administrator rights are required" : "";
                throw new SensorException("cannot open the PawnIO driver: " + Native.Describe(error) + hint);
            }

            uint returned;
            if (!Native.DeviceIoControl(device, IoctlLoadBinary, blob, (uint)blob.Length, null, 0, out returned, IntPtr.Zero))
            {
                string reason = Native.LastError();
                device.Dispose();
                throw new SensorException("PawnIO refused the module: " + reason);
            }

            return new PawnIoModule(device);
        }

        static SafeFileHandle OpenDevice()
        {
            return Native.CreateFile(DevicePath, Native.GenericRead | Native.GenericWrite,
                Native.FileShareRead | Native.FileShareWrite, IntPtr.Zero, Native.OpenExisting, 0, IntPtr.Zero);
        }

        static bool TryStartService()
        {
            try
            {
                using (ServiceController service = new ServiceController(ServiceName))
                {
                    if (service.Status != ServiceControllerStatus.Running)
                    {
                        service.Start();
                        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
                        Log.Info("sensor", "started the PawnIO driver service");
                    }
                    return true;
                }
            }
            catch (Exception error)
            {
                Log.Warn("sensor", "cannot start the PawnIO service: " + error.Message);
                return false;
            }
        }

        // Service state and start type, for --diagnose.
        public static string DriverStatus()
        {
            try
            {
                string[] startTypes = { "boot", "system", "automatic", "manual", "disabled" };
                string start = "?";
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + ServiceName))
                {
                    if (key == null) return "service '" + ServiceName + "' not found (PawnIO not installed?)";
                    object value = key.GetValue("Start");
                    if (value is int && (int)value >= 0 && (int)value < startTypes.Length) start = startTypes[(int)value];
                }
                using (ServiceController service = new ServiceController(ServiceName))
                    return "service '" + ServiceName + "' " + service.Status + ", start type " + start;
            }
            catch (Exception error)
            {
                return "cannot query the PawnIO service: " + error.Message;
            }
        }

        // Input: 32-byte NUL-padded function name, then the 64-bit arguments. Output: 64-bit values.
        public ulong[] Execute(string function, ulong[] arguments, int outputCount)
        {
            if (function.Length >= NameSize) throw new ArgumentException("PawnIO function name too long");

            byte[] input = new byte[NameSize + arguments.Length * 8];
            Encoding.ASCII.GetBytes(function).CopyTo(input, 0);
            for (int index = 0; index < arguments.Length; index++)
                BitConverter.GetBytes(arguments[index]).CopyTo(input, NameSize + index * 8);

            byte[] output = new byte[outputCount * 8];
            uint returned;
            if (!Native.DeviceIoControl(device, IoctlExecute, input, (uint)input.Length, output, (uint)output.Length, out returned, IntPtr.Zero))
                throw new SensorException("PawnIO " + function + " failed: " + Native.LastError());

            ulong[] values = new ulong[returned / 8];
            for (int index = 0; index < values.Length; index++) values[index] = BitConverter.ToUInt64(output, index * 8);
            return values;
        }

        public void Dispose()
        {
            device.Dispose();
        }
    }

    // CPU temperature of AMD Ryzen (Zen 1 to Zen 5), the Windows counterpart of the k10temp hwmon sensor.
    // Reads Tctl from the SMN register THM_TCON_CUR_TMP through PawnIO's AMDFamily17 module, with the
    // same decoding as LibreHardwareMonitor and the Linux k10temp driver.
    static class AmdCpu
    {
        public const string ModuleFile = "AMDFamily17.bin";

        const ulong ThmTconCurTmp = 0x00059800;
        const uint RangeSelMask = 0x80000;
        const uint TjSelMask = 0x30000;
        const int PciMutexTimeoutMs = 1000;

        static PawnIoModule module;
        static double offset = double.NaN;

        public static double ReadCelsius()
        {
            if (module == null)
            {
                module = PawnIoModule.Load(ReadModule());
                Log.Info("sensor", "PawnIO " + ModuleFile + " loaded");
            }

            try
            {
                return DecodeTctl(ReadSmn(ThmTconCurTmp)) + CpuOffset();
            }
            catch (SensorException)
            {
                // Resume from sleep can invalidate the driver handle: reload the module next time.
                module.Dispose();
                module = null;
                throw;
            }
        }

        // Tctl in degrees Celsius from the raw THM_TCON_CUR_TMP value.
        public static double DecodeTctl(uint raw)
        {
            bool shifted = (raw & RangeSelMask) != 0 || (raw & TjSelMask) == TjSelMask;
            double celsius = (raw >> 21) * 0.125;
            return shifted ? celsius - 49.0 : celsius;
        }

        // Tctl runs hotter than the die on a few early SKUs (same table as LibreHardwareMonitor and k10temp).
        public static double OffsetFor(string processorName)
        {
            if (string.IsNullOrEmpty(processorName)) return 0;
            if (processorName.Contains("1600X") || processorName.Contains("1700X") || processorName.Contains("1800X")) return -20;
            if (processorName.Contains("Threadripper 19") || processorName.Contains("Threadripper 29")) return -27;
            if (processorName.Contains("2700X")) return -10;
            return 0;
        }

        public static string ProcessorName()
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                return key == null ? "" : ((key.GetValue("ProcessorNameString") as string) ?? "").Trim();
        }

        // Where the module blob may live. Only admin-writable folders: the blob goes to a kernel driver.
        public static string[] ModuleSearchPaths()
        {
            string exe = AppDomain.CurrentDomain.BaseDirectory;
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return new[]
            {
                Path.Combine(exe, ModuleFile),
                Path.Combine(programs, "PawnIO", "modules", ModuleFile),
                Path.Combine(programs, "PawnIO", ModuleFile),
            };
        }

        public static string FindModule()
        {
            foreach (string path in ModuleSearchPaths())
                if (File.Exists(path)) return path;
            return null;
        }

        static byte[] ReadModule()
        {
            string path = FindModule();
            if (path == null)
                throw new SensorException(ModuleFile + " not found. Put it next to strix-lcd.exe (looked in: " + string.Join("; ", ModuleSearchPaths()) + ")");
            return File.ReadAllBytes(path);
        }

        static double CpuOffset()
        {
            if (double.IsNaN(offset)) offset = OffsetFor(ProcessorName());
            return offset;
        }

        static uint ReadSmn(ulong address)
        {
            // The module reads SMN through the PCI index/data pair, which other tools share:
            // take the global "Access_PCI" mutex around it, like HWiNFO and LibreHardwareMonitor.
            Mutex pci = null;
            bool owned = false;
            try
            {
                try
                {
                    pci = new Mutex(false, @"Global\Access_PCI");
                    owned = pci.WaitOne(PciMutexTimeoutMs);
                }
                catch (AbandonedMutexException)
                {
                    owned = true;
                }
                catch (UnauthorizedAccessException)
                {
                    pci = null; // cannot share the mutex: read without it
                }

                if (pci != null && !owned) throw new SensorException("timed out waiting for the PCI bus mutex");

                ulong[] values = module.Execute("ioctl_read_smn", new[] { address }, 1);
                if (values.Length < 1) throw new SensorException("ioctl_read_smn returned no value");
                return (uint)values[0];
            }
            finally
            {
                if (pci != null)
                {
                    if (owned) pci.ReleaseMutex();
                    pci.Dispose();
                }
            }
        }
    }
}
