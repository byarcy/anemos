using System;

namespace Anemos.Control
{
    /// <summary>
    /// The noise of the fans in dB, calculated from their speed: the laptop has no meter for it. Four measurements with a phone fit the usual law of
    /// fans, 60 dB for ten times the speed, within 0.5 dB (docs/HARDWARE.md). The phone was not calibrated, so the differences are better than the number.
    /// </summary>
    public static class Noise
    {
        /// <summary>The fastest speed seen on this laptop.</summary>
        public const int FullSpeed = 6830;
        /// <summary>The factory speed of a cool laptop and of one under load, from the activity log.</summary>
        internal const int FactoryCool = 1800, FactoryHot = 3170;
        /// <summary>Under this, the room is usually louder than the fans.</summary>
        public const int Quietest = 25;
        private const double KnownSpeed = 2700, KnownNoise = 35;

        /// <summary>Null when no speed is known. Never less than <see cref="Quietest"/>.</summary>
        public static int? Of(int cpuFan, int gpuFan)
        {
            if (cpuFan < 0 || gpuFan < 0) return null;
            // Both fans were turning at about the same speed, so each one makes half of the sound power.
            double power = (Math.Pow(cpuFan / KnownSpeed, 6) + Math.Pow(gpuFan / KnownSpeed, 6)) / 2;
            return power <= 0 ? Quietest : (int)Math.Round(Math.Max(Quietest, KnownNoise + 10 * Math.Log10(power)));
        }

        /// <summary>With an extra speed in percent, in a cool laptop or in one under load.</summary>
        public static int WithExtra(int percent, bool underLoad)
        {
            int factory = underLoad ? FactoryHot : FactoryCool, speed = factory + (FullSpeed - factory) * percent / 100;
            return Of(speed, speed).Value;
        }

        public static string Describe(int noise) =>
            noise < 30 ? "almost silent" : noise < 38 ? "quiet" : noise < 46 ? "noticeable" : noise < 54 ? "loud" : "very loud";

        public static string Text(int noise) => noise <= Quietest ? $"under {Quietest + 1} dB" : $"about {noise} dB";
    }
}
