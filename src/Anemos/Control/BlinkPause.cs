using System;
using System.Diagnostics;
using System.Threading;

namespace Anemos.Control
{
    /// <summary>
    /// Keeps the CPU limits apart from the lights. The keyboard blinks for about two seconds each time the laptop's own mode is written, and the lights of
    /// Anemos go three seconds after it (<see cref="LightControl"/>). The moving lights stopped once for an unknown reason, so XTU writes nothing
    /// in those two moments, and the laptop's mode is not written while XTU writes (docs/HARDWARE.md). It is a precaution: XTU does not talk to the lighting chip.
    /// </summary>
    internal sealed class BlinkPause
    {
        public static readonly TimeSpan Blink = TimeSpan.FromSeconds(2.25);
        public static readonly TimeSpan BeforeLights = LightControl.BlinkTime - TimeSpan.FromSeconds(0.25), AfterLights = LightControl.BlinkTime + TimeSpan.FromSeconds(0.75);

        private readonly object gate = new object();
        /// <summary>From its answer XTU needs 0.2 to 0.35 s to write.</summary>
        public static readonly TimeSpan LongestWrite = TimeSpan.FromSeconds(1);

        private long blinked, began;        // 0: not yet
        private bool writing;

        /// <summary>The laptop's own mode was just written.</summary>
        public void Start()
        {
            lock (gate) blinked = Stopwatch.GetTimestamp();
        }

        /// <summary>The laptop's own mode is about to be written: waits for a write of XTU that has already begun, and allows no other.</summary>
        /// <returns>False when XTU did not say in time that it ended.</returns>
        public bool BeforeBlink()
        {
            lock (gate)
            {
                for (TimeSpan left; writing && (left = LongestWrite - Since(began)) > TimeSpan.Zero;) Monitor.Wait(gate, left);
                blinked = Stopwatch.GetTimestamp();
                return !writing;
            }
        }

        /// <summary>How long the CPU limits still have to wait.</summary>
        public TimeSpan Left
        {
            get { lock (gate) return blinked == 0 ? TimeSpan.Zero : LeftAfter(Since(blinked)); }
        }

        private static TimeSpan Since(long moment) => TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - moment) / (double)Stopwatch.Frequency);

        /// <summary>XTU wants to write. Zero: it can, and the laptop's mode waits until <see cref="Written"/>. Otherwise it has to ask again after this time.</summary>
        public TimeSpan BeginWrite()
        {
            lock (gate)
            {
                var left = Left;
                if (left <= TimeSpan.Zero) { writing = true; began = Stopwatch.GetTimestamp(); }
                return left;
            }
        }

        /// <summary>XTU has written, or will not do it.</summary>
        public void Written()
        {
            lock (gate)
            {
                writing = false;
                Monitor.PulseAll(gate);
            }
        }

        internal static TimeSpan LeftAfter(TimeSpan since) =>
            since < Blink ? Blink - since : since >= BeforeLights && since < AfterLights ? AfterLights - since : TimeSpan.Zero;
    }
}