using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Anemos.Display
{
    /// <summary>The custom timings of the NVIDIA driver, as NV_CUSTOM_DISPLAY blocks. Tests replace it with a simulated one.</summary>
    public interface INvidiaTimings
    {
        /// <summary>The timing of 2560x1600 at 240 Hz (NV_TIMING).</summary>
        byte[] FactoryTiming();

        IReadOnlyList<byte[]> Saved();

        /// <summary>Shows a timing without keeping it.</summary>
        void Try(byte[] custom);

        /// <summary>Keeps the timing that is being tried.</summary>
        void Save();

        /// <summary>Ends the trial.</summary>
        void Revert();

        void Delete(byte[] saved);
    }

    /// <summary>
    /// Adds and removes refresh rates on the NVIDIA GPU, which ignores the registry key that the Intel one obeys. The driver keeps them itself.
    /// </summary>
    /// <remarks>
    /// There is no undo task here, because the dangerous part does not exist: the driver does not restart, adding a rate does not choose it, and
    /// Windows keeps its saved mode, so a restart always returns to it. Each rate has to be on the screen for a moment before it can be kept.
    /// </remarks>
    public sealed class NvidiaChanger
    {
        /// <summary>Longer than on the Intel GPU: the screen is already back at its own rate, so nobody can be left with a dark one.</summary>
        public static readonly TimeSpan QuestionTime = TimeSpan.FromMinutes(5);

        private const int Calm = 1500, Again = 2000;

        private readonly IScreen screen;
        private readonly INvidiaTimings nvidia;
        private readonly Action<string> log;
        private readonly Action<int> sleep;

        public NvidiaChanger(IScreen screen, INvidiaTimings nvidia, Action<string> log, Action<int> sleep = null)
        {
            this.screen = screen;
            this.nvidia = nvidia;
            this.log = log;
            this.sleep = sleep ?? Thread.Sleep;
        }

        /// <summary>The rates that were added to the driver with these timings.</summary>
        public int[] Added() => nvidia.Saved().Select(NvidiaTiming.Rate).Where(hz => hz != 0).OrderBy(hz => hz).ToArray();

        /// <summary>Adds rates to the ones that were added before. If something fails, only the new ones are removed.</summary>
        /// <param name="keep">Asks "Keep these rates?" with the rates that are missing. Must answer false when nobody answers.</param>
        /// <returns>True when the rates stay, false when they were removed again.</returns>
        public bool Add(IEnumerable<int> rates, Func<IReadOnlyList<int>, bool> keep)
        {
            CheckPanel();
            int[] wanted = RefreshRates.Check(rates).Except(Added()).ToArray(), own = wanted.Intersect(screen.OfferedRates()).ToArray();
            if (wanted.Length == 0) throw new InvalidOperationException("The NVIDIA driver already keeps every asked rate.");
            try
            {
                FromFactory(() => Save(wanted, own));
                if (!Added().Intersect(wanted).Any()) throw new InvalidOperationException("The driver kept none of the rates.");
                int[] missing = NotListed(wanted);
                if (missing.Length > 0)
                {
                    log("Asking Windows to read the list of modes again.");
                    screen.RefreshModes();
                    missing = NotListed(wanted);
                }
                int[] hidden = wanted.Intersect(screen.HiddenRates()).ToArray();
                if (hidden.Length > 0) log($"Windows hides {string.Join(", ", hidden)} Hz in its own list, but accepts them.");
                log(missing.Length == 0 ? "Every rate can be chosen." : $"Windows does not offer {string.Join(", ", missing)} Hz.");
                if (keep(missing))
                {
                    log("The rates were confirmed.");
                    return true;
                }
                log("The rates were not confirmed.");
            }
            catch (Exception error)
            {
                log($"ERROR while adding the rates: {error.Message}");
                DeleteAdded(wanted);
                throw;
            }
            DeleteAdded(wanted);
            return false;
        }

        private int[] NotListed(int[] wanted)
        {
            int[] missing = wanted;
            for (int i = 0; i < 3 && missing.Length > 0; i++)
            {
                sleep(Calm);
                missing = wanted.Except(Added().Intersect(screen.OfferedRates())).ToArray();
            }
            return missing;
        }

        /// <summary>Returns the driver to the rates that it makes by itself. Timings that are not from here stay.</summary>
        /// <returns>False when there was nothing to remove.</returns>
        public bool Remove()
        {
            CheckPanel();
            return DeleteAdded(Added());
        }

        /// <param name="own">Rates that the driver also makes by itself. The other ones stay if it does not use a fixed one.</param>
        private void Save(int[] wanted, int[] own)
        {
            wanted = wanted.OrderBy(NvidiaTiming.IsOwn).ToArray();      // the driver accepted a fixed 120 Hz once the other rates were saved, and not before
            for (int i = 0; i < wanted.Length; i++)
            {
                log($"Now: {wanted[i]} Hz ({i + 1} of {wanted.Length})");
                try { OnScreen(wanted[i], nvidia.Save); }
                catch (InvalidOperationException error) when (own.Contains(wanted[i]) && !Added().Contains(wanted[i]))
                {
                    log($"{error.Message} Only the variable {wanted[i]} Hz of the driver is left.");
                }
            }
        }

        /// <summary>Shows a rate for some time and returns, without keeping it.</summary>
        public Signal Show(int hz, int milliseconds)
        {
            CheckPanel();
            Signal seen = default;
            FromFactory(() => OnScreen(hz, () =>
            {
                sleep(milliseconds);
                seen = screen.ReadSignal();
            }));
            return seen;
        }

        private void CheckPanel()
        {
            Panel panel = screen.ActivePanel() ?? throw new InvalidOperationException("The laptop's screen is off or was not found.");
            if (panel.Gpu != "NVIDIA") throw new InvalidOperationException("The NVIDIA GPU does not drive the screen.");
            PanelEdid.Parse(panel.Edid);        // refuses any other panel
        }

        /// <summary>
        /// Runs something from the factory timing, and then returns to the rate that was in use. The driver only describes the timing that is on the
        /// screen, and the new ones are calculated from the factory one.
        /// </summary>
        private void FromFactory(Action action)
        {
            if (screen.ReadSignal().TotalHeight == NvidiaTiming.FactoryLines)
            {
                action();
                return;
            }
            int hz = screen.ChosenRate();
            log($"Changing from {hz} to {RefreshRates.Factory} Hz, to start from the factory timing.");
            screen.SetRate(RefreshRates.Factory);
            try { action(); }
            finally
            {
                log($"Returning to {hz} Hz.");
                screen.SetRate(hz);
            }
        }

        /// <summary>Runs something while the rate is on the screen. It always returns to the rate that was there before.</summary>
        private void OnScreen(int hz, Action during)
        {
            int chosen = screen.ChosenRate(), lines = screen.ReadSignal().TotalHeight;
            foreach (byte[] custom in NvidiaTiming.Variants(nvidia.FactoryTiming(), hz))
                if (OnScreen(custom, hz, () => Return(chosen, lines), during)) return;
            throw new InvalidOperationException($"The driver does not use any timing for a fixed {hz} Hz.");
        }

        /// <returns>False when the driver used another timing than the asked one.</returns>
        private bool OnScreen(byte[] custom, int hz, Action goBack, Action during)
        {
            try { nvidia.Try(custom); }
            catch (InvalidOperationException error)     // it has refused a timing once and accepted it minutes later
            {
                log($"{error.Message} Trying once more.");
                sleep(Again);
                nvidia.Try(custom);
            }
            try
            {
                sleep(Calm);
                Signal now = screen.ReadSignal();
                if (now.TotalHeight != NvidiaTiming.Lines(custom))
                {
                    log($"The driver used another timing for {hz} Hz: {now}.");
                    return false;
                }
                log($"On the screen: {now}");
                during();
                return true;
            }
            finally { goBack(); }
        }

        private void Return(int chosen, int lines)
        {
            try { nvidia.Revert(); }
            catch (InvalidOperationException error) { log(error.Message); }
            sleep(Calm);
            if (screen.ReadSignal().TotalHeight == lines && screen.ChosenRate() == chosen) return;
            log($"Returning to {chosen} Hz through Windows.");
            screen.SetRate(chosen);
        }

        private bool DeleteAdded(int[] rates)
        {
            int[] added = Added().Intersect(rates).ToArray();
            if (added.Length == 0) return false;
            if (added.Contains(screen.ChosenRate())) screen.SetRate(RefreshRates.Factory);      // never delete the one in use
            foreach (byte[] saved in nvidia.Saved().Where(saved => added.Contains(NvidiaTiming.Rate(saved))).ToArray()) nvidia.Delete(saved);
            int[] left = Added().Intersect(added).ToArray();
            if (left.Length > 0) throw new InvalidOperationException($"The driver still keeps {string.Join(", ", left)} Hz.");
            log($"Removed {string.Join(", ", added)} Hz from the NVIDIA GPU.");
            return true;
        }
    }
}
