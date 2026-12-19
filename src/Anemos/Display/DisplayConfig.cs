using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Anemos.Display
{
    /// <summary>The part of Windows' display configuration functions that reads the active screens. Only RefreshModes, Choose and DrawAt ask for something.</summary>
    internal static class DisplayConfig
    {
        internal sealed class ActivePath
        {
            public string GdiName, MonitorPath, AdapterPath;
            public Signal Signal;

            /// <summary>"Dynamic refresh rate" of Windows is on.</summary>
            public bool Dynamic;

            internal Luid Adapter;
            internal uint Target;
        }

        private const uint OnlyActivePaths = 2, KnowsDynamic = 0x40, DynamicPath = 0x10, TargetMode = 2, NoMode = 0xFFFFFFFF;
        private const int SourceName = 1, TargetName = 2, AdapterName = 4, BufferTooSmall = 122;

        /// <param name="dynamic">
        /// Describes the chosen rate and says whether dynamic refresh rate is on. Without it, Windows gives the rate of this moment as if it were the
        /// chosen one.
        /// </param>
        public static ActivePath[] Read(bool dynamic = false)
        {
            uint query = dynamic ? OnlyActivePaths | KnowsDynamic : OnlyActivePaths;
            while (true)
            {
                Check(GetDisplayConfigBufferSizes(query, out uint pathCount, out uint modeCount));
                var paths = new PathInfo[pathCount];
                var modes = new ModeInfo[modeCount];
                int result = QueryDisplayConfig(query, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (result == BufferTooSmall) continue;         // the screens changed between the two calls
                Check(result);
                Array.Resize(ref paths, (int)pathCount);
                return Array.ConvertAll(paths, path => Describe(path, modes));
            }
        }

        /// <summary>
        /// Sets the configuration that is already in use, with the documented flag that lets the driver update the list of modes. Nothing is saved.
        /// </summary>
        public static void RefreshModes()
        {
            const uint Query = 0x2 | 0x10 | 0x40;                                   // active paths, with virtual modes and virtual refresh rates
            const uint Set = 0x20 | 0x80 | 0x1000 | 0x8000 | 0x20000;               // supplied configuration, apply, force mode enumeration, and the same two
            Check(GetDisplayConfigBufferSizes(Query, out uint pathCount, out uint modeCount));
            var paths = new byte[pathCount * Marshal.SizeOf(typeof(PathInfo))];     // as bytes, so that nothing is lost on the way back
            var modes = new byte[modeCount * Marshal.SizeOf(typeof(ModeInfo))];
            Check(QueryDisplayConfig(Query, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero));
            Check(SetDisplayConfig(pathCount, paths, modeCount, modes, Set));
        }

        /// <summary>
        /// Chooses a timing and saves the choice, with the same function as Windows Settings. The older ChangeDisplaySettingsEx only names the rate, and
        /// NVIDIA's driver answers with variable refresh over the factory timing. Only for timings that the driver already has: Windows also accepts
        /// invented ones here. "Dynamic refresh rate" is turned off.
        /// </summary>
        public static void Choose(ActivePath screen, Signal timing)
        {
            var now = new Configuration(screen);
            Write(timing, now.Paths, now.Path, now.Modes, now.Mode);
            Check(now.Validate());
            now.Apply();
        }

        /// <summary>
        /// Changes how often the desktop is drawn and leaves the signal alone, so the screen does not go dark: Windows calls it a virtual refresh rate.
        /// The choice is saved.
        /// </summary>
        /// <param name="hz">0 for the rate of the signal itself.</param>
        /// <param name="dynamic">"Dynamic refresh rate": half the rate while nothing moves. Only together with 0.</param>
        /// <returns>False when Windows refuses it. Nothing has changed then.</returns>
        public static bool DrawAt(ActivePath screen, int hz, bool dynamic)
        {
            var now = new Configuration(screen);
            WriteDesktop(DesktopRate(hz, dynamic, now.Modes, now.Mode), dynamic, now.Paths, now.Path);
            if (now.Validate() != 0) return false;
            now.Apply();
            return true;
        }

        /// <summary>A copy of the active configuration as bytes, so that nothing is lost on the way back.</summary>
        private sealed class Configuration
        {
            private const uint Query = OnlyActivePaths | 0x10 | KnowsDynamic;       // with virtual modes and virtual refresh rates
            private const uint Set = 0x20 | 0x8000 | 0x20000;                       // supplied configuration, and the same two
            private const uint OnlyCheck = 0x40, ApplyAndSave = 0x80 | 0x200;
            private readonly uint pathCount, modeCount;
            public readonly byte[] Paths, Modes;

            /// <summary>Where the path of the screen and its target mode start.</summary>
            public readonly int Path, Mode;

            public Configuration(ActivePath screen)
            {
                int pathSize = Marshal.SizeOf(typeof(PathInfo)), modeSize = Marshal.SizeOf(typeof(ModeInfo));
                Check(GetDisplayConfigBufferSizes(Query, out pathCount, out modeCount));
                Paths = new byte[pathCount * pathSize];
                Modes = new byte[modeCount * modeSize];
                Check(QueryDisplayConfig(Query, ref pathCount, Paths, ref modeCount, Modes, IntPtr.Zero));

                while (Path < pathCount * pathSize && !(Number(Paths, Path + 20) == screen.Adapter.Low && (int)Number(Paths, Path + 24) == screen.Adapter.High && Number(Paths, Path + 28) == screen.Target)) Path += pathSize;
                if (Path >= pathCount * pathSize) throw new InvalidOperationException("The laptop's screen is off.");
                Mode = (int)(Number(Paths, Path + 32) >> 16) * modeSize;            // the upper half is the index of the target mode
                if (Mode >= modeCount * modeSize || Number(Modes, Mode) != TargetMode) throw new InvalidOperationException("Windows did not describe the signal.");
            }

            public int Validate() => SetDisplayConfig(pathCount, Paths, modeCount, Modes, Set | OnlyCheck);

            public void Apply() => Check(SetDisplayConfig(pathCount, Paths, modeCount, Modes, Set | ApplyAndSave));
        }

        /// <summary>The rate for the desktop as a fraction. NVIDIA's driver accepts a simple 60/1, also without a timing for it.</summary>
        internal static uint[] DesktopRate(int hz, bool dynamic, byte[] modes, int mode) =>
            hz > 0 ? new[] { (uint)hz, 1u } : new[] { Number(modes, mode + 32), Number(modes, mode + 36) * (dynamic ? 2u : 1u) };

        /// <summary>Only changes the path: its rate is the one of the desktop, and the one of the target mode is the one of the signal.</summary>
        internal static void WriteDesktop(uint[] rate, bool dynamic, byte[] paths, int path)
        {
            Put(paths, path + 48, rate);
            uint flags = Number(paths, path + 68);
            Put(paths, path + 68, dynamic ? flags | DynamicPath : flags & ~DynamicPath);
        }

        /// <summary>Puts a timing in one path and in its target mode, with the same numbers that Windows gives after a change in Settings.</summary>
        internal static void Write(Signal timing, byte[] paths, int path, byte[] modes, int mode)
        {
            uint clock = (uint)Math.Round(timing.ClockHz), rate = (uint)Math.Round(timing.Hz * 1000);
            Put(paths, path + 48, rate, 1000);
            Put(paths, path + 68, Number(paths, path + 68) & ~DynamicPath);
            Put(modes, mode + 16, clock, 0);                                        // 64 bits
            Put(modes, mode + 24, clock, (uint)timing.TotalWidth);                  // horizontal rate
            Put(modes, mode + 32, rate, 1000);                                      // vertical rate
            Put(modes, mode + 40, (uint)timing.Width, (uint)timing.Height, (uint)timing.TotalWidth, (uint)timing.TotalHeight);
        }

        private static uint Number(byte[] data, int at) => BitConverter.ToUInt32(data, at);

        private static void Put(byte[] data, int at, params uint[] values) => Buffer.BlockCopy(values, 0, data, at, values.Length * sizeof(uint));

        private static ActivePath Describe(PathInfo path, ModeInfo[] modes)
        {
            var source = new SourceNameInfo { Header = Header<SourceNameInfo>(SourceName, path.Source.Adapter, path.Source.Id) };
            var target = new TargetNameInfo { Header = Header<TargetNameInfo>(TargetName, path.Target.Adapter, path.Target.Id) };
            var adapter = new AdapterNameInfo { Header = Header<AdapterNameInfo>(AdapterName, path.Target.Adapter, 0) };
            Check(DisplayConfigGetDeviceInfo(ref source));
            Check(DisplayConfigGetDeviceInfo(ref target));
            Check(DisplayConfigGetDeviceInfo(ref adapter));

            var active = new ActivePath
            {
                GdiName = source.Name, MonitorPath = target.MonitorPath, AdapterPath = adapter.Path, Dynamic = (path.Flags & DynamicPath) != 0,
                Adapter = path.Target.Adapter, Target = path.Target.Id
            };
            if (path.Target.ModeIndex != NoMode && path.Target.ModeIndex < modes.Length && modes[path.Target.ModeIndex].Type == TargetMode)
            {
                ModeInfo mode = modes[path.Target.ModeIndex];
                active.Signal = new Signal
                {
                    Width = (int)mode.ActiveWidth, Height = (int)mode.ActiveHeight, TotalWidth = (int)mode.TotalWidth, TotalHeight = (int)mode.TotalHeight,
                    ClockHz = mode.PixelRate, Hz = mode.VSyncDenominator == 0 ? 0 : (double)mode.VSyncNumerator / mode.VSyncDenominator
                };
            }
            return active;
        }

        /// <summary>Turns \\?\DISPLAY#SDC41AB#4&amp;...#{class} into DISPLAY\SDC41AB\4&amp;...</summary>
        public static string InstanceId(string interfacePath)
        {
            if (string.IsNullOrEmpty(interfacePath) || !interfacePath.StartsWith(@"\\?\", StringComparison.Ordinal)) return null;
            int end = interfacePath.LastIndexOf("#{", StringComparison.Ordinal);
            return end < 0 ? null : interfacePath.Substring(4, end - 4).Replace('#', '\\');
        }

        private static InfoHeader Header<T>(int type, Luid adapter, uint id) => new InfoHeader { Type = type, Size = Marshal.SizeOf(typeof(T)), Adapter = adapter, Id = id };

        private static void Check(int result)
        {
            if (result != 0) throw new Win32Exception(result);
        }

        [StructLayout(LayoutKind.Sequential)] internal struct Luid { public uint Low; public int High; }

        [StructLayout(LayoutKind.Sequential)] private struct PathSource { public Luid Adapter; public uint Id, ModeIndex, Status; }

        [StructLayout(LayoutKind.Sequential)]
        private struct PathTarget
        {
            public Luid Adapter;
            public uint Id, ModeIndex, Technology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, ScanLines, Available, Status;
        }

        [StructLayout(LayoutKind.Sequential)] private struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

        // Only the fields of a target mode (DISPLAYCONFIG_VIDEO_SIGNAL_INFO) are named.
        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct ModeInfo
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(16)] public ulong PixelRate;
            [FieldOffset(32)] public uint VSyncNumerator;
            [FieldOffset(36)] public uint VSyncDenominator;
            [FieldOffset(40)] public uint ActiveWidth;
            [FieldOffset(44)] public uint ActiveHeight;
            [FieldOffset(48)] public uint TotalWidth;
            [FieldOffset(52)] public uint TotalHeight;
        }

        [StructLayout(LayoutKind.Sequential)] private struct InfoHeader { public int Type, Size; public Luid Adapter; public uint Id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SourceNameInfo
        {
            public InfoHeader Header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TargetNameInfo
        {
            public InfoHeader Header;
            public uint Flags, Technology;
            public ushort Manufacturer, Product;
            public uint Connector;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string MonitorPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct AdapterNameInfo
        {
            public InfoHeader Header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
        }

        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, byte[] paths, ref uint modeCount, byte[] modes, IntPtr topology);
        [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint pathCount, byte[] paths, uint modeCount, byte[] modes, uint flags);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref SourceNameInfo info);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TargetNameInfo info);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref AdapterNameInfo info);
    }
}
