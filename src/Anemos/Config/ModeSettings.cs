using System;
using System.Linq;

namespace Anemos.Config
{
    public enum ModeId { Daily, Games, Maximum }

    public enum FanSetting { Target, Auto }

    /// <summary>
    /// The laptop's own mode, which decides how much power the CPU and the GPU share. The numbers are Acer's. Eco is the one that PredatorSense uses on battery. The window does not offer it until it is tested
    /// with the charger; a test configuration can still choose it.
    /// </summary>
    public enum LaptopMode { Quiet = 0, Balanced = 1, Performance = 4, Turbo = 5, Eco = 6 }

    /// <summary>Every editable value of one mode.</summary>
    public sealed class ModeSettings
    {
        public int SustainedWatts { get; set; }
        public int ShortWatts { get; set; }
        public int WindowSeconds { get; set; }
        public int TargetTemp { get; set; }
        public int ThermalLimit { get; set; }
        /// <summary>Fan boost that the mode always has, also when cool.</summary>
        public int BaseBoost { get; set; }
        public int MaxBoost { get; set; }
        public FanSetting Fans { get; set; }
        public LaptopMode Laptop { get; set; }
        /// <summary>The highest graphics clock of the NVIDIA GPU in MHz, or 0 for no limit. Only the user chooses one (docs/SAFETY.md).</summary>
        public int GpuClock { get; set; }
        /// <summary>
        /// The limit follows the temperature: <see cref="GpuClock"/> is then the lowest clock that it may reach.
        /// </summary>
        public bool GpuClockAuto { get; set; }

        public ModeSettings Clone() => (ModeSettings)MemberwiseClone();

        public bool SameAs(ModeSettings other) =>
            other != null && SustainedWatts == other.SustainedWatts && ShortWatts == other.ShortWatts &&
            WindowSeconds == other.WindowSeconds && TargetTemp == other.TargetTemp &&
            ThermalLimit == other.ThermalLimit && BaseBoost == other.BaseBoost && MaxBoost == other.MaxBoost && Fans == other.Fans &&
            Laptop == other.Laptop && GpuClock == other.GpuClock && GpuClockAuto == other.GpuClockAuto;

        public static ModeSettings Default(ModeId mode)
        {
            switch (mode)
            {
                case ModeId.Daily:
                    return new ModeSettings { SustainedWatts = 25, ShortWatts = 35, WindowSeconds = 8, TargetTemp = 72, ThermalLimit = 84, BaseBoost = 0, MaxBoost = 50, Laptop = LaptopMode.Quiet };
                case ModeId.Games:
                    return new ModeSettings { SustainedWatts = 35, ShortWatts = 50, WindowSeconds = 16, TargetTemp = 82, ThermalLimit = 92, BaseBoost = 15, MaxBoost = 60, Laptop = LaptopMode.Balanced };
                case ModeId.Maximum:
                    return new ModeSettings { SustainedWatts = 65, ShortWatts = 140, WindowSeconds = 56, TargetTemp = 85, ThermalLimit = 95, BaseBoost = 30, MaxBoost = 100, Laptop = LaptopMode.Turbo };
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }
    }

    /// <summary>Safe ranges from docs/DESIGN.md. Everything that reaches the hardware goes through Clamp.</summary>
    public static class Ranges
    {
        /// <summary>
        /// 15 W is the lowest sustained power that was tried: with a game running at it, Anemos still changed the limits in 17 to 26 s. Less was not
        /// measured, and a laptop that is too slow cannot raise its own limits (docs/DESIGN.md). The highest are the factory values in Balanced.
        /// </summary>
        public const int MinSustained = 15, MaxSustained = 65;
        public const int MinShort = 25, MaxShort = 140;
        public const int MinTarget = 65, MaxTarget = 85;
        public const int MinLimit = 78, MaxLimit = 97;
        public const int MinMargin = 8;
        public const int MinBoost = 20, MaxBoost = 100;
        public const int MinGpuClock = Hardware.GpuClockRule.MinMhz, MaxGpuClock = Hardware.GpuClockRule.MaxMhz, GpuClockStep = 50;

        /// <summary>Time windows the processor can encode, in whole seconds.</summary>
        public static readonly int[] Windows = { 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 28, 32, 40, 48, 56 };

        public static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

        public static ModeSettings Clamp(ModeSettings value)
        {
            var result = value.Clone();
            result.SustainedWatts = Clamp(value.SustainedWatts, MinSustained, MaxSustained);
            result.ShortWatts = Clamp(value.ShortWatts, Math.Max(MinShort, result.SustainedWatts), MaxShort);
            result.WindowSeconds = Windows.OrderBy(w => Math.Abs((long)w - value.WindowSeconds)).First();
            result.TargetTemp = Clamp(value.TargetTemp, MinTarget, MaxTarget);
            result.ThermalLimit = Clamp(value.ThermalLimit, MinLimit, MaxLimit);
            // Keep the margin by raising the limit first: a low limit is the dangerous side.
            result.ThermalLimit = Math.Min(MaxLimit, Math.Max(result.ThermalLimit, result.TargetTemp + MinMargin));
            result.TargetTemp = Math.Min(result.TargetTemp, result.ThermalLimit - MinMargin);
            result.MaxBoost = 5 * (Clamp(value.MaxBoost, MinBoost, MaxBoost) / 5);   // the fans move in steps of 5 %
            result.BaseBoost = 5 * (Clamp(value.BaseBoost, 0, result.MaxBoost) / 5);
            if (!Enum.IsDefined(typeof(FanSetting), value.Fans)) result.Fans = FanSetting.Target;
            if (!Enum.IsDefined(typeof(LaptopMode), value.Laptop)) result.Laptop = LaptopMode.Balanced;
            result.GpuClock = ClampGpuClock(value.GpuClock);
            // An automatic limit needs a lowest clock: without one, the mode has no limit.
            result.GpuClockAuto = value.GpuClockAuto && result.GpuClock > 0;
            return result;
        }

        /// <summary>0 or less is no limit. Anything else goes into the range, in steps of 50 MHz.</summary>
        public static int ClampGpuClock(int mhz) =>
            mhz <= 0 ? 0 : GpuClockStep * ((Clamp(mhz, MinGpuClock, MaxGpuClock) + GpuClockStep / 2) / GpuClockStep);
    }
}
