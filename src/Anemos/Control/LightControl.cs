using System;
using System.Threading;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// Everything about the lights in one place: what to send, when and why. The chip cannot be read, so each message goes to a log of its own (lights.log).
    /// After a change of mode the lights go once, when the blink of the laptop is over. Sent during the blink they are useless, because the chip
    /// shows nothing of Anemos then (docs/HARDWARE.md).
    /// </summary>
    internal sealed class LightControl : IDisposable
    {
        /// <summary>The keyboard blinks for about two seconds each time the laptop's own mode is written.</summary>
        public static readonly TimeSpan BlinkTime = TimeSpan.FromSeconds(3);

        private readonly object gate = new object();
        private readonly ILights chip;
        private readonly Func<LightSettings> settings;
        private readonly Action<string> trace;
        private readonly bool readOnly;
        private readonly LightKeeper keeper;
        private readonly Timer afterBlink;
        private ModeId? mode;
        private string reason;
        private bool held;

        /// <param name="settings">The lights that the user wants now.</param>
        /// <param name="log">Only for problems.</param>
        /// <param name="trace">Every message to the chip, and what makes the keyboard blink.</param>
        public LightControl(ILights chip, Func<LightSettings> settings, bool readOnly, Action<string> log, Action<string> trace)
        {
            this.chip = chip;
            this.settings = settings;
            this.readOnly = readOnly;
            this.trace = trace ?? (text => { });
            keeper = new LightKeeper(chip, log, this.trace);
            keeper.Failed += () => Failed?.Invoke();
            afterBlink = new Timer(state => Send(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>A change that the user asked for did not reach the chip.</summary>
        public event Action Failed;

        /// <summary>The user changed the lights: at once, without waiting for anything.</summary>
        public void Choose(LightSettings before, LightSettings wanted)
        {
            if (readOnly) return;
            ModeId now;
            lock (gate) now = mode ?? ModeId.Daily;
            if (wanted.Enabled) keeper.Send(LightReport.Build(wanted, now), "chosen by the user", true);
            else if (before.Enabled) keeper.Send(chip.Factory(), "back to the lights of the laptop", true);
        }

        /// <summary>Another mode, or the same one again: its lights when the blink is over.</summary>
        public void Follow(ModeId next)
        {
            lock (gate) mode = next;
            AfterBlink($"mode {next}");
        }

        /// <summary>The laptop's own mode is about to be written: waits for the messages that are on their way and starts no others until <see cref="Release"/>.</summary>
        public bool Hold(TimeSpan longest)
        {
            lock (gate) held = true;
            return keeper.WaitIdle(longest);
        }

        /// <summary>The laptop's own mode was written, or could not be.</summary>
        public void Release()
        {
            lock (gate) held = false;
            AfterBlink(null);
        }

        /// <summary>The laptop announces its mode with the lights, and puts its own color on the mode key: ours go again after it.</summary>
        public void LaptopModeWritten(LaptopMode written)
        {
            trace($"The laptop's own mode was written: {written}. The keyboard blinks.");
            AfterBlink($"laptop mode {written}");
        }

        /// <summary>Several reasons in a row send the lights only once.</summary>
        /// <param name="why">For the log, or null to keep the last one.</param>
        private void AfterBlink(string why)
        {
            lock (gate) reason = why ?? reason;
            try { afterBlink.Change(BlinkTime, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }     // Anemos is closing
        }

        private void Send()
        {
            var wanted = settings();
            lock (gate)
            {
                if (!readOnly && !held && mode != null && wanted.Enabled) keeper.Send(LightReport.Build(wanted, mode.Value), reason, false);
            }
        }

        public void Dispose() => afterBlink.Dispose();
    }
}
