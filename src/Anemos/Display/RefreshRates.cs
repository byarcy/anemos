using System;
using System.Collections.Generic;
using System.Linq;

namespace Anemos.Display
{
    /// <summary>The refresh rates that can be added. The panel's own range is 60 to 240 Hz.</summary>
    public static class RefreshRates
    {
        public const int Min = 60, Max = 240, Factory = 240;
        public static readonly IReadOnlyList<int> Standard = new[] { 60, 120, 165 };
        public static readonly IReadOnlyList<int> Optional = new[] { 75, 100, 144 };

        /// <summary>Only the factory rate and the known ones. Windows would also accept others that the panel is not made for, such as 48 Hz.</summary>
        public static bool Allowed(int hz) => hz == Factory || Standard.Contains(hz) || Optional.Contains(hz);

        /// <summary>Sorted and without repetitions. Throws if a rate is not one of the known ones.</summary>
        public static int[] Check(IEnumerable<int> rates)
        {
            int[] wanted = rates.Where(hz => hz != Factory).Distinct().OrderBy(hz => hz).ToArray();
            foreach (int hz in wanted)
                if (!Allowed(hz)) throw new ArgumentOutOfRangeException(nameof(rates), $"{hz} Hz is not one of the rates that can be added.");
            return wanted.Length > 0 ? wanted : throw new ArgumentException("No rate to add.", nameof(rates));
        }
    }
}
