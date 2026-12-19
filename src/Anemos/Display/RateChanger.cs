using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Anemos.Display
{
    /// <summary>
    /// Adds and removes refresh rates on the GPU that drives the screen. The order is always the same: backup, undo task, write,
    /// read back, restart, question. Without a clear yes, everything returns to the factory state.
    /// </summary>
    public sealed class RateChanger
    {
        public static readonly TimeSpan QuestionTime = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan UndoAfter = TimeSpan.FromSeconds(120), UndoAfterStart = TimeSpan.FromMinutes(3);
        private const int PanelTries = 40, PanelPause = 500, GoodReads = 3;      // 20 s for the screen to come back, and 1 s of calm

        private readonly IScreen screen;
        private readonly IUndoTask undo;
        private readonly Action<Panel, byte[][]> backup;
        private readonly Action<string> log;
        private readonly Action<int> sleep;

        /// <param name="backup">Saves the panel's present EDID and override (null when there is none). It must throw if it cannot.</param>
        public RateChanger(IScreen screen, IUndoTask undo, Action<Panel, byte[][]> backup, Action<string> log, Action<int> sleep = null)
        {
            this.screen = screen;
            this.undo = undo;
            this.backup = backup;
            this.log = log;
            this.sleep = sleep ?? Thread.Sleep;
        }

        /// <param name="keep">Asks "Keep these rates?" with the rates that are missing. Must answer false after QuestionTime.</param>
        /// <returns>True when the rates stay, false when they were removed again.</returns>
        public bool Add(IEnumerable<int> rates, Func<IReadOnlyList<int>, bool> keep)
        {
            Panel panel = Write(rates, p => undo.ArmNow(p, UndoAfter), out int[] wanted);
            try
            {
                screen.RestartGpu(panel.GpuId);
                WaitForPanel(panel);
                if (keep(Missing(wanted))) return Confirm(panel);
                log("The rates were not confirmed.");
            }
            catch (Exception error)
            {
                log($"ERROR while adding the rates: {error.Message}");
                Undo(panel);
                throw;
            }
            Undo(panel);
            return false;
        }

        /// <summary>Adds the rates without restarting the driver. After the next start of Windows, call AnswerPending.</summary>
        public void AddAtNextStart(IEnumerable<int> rates)
        {
            Write(rates, p => undo.ArmNextStart(p, UndoAfterStart), out _);
            log("The rates will appear when Windows restarts.");
        }

        /// <summary>Asks about rates that were added before Windows restarted. Returns null when there is nothing to ask.</summary>
        public bool? AnswerPending(IReadOnlyList<int> rates, Func<IReadOnlyList<int>, bool> keep)
        {
            Panel panel = screen.ActivePanel();
            if (!undo.Armed || panel == null || screen.ReadOverride(panel.InstanceId) == null) return null;
            if (keep(Missing(rates))) return Confirm(panel);
            Undo(panel);
            return false;
        }

        /// <summary>Returns the GPU that drives the screen to the factory state: only 240 Hz.</summary>
        /// <returns>False when there was nothing to remove.</returns>
        public bool Remove(bool restartDriver)
        {
            Panel panel = NeedPanel();
            byte[][] present = screen.ReadOverride(panel.InstanceId);
            if (present == null) return false;
            backup(panel, present);
            Delete(panel);
            if (undo.Armed) undo.Disarm();
            log($"Removed the added rates from the {panel.Gpu} GPU.");
            if (!restartDriver) return true;
            screen.RestartGpu(panel.GpuId);
            WaitForPanel(panel);
            return true;
        }

        private Panel NeedPanel() => screen.ActivePanel() ?? throw new InvalidOperationException("The laptop's screen is off or was not found.");

        private Panel Write(IEnumerable<int> rates, Action<Panel> arm, out int[] wanted)
        {
            Panel panel = NeedPanel();
            if (string.IsNullOrEmpty(panel.GpuId)) throw new InvalidOperationException("The GPU that drives the screen was not found.");
            if (screen.ReadOverride(panel.InstanceId) != null)
                throw new InvalidOperationException($"The {panel.Gpu} GPU already has added rates. Remove them first.");
            wanted = RefreshRates.Check(rates);
            byte[][] blocks = EdidOverride.Build(PanelEdid.Parse(panel.Edid), wanted);

            backup(panel, null);
            arm(panel);
            if (!undo.Armed) throw new InvalidOperationException("The undo task is not there, so nothing was written.");
            try
            {
                screen.WriteOverride(panel.InstanceId, blocks);
                if (!Same(blocks, screen.ReadOverride(panel.InstanceId))) throw new InvalidOperationException("The registry kept other values.");
            }
            catch (Exception error)
            {
                log($"ERROR while writing: {error.Message}");
                Delete(panel);          // the driver was not restarted, so this is enough
                undo.Disarm();
                throw;
            }
            log($"Wrote {string.Join(", ", wanted)} Hz for the {panel.Gpu} GPU.");
            return panel;
        }

        private bool Confirm(Panel panel)
        {
            undo.Disarm();
            // The undo task may have run just before the answer.
            bool kept = screen.ReadOverride(panel.InstanceId) != null;
            log(kept ? "The rates were confirmed." : "The answer came too late: the rates were already removed.");
            return kept;
        }

        /// <summary>If any step fails, the undo task stays armed and tries again by itself.</summary>
        private void Undo(Panel panel)
        {
            Delete(panel);
            screen.RestartGpu(panel.GpuId);
            WaitForPanel(panel);
            undo.Disarm();
            log("Back to the factory state.");
        }

        private void Delete(Panel panel)
        {
            screen.DeleteOverride(panel.InstanceId);
            if (screen.ReadOverride(panel.InstanceId) != null) throw new InvalidOperationException("The added rates are still in the registry.");
        }

        private int[] Missing(IEnumerable<int> wanted)
        {
            int[] missing = wanted.Except(screen.OfferedRates()).ToArray();
            log(missing.Length == 0 ? "Windows offers every rate." : $"Windows does not offer {string.Join(", ", missing)} Hz.");
            return missing;
        }

        /// <summary>
        /// While the driver comes back, Windows answers with errors that go away by themselves (seen on the laptop: "The parameter is incorrect",
        /// "A device attached to the system is not functioning"). So only several good readings in a row count.
        /// </summary>
        private void WaitForPanel(Panel panel)
        {
            string last = "no answer";
            for (int i = 0, good = 0; i < PanelTries; i++)
            {
                sleep(PanelPause);
                try
                {
                    bool back = screen.ActivePanel()?.InstanceId == panel.InstanceId && screen.OfferedRates().Count > 0;
                    good = back ? good + 1 : 0;
                    if (!back) last = "the panel is off";
                    if (good == GoodReads) return;
                }
                catch (Exception error)
                {
                    good = 0;
                    last = error.Message;
                }
            }
            throw new TimeoutException($"The screen did not come back after the driver restarted: {last}.");
        }

        private static bool Same(byte[][] a, byte[][] b) => b != null && a.Length == b.Length && a.Zip(b, (x, y) => x.SequenceEqual(y)).All(same => same);
    }
}
