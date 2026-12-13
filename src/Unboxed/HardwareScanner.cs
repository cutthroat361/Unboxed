using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace Unboxed
{
    /// <summary>Reads the hardware through WMI. Every query is wrapped so one failure never stops the scan.</summary>
    public static class HardwareScanner
    {
        // USB\VID_046D&PID_C539\...  or  HID\VID_046D&PID_C539&MI_01\...
        private static readonly Regex UsbIds = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        // Bluetooth: ...VID&02046d_PID&b023...  or  ...VID&0001046d_PID&b01a...
        private static readonly Regex BtIds = new Regex(@"VID&(?:0[0-9A-F]|000[0-9A-F])([0-9A-F]{4})_PID&([0-9A-F]{4})", RegexOptions.IgnoreCase);
        private static readonly Regex PciVendor = new Regex(@"VEN_([0-9A-F]{4})", RegexOptions.IgnoreCase);

        // Names Windows gives to almost everything - useless for showing the user what was found.
        private static readonly Regex GenericName = new Regex(
            @"HID-compliant|USB Input Device|USB Composite Device|HID Keyboard Device|^USB Root|Hub\b|^Generic|^Standard|" +
            @"^HID |Bluetooth Low Energy GATT|Bluetooth LE Generic|Consumer Control|System Controller|Vendor-defined|" +
            @"^USB Audio Device$|^USB Device$|^Unknown|^Device Identification Service$|^USB Audio$",
            RegexOptions.IgnoreCase);

        // Bluetooth adds the profile to the name: "HK Onyx Studio 7 Avrcp Transport", "... Hands-Free AG".
        private static readonly Regex BtProfileSuffix = new Regex(
            @"\s+(Avrcp Transport|Hands-Free( AG)?( Audio)?|Stereo|A2DP SNK|Audio Gateway)$", RegexOptions.IgnoreCase);

        private static readonly Regex VirtualMachine = new Regex(
            @"VMware|VirtualBox|innotek|QEMU|KVM|Xen|Parallels|Bochs|Hyper-V|Virtual Machine|Virtual Platform",
            RegexOptions.IgnoreCase);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, BestFitMapping = false)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        /// <summary>Wine's ntdll exports wine_get_version; real Windows does not. The registry key is a second check.</summary>
        private static bool DetectWine()
        {
            try
            {
                var ntdll = GetModuleHandle("ntdll.dll");
                if (ntdll != IntPtr.Zero && GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero) return true;
            }
            catch { }
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"Software\Wine")) { if (k != null) return true; }
            }
            catch { }
            return false;
        }

        // ConfigManagerErrorCode values we do not report: 22 = disabled on purpose, 45 = device not connected now.
        private static readonly HashSet<int> IgnoredErrorCodes = new HashSet<int> { 0, 22, 45 };

        public static SystemProfile Scan()
        {
            var p = new SystemProfile();
            p.IsWine = DetectWine();

            foreach (var mo in Query("SELECT Manufacturer, Model, SystemFamily, PCSystemType FROM Win32_ComputerSystem"))
            {
                p.Manufacturer = S(mo, "Manufacturer");
                var family = S(mo, "SystemFamily");
                p.Model = S(mo, "Model");
                if (family.Length > 0 && p.Model.IndexOf(family, StringComparison.OrdinalIgnoreCase) < 0)
                    p.Model = (family + " " + p.Model).Trim();
                if (S(mo, "PCSystemType") == "2") p.IsLaptop = true; // 2 = Mobile
            }

            // Chassis types: 8,9,10,11,12,14,18,21,30,31,32 are portable / laptop / tablet / convertible.
            var portable = new HashSet<int> { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
            foreach (var mo in Query("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            {
                try
                {
                    var types = mo["ChassisTypes"] as ushort[];
                    if (types != null && types.Any(t => portable.Contains(t))) p.IsLaptop = true;
                }
                catch { }
            }

            p.IsVirtualMachine = !p.IsWine && VirtualMachine.IsMatch(p.Manufacturer + " " + p.Model);

            foreach (var mo in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
            {
                p.BoardManufacturer = S(mo, "Manufacturer");
                p.BoardProduct = S(mo, "Product");
            }

            foreach (var mo in Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
            {
                p.CpuName = S(mo, "Name");
                p.CpuVendor = S(mo, "Manufacturer");
                p.CpuCores += I(mo, "NumberOfCores");
                p.CpuThreads += I(mo, "NumberOfLogicalProcessors");
            }

            foreach (var mo in Query("SELECT Caption, BuildNumber FROM Win32_OperatingSystem"))
            {
                p.OsCaption = S(mo, "Caption");
                p.OsBuild = S(mo, "BuildNumber");
            }

            foreach (var mo in Query("SELECT Name, PNPDeviceID, DriverVersion FROM Win32_VideoController"))
            {
                var pnp = S(mo, "PNPDeviceID");
                var m = PciVendor.Match(pnp);
                if (!m.Success) continue; // skips remote-desktop / virtual display adapters
                p.Gpus.Add(new GpuInfo
                {
                    Name = S(mo, "Name"),
                    PciVendor = m.Groups[1].Value.ToUpperInvariant(),
                    DriverVersion = S(mo, "DriverVersion")
                });
            }

            foreach (var mo in Query("SELECT Manufacturer, PartNumber, Capacity, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory"))
            {
                long capacity;
                long.TryParse(S(mo, "Capacity"), out capacity);
                var speed = I(mo, "ConfiguredClockSpeed");
                if (speed <= 0) speed = I(mo, "Speed");
                p.Memory.Add(new MemoryModule
                {
                    Manufacturer = S(mo, "Manufacturer"),
                    PartNumber = S(mo, "PartNumber"),
                    Capacity = capacity,
                    Speed = speed
                });
            }

            ScanDevices(p);
            return p;
        }

        private static void ScanDevices(SystemProfile p)
        {
            var byKey = new Dictionary<string, PeripheralDevice>(StringComparer.OrdinalIgnoreCase);

            var all = Query("SELECT DeviceID, Name, PNPDeviceID, PNPClass, ConfigManagerErrorCode FROM Win32_PnPEntity");
            foreach (var mo in all)
            {
                var id = S(mo, "PNPDeviceID");
                var name = S(mo, "Name");
                var cls = S(mo, "PNPClass");

                int err = 0;
                int.TryParse(S(mo, "ConfigManagerErrorCode"), out err);
                if (!IgnoredErrorCodes.Contains(err))
                {
                    (IsVirtual(id) ? p.VirtualProblems : p.Problems).Add(new ProblemDevice
                    {
                        Name = name.Length > 0 ? name : "(no name)",
                        InstanceId = id,
                        Class = cls,
                        ErrorCode = err
                    });
                }

                string vid = null, pid = null, connection = null;
                var m = UsbIds.Match(id);
                if (m.Success && (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) || id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)))
                {
                    vid = m.Groups[1].Value; pid = m.Groups[2].Value; connection = "USB";
                }
                else
                {
                    var b = BtIds.Match(id);
                    if (b.Success) { vid = b.Groups[1].Value; pid = b.Groups[2].Value; connection = "Bluetooth"; }
                }
                if (vid == null) continue;

                vid = vid.ToUpperInvariant();
                pid = pid.ToUpperInvariant();
                if (vid == "0000" || vid == "FFFF") continue;

                PeripheralDevice dev;
                if (!byKey.TryGetValue(vid + ":" + pid, out dev))
                {
                    dev = new PeripheralDevice { Vid = vid, Pid = pid, Connection = connection, Name = "" };
                    byKey[dev.Key] = dev;
                }
                if (cls.Length > 0) dev.Classes.Add(cls);
                if (err != 45 && err != 24) dev.Present = true; // 45/24 = remembered but not connected now

                // The parent USB device (no &MI_ interface part) carries the real product name
                // in the "bus reported device description" property.
                bool isUsbParent = id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                                   id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) < 0;
                if (isUsbParent)
                {
                    var busName = BusReportedName(mo);
                    if (!string.IsNullOrEmpty(busName) && !GenericName.IsMatch(busName))
                    {
                        dev.Name = busName;
                        continue;
                    }
                }

                if (dev.Name.Length == 0 && name.Length > 0 && !GenericName.IsMatch(name))
                    dev.Name = BtProfileSuffix.Replace(name, "");
            }

            foreach (var dev in byKey.Values)
            {
                var known = KnownDevices.Name(dev.Vid, dev.Pid);
                if (known != null) dev.Name = known;
                if (dev.Name.Length == 0) dev.Name = "Device " + dev.Key;
                p.Peripherals.Add(dev);
            }
            p.Peripherals.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.Ordinal));
        }

        /// <summary>Devices created by software rather than plugged in: software device enumerator and root-enumerated.</summary>
        private static bool IsVirtual(string instanceId)
        {
            return instanceId.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase) ||
                   instanceId.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase);
        }

        private static string BusReportedName(ManagementObject mo)
        {
            try
            {
                var inParams = mo.GetMethodParameters("GetDeviceProperties");
                inParams["devicePropertyKeys"] = new[] { "DEVPKEY_Device_BusReportedDeviceDesc" };
                var outParams = mo.InvokeMethod("GetDeviceProperties", inParams, null);
                if (outParams == null) return null;
                var props = outParams["deviceProperties"] as ManagementBaseObject[];
                if (props == null) return null;
                foreach (var prop in props)
                {
                    var data = prop["Data"];
                    if (data != null)
                    {
                        var s = data.ToString().Trim();
                        if (s.Length > 0) return s;
                    }
                }
            }
            catch
            {
                // Older builds or locked-down WMI - fall back to the plain device name.
            }
            return null;
        }

        private static List<ManagementObject> Query(string wql)
        {
            var list = new List<ManagementObject>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(wql))
                {
                    foreach (ManagementObject mo in searcher.Get()) list.Add(mo);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("WMI query failed (" + wql + "): " + ex.Message);
            }
            return list;
        }

        private static int I(ManagementBaseObject mo, string prop)
        {
            int v;
            return int.TryParse(S(mo, prop), out v) ? v : 0;
        }

        private static string S(ManagementBaseObject mo, string prop)
        {
            try
            {
                var v = mo[prop];
                return v == null ? "" : v.ToString().Trim();
            }
            catch
            {
                return "";
            }
        }

        public static string ErrorCodeText(int code)
        {
            switch (code)
            {
                case 1: return "not configured";
                case 3: return "driver may be corrupted";
                case 10: return "cannot start";
                case 18: return "needs driver reinstall";
                case 24: return "not present / not working";
                case 28: return "no driver installed";
                case 31: return "not working properly";
                case 37: return "driver failed to initialize";
                case 39: return "driver missing or corrupted";
                case 43: return "stopped - reported a problem";
                case 52: return "driver signature problem";
                default: return "problem code " + code;
            }
        }
    }
}
