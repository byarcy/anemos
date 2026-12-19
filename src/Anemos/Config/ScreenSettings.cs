using Anemos.Display;

namespace Anemos.Config
{
    /// <summary>What Anemos remembers about the screen. The default leaves it as it is.</summary>
    public sealed class ScreenSettings
    {
        public bool SlowOnBattery { get; set; }

        /// <summary>The rate to return to when the laptop is plugged in, or 0 when Anemos did not change it.</summary>
        public int RateBefore { get; set; }

        /// <summary>"Dynamic refresh rate" was on at that rate.</summary>
        public bool DynamicBefore { get; set; }

        public bool SameAs(ScreenSettings other) => SlowOnBattery == other.SlowOnBattery && RateBefore == other.RateBefore && DynamicBefore == other.DynamicBefore;

        /// <summary>A copy. A rate that can never be the way back is forgotten.</summary>
        public ScreenSettings Clean()
        {
            bool valid = RefreshRates.Allowed(RateBefore) && RateBefore != BatteryRate.Hz;
            return new ScreenSettings { SlowOnBattery = SlowOnBattery, RateBefore = valid ? RateBefore : 0, DynamicBefore = valid && DynamicBefore };
        }
    }
}
