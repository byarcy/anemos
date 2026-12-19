using System;
using System.Collections.Generic;

namespace Anemos.Display
{
    /// <summary>The laptop's panel as one GPU sees it. Each GPU has its own copy of the registry values.</summary>
    public sealed class Panel
    {
        /// <summary>For example DISPLAY\SDC41AB\4&amp;1a2b3c4&amp;1&amp;UID1234567.</summary>
        public string InstanceId { get; set; }

        /// <summary>Device that drives the screen, for example PCI\VEN_8086&amp;DEV_7D67...</summary>
        public string GpuId { get; set; }

        /// <summary>The EDID that Windows uses now. It includes the added rates when there are any.</summary>
        public byte[] Edid { get; set; }

        public string Gpu =>
            GpuId == null ? "unknown GPU" :
            GpuId.IndexOf("VEN_8086", StringComparison.OrdinalIgnoreCase) >= 0 ? "Intel" :
            GpuId.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0 ? "NVIDIA" : "unknown GPU";
    }

    /// <summary>The signal that the GPU really sends, not the rate of the desktop.</summary>
    public struct Signal
    {
        public int Width, Height, TotalWidth, TotalHeight;
        public double ClockHz, Hz;

        /// <summary>
        /// Rate of the timing itself. It is higher than Hz when the driver keeps a fast timing and slows it down with variable refresh,
        /// as NVIDIA does at 100 and 120 Hz.
        /// </summary>
        public double TimingHz => TotalWidth > 0 && TotalHeight > 0 ? ClockHz / ((double)TotalWidth * TotalHeight) : 0;

        public override string ToString() => $"{Width}x{Height} at {Hz:0.###} Hz ({ClockHz / 1000:0} kHz, {TotalWidth}x{TotalHeight})" +
            (Math.Abs(TimingHz - Hz) > 0.5 ? $", with variable refresh over a timing of {TimingHz:0.###} Hz" : "");
    }

    /// <summary>Everything that touches Windows. Tests replace it with a simulated one.</summary>
    public interface IScreen
    {
        /// <summary>The panel on the GPU that drives it now, or null when it is off.</summary>
        Panel ActivePanel();

        /// <summary>The signal at this moment. With dynamic refresh rate it is slower than the chosen rate while nothing moves.</summary>
        Signal ReadSignal();

        /// <summary>The rate that is chosen in Windows.</summary>
        int ChosenRate();

        /// <summary>"Dynamic refresh rate" of Windows is on.</summary>
        bool IsDynamic();

        /// <summary>
        /// Rates that can be chosen at 2560x1600, from slow to fast: the ones that Windows offers, and the allowed ones that the driver has and
        /// Windows only hides.
        /// </summary>
        IReadOnlyList<int> OfferedRates();

        /// <summary>Rates that the driver has at 2560x1600 and Windows does not offer, because it thinks that the panel cannot show them.</summary>
        IReadOnlyList<int> HiddenRates();

        /// <summary>Asks Windows to read the driver's list of modes again. The mode in use stays the same.</summary>
        void RefreshModes();

        /// <summary>Changes to one of the offered rates, and checks the real signal.</summary>
        void SetRate(int hz);

        /// <summary>The blocks of the override, or null when there is none.</summary>
        byte[][] ReadOverride(string instanceId);

        void WriteOverride(string instanceId, byte[][] blocks);

        void DeleteOverride(string instanceId);

        /// <summary>Restarts the driver of the GPU. The screen goes black for a moment.</summary>
        void RestartGpu(string gpuId);
    }

    /// <summary>Removes the added rates by itself if nobody confirms them, also when this program is no longer running.</summary>
    public interface IUndoTask
    {
        bool Armed { get; }

        /// <summary>Undo after this time, and also when Windows starts if that comes first.</summary>
        void ArmNow(Panel panel, TimeSpan wait);

        /// <summary>Undo this time after the next start of Windows.</summary>
        void ArmNextStart(Panel panel, TimeSpan wait);

        void Disarm();
    }
}
