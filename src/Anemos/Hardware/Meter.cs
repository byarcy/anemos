using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Anemos.Hardware
{
    /// <summary>A performance counter of Windows. Each reading is the average since the one before, so every user needs a meter of its own.</summary>
    internal sealed class Meter : IDisposable
    {
        private volatile PerformanceCounter counter;

        /// <summary>
        /// Processor utility in percent. Unlike plain CPU usage it counts the clock speed, so a processor
        /// that is busy at its minimum speed shows a low value.
        /// </summary>
        public static Meter Load(Action<string> log) => new Meter("Processor Information", "% Processor Utility", "_Total", "processor load", log);

        /// <summary>Power of the whole processor in mW, as it measures itself.</summary>
        public static Meter CpuPower(Action<string> log) => new Meter("Energy Meter", "Power", "RAPL_Package0_PKG", "processor power", log);

        // Opening a counter can take seconds, so it must not delay the fans.
        private Meter(string category, string name, string instance, string what, Action<string> log) => Task.Run(() =>
        {
            try
            {
                var opened = new PerformanceCounter(category, name, instance, true);
                opened.NextValue();     // the first value is always 0
                counter = opened;
            }
            catch (Exception error) { log($"The {what} is not available: {error.Message}"); }
        });

        public double? Read()
        {
            try { return counter?.NextValue(); }
            catch (Exception) { return null; }
        }

        public void Dispose() => counter?.Dispose();
    }
}
