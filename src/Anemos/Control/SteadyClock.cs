using System;
using System.Diagnostics;

namespace Anemos.Control
{
    /// <summary>
    /// The time for everything that waits or runs out. The clock of Windows is not good for that: it can be corrected, and a step back would leave the fans without
    /// checks for as long as the step. This one starts with the time of Windows and then only counts. It includes the time asleep, so a long gap still shows a sleep.
    /// Only for differences: a time for the user comes from Windows.
    /// </summary>
    internal static class SteadyClock
    {
        private static readonly DateTime Origin = DateTime.Now;
        private static readonly Stopwatch Count = Stopwatch.StartNew();

        public static DateTime Now => Origin + Count.Elapsed;
    }
}
