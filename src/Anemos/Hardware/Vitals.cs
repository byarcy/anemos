using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Anemos.Hardware
{
    /// <summary>What the charts show besides the sensors of the laptop. Null means that it is not known.</summary>
    public sealed class Vitals
    {
        public double? CpuLoad { get; set; }
        public double? CpuWatts { get; set; }
        /// <summary>Of the NVIDIA GPU, or null while it sleeps.</summary>
        public double? GpuLoad { get; set; }
        /// <summary>Of the NVIDIA GPU, only while it works and somebody looks at the window.</summary>
        public double? GpuWatts { get; set; }
        public double? MemoryGb { get; set; }
        public double? Ssd { get; set; }
        public bool? Plugged { get; set; }
        public int? BatteryPercent { get; set; }
        /// <summary>Negative while the battery gives power, and positive while it charges.</summary>
        public double? BatteryWatts { get; set; }
    }

    /// <summary>Reads them with functions of Windows, and nothing here wakes the NVIDIA GPU: its power is only asked while it works.</summary>
    internal sealed class VitalsReader : IDisposable
    {
        private readonly Meter load, power;
        private readonly GpuLoad gpu;
        private readonly GpuWatts gpuWatts;

        /// <summary>Somebody looks at the readings now.</summary>
        public Func<bool> Watched { get; set; } = () => false;

        public VitalsReader(Func<double?> readGpuWatts, Action<string> log)
        {
            load = Meter.Load(log);
            power = Meter.CpuPower(log);
            gpu = new GpuLoad(log);
            gpuWatts = new GpuWatts(readGpuWatts);
        }

        public Vitals Read(bool gpuAwake)
        {
            BatteryReading battery = BatteryReading.Read();
            double? busy = gpuAwake ? gpu.Read() : null;
            return new Vitals
            {
                CpuLoad = load.Read() is double value ? Math.Min(100, value) : (double?)null, CpuWatts = power.Read() / 1000, GpuLoad = busy,
                GpuWatts = gpuWatts.Read(Watched() ? busy : null, Control.SteadyClock.Now), MemoryGb = Memory()?.Used, Ssd = SsdTemperature(),
                Plugged = battery?.Plugged, BatteryPercent = battery?.Percent, BatteryWatts = battery?.Watts
            };
        }

        public void Dispose()
        {
            load.Dispose();
            power.Dispose();
        }

        /// <summary>Memory in GB of 1024 MB, or null.</summary>
        public static (double Used, double Total)? Memory()
        {
            var status = new MemoryStatus { Size = Marshal.SizeOf(typeof(MemoryStatus)) };
            const double gb = 1024.0 * 1024 * 1024;
            return GlobalMemoryStatusEx(ref status) ? ((status.Total - status.Free) / gb, status.Total / gb) : ((double, double)?)null;
        }

        /// <summary>The temperature that the first disk reports to Windows (docs/HARDWARE.md). It needs no rights over the disk and cannot change it.</summary>
        public static double? SsdTemperature()
        {
            using (var disk = CreateFile(@"\\.\PhysicalDrive0", 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
            {
                if (disk.IsInvalid) return null;
                var query = new byte[12];
                query[0] = DeviceTemperature;
                var answer = new byte[512];
                return DeviceIoControl(disk, QueryProperty, query, query.Length, answer, answer.Length, out int length, IntPtr.Zero) ? ParseTemperature(answer, length) : null;
            }
        }

        /// <summary>The first sensor of a STORAGE_TEMPERATURE_DATA_DESCRIPTOR.</summary>
        internal static double? ParseTemperature(byte[] answer, int length)
        {
            const int count = 12, first = 24, temperature = 2;
            if (length < first + temperature + 2 || BitConverter.ToUInt16(answer, count) == 0) return null;
            int value = BitConverter.ToInt16(answer, first + temperature);
            return value >= 1 && value <= 120 ? value : (double?)null;
        }

        private const byte DeviceTemperature = 52;
        private const uint QueryProperty = 0x2D1400, ShareAll = 3, OpenExisting = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus { public int Size, Load; public ulong Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, Extended; }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
    }

    /// <summary>
    /// The power of the NVIDIA GPU. Asking takes a short process of about 0.1 s and would wake a GPU that sleeps, so it is only asked while it works, and
    /// not often.
    /// </summary>
    internal sealed class GpuWatts
    {
        internal static readonly TimeSpan Between = TimeSpan.FromSeconds(6);
        private readonly Func<double?> ask;
        private double? last;
        private DateTime next = DateTime.MinValue;

        public GpuWatts(Func<double?> ask) => this.ask = ask;

        /// <param name="load">In percent, or null when it is not known or nobody needs the power.</param>
        public double? Read(double? load, DateTime now)
        {
            if (!(load >= Control.PowerUse.BusyLoad)) return null;
            if (now < next) return last;        // also when it gave no answer
            next = now + Between;
            return last = ask();
        }
    }

    /// <summary>
    /// The load of the NVIDIA GPU in percent, from the counters of Windows that the Task Manager uses. The busiest engine counts, as there.
    /// Windows gives the adapter a new number at each start, and the registry says which one it is.
    /// </summary>
    internal sealed class GpuLoad
    {
        private const string Category = "GPU Engine", Counter = "Utilization Percentage";
        private const int Nvidia = 0x10DE;
        private static readonly TimeSpan Old = TimeSpan.FromSeconds(30);
        private readonly Action<string> log;
        private Dictionary<string, CounterSample> before = new Dictionary<string, CounterSample>();
        private DateTime last = DateTime.MinValue;
        private PerformanceCounterCategory category;
        private string lastError;

        public GpuLoad(Action<string> log) => this.log = log;

        /// <summary>The average since the last reading, or null when there was none before.</summary>
        public double? Read()
        {
            try
            {
                string adapter = Adapter();
                if (adapter == null) return null;
                category = category ?? new PerformanceCounterCategory(Category);
                var all = category.ReadCategory()[Counter];
                if (all == null) return null;
                var now = new Dictionary<string, CounterSample>();
                foreach (InstanceData one in all.Values)
                    if (one.InstanceName.IndexOf(adapter, StringComparison.OrdinalIgnoreCase) >= 0) now[one.InstanceName] = one.Sample;
                bool usable = DateTime.UtcNow - last < Old;
                var engines = now.Where(pair => before.ContainsKey(pair.Key))
                    .Select(pair => new KeyValuePair<string, double>(Engine(pair.Key), CounterSample.Calculate(before[pair.Key], pair.Value))).ToList();
                before = now;
                last = DateTime.UtcNow;
                return usable ? Busiest(engines) : (double?)null;
            }
            catch (Exception error)
            {
                if (error.Message != lastError) log($"The GPU load is not available: {lastError = error.Message}");
                return null;
            }
        }

        /// <summary>"pid_1_luid_0x00000000_0x00014694_phys_0_eng_0_engtype_3D" gives the part after the process.</summary>
        internal static string Engine(string instance)
        {
            int at = instance.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
            return at < 0 ? instance : instance.Substring(at);
        }

        internal static double Busiest(IEnumerable<KeyValuePair<string, double>> engines) =>
            Math.Max(0, Math.Min(100, engines.GroupBy(pair => pair.Key).Select(group => group.Sum(pair => pair.Value)).DefaultIfEmpty(0).Max()));

        private static string Adapter()
        {
            using (var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX"))
            {
                if (root == null) return null;
                foreach (string name in root.GetSubKeyNames())
                    using (var key = root.OpenSubKey(name))
                    {
                        object vendor = key?.GetValue("VendorId"), luid = key?.GetValue("AdapterLuid");
                        if (vendor == null || luid == null || Convert.ToInt64(vendor, CultureInfo.InvariantCulture) != Nvidia) continue;
                        long number = Convert.ToInt64(luid, CultureInfo.InvariantCulture);
                        if (number != 0) return $"luid_0x{number >> 32:X8}_0x{number & 0xFFFFFFFF:X8}_";
                    }
                return null;
            }
        }
    }
}
