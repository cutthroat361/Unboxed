using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Unboxed
{
    /// <summary>Turns raw WMI names into the friendly names, device cards and tiles the window shows.</summary>
    public static class Describe
    {
        private const RegexOptions I = RegexOptions.IgnoreCase;

        // ---------------- names ----------------

        private static readonly string[][] Makers =
        {
            new[] { "ASUSTeK|^ASUS", "ASUS" }, new[] { "Micro-Star|^MSI", "MSI" }, new[] { "Gigabyte", "Gigabyte" },
            new[] { "ASRock", "ASRock" }, new[] { "Alienware", "Alienware" }, new[] { "^Dell", "Dell" },
            new[] { "^LENOVO", "Lenovo" }, new[] { "^HP$|^HP |Hewlett", "HP" }, new[] { "^Acer", "Acer" },
            new[] { "Microsoft", "Microsoft" }, new[] { "Samsung", "Samsung" }, new[] { "Razer", "Razer" },
            new[] { "Apple", "Apple" }, new[] { "GenuineIntel|^Intel", "Intel" }, new[] { "AuthenticAMD|Advanced Micro|^AMD", "AMD" },
            new[] { "Kingston", "Kingston" }, new[] { "Corsair", "Corsair" }, new[] { "G[. ]?Skill", "G.Skill" },
            new[] { "Crucial|Micron", "Crucial" }, new[] { "hynix", "SK hynix" }, new[] { "NVIDIA", "NVIDIA" },
            new[] { "Huawei", "Huawei" }, new[] { "Xiaomi", "Xiaomi" }, new[] { "Framework", "Framework" },
            new[] { "Toshiba|Dynabook", "Dynabook" }, new[] { "Fujitsu", "Fujitsu" }, new[] { "Medion", "Medion" },
            new[] { "Biostar", "Biostar" }, new[] { "EVGA", "EVGA" }
        };

        /// <summary>"Gigabyte Technology Co., Ltd." -> "Gigabyte", "ASUSTeK COMPUTER INC." -> "ASUS".</summary>
        public static string Brand(string manufacturer)
        {
            var m = (manufacturer ?? "").Trim();
            if (m.Length == 0) return "";
            foreach (var pair in Makers)
                if (Regex.IsMatch(m, pair[0], I)) return pair[1];
            var cleaned = Regex.Replace(m,
                @"[,.]?\s*\b(Co\.?,?\s*Ltd\.?|Inc\.?|Corporation|Corp\.?|Technology|Technologies|International|Computer|Limited|GmbH|LLC)\b\.?", "", I)
                .Trim(' ', ',', '.');
            return cleaned.Length == 0 ? m : cleaned;
        }

        private static readonly Regex JunkName = new Regex(
            @"^(System Product Name|System manufacturer|System Version|To Be Filled By O\.?E\.?M\.?.*|Default string|Not Applicable|" +
            @"None|O\.?E\.?M\.?|Type1ProductConfigId|All Series|Unknown|Undefined|Base Board Product Name)$", I);

        public static bool IsJunk(string s)
        {
            return string.IsNullOrWhiteSpace(s) || JunkName.IsMatch(s.Trim());
        }

        /// <summary>"MAG B650 TOMAHAWK WIFI (MS-7D75)" -> "MAG B650 TOMAHAWK WIFI".</summary>
        public static string BoardName(SystemProfile sys)
        {
            return Regex.Replace(sys.BoardProduct ?? "", @"\s*\([A-Z]{1,4}-[0-9A-Z]{3,6}\)\s*$", "", I).Trim();
        }

        /// <summary>What to call this PC: the maker's model, or the motherboard for self-built PCs.</summary>
        public static string PcName(SystemProfile sys)
        {
            // self-built PCs: Windows reports "B650 MB B650 AORUS ELITE AX ICE" - the board name says it better
            if (!sys.IsLaptop && !IsJunk(sys.BoardProduct) &&
                (sys.Model ?? "").IndexOf(sys.BoardProduct, StringComparison.OrdinalIgnoreCase) >= 0)
                return (Brand(sys.BoardManufacturer) + " " + BoardName(sys)).Trim();
            if (!IsJunk(sys.Model) && !IsJunk(sys.Manufacturer) && !Regex.IsMatch(sys.Model, @"^\s*$"))
            {
                var brand = Brand(sys.Manufacturer);
                return sys.Model.StartsWith(brand, StringComparison.OrdinalIgnoreCase) ? sys.Model : brand + " " + sys.Model;
            }
            if (!IsJunk(sys.BoardProduct))
                return (Brand(sys.BoardManufacturer) + " " + BoardName(sys)).Trim();
            return "This PC";
        }

        public static string CleanCpu(string name)
        {
            var n = name ?? "";
            n = Regex.Replace(n, @"\((R|TM)\)|®|™", "", I);
            n = Regex.Replace(n, @"@\s*[\d.]+\s*GHz", "", I);
            n = Regex.Replace(n, @"\bwith Radeon.*$", "", I);
            n = Regex.Replace(n, @"\b\d+-Core\b", "", I);
            n = Regex.Replace(n, @"\b(CPU|Processor)\b", "", I);
            return Regex.Replace(n, @"\s{2,}", " ").Trim();
        }

        public static string CleanGpu(string name)
        {
            var n = Regex.Replace(name ?? "", @"\((R|TM)\)|®|™", "", I);
            n = Regex.Replace(n, @"^(NVIDIA|AMD|Intel|ATI)\s+", "", I);
            return Regex.Replace(n, @"\s{2,}", " ").Trim();
        }

        public static string GpuBrand(string pciVendor)
        {
            switch ((pciVendor ?? "").ToUpperInvariant())
            {
                case "10DE": return "NVIDIA";
                case "1002": return "AMD";
                case "8086": return "Intel";
                case "1414": return "Microsoft";
                case "15AD": return "VMware";
                default: return "Graphics";
            }
        }

        /// <summary>Discrete graphics first.</summary>
        private static int GpuRank(GpuInfo g)
        {
            var v = (g.PciVendor ?? "").ToUpperInvariant();
            if (v == "10DE") return 0;
            if (v == "1002" && Regex.IsMatch(g.Name ?? "", @"\bRX\b|\bPro\b|XT\b|Vega 56|Vega 64", I)) return 1;
            if (v == "8086" && Regex.IsMatch(g.Name ?? "", @"\bArc\b A", I)) return 1;
            return 2;
        }

        public static List<GpuInfo> GpusInOrder(SystemProfile sys)
        {
            return sys.Gpus.Select((g, i) => new { g, i }).OrderBy(x => GpuRank(x.g)).ThenBy(x => x.i).Select(x => x.g).ToList();
        }

        public static string MemoryBrand(MemoryModule m)
        {
            var part = (m.PartNumber ?? "").Trim().ToUpperInvariant();
            if (part.StartsWith("KF") || part.StartsWith("KHX") || part.StartsWith("HX")) return "Kingston FURY";
            if (part.StartsWith("KVR") || part.StartsWith("KCP") || part.StartsWith("KSM") || part.StartsWith("ACR")) return "Kingston";
            if (part.StartsWith("CM")) return "Corsair";
            if (part.StartsWith("F3-") || part.StartsWith("F4-") || part.StartsWith("F5-")) return "G.Skill";
            if (part.StartsWith("CT") || part.StartsWith("BL")) return "Crucial";
            if (part.StartsWith("M471") || part.StartsWith("M378") || part.StartsWith("M321") || part.StartsWith("M425")) return "Samsung";
            if (part.StartsWith("HMA") || part.StartsWith("HMT") || part.StartsWith("HMC") || part.StartsWith("HMCG")) return "SK hynix";
            if (part.StartsWith("MTA") || part.StartsWith("MT5") || part.StartsWith("MT4")) return "Micron";
            if (part.StartsWith("AX4") || part.StartsWith("AX5") || part.StartsWith("AD4") || part.StartsWith("AD5")) return "ADATA";
            if (part.StartsWith("IR-")) return "GOODRAM IRDM";
            if (Regex.IsMatch(part, @"^GR\d")) return "GOODRAM";
            var b = Brand(m.Manufacturer);
            if (b.Length == 0 || Regex.IsMatch(b, @"^[0-9A-F]{4,}$|^Unknown|^Undefined|^Manufacturer", I)) return "";
            return b;
        }

        /// <summary>"Microsoft Visual C++ Redistributable (x64)" -> "Visual C++", "NVIDIA App (GeForce drivers)" -> "NVIDIA App".</summary>
        public static string ShortAppName(string name)
        {
            var n = name ?? "";
            if (n.IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) >= 0) return "Visual C++";
            n = Regex.Replace(n, @"\s*\([^)]*\)\s*$", "");
            n = Regex.Replace(n, @"\s+\+\s.*$", "");
            return n.Trim();
        }

        /// <summary>Short text for a pill: "Updated - restart needed" -> "Restart needed".</summary>
        public static string ShortStatus(string status)
        {
            var s = status ?? "";
            if (s.IndexOf("restart", StringComparison.OrdinalIgnoreCase) >= 0) return "Restart needed";
            if (s.StartsWith("Opened", StringComparison.OrdinalIgnoreCase)) return "Page opened";
            var cut = s.IndexOf(" - ", StringComparison.Ordinal);
            if (cut > 0) s = s.Substring(0, cut);
            cut = s.IndexOf(" (", StringComparison.Ordinal);
            if (cut > 0) s = s.Substring(0, cut);
            return s.Length > 22 ? s.Substring(0, 21) + "…" : s;
        }

        public static string Plural(int n, string one, string many)
        {
            return n + " " + (n == 1 ? one : many);
        }

        // ---------------- USB / Bluetooth devices ----------------

        private static readonly Dictionary<string, string> VendorIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "046D", "Logitech" }, { "1532", "Razer" }, { "1B1C", "Corsair" }, { "1038", "SteelSeries" }, { "1E71", "NZXT" },
            { "0951", "HyperX" }, { "03F0", "HP" }, { "1E7D", "ROCCAT" }, { "10F5", "Turtle Beach" }, { "0FD9", "Elgato" },
            { "B58E", "Blue" }, { "045E", "Microsoft" }, { "054C", "Sony" }, { "057E", "Nintendo" }, { "28DE", "Valve" }, { "05AC", "Apple" },
            { "0B05", "ASUS" }, { "1462", "MSI" }, { "3434", "Keychron" }, { "31E3", "Wooting" }, { "2DC8", "8BitDo" },
            { "0B0E", "Jabra" }, { "047F", "Poly" }, { "1395", "EPOS" }, { "041E", "Creative" }, { "046A", "Cherry" },
            { "1050", "Yubico" }, { "0C76", "JieLi" }, { "24AE", "Rapoo" }, { "17EF", "Lenovo" }, { "413C", "Dell" },
            { "04E8", "Samsung" }, { "2516", "Cooler Master" }, { "0738", "Mad Catz" }, { "0E6F", "PDP" }, { "11C0", "Betop" },
            { "1A86", "QinHeng" }, { "0D8C", "C-Media" }, { "2109", "VIA" }, { "05E3", "Genesys" }, { "8087", "Intel" },
            { "8086", "Intel" }, { "0BDA", "Realtek" }, { "0CF3", "Qualcomm" }, { "0489", "Foxconn" }, { "13D3", "AzureWave" },
            { "0A12", "Bluetooth" }, { "1209", "Generic" }, { "3633", "Glorious" }, { "373B", "Pulsar" }, { "361D", "Finalmouse" },
            { "0416", "Winbond" }, { "1D50", "OpenMoko" }, { "05A4", "Ortek" }, { "1EA7", "SHARKOON" }, { "258A", "Sino Wealth" }
        };

        // Vendors whose IDs are chips inside many brands' products: the product name is a better brand.
        private static readonly HashSet<string> ChipVendors = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Bluetooth", "Generic", "QinHeng", "C-Media", "VIA", "Genesys", "JieLi", "Winbond", "Sino Wealth", "OpenMoko", "Realtek"
        };

        private static readonly string[] NameBrands =
        {
            "Logitech", "Razer", "Corsair", "SteelSeries", "NZXT", "HyperX", "ROCCAT", "Elgato", "Sony", "JBL", "Bose", "Apple",
            "Samsung", "Jabra", "Sennheiser", "Varmilo", "Keychron", "Ducky", "Wooting", "Akko", "Xbox", "Microsoft", "Glorious",
            "Anker", "Soundcore", "Marshall", "Beats", "Galaxy", "AirPods", "Huawei", "Xiaomi", "Edifier", "Audio-Technica",
            "Shure", "Rode", "RODE", "Fifine", "Elgato", "Cooler Master", "ASUS", "ROG", "MSI", "Lenovo", "Dell", "HP", "Turtle Beach",
            "EPOS", "Creative", "Plantronics", "Poly", "8BitDo", "PowerA", "Thrustmaster", "Fanatec", "Moza", "Lamzu", "Pulsar",
            "Zowie", "BenQ", "Endgame", "Ajazz", "Redragon", "HK", "Harman"
        };

        public static string DeviceBrand(PeripheralDevice dev)
        {
            string byVid;
            VendorIds.TryGetValue(dev.Vid ?? "", out byVid);
            var name = dev.Name ?? "";
            if (byVid == "Apple" && !Regex.IsMatch(name, @"Apple|Magic|AirPods|Beats|iPhone|iPad", I))
                byVid = null; // e.g. Varmilo keyboards in Mac mode report 05AC
            if (byVid != null && !ChipVendors.Contains(byVid)) return byVid;
            foreach (var b in NameBrands)
                if (Regex.IsMatch(name, @"^" + Regex.Escape(b) + @"\b", I))
                    return b == "HK" || b == "Harman" ? "Harman Kardon" : b == "ROG" ? "ASUS" : b == "Galaxy" ? "Samsung" : b == "AirPods" ? "Apple" : b;
            return "";
        }

        private static readonly Regex NotAUserDevice = new Regex(
            @"Bluetooth (Radio|Adapter|Module|Device \(RFCOMM|Device \(Personal)|Wireless Bluetooth|Fingerprint|Card ?Reader|Smart ?Card|Billboard|" +
            @"\bHub\b|LED Controller|AURA|RGB Fusion|Mystic Light|Polychrome|Integrated|Internal|IR Camera|Windows Hello|Realtek|" +
            @"Intel\(R\)|\bIntel\b|Goodix|Synaptics|ELAN|Validity|Wireless Network|Wi-?Fi|Ethernet|Modem|Touch ?pad|Touchscreen|" +
            @"Mass Storage|Flash|Disk|SSD|Storage|Hub|Dock|Ugreen|Generic|Composite|Root|Unknown|Serial|UART|COM\d|Arduino|Debug",
            I);

        private static readonly HashSet<string> UserClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Mouse", "Keyboard", "AudioEndpoint", "MEDIA", "Camera", "Image", "XnaComposite", "XboxComposite"
        };

        /// <summary>A mouse, keyboard, headset, speaker, camera or controller someone plugged in or paired.</summary>
        public static bool IsUserDevice(PeripheralDevice dev)
        {
            if (!dev.Present) return false;
            if ((dev.Name ?? "").StartsWith("Device ", StringComparison.Ordinal)) return false;
            if (NotAUserDevice.IsMatch(dev.Name ?? "")) return false;
            if (dev.Classes.Any(c => UserClasses.Contains(c))) return true;
            return dev.Connection == "Bluetooth";
        }

        /// <summary>Kind of device and its icon name, from the product name first and Windows' device classes second.</summary>
        public static string[] DeviceType(PeripheralDevice dev, string brand)
        {
            var n = dev.Name ?? "";
            var c = dev.Classes;
            if ((brand == "NZXT" && Regex.IsMatch(n, @"Kraken|Cooler|Fan|RGB|Controller|Smart Device|HUE|Grid", I)) ||
                (brand == "Corsair" && Regex.IsMatch(n, @"Commander|Hydro|iCUE LINK|Lighting Node|Cooler|\bH1\d\d|Fan|Capellix", I)) ||
                Regex.IsMatch(n, @"\bAIO\b|Liquid Cooler|Fan Controller", I))
                return new[] { "Cooling", "Cooling" };
            if (Regex.IsMatch(n, @"Stream ?Deck", I)) return new[] { "Stream Deck", "StreamDeck" };
            if (Regex.IsMatch(n, @"Keyboard|\bTKL\b|Keychron|BlackWidow|Huntsman|Ornata|Cynosa|DeathStalker|\bApex\b|\bK(55|57|60|63|65|68|70|95|100)\b|Alloy|Vulcan|\bPyro\b|\bMX Keys|Varmilo|Ducky|Wooting|Akko|\bG ?(213|413|512|513|613|715|815|915|910)\b", I))
                return new[] { "Keyboard", "Keyboard" };
            if (Regex.IsMatch(n, @"Mouse|Viper|DeathAdder|Basilisk|Naga|Cobra|Orochi|Superlight|\bRival\b|Sensei|Aerox|Harpoon|Dark Core|IronClaw|Scimitar|M65|Glaive|Katar|Nightsword|Pulsefire|\bKone\b|\bBurst\b|\bMX Master|\bMX Anywhere|\bLift\b|Pebble|\bG ?(30[0-9]|40[0-9]|50[0-9]|60[0-9]|70[0-9]|90[0-9])\b", I))
                return new[] { "Mouse", "Mouse" };
            if (Regex.IsMatch(n, @"Receiver|Dongle|Unifying|\bBolt\b|Wireless Adapter", I)) return new[] { "Receiver", "Receiver" };
            if (Regex.IsMatch(n, @"Head(set|phone)|Arctis|\bPRO X\b|ASTRO|BlackShark|Barracuda|Kraken|Nari|\bCloud\b|\bHS\d|\bVoid\b|Virtuoso|Hammerhead|AirPods|Buds|\bWH-|\bWF-|Earbuds|Stealth \d|Aerox 9", I))
                return new[] { "Headset", "Headset" };
            if (Regex.IsMatch(n, @"Speaker|Soundbar|Onyx|\bJBL\b|Bose|Sonos|Soundcore|\bBoom\b|\bFlip \d|\bCharge \d", I)) return new[] { "Speaker", "Speaker" };
            if (Regex.IsMatch(n, @"\bMic\b|Microphone|Yeti|QuadCast|Wave:\d|Seiren|Snowball|PodMic|\bSM7", I)) return new[] { "Microphone", "Microphone" };
            if (Regex.IsMatch(n, @"\bCam\b|Webcam|\bBRIO\b|\bC9\d\d|Kiyo|Facecam|StreamCam", I) || c.Contains("Camera") || c.Contains("Image"))
                return new[] { "Webcam", "Webcam" };
            if (Regex.IsMatch(n, @"Wheel|\bG29\b|\bG920\b|\bG923\b", I)) return new[] { "Racing wheel", "Gamepad" };
            if (Regex.IsMatch(n, @"Controller|Gamepad|Xbox|DualSense|DualShock|Joy-?Con", I) || c.Contains("XnaComposite") || c.Contains("XboxComposite"))
                return new[] { "Controller", "Gamepad" };
            if (c.Contains("Mouse") && !c.Contains("Keyboard")) return new[] { "Mouse", "Mouse" };
            if (c.Contains("Keyboard") && !c.Contains("Mouse")) return new[] { "Keyboard", "Keyboard" };
            if (c.Contains("Mouse")) return new[] { "Mouse", "Mouse" };
            if (c.Contains("AudioEndpoint") || c.Contains("MEDIA")) return new[] { dev.Connection == "Bluetooth" ? "Audio" : "Audio device", "Speaker" };
            if (dev.Connection == "Bluetooth") return new[] { "Bluetooth device", "Bluetooth" };
            return new[] { "USB device", "Receiver" };
        }

        private static readonly Dictionary<string, string> BrandColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Logitech", "#38BDF8" }, { "Razer", "#22C55E" }, { "Corsair", "#FACC15" }, { "SteelSeries", "#F97316" },
            { "NZXT", "#A78BFA" }, { "HyperX", "#EF4444" }, { "Kingston", "#FB7185" }, { "Kingston FURY", "#FB7185" },
            { "NVIDIA", "#84CC16" }, { "AMD", "#F87171" }, { "Intel", "#3B82F6" }, { "Gigabyte", "#FB923C" },
            { "ASUS", "#60A5FA" }, { "MSI", "#EF4444" }, { "ASRock", "#94A3B8" }, { "Dell", "#3B82F6" }, { "Alienware", "#22D3EE" },
            { "HP", "#38BDF8" }, { "Lenovo", "#F87171" }, { "Microsoft", "#22D3EE" }, { "Elgato", "#818CF8" },
            { "ROCCAT", "#A78BFA" }, { "Turtle Beach", "#F97316" }, { "Sony", "#60A5FA" }, { "Samsung", "#3B82F6" },
            { "Acer", "#84CC16" }, { "G.Skill", "#F87171" }, { "Crucial", "#60A5FA" }, { "Blue", "#60A5FA" },
            { "Wooting", "#F97316" }, { "8BitDo", "#F87171" }, { "Apple", "#94A3B8" }, { "Jabra", "#FACC15" }
        };

        public static Color BrandColor(string brand)
        {
            string hex;
            return Palette.Hex(BrandColors.TryGetValue(brand ?? "", out hex) ? hex : "#94A3B8");
        }

        // ---------------- cards and tiles ----------------

        /// <summary>One card per device worth showing, each with the apps suggested for it.</summary>
        public static List<DeviceVM> Cards(SystemProfile sys, List<PlanItem> plan, Func<PlanItem, ItemVM> vm)
        {
            var cards = new List<DeviceVM>();
            var used = new HashSet<PlanItem>();
            Func<string, List<ItemVM>> appsFor = key =>
            {
                var list = plan.Where(p => p.DeviceKeys.Contains(key) && !IsPopularApp(p)).ToList();
                foreach (var p in list) used.Add(p);
                return list.OrderBy(p => p.Recommended ? 0 : 1).Select(vm).ToList();
            };

            // peripherals, grouped by name (the same headset over USB and Bluetooth is one card)
            var groups = new List<KeyValuePair<PeripheralDevice, List<ItemVM>>>();
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var dev in sys.Peripherals)
            {
                var apps = appsFor("usb:" + dev.Key);
                if (apps.Count == 0 && !IsUserDevice(dev)) continue;
                var brand = DeviceBrand(dev);
                var name = dev.Name.StartsWith("Device ", StringComparison.Ordinal)
                    ? (brand.Length > 0 ? brand + " device" : dev.Name)
                    : dev.Name;
                int at;
                if (byName.TryGetValue(name, out at))
                {
                    foreach (var a in apps)
                        if (!groups[at].Value.Contains(a)) groups[at].Value.Add(a);
                    continue;
                }
                byName[name] = groups.Count;
                var named = new PeripheralDevice { Vid = dev.Vid, Pid = dev.Pid, Name = name, Connection = dev.Connection, Present = dev.Present };
                foreach (var cl in dev.Classes) named.Classes.Add(cl);
                groups.Add(new KeyValuePair<PeripheralDevice, List<ItemVM>>(named, apps));
            }
            foreach (var g in groups)
            {
                var dev = g.Key;
                var brand = DeviceBrand(dev);
                var type = DeviceType(dev, brand);
                var cooling = type[1] == "Cooling";
                cards.Add(new DeviceVM
                {
                    Name = dev.Name,
                    Kind = type[0] + " · " + (brand.Length > 0 ? brand : dev.Connection) + (dev.Present ? "" : " · not connected"),
                    Icon = Icons.Get(type[1]),
                    Brand = BrandColor(brand),
                    Apps = g.Value,
                    Order = g.Value.Count > 0 ? (cooling ? 1 : 0) : 20
                });
            }

            if (!sys.IsVirtualMachine)
            {
                // memory
                if (sys.Memory.Count > 0)
                {
                    var brand = MemoryBrand(sys.Memory[0]);
                    var gb = sys.Memory.Sum(m => m.Capacity) / 1073741824.0;
                    cards.Add(new DeviceVM
                    {
                        Name = (brand.Length > 0 ? brand : "Memory") + ", " + Plural(sys.Memory.Count, "stick", "sticks"),
                        Kind = "Memory" + (gb > 0 ? " · " + Math.Round(gb) + " GB" : ""),
                        Icon = Icons.Get("Memory"),
                        Brand = BrandColor(brand.StartsWith("Kingston") ? "Kingston" : brand),
                        Apps = appsFor("memory"),
                        Order = 2
                    });
                }

                // graphics (integrated graphics of the same maker as the CPU go on the processor card)
                var cpuBrand = Brand(sys.CpuVendor);
                var integrated = new List<int>();
                for (var i = 0; i < sys.Gpus.Count; i++)
                {
                    var gpu = sys.Gpus[i];
                    var brand = GpuBrand(gpu.PciVendor);
                    if (GpuRank(gpu) == 2 && brand == cpuBrand && !string.IsNullOrEmpty(sys.CpuName))
                    {
                        integrated.Add(i);
                        continue;
                    }
                    cards.Add(new DeviceVM
                    {
                        Name = CleanGpu(gpu.Name),
                        Kind = "Graphics · " + brand,
                        Icon = Icons.Get("Gpu"),
                        Brand = BrandColor(brand),
                        Apps = appsFor("gpu:" + i),
                        Order = 3 + GpuRank(gpu)
                    });
                }

                // processor and chipset
                if (!string.IsNullOrEmpty(sys.CpuName))
                {
                    var apps = appsFor("cpu");
                    foreach (var gi in integrated)
                        foreach (var a in appsFor("gpu:" + gi))
                            if (!apps.Contains(a)) apps.Add(a);
                    var name = CleanCpu(sys.CpuName);
                    if (integrated.Count > 0) name += " + " + CleanGpu(sys.Gpus[integrated[0]].Name);
                    cards.Add(new DeviceVM
                    {
                        Name = name,
                        Kind = (integrated.Count > 0 ? "Processor and graphics" : "Processor") + " · " + (cpuBrand.Length > 0 ? cpuBrand : "CPU"),
                        Icon = Icons.Get("Cpu"),
                        Brand = BrandColor(cpuBrand),
                        Apps = apps.OrderBy(a => a.Item.Recommended ? 0 : 1).ToList(),
                        Order = 6
                    });
                }

                // the PC itself (laptops, Dell / HP / Lenovo desktops) and / or the motherboard
                var systemApps = appsFor("system");
                var maker = Brand(sys.Manufacturer);
                var boardMaker = Brand(sys.BoardManufacturer);
                var showSystem = sys.IsLaptop || systemApps.Count > 0 || IsJunk(sys.BoardProduct);
                if (showSystem && !IsJunk(sys.Model))
                {
                    cards.Add(new DeviceVM
                    {
                        Name = PcName(sys),
                        Kind = (sys.IsLaptop ? "Laptop" : "PC") + " · " + maker,
                        Icon = Icons.Get(sys.IsLaptop ? "Laptop" : "Desktop"),
                        Brand = BrandColor(maker),
                        Apps = systemApps,
                        Order = 7
                    });
                }
                var boardApps = appsFor("board");
                if (!sys.IsLaptop && !IsJunk(sys.BoardProduct) && (!showSystem || !string.Equals(maker, boardMaker, StringComparison.OrdinalIgnoreCase)))
                {
                    cards.Add(new DeviceVM
                    {
                        Name = BoardName(sys),
                        Kind = "Motherboard · " + boardMaker,
                        Icon = Icons.Get("Board"),
                        Brand = BrandColor(boardMaker),
                        Apps = boardApps,
                        Order = 8
                    });
                }
            }

            // runtimes and anything that did not land on a card
            var rest = plan.Where(p => !IsPopularApp(p) && !used.Contains(p))
                           .OrderBy(p => PlanBuilder.CategoryRank(p.Package.Category)).Select(vm).ToList();
            if (rest.Count > 0)
            {
                var onlyRuntimes = rest.All(r => string.Equals(r.Item.Package.Category, "runtimes", StringComparison.OrdinalIgnoreCase));
                cards.Add(new DeviceVM
                {
                    Name = onlyRuntimes ? "Windows components" : "Other software",
                    Kind = onlyRuntimes ? "Runtimes · Microsoft" : "Needed by your devices",
                    Icon = Icons.Get("Package"),
                    Brand = BrandColor("Intel"),
                    Apps = rest,
                    Order = 9
                });
            }

            foreach (var c in cards) c.Recolor();
            return cards.OrderBy(c => c.HasApps ? 0 : 1).ThenBy(c => c.Order).ToList();
        }

        public static bool IsPopularApp(PlanItem p)
        {
            return string.Equals(p.Package.Category, "apps", StringComparison.OrdinalIgnoreCase);
        }

        public static List<TileVM> Tiles(SystemProfile sys)
        {
            var tiles = new List<TileVM>();

            var cpuSub = sys.CpuCores > 0
                ? Plural(sys.CpuCores, "core", "cores") + (sys.CpuThreads > sys.CpuCores ? " · " + sys.CpuThreads + " threads" : "")
                : Brand(sys.CpuVendor);
            tiles.Add(new TileVM { Label = "PROCESSOR", Value = Or(CleanCpu(sys.CpuName), "Unknown"), Sub = cpuSub, Icon = Icons.Get("Cpu") });

            var gpus = GpusInOrder(sys);
            tiles.Add(new TileVM
            {
                Label = "GRAPHICS",
                Value = gpus.Count == 0 ? "Not found" : CleanGpu(gpus[0].Name),
                Sub = gpus.Count > 1
                    ? "+ " + string.Join(", ", gpus.Skip(1).Select(g => CleanGpu(g.Name)))
                    : gpus.Count == 1 && !string.IsNullOrEmpty(gpus[0].DriverVersion) ? "Driver " + gpus[0].DriverVersion : "",
                Icon = Icons.Get("Gpu")
            });

            var total = sys.Memory.Sum(m => m.Capacity);
            var sizes = sys.Memory.Select(m => m.Capacity).Distinct().ToList();
            var speed = sys.Memory.Select(m => m.Speed).Where(s => s > 0).DefaultIfEmpty(0).Max();
            var memSub = sys.Memory.Count == 0 ? ""
                : sizes.Count == 1 && sizes[0] > 0
                    ? sys.Memory.Count + " × " + Math.Round(sizes[0] / 1073741824.0) + " GB"
                    : Plural(sys.Memory.Count, "stick", "sticks");
            if (speed > 0) memSub += " · " + speed + " MT/s";
            tiles.Add(new TileVM
            {
                Label = "MEMORY",
                Value = total > 0 ? Math.Round(total / 1073741824.0) + " GB" : "Unknown",
                Sub = memSub,
                Icon = Icons.Get("Memory")
            });

            var connected = sys.Peripherals.Count(p => p.Present);
            tiles.Add(new TileVM
            {
                Label = "DRIVERS",
                Value = sys.Problems.Count == 0 ? "No problems found" : Plural(sys.Problems.Count, "device needs", "devices need") + " a driver",
                Sub = Plural(connected, "USB or Bluetooth device", "USB and Bluetooth devices"),
                Icon = Icons.Get(sys.Problems.Count == 0 ? "Shield" : "Alert")
            });
            return tiles;
        }

        public static string Subtitle(SystemProfile sys)
        {
            var os = Regex.Replace(sys.OsCaption ?? "", @"^Microsoft\s+", "", I).Trim();
            var parts = new List<string> { PcName(sys) };
            if (os.Length > 0) parts.Add(os + (string.IsNullOrEmpty(sys.OsBuild) ? "" : " (build " + sys.OsBuild + ")"));
            parts.Add("scanned at " + DateTime.Now.ToString("HH:mm"));
            return string.Join(" · ", parts);
        }

        private static string Or(string s, string fallback)
        {
            return string.IsNullOrWhiteSpace(s) ? fallback : s;
        }
    }
}
