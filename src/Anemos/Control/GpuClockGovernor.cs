using System;
using Anemos.Config;

namespace Anemos.Control
{
    /// <summary>
    /// The automatic GPU clock limit of a mode: the step after the fans. When the fans are at their noise ceiling, the GPU is busy and the
    /// laptop is still above the target, it lowers the top clock of the GPU, never under the lowest clock that the user chose. When there
    /// is room again, it raises it, and past the highest limit it removes it. Pure calculation, like <see cref="FanController"/>.
    /// The temperature is the same as the fans': the hotter of the CPU and the GPU, with the GPU's target capped.
    /// </summary>
    public sealed class GpuClockGovernor
    {
        /// <summary>Seconds between two decisions: each limit is checked 10 s after it is set.</summary>
        public const double DecideSeconds = 15;
        private const double TimeConstant = 30;     // seconds, as the fans' filter
        private const double LowerAbove = 1;        // C above the target, with the fans at the ceiling
        private const double RaiseBelow = 2, FastRaiseBelow = 5;    // C below the target
        private const int Headroom = 15;            // % under the fans' ceiling that counts as room
        private const int MaxStepsDown = 4;

        private readonly int target, lowest;
        private bool started;
        private double error, sinceDecision;

        /// <param name="lowest">The lowest clock that the user chose for the mode, in MHz.</param>
        public GpuClockGovernor(int target, int lowest)
        {
            this.target = target;
            this.lowest = Ranges.ClampGpuClock(lowest) > 0 ? Ranges.ClampGpuClock(lowest) : Ranges.MinGpuClock;
        }

        public bool Matches(int otherTarget, int otherLowest) => target == otherTarget && lowest == Ranges.ClampGpuClock(otherLowest);

        /// <summary>The limit in MHz, or 0 for none.</summary>
        public int Limit { get; private set; }

        /// <summary>The filtered distance to the target, in C. Positive is hotter.</summary>
        public double Error => error;

        /// <param name="cpu">CPU temperature.</param>
        /// <param name="gpu">GPU temperature, or 0 while it sleeps.</param>
        /// <param name="boost">The fans' boost now, and their noise ceiling in this mode.</param>
        /// <param name="gpuBusy">A recent reading showed the GPU at 50 % load or more.</param>
        /// <param name="clock">The last graphics clock read, or 0: where the first limit starts.</param>
        public int Step(double cpu, double gpu, double seconds, int boost, int ceiling, bool gpuBusy, int clock)
        {
            double raw = cpu - target;
            if (gpu > 0) raw = Math.Max(raw, gpu - Math.Min(target, FanController.GpuTargetCap));
            double dt = Math.Max(0, Math.Min(seconds, 2 * FanController.StepSeconds));
            if (!started) { started = true; error = raw; }
            else error += (1 - Math.Exp(-dt / TimeConstant)) * (raw - error);

            sinceDecision += dt;
            if (sinceDecision < DecideSeconds) return Limit;
            sinceDecision = 0;

            if (boost >= ceiling && error > LowerAbove && gpuBusy)
            {
                // Bigger steps when far from the target: 50 MHz for each 1.5 C, up to 200 MHz.
                int step = Ranges.GpuClockStep * Ranges.Clamp((int)Math.Ceiling(error / 1.5), 1, MaxStepsDown);
                int from = Limit > 0 ? Limit : clock > 0 ? Math.Min(Ranges.MaxGpuClock + step, Down(clock)) : Ranges.MaxGpuClock + step;
                Limit = Math.Max(lowest, Math.Min(Ranges.MaxGpuClock, from - step));
            }
            else if (Limit > 0 && (error < -RaiseBelow || (boost <= ceiling - Headroom && error < 0)))
            {
                // An idle or sleeping GPU does not need the limit: it goes faster then.
                Limit += error < -FastRaiseBelow || !gpuBusy ? 2 * Ranges.GpuClockStep : Ranges.GpuClockStep;
                if (Limit > Ranges.MaxGpuClock) Limit = 0;
            }
            return Limit;
        }

        private static int Down(int mhz) => Ranges.GpuClockStep * (mhz / Ranges.GpuClockStep);
    }
}
