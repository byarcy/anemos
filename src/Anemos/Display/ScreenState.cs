using System;
using System.Collections.Generic;
using System.Linq;

namespace Anemos.Display
{
    /// <summary>What a window or a menu needs to know about the screen at one moment. Reading it changes nothing.</summary>
    public sealed class ScreenState
    {
        /// <summary>"Intel", "NVIDIA" or "unknown GPU".</summary>
        public string Gpu { get; internal set; }

        public int Chosen { get; internal set; }

        /// <summary>"Dynamic refresh rate" of Windows is on. Choosing a rate turns it off.</summary>
        public bool Dynamic { get; internal set; }

        /// <summary>Rates that can be chosen now, from slow to fast.</summary>
        public IReadOnlyList<int> Offered { get; internal set; }

        /// <summary>Rates that can be added now. On the Intel GPU the added ones must be removed first.</summary>
        public IReadOnlyList<int> Missing { get; internal set; }

        /// <summary>
        /// The desktop can slow down while the signal stays, so the screen does not go dark. Intel's driver changes the signal anyway, and the screen
        /// is dark for 1.3 s each time.
        /// </summary>
        public bool SlowsDownSmoothly => Gpu == "NVIDIA";

        /// <summary>There are added rates on this GPU.</summary>
        public bool CanRemove { get; internal set; }

        /// <summary>One line for the answer of the screen process.</summary>
        internal string ToLine() => $"{Gpu}|{Chosen}|{(Dynamic ? 1 : 0)}|{(CanRemove ? 1 : 0)}|{string.Join(",", Offered)}|{string.Join(",", Missing)}";

        /// <summary>The state in such a line, or null when it is empty.</summary>
        internal static ScreenState Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            string[] parts = line.Split('|');
            if (parts.Length != 6) throw new FormatException("The answer about the screen is not complete.");
            int[] Numbers(string list) => list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            return new ScreenState { Gpu = parts[0], Chosen = int.Parse(parts[1]), Dynamic = parts[2] == "1", CanRemove = parts[3] == "1", Offered = Numbers(parts[4]), Missing = Numbers(parts[5]) };
        }

        /// <summary>Null when the laptop's screen is off.</summary>
        /// <param name="nvidia">Only called while the NVIDIA GPU drives the screen.</param>
        public static ScreenState Read(IScreen screen, Func<INvidiaTimings> nvidia)
        {
            Panel panel = screen.ActivePanel();
            if (panel == null) return null;
            int[] known = RefreshRates.Standard.Concat(RefreshRates.Optional).OrderBy(hz => hz).ToArray();
            var state = new ScreenState { Gpu = panel.Gpu, Chosen = screen.ChosenRate(), Dynamic = screen.IsDynamic(), Offered = screen.OfferedRates(), Missing = new int[0] };
            if (panel.Gpu == "NVIDIA")
            {
                int[] added = nvidia().Saved().Select(NvidiaTiming.Rate).Where(hz => hz != 0).ToArray();
                state.CanRemove = added.Length > 0;
                state.Missing = known.Except(added).ToArray();
            }
            else if (panel.Gpu == "Intel")
            {
                state.CanRemove = screen.ReadOverride(panel.InstanceId) != null;
                if (!state.CanRemove) state.Missing = known;
            }
            return state;
        }
    }
}
