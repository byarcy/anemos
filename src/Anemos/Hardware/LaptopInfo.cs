using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Anemos.Hardware
{
    /// <summary>The information sheet of the About tab. It has no serial number, no user name and no computer name, so it can be shared.</summary>
    internal static class LaptopInfo
    {
        private const double Gb = 1024.0 * 1024 * 1024;

        /// <summary>It can take a second. What cannot be read is left out.</summary>
        public static List<KeyValuePair<string, string>> Read(Action<string> log)
        {
            var sheet = new List<KeyValuePair<string, string>>();
            void Add(string name, Func<string> read)
            {
                try
                {
                    string value = read();
                    if (!string.IsNullOrWhiteSpace(value)) sheet.Add(new KeyValuePair<string, string>(name, value.Trim()));
                }
                catch (Exception error) { log($"Laptop information, {name}: {error.Message}"); }
            }
            const string bios = @"HARDWARE\DESCRIPTION\System\BIOS", windows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            Add("Laptop", () => $"{Value(bios, "SystemManufacturer")} {Value(bios, "SystemProductName")}");
            Add("BIOS", () => DateTime.TryParse(Value(bios, "BIOSReleaseDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
                ? $"{Value(bios, "BIOSVersion")} ({date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})" : Value(bios, "BIOSVersion"));
            Add("Processor", () => Processor(Value(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"), (int)Numbers("NumberOfCores", "Win32_Processor").Sum()));
            Add("Graphics", Graphics);
            Add("Memory", () => DescribeMemory(Numbers("Capacity", "Win32_PhysicalMemory"), Numbers("ConfiguredClockSpeed", "Win32_PhysicalMemory").DefaultIfEmpty(0).Max()));
            Add("Storage", () =>
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                return $"SSD {DescribeDisk(Numbers("Size", "Win32_DiskDrive WHERE Index = 0").FirstOrDefault())}, {drive.AvailableFreeSpace / Gb:0} GB free in {drive.Name.TrimEnd('\\')}";
            });
            Add("Windows", () => $"{All("Caption", "Win32_OperatingSystem").FirstOrDefault()} {Value(windows, "DisplayVersion")} ({Value(windows, "CurrentBuildNumber")})".Replace("Microsoft ", ""));
            Add("Intel XTU", () => XtuWorker.Version ?? "not installed");
            return sheet;
        }

        internal static string Processor(string name, int cores) => Plain(name ?? "") + (cores > 0 ? $", {cores} cores" : "");

        internal static string DescribeMemory(IReadOnlyCollection<double> modules, double speed)
        {
            if (modules.Count == 0) return null;
            string parts = modules.Distinct().Count() == 1 ? $"{modules.Count} x {modules.First() / Gb:0} GB" : string.Join(" + ", modules.Select(size => $"{size / Gb:0} GB"));
            return $"{modules.Sum() / Gb:0} GB, {parts}{(speed > 0 ? $" at {speed:0} MT/s" : "")}";
        }

        /// <summary>Disks are sold in decimal units.</summary>
        internal static string DescribeDisk(double bytes) => bytes >= 0.95e12 ? (bytes / 1e12).ToString("0.#", CultureInfo.InvariantCulture) + " TB" : $"{bytes / 1e9:0} GB";

        /// <summary>From the registry, because asking the driver could wake the NVIDIA GPU.</summary>
        private static string Graphics()
        {
            var found = new List<string>();
            using (var all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (string name in all.GetSubKeyNames().Where(name => name.Length == 4 && name.All(char.IsDigit)))
                    using (var key = all.OpenSubKey(name))
                        if (key?.GetValue("DriverDesc") is string card && key.GetValue("DriverVersion") is string version)
                            found.Add($"{Plain(card)} ({DriverName(card, version)})");
            return string.Join("\n", found.Distinct().OrderByDescending(card => card.StartsWith("NVIDIA", StringComparison.Ordinal)));
        }

        /// <summary>NVIDIA calls its driver by the last five digits: 32.0.16.2147 is 621.47.</summary>
        internal static string DriverName(string card, string version)
        {
            string digits = version.Replace(".", "");
            return card.StartsWith("NVIDIA", StringComparison.Ordinal) && digits.Length > 5 ? digits.Substring(digits.Length - 5).Insert(3, ".") : version;
        }

        private static string Plain(string name) => Regex.Replace(name, @"\((R|TM)\)", "");

        private static string Value(string key, string name)
        {
            using (var open = Registry.LocalMachine.OpenSubKey(key)) return open?.GetValue(name)?.ToString();
        }

        private static List<double> Numbers(string property, string from) => All(property, from).Select(value => Convert.ToDouble(value, CultureInfo.InvariantCulture)).ToList();

        private static List<object> All(string property, string from)
        {
            var values = new List<object>();
            using (var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {from}"))
            using (var found = searcher.Get())
                foreach (ManagementObject item in found)
                    using (item)
                        if (item[property] is object value) values.Add(value);
            return values;
        }
    }
}
