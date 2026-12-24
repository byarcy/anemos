using System;

namespace Anemos.Control
{
    /// <summary>
    /// What the whole laptop uses. On battery, the battery measures it. With the charger nothing does: the processor and a busy NVIDIA GPU measure themselves,
    /// and the rest is an estimate from the readings on battery (docs/HARDWARE.md).
    /// </summary>
    public sealed class PowerUse
    {
        /// <summary>The screen, the memory, the disk and the fans in light use.</summary>
        internal const double RestWatts = 9;
        /// <summary>An NVIDIA GPU that is awake but has nothing to do.</summary>
        internal const double IdleGpuWatts = 14;
        /// <summary>With less load the GPU may be about to sleep, so nobody asks it.</summary>
        internal const double BusyLoad = 5;

        public double Total { get; private set; }
        public bool Measured { get; private set; }
        public double Cpu { get; private set; }
        /// <summary>0 while the GPU sleeps.</summary>
        public double Gpu { get; private set; }
        public bool GpuMeasured { get; private set; }
        public double Rest { get; private set; }

        /// <summary>Null when the parts are not known, as in the first seconds of a game.</summary>
        public static PowerUse Of(HistoryPoint point)
        {
            if (!(point?.CpuWatts is double cpu)) return null;
            bool asleep = point.Gpu == null;
            double? gpu = asleep ? 0 : point.GpuWatts ?? (point.GpuLoad < BusyLoad ? IdleGpuWatts : (double?)null);
            var use = new PowerUse { Cpu = cpu, Gpu = gpu ?? 0, GpuMeasured = !asleep && point.GpuWatts != null };
            if (point.Plugged == false && point.BatteryWatts < 0)
            {
                use.Measured = true;
                use.Total = -point.BatteryWatts.Value;
                if (gpu == null) use.Gpu = Math.Max(0, use.Total - cpu - RestWatts);
                use.Rest = Math.Max(0, use.Total - cpu - use.Gpu);
                return use;
            }
            if (gpu == null || point.Plugged == false) return null;
            use.Rest = RestWatts;
            use.Total = cpu + use.Gpu + RestWatts;
            return use;
        }
    }
}
