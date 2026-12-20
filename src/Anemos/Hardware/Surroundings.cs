using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Anemos.Hardware
{
    /// <summary>What the laptop is doing at one moment, for the activity log. Null means that it is not known.</summary>
    public sealed class Surroundings
    {
        /// <summary>File name of the program in front, without its folder. The title of the window is never read.</summary>
        public string Program { get; set; }
        /// <summary>The process in front when it can be a game: it fills the screen without a title bar, and it is not part of Windows or a browser.</summary>
        public int? Game { get; set; }
        /// <summary>Since the last key or mouse movement. Windows does not count a game controller.</summary>
        public int IdleSeconds { get; set; }
        public double? Load { get; set; }
        public double? CpuWatts { get; set; }
        public bool? OnBattery { get; set; }
        public int? BatteryPercent { get; set; }
        /// <summary>What the whole laptop takes from the battery. Null with the charger.</summary>
        public double? BatteryWatts { get; set; }
        public int? ScreenHz { get; set; }
        public double? GpuLoad { get; set; }
        public double? Ssd { get; set; }
        public double? MemoryGb { get; set; }
    }

    /// <summary>Reads the surroundings with functions of Windows only. Nothing here wakes the NVIDIA GPU.</summary>
    internal sealed class SurroundingsReader : IDisposable
    {
        private readonly Meter load, power;
        private readonly Func<int?> screenHz;

        public SurroundingsReader(Func<int?> screenHz, Action<string> log)
        {
            this.screenHz = screenHz;
            load = Meter.Load(log);
            power = Meter.CpuPower(log);
        }

        public Surroundings Read()
        {
            IntPtr window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out int process);
            string path = PathOf(process);
            var now = new Surroundings { Program = path == null ? null : Path.GetFileName(path), Game = CanBeGame(path) && FillsTheScreen(window) ? process : (int?)null, IdleSeconds = (int)Unused.TotalSeconds, Load = load.Read(), CpuWatts = power.Read() / 1000, ScreenHz = screenHz() };
            if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out BatteryState battery, Marshal.SizeOf(typeof(BatteryState))) != 0) return now;
            now.OnBattery = !battery.Plugged;
            if (battery.Present && battery.Capacity > 0) now.BatteryPercent = (int)Math.Round(100.0 * battery.Remaining / battery.Capacity);
            // Negative while it discharges, and the lowest number when the battery does not know.
            if (!battery.Plugged && battery.Rate < 0 && battery.Rate != int.MinValue) now.BatteryWatts = -battery.Rate / 1000.0;
            return now;
        }

        public void Dispose()
        {
            load.Dispose();
            power.Dispose();
        }

        private static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe" };

        /// <summary>The desktop and a video in a browser fill the screen too.</summary>
        internal static bool CanBeGame(string path) =>
            path != null && !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)
            && Array.IndexOf(Browsers, Path.GetFileName(path).ToLowerInvariant()) < 0;

        private static bool FillsTheScreen(IntPtr window)
        {
            if ((GetWindowLong(window, WindowStyle) & TitleBar) == TitleBar || !GetWindowRect(window, out Bounds bounds)) return false;
            var monitor = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), ref monitor)) return false;
            return bounds.Left <= monitor.Whole.Left && bounds.Top <= monitor.Whole.Top && bounds.Right >= monitor.Whole.Right && bounds.Bottom >= monitor.Whole.Bottom;
        }

        private static string PathOf(int process)
        {
            if (process == 0) return null;
            IntPtr handle = OpenProcess(QueryLimitedInformation, false, process);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(handle); }
        }

        /// <summary>How long nobody has used the keyboard, the mouse or the touchpad. A game controller does not count.</summary>
        internal static TimeSpan Unused
        {
            get
            {
                var last = new LastInput { Size = Marshal.SizeOf(typeof(LastInput)) };
                return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
            }
        }

        private const int SystemBatteryState = 5, QueryLimitedInformation = 0x1000, WindowStyle = -16, TitleBar = 0x00C00000, NearestMonitor = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Bounds Whole, Work; public int Flags; }

        [StructLayout(LayoutKind.Sequential)]
        private struct BatteryState
        {
            [MarshalAs(UnmanagedType.I1)] public bool Plugged;
            [MarshalAs(UnmanagedType.I1)] public bool Present;
            [MarshalAs(UnmanagedType.I1)] public bool Charging;
            [MarshalAs(UnmanagedType.I1)] public bool Discharging;
            public byte Spare1, Spare2, Spare3, Tag;
            public uint Capacity, Remaining;
            public int Rate;
            public uint EstimatedTime, Alert1, Alert2;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput { public int Size; public uint Time; }

        [DllImport("powrprof.dll")]
        private static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out BatteryState output, int outputSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr window, out Bounds bounds);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr window, int otherwise);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr window, out int process);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLastInputInfo(ref LastInput last);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
    }
}
