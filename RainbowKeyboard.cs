// RainbowKeyboard.cs
// Rainbow lighting for HP Victus / OMEN laptops with an RGB keyboard.
//
// Drives the keyboard through HP's BIOS firmware mailbox (root\wmi:hpqBIntM,
// command 0x20009), the same interface OMEN Gaming Hub / OMEN Light Studio use.
// The HID LampArray the driver advertises accepts writes but ignores them, so
// this mailbox is the only path that reaches the LEDs on these machines.
//
// The mailbox is administrator-only, so the .exe embeds a requireAdministrator
// manifest and Windows prompts (UAC) once on launch. While running, Windows
// Dynamic Lighting is suspended for this keyboard; both are restored on exit
// unless --keep is used.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using Microsoft.Win32;

namespace RainbowKeyboard
{
    internal sealed class SecuResult
    {
        public uint ReturnCode;
        public string Sign = "";
        public byte[] Data = new byte[0];
    }

    internal static class Program
    {
        private static readonly byte[] Sign = { 0x53, 0x45, 0x43, 0x55 }; // "SECU"

        private static ManagementObject bios;
        private static string biosInstance = "";
        private static ManagementClass inClass;
        private static readonly InvokeMethodOptions InvokeOptions =
            new InvokeMethodOptions { Timeout = TimeSpan.MaxValue };

        private static int keyboardType;
        private static int zoneCount;
        private static byte[] originalTable;
        private static byte[] workingTable;
        private static int originalBacklight = 0xE4;

        private static RegistryKey lightingKey;      // kept open while running
        private static int? originalDynamicLighting; // null = unknown / not found

        private static volatile bool stopRequested;

        private static int Main(string[] args)
        {
            // ---- options -------------------------------------------------
            string mode = "rainbow";
            double speed = 0.25;
            int brightness = 100;
            string color = "#FF0044";
            int fps = 100;
            int duration = 0;
            bool keep = false;
            bool probe = false;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].TrimStart('-');
                string val = null;
                int eq = a.IndexOf('=');
                if (eq >= 0)
                {
                    val = a.Substring(eq + 1);
                    a = a.Substring(0, eq);
                }
                string key = a.ToLowerInvariant();
                bool isSwitch = key == "keep" || key == "probe" || key == "help" || key == "h" || key == "?";
                if (val == null && !isSwitch)
                {
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for -" + a);
                        return 2;
                    }
                    val = args[++i];
                }

