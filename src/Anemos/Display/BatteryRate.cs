using System;
using System.Linq;

namespace Anemos.Display
{
    /// <summary>
    /// The option "60 Hz on battery". It only acts when the power source changes, so a rate chosen by hand stays. When the laptop
    /// is plugged in again, it returns to the rate that was there before. It does nothing where the screen would go dark for it.
    /// </summary>
    public sealed class BatteryRate
    {
        public const int Hz = RefreshRates.Min;
        // From these the NVIDIA driver keeps the signal and only slows the desktop down. From 75, 100 and 240 Hz it changes the signal, and the screen goes dark.
        private static readonly int[] Smooth = { 120, 144, 165 };
        private bool? battery;

        /// <param name="before">The rate to return to, kept from the last time that the program ran, or 0.</param>
        /// <param name="dynamicBefore">"Dynamic refresh rate" was on at that rate.</param>
        public BatteryRate(bool enabled, int before, bool dynamicBefore)
        {
            Enabled = enabled;
            Before = before;
            DynamicBefore = dynamicBefore;
        }

        public bool Enabled { get; private set; }

        /// <summary>The screen does not go dark when the desktop slows down from this rate (measured, docs/HARDWARE.md).</summary>
        public static bool IsSmoothFrom(int hz) => Array.IndexOf(Smooth, hz) >= 0;

        /// <summary>The rate to return to when the laptop is plugged in, or 0 when this option did not change it.</summary>
        public int Before { get; private set; }

        /// <summary>"Dynamic refresh rate" was on before the last change, so it must be turned on again.</summary>
        public bool DynamicBefore { get; private set; }

        /// <summary>The present power source counts as a new one, so the option works at once.</summary>
        public void Enable(bool enabled)
        {
            Enabled = enabled;
            battery = null;
        }

        /// <summary>The rate to change to now, or 0 to leave the screen as it is.</summary>
        public int Next(bool onBattery, ScreenState now)
        {
            if (!now.SlowsDownSmoothly) return 0;       // the way back stays, for when the other GPU drives the screen again
            bool changed = battery != onBattery;
            battery = onBattery;
            if (Enabled && onBattery)
            {
                if (!changed || now.Chosen == Hz || !now.Offered.Contains(Hz) || !IsSmoothFrom(now.Chosen)) return 0;         // at 60 Hz, a rate kept from an earlier start is still the way back
                Before = now.Chosen;
                DynamicBefore = now.Dynamic;
                return Hz;
            }
            int back = Before;
            Before = 0;
            return back != 0 && now.Chosen == Hz && now.Offered.Contains(back) ? back : 0;
        }
    }
}
