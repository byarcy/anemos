using System;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using Anemos.Hardware;

namespace Anemos.Setup
{
    /// <summary>Read-only report of everything the app depends on.</summary>
    internal static class Probe
    {
        public static readonly string ReportPath = Path.Combine(Log.Folder, "probe.txt");

        public static string Model() => Query("Win32_ComputerSystem", "Model");

        public static int Run()
        {
            var report = new StringBuilder();
            void Line(string text) => report.AppendLine(text);
            void Try(string label, Func<string> read)
            {
                try { Line($"{label}: {read()}"); }
                catch (Exception error) { Line($"{label}: ERROR {error.Message}"); }
            }

            Line($"Anemos v{Program.Version} probe, {DateTime.Now:yyyy-MM-dd HH:mm:ss}. Nothing was written to the hardware.");
            Try("Model", Model);
            Try("BIOS", () => Query("Win32_BIOS", "SMBIOSBIOSVersion"));
            Try("Session", () => Program.BlockedReason() ?? "writes would be allowed");
            try
            {
                using (var acer = new AcerWmi(true))
                {
                    foreach (Sensor sensor in Enum.GetValues(typeof(Sensor)))
                        Try($"Sensor {sensor}", () => acer.ReadSensor(sensor).ToString());
                    Try("Fan mode", () => acer.ReadFanMode().ToString());
                    foreach (ulong fan in new ulong[] { 1, 4 })
                        Try($"GetGamingFanSpeed({fan})", () => $"0x{acer.ReadRaw("GetGamingFanSpeed", fan):X}");
                    Try("GetGamingMiscSetting(0x0A), supported Acer modes", () => $"0x{acer.ReadRaw("GetGamingMiscSetting", 0x0A):X}");
                    Try("Lighting chip", () => "lights " + BitConverter.ToString(LightChip.ReadTargets()));
                    Try("GPU mode (next start)", () => acer.ReadGraphicsMode() is GraphicsMode graphics ? Graphics.Name(graphics) : "unknown value");
                    Try("Battery charge limit", () => acer.ReadBatteryLimit() is bool on ? (on ? "80 %" : "100 %") : "not supported");
                    Try("GetGamingMiscSetting(0x0B), current Acer mode", () => $"0x{acer.ReadRaw("GetGamingMiscSetting", 0x0B):X}");
                }
            }
            catch (Exception error) { Line($"Acer WMI: ERROR {error.Message}"); }
            Try("Screen (GPU, rate, dynamic, can remove, offered, can be added)", () => new ScreenClient(true, Line).Read()?.ToLine() ?? "off");
            Try("XTU", () => Environment.NewLine + XtuClient.Describe());

            File.WriteAllText(ReportPath, report.ToString(), new UTF8Encoding(false));
            return 0;
        }

        private static string Query(string type, string property)
        {
            using (var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {type}"))
            using (var found = searcher.Get())
                return found.Cast<ManagementObject>().Select(item => item[property]?.ToString()).FirstOrDefault() ?? "";
        }
    }
}