                switch (key)
                {
                    case "mode": mode = val.ToLowerInvariant(); break;
                    case "speed": speed = double.Parse(val, System.Globalization.CultureInfo.InvariantCulture); break;
                    case "brightness": brightness = int.Parse(val); break;
                    case "color": color = val; break;
                    case "fps": fps = int.Parse(val); break;
                    case "duration": duration = int.Parse(val); break;
                    case "keep": keep = true; break;
                    case "probe": probe = true; break;
                    case "help":
                    case "h":
                    case "?":
                        PrintHelp();
                        return 0;
                    default:
                        Console.Error.WriteLine("Unknown option: -" + a);
                        PrintHelp();
                        return 2;
                }
            }

            if (mode != "rainbow" && mode != "breathe" && mode != "static" && mode != "off")
            {
                Console.Error.WriteLine("Mode must be rainbow, breathe, static or off.");
                return 2;
            }
            speed = Math.Max(0.02, Math.Min(10.0, speed));
            brightness = Math.Max(0, Math.Min(100, brightness));
            fps = Math.Max(5, Math.Min(60, fps));
            duration = Math.Max(0, duration);

            byte[] staticRgb = null;
            if (mode == "static")
            {
                staticRgb = ParseHexColor(color);
                if (staticRgb == null)
                {
                    Console.Error.WriteLine("Color must look like #RRGGBB.");
                    return 2;
                }
            }

            // ---- connect to the HP BIOS mailbox --------------------------
            if (!ConnectHpBios())
            {
                Console.WriteLine();
                Console.WriteLine("Could not open the HP BIOS WMI mailbox (hpqBIntM).");
                Console.WriteLine("This laptop may not expose keyboard lighting through WMI.");
                return 1;
            }
            inClass = new ManagementClass(@"root\wmi:hpqBDataIn");

            // ---- capabilities --------------------------------------------
            SecuResult typeReply;
            try
            {
                typeReply = InvokeSecu(0x20008, 0x2B, new byte[0], "hpqBIOSInt4");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Keyboard type query failed: " + ex.Message);
                return 1;
            }
            if (typeReply.ReturnCode != 0 || typeReply.Data.Length == 0)
            {
                Console.Error.WriteLine("Keyboard type query failed (rc=" + typeReply.ReturnCode + ").");
                return 1;
            }
            keyboardType = typeReply.Data[0];

            // 0 none | 1 4-zone+numpad | 2 4-zone | 3 per-key (inert) | 4 1-zone+numpad | 5 1-zone
            zoneCount = (keyboardType == 1 || keyboardType == 2) ? 4
                      : (keyboardType == 4 || keyboardType == 5) ? 1 : 0;

            if (keyboardType == 0)
            {
                Console.Error.WriteLine("The firmware reports no RGB keyboard on this machine.");
                return 1;
            }
            if (keyboardType == 3)
            {
                Console.Error.WriteLine("The firmware reports a per-key keyboard, whose WMI lighting interface is inert.");
                Console.Error.WriteLine("Use Windows Dynamic Lighting (Settings > Personalization > Dynamic Lighting) instead.");
                return 1;
            }

            SecuResult tableReply = InvokeSecu(0x20009, 0x02, new byte[0], "hpqBIOSInt128");
            if (tableReply.ReturnCode != 0 || tableReply.Data.Length < 128)
            {
                Console.Error.WriteLine("Could not read the colour table (rc=" + tableReply.ReturnCode +
                                        ", " + tableReply.Data.Length + " bytes).");
                return 1;
            }
            originalTable = (byte[])tableReply.Data.Clone();
            workingTable = (byte[])originalTable.Clone();

            SecuResult blReply = InvokeSecu(0x20009, 0x04, new byte[0], "hpqBIOSInt128");
            if (blReply.ReturnCode == 0 && blReply.Data.Length > 0)
                originalBacklight = blReply.Data[0];

            // ---- Windows Dynamic Lighting arbitration --------------------
            FindLightingDevice();
            string zoneLabel = zoneCount == 4 ? "four zones" : "single zone";

            // ---- probe ----------------------------------------------------
            if (probe)
            {
                Console.WriteLine();
                Console.WriteLine("HP keyboard lighting probe");
                Console.WriteLine("  firmware instance : " + biosInstance);
                Console.WriteLine("  keyboard type     : " + keyboardType + " (" + zoneLabel + ")");
                Console.WriteLine("  backlight byte    : 0x" + originalBacklight.ToString("X2") +
                                  " (bit7=" + ((originalBacklight & 0x80) != 0 ? 1 : 0) + ")");
                var zones = new List<string>();
                for (int z = 0; z < zoneCount; z++)
                    zones.Add(string.Format("{0:X2}{1:X2}{2:X2}",
                        originalTable[25 + 3 * z], originalTable[26 + 3 * z], originalTable[27 + 3 * z]));
                Console.WriteLine("  current colours   : " + string.Join(" ", zones));
                Console.WriteLine("  dynamic lighting  : " +
                    (originalDynamicLighting.HasValue ? originalDynamicLighting.Value.ToString() : "n/a"));

                var sw = Stopwatch.StartNew();
                const int iterations = 60;
                for (int n = 0; n < iterations; n++)
                    InvokeSecu(0x20009, 0x03, workingTable, "hpqBIOSInt4");
                sw.Stop();
                double per = sw.Elapsed.TotalMilliseconds / iterations;
                Console.WriteLine("  write speed       : " + per.ToString("N1") +
                                  " ms/frame (" + (1000.0 / Math.Max(per, 0.001)).ToString("N0") + " fps max)");
                Console.WriteLine();
                CloseLightingKey();
                return 0;
            }

            SuspendDynamicLighting();

            // ---- run ------------------------------------------------------
            Console.WriteLine();
            Console.WriteLine("HP keyboard rainbow");
            Console.WriteLine("  controller : " + biosInstance);
            Console.WriteLine("  keyboard   : type " + keyboardType + ", " + zoneLabel);
            Console.WriteLine("  mode       : " + mode + ", speed " + speed + "/s, brightness " +
                              brightness + "%, " + fps + " fps");
            if (lightingKey != null)
                Console.WriteLine("  dynamic lighting : suspended for this keyboard while running");
            Console.WriteLine("  Press Ctrl+C to stop and restore the previous lighting.");
            Console.WriteLine();

            Console.CancelKeyPress += delegate (object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true; // suppress default termination so we can restore first
                stopRequested = true;
            };

            double brightnessScale = brightness / 100.0;
            double frameMs = 1000.0 / fps;

            if (mode == "off") SetBacklightByte(0x64);
            else SetBacklightByte(0xE4);

            var stopwatch = Stopwatch.StartNew();
            double nextFrame = 0;

            try
            {
                while (!stopRequested)
                {
                    double t = stopwatch.Elapsed.TotalSeconds;
                    if (duration > 0 && t >= duration) break;

                    for (int z = 0; z < zoneCount; z++)
                    {
                        int r, g, b;
                        if (mode == "off")
                        {
                            r = g = b = 0;
                        }
                        else if (mode == "static")
                        {
                            r = staticRgb[0]; g = staticRgb[1]; b = staticRgb[2];
                        }
                        else if (mode == "breathe")
                        {
                            double offset = zoneCount > 1 ? (double)z / zoneCount : 0.0;
                            double level = 0.25 + 0.75 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * speed * t));
                            HsvToRgb(speed * 0.1 + offset, 1.0, level, out r, out g, out b);
                        }
                        else // rainbow
                        {
                            double offset = zoneCount > 1 ? (double)z / zoneCount : 0.0;
                            HsvToRgb(t * speed + offset, 1.0, 1.0, out r, out g, out b);
                        }

                        workingTable[25 + 3 * z] = (byte)Math.Round(r * brightnessScale);
                        workingTable[26 + 3 * z] = (byte)Math.Round(g * brightnessScale);
                        workingTable[27 + 3 * z] = (byte)Math.Round(b * brightnessScale);
                    }

                    WriteColors(workingTable);

                    nextFrame += frameMs;
                    double remaining = nextFrame - stopwatch.Elapsed.TotalMilliseconds;
                    if (remaining > 1) System.Threading.Thread.Sleep((int)remaining);
                    else nextFrame = stopwatch.Elapsed.TotalMilliseconds;
                }
            }
            finally
            {
                Console.WriteLine();
                if (keep)
                {
                    Console.WriteLine("Stopped. Last frame left on the keyboard (--keep).");
                }
                else
                {
                    RestorePrevious();
                    Console.WriteLine("Stopped. Previous lighting restored.");
                }
                CloseLightingKey();
            }
            return 0;
        }

        // ------------------------------------------------------------------
        // HP BIOS WMI mailbox
        // ------------------------------------------------------------------
        private static bool ConnectHpBios()
        {
            // The class cannot be enumerated on these boards; it must be opened
            // by object path, exactly like HP's own Light Studio does.
            var candidates = new List<string> { @"ACPI\PNP0C14\0_0", @"ACPI\PNP0C14\0" };

            try
            {
                var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID FROM Win32_PnPEntity");
                foreach (ManagementBaseObject mo in searcher.Get())
                {
                    string id = mo["DeviceID"] as string;
                    if (id != null && id.StartsWith(@"ACPI\PNP0C14", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!candidates.Contains(id)) candidates.Add(id);
                        string withSuffix = id + "_0";
                        if (!candidates.Contains(withSuffix)) candidates.Add(withSuffix);
                    }
                    mo.Dispose();
                }
            }
            catch { /* fall back to the well-known names above */ }

            foreach (string name in candidates)
            {
                try
                {
                    var obj = new ManagementObject(
                        @"root\wmi:hpqBIntM.InstanceName='" + name + "'");
                    obj.Get();
                    bios = obj;
                    biosInstance = name;
                    return true;
                }
                catch { }
            }
            return false;
        }

        private static SecuResult InvokeSecu(uint command, uint commandType, byte[] payload, string method)
        {
            if (payload == null) payload = new byte[0];

            ManagementBaseObject inData = inClass.CreateInstance();
            inData["Sign"] = Sign;
            inData["Command"] = command;
            inData["CommandType"] = commandType;
            inData["hpqBData"] = payload;
            inData["Size"] = (uint)payload.Length;

            ManagementBaseObject parms = bios.GetMethodParameters(method);
            parms["InData"] = inData;

            ManagementBaseObject result = bios.InvokeMethod(method, parms, InvokeOptions);
            var outData = result["OutData"] as ManagementBaseObject;

            var r = new SecuResult();
            if (outData != null)
            {
                r.ReturnCode = (uint)outData["rwReturnCode"];
                var signBytes = outData["Sign"] as byte[];
                r.Sign = signBytes != null ? System.Text.Encoding.ASCII.GetString(signBytes) : "";
                r.Data = (outData["Data"] as byte[]) ?? new byte[0];
            }
            return r;
        }

        private static void SetBacklightByte(int value)
        {
            // 0xE4 = on at full level, 0x64 = off. Bit 7 is the on/off flag.
            InvokeSecu(0x20009, 0x05, new byte[] { (byte)value, 0, 0, 0 }, "hpqBIOSInt4");
        }

        private static void WriteColors(byte[] table)
        {
            InvokeSecu(0x20009, 0x03, table, "hpqBIOSInt4");
        }

        // ------------------------------------------------------------------
        // Windows Dynamic Lighting arbitration
        // ------------------------------------------------------------------
        private static void FindLightingDevice()
        {
            try
            {
                using (var devices = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Lighting\Devices"))
                {
                    if (devices == null) return;
                    foreach (string name in devices.GetSubKeyNames())
                    {
                        if (name.IndexOf("HID_DEVICE_SYSTEM_VHF", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lightingKey = devices.OpenSubKey(name, true);
                            object v = lightingKey != null ? lightingKey.GetValue("AmbientLightingEnabled") : null;
                            if (v != null) originalDynamicLighting = Convert.ToInt32(v);
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private static void SuspendDynamicLighting()
        {
            try
            {
                if (lightingKey != null && originalDynamicLighting.HasValue &&
                    originalDynamicLighting.Value != 0)
                {
                    lightingKey.SetValue("AmbientLightingEnabled", 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        private static void CloseLightingKey()
        {
            try { if (lightingKey != null) lightingKey.Dispose(); } catch { }
            lightingKey = null;
        }

        private static void RestorePrevious()
        {
            try { WriteColors(originalTable); } catch { }
            try { SetBacklightByte(originalBacklight); } catch { }
            try
            {
                if (lightingKey != null && originalDynamicLighting.HasValue)
                    lightingKey.SetValue("AmbientLightingEnabled",
                        originalDynamicLighting.Value, RegistryValueKind.DWord);
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // Colour helpers
        // ------------------------------------------------------------------
        private static void HsvToRgb(double hue, double sat, double val,
                                     out int r, out int g, out int b)
        {
            double h = hue % 1.0;
            if (h < 0) h += 1.0;
            double scaled = h * 6.0;
            int i = (int)Math.Floor(scaled) % 6;
            double f = scaled - Math.Floor(scaled);
            double p = val * (1.0 - sat);
            double q = val * (1.0 - f * sat);
            double t = val * (1.0 - (1.0 - f) * sat);
            double rr, gg, bb;
            switch (i)
            {
                case 0: rr = val; gg = t; bb = p; break;
                case 1: rr = q; gg = val; bb = p; break;
                case 2: rr = p; gg = val; bb = t; break;
                case 3: rr = p; gg = q; bb = val; break;
                case 4: rr = t; gg = p; bb = val; break;
                default: rr = val; gg = p; bb = q; break;
            }
            r = (int)Math.Round(rr * 255);
            g = (int)Math.Round(gg * 255);
            b = (int)Math.Round(bb * 255);
        }

        private static byte[] ParseHexColor(string hex)
        {
            if (hex == null) return null;
            hex = hex.Trim().TrimStart('#');
            if (hex.Length != 6) return null;
            try
            {
                return new byte[]
                {
                    Convert.ToByte(hex.Substring(0, 2), 16),
                    Convert.ToByte(hex.Substring(2, 2), 16),
                    Convert.ToByte(hex.Substring(4, 2), 16)
                };
            }
            catch { return null; }
        }

        private static void PrintHelp()
        {
            Console.WriteLine("RainbowKeyboard - rainbow lighting for HP Victus / OMEN keyboards");
            Console.WriteLine();
            Console.WriteLine("Usage: RainbowKeyboard.exe [--mode rainbow|breathe|static|off]");
            Console.WriteLine("                                 [--speed 0.35] [--brightness 100]");
            Console.WriteLine("                                 [--color #RRGGBB] [--fps 30]");
            Console.WriteLine("                                 [--duration 0] [--keep] [--probe]");
            Console.WriteLine();
            Console.WriteLine("  --mode        rainbow (default), breathe, static, off");
            Console.WriteLine("  --speed       cycles per second (default 0.35)");
            Console.WriteLine("  --brightness  0-100 (default 100)");
            Console.WriteLine("  --color       #RRGGBB for --mode static (default #FF0044)");
            Console.WriteLine("  --fps         frames per second pushed to firmware (default 30)");
            Console.WriteLine("  --duration    stop after N seconds, 0 = until Ctrl+C (default 0)");
            Console.WriteLine("  --keep        leave the last frame on instead of restoring");
            Console.WriteLine("  --probe       print keyboard info + write-speed benchmark, then exit");
            Console.WriteLine();
            Console.WriteLine("Run from PowerShell with single dashes if you prefer, e.g.");
            Console.WriteLine("  .\\RainbowKeyboard.exe -Mode static -Color '#00A3FF'");
        }
    }
}
