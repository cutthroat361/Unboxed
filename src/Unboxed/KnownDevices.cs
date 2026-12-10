using System;
using System.Collections.Generic;

namespace Unboxed
{
    /// <summary>
    /// Product names for devices that Windows names badly. Game controllers paired over Bluetooth often show only
    /// "Device Identification Service" or "HID-compliant game controller"; the USB vendor and product id tell what they are.
    /// </summary>
    internal static class KnownDevices
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Microsoft (Xbox)
            { "045E:028E", "Xbox 360 Controller" },
            { "045E:0719", "Xbox 360 Wireless Receiver" },
            { "045E:02D1", "Xbox One Controller" },
            { "045E:02DD", "Xbox One Controller" },
            { "045E:02E3", "Xbox Elite Wireless Controller" },
            { "045E:02EA", "Xbox Wireless Controller" },
            { "045E:02E0", "Xbox Wireless Controller" },
            { "045E:02FD", "Xbox Wireless Controller" },
            { "045E:0B12", "Xbox Wireless Controller" },
            { "045E:0B13", "Xbox Wireless Controller" },
            { "045E:0B00", "Xbox Elite Wireless Controller Series 2" },
            { "045E:0B05", "Xbox Elite Wireless Controller Series 2" },
            { "045E:02E6", "Xbox Wireless Adapter" },
            { "045E:02FE", "Xbox Wireless Adapter" },
            // Sony (PlayStation)
            { "054C:05C4", "DualShock 4 Wireless Controller" },
            { "054C:09CC", "DualShock 4 Wireless Controller" },
            { "054C:0BA0", "DualShock 4 USB Wireless Adapter" },
            { "054C:0CE6", "DualSense Wireless Controller" },
            { "054C:0DF2", "DualSense Edge Wireless Controller" },
            // Nintendo
            { "057E:2006", "Joy-Con (L)" },
            { "057E:2007", "Joy-Con (R)" },
            { "057E:2009", "Switch Pro Controller" },
            // Valve
            { "28DE:1102", "Steam Controller" },
            { "28DE:1142", "Steam Controller Dongle" }
        };

        /// <summary>The product name for VID:PID, or null when it is not in the list.</summary>
        public static string Name(string vid, string pid)
        {
            string name;
            return Names.TryGetValue(vid + ":" + pid, out name) ? name : null;
        }
    }
}
