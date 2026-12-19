using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Anemos.Hardware
{
    /// <summary>
    /// Leaves time between the messages of the lighting chip. When the message of another light comes right behind, the chip often loses the
    /// one of the keyboard and still reports success (docs/HARDWARE.md).
    /// </summary>
    public sealed class LightPacer
    {
        /// <summary>Tested on the laptop. Shorter times were not.</summary>
        public const int GapMilliseconds = 100;

        private readonly Stopwatch sinceLast = new Stopwatch();

        /// <summary>
        /// Writes the messages one by one. When newer ones are waiting it leaves out the lights that are still to be written, because the newer
        /// messages bring them too. The zones of the keyboard always go together. Returns how many it wrote.
        /// </summary>
        public int Send(IReadOnlyList<byte[]> reports, Action<byte[]> write, Func<bool> outdated)
        {
            for (int i = 0; i < reports.Count; i++)
            {
                if (sinceLast.IsRunning)
                    for (long left; (left = GapMilliseconds - sinceLast.ElapsedMilliseconds) > 0;) Thread.Sleep((int)left);
                if (i > 0 && reports[i][1] != reports[i - 1][1] && outdated != null && outdated()) return i;
                try { write(reports[i]); }
                finally { sinceLast.Restart(); }
            }
            return reports.Count;
        }
    }
}
