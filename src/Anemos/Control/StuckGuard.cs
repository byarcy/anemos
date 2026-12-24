namespace Anemos.Control
{
    /// <summary>
    /// Detects the CPU being held at its thermal limit. "Limited" means it is slowing down now. "Stuck" means
    /// it has been there for a minute while doing little work, as with the 65 C limit that made the laptop unusable.
    /// Only when the fans are already at full speed and the NVIDIA GPU sleeps: before that, more air can still help, and
    /// with the GPU awake the heat comes from it. A game in Daily can look like little work (a few slow cores), and the limit
    /// would go up without need.
    /// </summary>
    public sealed class StuckGuard
    {
        public const int RaiseBy = 5;
        private const double LimitedSeconds = 5, StuckSeconds = 60;
        private const double LowLoad = 30;      // % of processor utility

        private double atLimit, stuck;

        public bool Limited => atLimit >= LimitedSeconds;

        /// <param name="load">
        /// Processor utility in percent, or null when unknown. It counts the clock speed too, so a CPU that is
        /// busy at minimum speed still shows a low value.
        /// </param>
        /// <returns>True once when the limit must go up.</returns>
        /// <param name="fansAtFull">The fans already turn at 100 %.</param>
        /// <param name="gpuAwake">The NVIDIA GPU is awake, as in a game: Acer's sensor reads more than 0.</param>
        public bool Step(int cpu, int limit, double? load, double seconds, bool fansAtFull, bool gpuAwake)
        {
            bool near = cpu >= limit - 1;
            atLimit = near ? atLimit + seconds : 0;
            if (!near || load >= LowLoad || !fansAtFull || gpuAwake) stuck = 0;
            else if (load != null) stuck += seconds;        // an unknown load proves nothing
            if (stuck < StuckSeconds) return false;
            stuck = 0;
            return true;
        }

        public void Reset() => atLimit = stuck = 0;
    }
}
