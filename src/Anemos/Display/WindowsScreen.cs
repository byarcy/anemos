using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Anemos.Display
{
    /// <summary>The real screen: Windows' display functions, the registry key documented by Microsoft, and pnputil.</summary>
    public sealed class WindowsScreen : IScreen
    {
        private const int Width = 2560, Height = 1600, RestartSeconds = 45;
        private const string OverrideKey = "EDID_OVERRIDE";
        private readonly bool readOnly;
        private readonly Action<string> log;

        /// <param name="readOnly">When true, every change fails before it reaches Windows.</param>
        public WindowsScreen(bool readOnly, Action<string> log)
        {
            this.readOnly = readOnly;
            this.log = log;
        }

        public static string ParametersPath(string instanceId) => $@"SYSTEM\CurrentControlSet\Enum\{instanceId}\Device Parameters";

        public static string OverridePath(string instanceId) => $@"{ParametersPath(instanceId)}\{OverrideKey}";

        private static DisplayConfig.ActivePath Active(bool dynamic = false) => DisplayConfig.Read(dynamic).FirstOrDefault(path =>
            DisplayConfig.InstanceId(path.MonitorPath)?.StartsWith($@"DISPLAY\{PanelEdid.HardwareId}\", StringComparison.OrdinalIgnoreCase) == true);

        public Panel ActivePanel()
        {
            var path = Active();
            if (path == null) return null;
            string id = DisplayConfig.InstanceId(path.MonitorPath);
            using (var key = Registry.LocalMachine.OpenSubKey(ParametersPath(id)))
                return new Panel { InstanceId = id, GpuId = DisplayConfig.InstanceId(path.AdapterPath), Edid = key?.GetValue("EDID") as byte[] };
        }

        /// <summary>The custom timings of the NVIDIA driver. Only call it while that GPU drives the screen: it would wake it up.</summary>
        public INvidiaTimings NvidiaTimings()
        {
            if (ActivePanel()?.Gpu != "NVIDIA") throw new InvalidOperationException("The NVIDIA GPU does not drive the screen.");
            if (!readOnly && DisplayConfig.Read().Length != 1) throw new InvalidOperationException("Disconnect the other screens first.");
            return new Nvapi(Active().GdiName, readOnly);
        }

        public Signal ReadSignal() => Active()?.Signal ?? throw new InvalidOperationException("The laptop's screen is off.");

        /// <summary>"Dynamic refresh rate" of Windows is on: the signal is slower than the chosen rate while nothing moves.</summary>
        public bool IsDynamic() => Active(true)?.Dynamic == true;

        public int ChosenRate()
        {
            var path = Active(true) ?? throw new InvalidOperationException("The laptop's screen is off.");
            if (path.Dynamic) return (int)Math.Round(path.Signal.Hz);          // the mode of the desktop only tells the slow rate in this case
            var mode = new DevMode { Size = (short)Marshal.SizeOf(typeof(DevMode)) };
            if (!EnumDisplaySettingsEx(path.GdiName, InUse, ref mode, 0)) throw new InvalidOperationException("Windows did not tell the rate in use.");
            return mode.Frequency;
        }

        public IReadOnlyList<int> OfferedRates()
        {
            string name = Active()?.GdiName;
            return name == null ? new int[0] : Rates(name, 0).Union(Rates(name, AlsoHidden).Where(RefreshRates.Allowed)).OrderBy(hz => hz).ToArray();
        }

        public IReadOnlyList<int> HiddenRates()
        {
            string name = Active()?.GdiName;
            return name == null ? new int[0] : Rates(name, AlsoHidden).Except(Rates(name, 0)).OrderBy(hz => hz).ToArray();
        }

        private static int[] Rates(string gdiName, uint flags) => Modes(gdiName, flags).Select(mode => mode.Frequency).Distinct().ToArray();

        public void RefreshModes()
        {
            Writable();
            DisplayConfig.RefreshModes();
        }

        private static IEnumerable<DevMode> Modes(string gdiName, uint flags)
        {
            var mode = new DevMode { Size = (short)Marshal.SizeOf(typeof(DevMode)) };
            for (int i = 0; EnumDisplaySettingsEx(gdiName, i, ref mode, flags); i++)
                if (mode.Width == Width && mode.Height == Height && mode.BitsPerPixel == 32) yield return mode;
        }

        public void SetRate(int hz)
        {
            if (!RefreshRates.Allowed(hz)) throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz is never used on this panel.");
            Writable();
            string name = Active()?.GdiName ?? throw new InvalidOperationException("The laptop's screen is off.");
            DevMode mode = Modes(name, AlsoHidden).FirstOrDefault(m => m.Frequency == hz);
            if (mode.Frequency != hz) throw new InvalidOperationException($"Windows does not offer {hz} Hz.");
            Signal? kept = KeptByNvidia(hz);
            if (kept.HasValue) DisplayConfig.Choose(Active(), kept.Value);
            else ChangeRate(name, mode);

            bool chosen = false;
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(100);
                Signal now = Active()?.Signal ?? default;       // the signal may be slower with dynamic refresh rate, and its timing faster with variable refresh
                chosen = (Math.Abs(now.Hz - hz) < 0.5 || Math.Abs(now.TimingHz - hz) < 0.5) && ChosenRate() == hz;
                if (chosen && (!kept.HasValue || now.TotalHeight == kept.Value.TotalHeight)) return;
            }
            if (!chosen) throw new InvalidOperationException($"The screen did not change to {hz} Hz. It runs at {ReadSignal()}.");
            log($"{hz} Hz is chosen, but the driver does not use the fixed timing: {ReadSignal()}.");
        }

        /// <summary>
        /// Draws the desktop at a slower rate and keeps the signal, so the screen does not go dark as it does with SetRate. Windows then tells the slow
        /// rate as the chosen one.
        /// </summary>
        /// <returns>False when it is not possible. SetRate is the other way.</returns>
        public bool SlowDown(int hz)
        {
            if (!RefreshRates.Allowed(hz)) throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz is never used on this panel.");
            Writable();
            var path = Active(true) ?? throw new InvalidOperationException("The laptop's screen is off.");
            return path.Signal.TimingHz > hz + 0.5 && DisplayConfig.DrawAt(path, hz, false) && BecomesChosen(hz);
        }

        /// <summary>Draws the desktop at the rate of the signal again, after SlowDown.</summary>
        /// <param name="dynamic">With "dynamic refresh rate", when it was on before.</param>
        /// <returns>False when the signal has another rate by now. SetRate is the other way.</returns>
        public bool SpeedUp(int hz, bool dynamic)
        {
            Writable();
            var path = Active(true) ?? throw new InvalidOperationException("The laptop's screen is off.");
            return Math.Abs(path.Signal.TimingHz - hz) < 0.5 && DisplayConfig.DrawAt(path, 0, dynamic) && BecomesChosen(hz);
        }

        private bool BecomesChosen(int hz)
        {
            for (int i = 0; i < 30; i++)
            {
                if (ChosenRate() == hz) return true;
                Thread.Sleep(100);
            }
            return false;
        }

        /// <summary>The fixed timing that the NVIDIA driver keeps for a rate, or null when there is none or another GPU drives the screen.</summary>
        private Signal? KeptByNvidia(int hz)
        {
            if (ActivePanel()?.Gpu != "NVIDIA") return null;
            byte[] saved = new Nvapi(Active().GdiName, true).Saved().FirstOrDefault(timing => NvidiaTiming.Rate(timing) == hz);
            return saved == null ? (Signal?)null : NvidiaTiming.Describe(saved);
        }

        private static void ChangeRate(string name, DevMode mode)
        {
            mode.Fields = UseBits | UseWidth | UseHeight | UseFrequency;
            foreach (uint flags in new[] { OnlyTest, SaveInRegistry })
            {
                int result = ChangeDisplaySettingsEx(name, ref mode, IntPtr.Zero, flags, IntPtr.Zero);
                if (result != 0) throw new InvalidOperationException($"Windows did not accept {mode.Frequency} Hz (result {result}).");
            }
        }

        public byte[][] ReadOverride(string instanceId)
        {
            using (var key = Registry.LocalMachine.OpenSubKey(OverridePath(Known(instanceId))))
                return key?.GetValueNames().Where(name => int.TryParse(name, out _)).OrderBy(int.Parse).Select(name => key.GetValue(name) as byte[] ?? new byte[0]).ToArray();
        }

        public void WriteOverride(string instanceId, byte[][] blocks)
        {
            Writable();
            using (var parent = Registry.LocalMachine.OpenSubKey(ParametersPath(Known(instanceId)), true) ?? throw new InvalidOperationException("The screen is not in the registry."))
            using (var key = parent.CreateSubKey(OverrideKey))
                for (int i = 0; i < blocks.Length; i++) key.SetValue(i.ToString(), blocks[i], RegistryValueKind.Binary);
        }

        public void DeleteOverride(string instanceId)
        {
            Writable();
            using (var parent = Registry.LocalMachine.OpenSubKey(ParametersPath(Known(instanceId)), true))
                parent?.DeleteSubKeyTree(OverrideKey, false);
        }

        public void RestartGpu(string gpuId)
        {
            Writable();
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), $"/restart-device \"{gpuId}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(RestartSeconds * 1000)) throw new TimeoutException("The graphics driver did not restart in time.");
                log($"Restart of {gpuId}: exit code {process.ExitCode}. {output.Result.Trim()}");
                if (process.ExitCode != 0) throw new InvalidOperationException($"The graphics driver did not restart (exit code {process.ExitCode}).");
            }
        }

        private void Writable()
        {
            if (readOnly) throw new InvalidOperationException("Read only: changes are blocked in this session.");
        }

        /// <summary>No other device may ever be read or written by mistake.</summary>
        private static string Known(string instanceId) =>
            instanceId != null && instanceId.StartsWith($@"DISPLAY\{PanelEdid.HardwareId}\", StringComparison.OrdinalIgnoreCase) && instanceId.Count(c => c == '\\') == 2
                ? instanceId : throw new ArgumentException($"{instanceId} is not the laptop's panel.");

        private const uint OnlyTest = 2, SaveInRegistry = 1, AlsoHidden = 2;
        private const int InUse = -1;
        private const int UseBits = 0x40000, UseWidth = 0x80000, UseHeight = 0x100000, UseFrequency = 0x400000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, PositionX, PositionY, Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TrueTypeOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPixel, Width, Height, Flags, Frequency;
            public int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsEx(string device, int number, ref DevMode mode, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr window, uint flags, IntPtr parameter);
    }
}
