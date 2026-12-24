using System;

namespace Anemos.Control
{
    /// <summary>
    /// The number on the screen: it goes up at once and comes down little by little. The processor really cools by several degrees in a
    /// second, for example when the mode changes. The fans, the protections and the activity log use the direct reading.
    /// </summary>
    public sealed class SteadyTemperature
    {
        /// <summary>Degrees per second, at most, when it falls. 1 looks too slow.</summary>
        public const double Fall = 3;
        private const int LongGap = 10;

        private double shown;
        private DateTime last;

        /// <summary>
        /// Takes a reading and returns the number to show, which is never under the reading. 0 (asleep or unknown) is shown at once,
        /// and so is the first reading after it.
        /// </summary>
        public int Add(int value, DateTime now)
        {
            double since = (now - last).TotalSeconds;
            last = now;
            bool gap = since < 0 || since > LongGap;        // the laptop slept, or there was no reading for a while
            shown = value <= 0 ? 0 : gap ? value : Math.Max(value, shown - Fall * since);
            return (int)Math.Round(shown);
        }
    }
}
