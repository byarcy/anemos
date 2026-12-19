using System;

namespace Anemos.Control
{
    /// <summary>
    /// Notices a CPU temperature that no longer moves. The laptop can keep answering 25 C with a warm CPU, and then its fans almost stop.
    /// A real one can stay the same for minutes when the CPU does the same work all the time, so the power is the evidence: in 7400 recorded
    /// readings no temperature stayed still for more than 90 seconds while the power of the CPU changed by 4 W (docs/HARDWARE.md).
    /// Pure calculation: no hardware, no clock.
    /// </summary>
    public sealed class FrozenSensor
    {
        private const double PowerChange = 4;       // W, between averages
        private const int NearLimit = 2;            // C: the processor itself keeps its temperature still at its limit
        private const int Moved = 2;                // C: the sensor works again

        private readonly double stillSeconds, averageSeconds;
        private double still, energy, measured;

        public FrozenSensor(double stillSeconds = 150, double averageSeconds = 9)
        {
            this.stillSeconds = stillSeconds;
            this.averageSeconds = averageSeconds;
        }

        public bool Stuck { get; private set; }

        /// <summary>The temperature that does not move.</summary>
        public int Value { get; private set; }

        /// <summary>The lowest and the highest power, in W, while the temperature was the same.</summary>
        public double Lowest { get; private set; }
        public double Highest { get; private set; }

        /// <param name="cpu">CPU temperature, already validated.</param>
        /// <param name="watts">Average power of the CPU since the previous call, or null when unknown: then there is no evidence.</param>
        /// <param name="limit">Temperature limit of the CPU.</param>
        public void Step(int cpu, double? watts, double seconds, int limit)
        {
            if (Stuck && Math.Abs(cpu - Value) < Moved) return;
            if (Stuck || cpu != Value || cpu >= limit - NearLimit)
            {
                Value = cpu;
                Forget();
                return;
            }
            still += seconds;
            if (watts == null) return;
            energy += watts.Value * seconds;
            measured += seconds;
            if (measured < averageSeconds) return;
            double average = energy / measured;
            energy = measured = 0;
            Lowest = Math.Min(Lowest, average);
            Highest = Math.Max(Highest, average);
            Stuck = still >= stillSeconds && Highest - Lowest >= PowerChange;
        }

        /// <summary>Starts over, also after sleep.</summary>
        public void Forget()
        {
            Stuck = false;
            still = energy = measured = 0;
            Lowest = double.MaxValue;
            Highest = 0;
        }
    }
}
