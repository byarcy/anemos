using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// Everything about the lights in one place: what to send, when and why. The chip cannot be read, so each message goes to a log of its own (lights.log).
    /// After a change of mode the lights go once, when the blink of the laptop is over. Sent during the blink they are useless, because the chip
    /// shows nothing of Anemos then (docs/HARDWARE.md). The keyboard can also rest: it goes dark when nobody types and comes back with the next key.
    /// </summary>
    internal sealed class LightControl : IDisposable
    {
        /// <summary>The keyboard blinks for about two seconds each time the laptop's own mode is written.</summary>
        public static readonly TimeSpan BlinkTime = TimeSpan.FromSeconds(3);

        /// <summary>While the keyboard is dark, how often Anemos looks whether somebody types again.</summary>
        private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(200);

        private readonly object gate = new object();
        private readonly ILights chip;
        private readonly Func<LightSettings> settings;
        private readonly IKeyboardUse keyboard;
        private readonly Action<string> trace;
        private readonly bool readOnly;
        private readonly LightKeeper keeper;
        private readonly Timer afterBlink, watch;
        private readonly Stopwatch sinceChange = Stopwatch.StartNew();
        private ModeId? mode;
        private string reason;
        private bool held, blinking, resting, closing;
        private bool dark;      // the last message for the keyboard turned it off because nobody typed

        /// <param name="settings">The lights that the user wants now.</param>
        /// <param name="log">Only for problems.</param>
        /// <param name="trace">Every message to the chip, and what makes the keyboard blink.</param>
        /// <param name="keyboard">How long nobody has typed. Without it the keyboard never rests.</param>
        public LightControl(ILights chip, Func<LightSettings> settings, bool readOnly, Action<string> log, Action<string> trace, IKeyboardUse keyboard = null)
        {
            this.chip = chip;
            this.settings = settings;
            this.readOnly = readOnly;
            this.trace = trace ?? (text => { });
            this.keyboard = keyboard;
            keeper = new LightKeeper(chip, log, this.trace);
            keeper.Failed += () => Failed?.Invoke();
            afterBlink = new Timer(state => Send(), null, Timeout.Infinite, Timeout.Infinite);
            watch = new Timer(state => Watch(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>A change that the user asked for did not reach the chip.</summary>
        public event Action Failed;

        /// <summary>The user changed the lights: at once, without waiting for anything.</summary>
        public void Choose(LightSettings before, LightSettings wanted)
        {
            if (readOnly) return;
            lock (gate)
            {
                Used(wanted);
                bool wasDark = dark;
                dark = false;
                if (wanted.Enabled)
                {
                    var reports = LightReport.Build(wanted, mode ?? ModeId.Daily);
                    // Another time to rest changes no light, and the same message again would start a moving effect over.
                    bool onlyTheRest = before.Enabled && (before.KeyboardRests != wanted.KeyboardRests || before.RestAfter != wanted.RestAfter)
                        && reports.SelectMany(report => report).SequenceEqual(LightReport.Build(before, mode ?? ModeId.Daily).SelectMany(report => report));
                    if (wasDark || !onlyTheRest) keeper.Send(reports, "chosen by the user", true);
                }
                else if (before.Enabled) keeper.Send(chip.Factory(), "back to the lights of the laptop", true);
            }
        }

        /// <summary>Another mode, or the same one again: its lights when the blink is over.</summary>
        public void Follow(ModeId next)
        {
            var wanted = settings();
            lock (gate)
            {
                mode = next;
                Used(wanted);
            }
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
            lock (gate)
            {
                reason = why ?? reason;
                blinking = true;
            }
            Start(afterBlink, BlinkTime);
        }

        private static void Start(Timer timer, TimeSpan after)
        {
            try { timer.Change(after, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }     // Anemos is closing
        }

        private void Send()
        {
            var wanted = settings();
            lock (gate)
            {
                blinking = false;
                if (closing || readOnly || held || mode == null || !wanted.Enabled) return;
                dark = resting;
                if (!resting) Used(wanted);         // the time starts when the lights can be seen
                keeper.Send(LightReport.Build(wanted, mode.Value, resting), reason, false);
            }
        }

        /// <summary>A change of the lights or of the mode counts as use: the keyboard is lit, and the time starts over.</summary>
        private void Used(LightSettings wanted)
        {
            if (!closing && !readOnly) keyboard?.Listen(CanRest(wanted));
            resting = false;
            sinceChange.Restart();
            Start(watch, LookEvery);
        }

        private static bool CanRest(LightSettings wanted) => wanted.Enabled && wanted.Effect != LightEffect.Off && wanted.KeyboardRests;

        /// <summary>Lets the keyboard rest when nobody types, and lights it again with the next key.</summary>
        private void Watch()
        {
            var wanted = settings();
            if (keyboard == null || !CanRest(wanted)) return;
            TimeSpan unused = keyboard.Unused, limit = TimeSpan.FromSeconds(wanted.RestAfter);
            lock (gate)
            {
                if (closing || readOnly || mode == null) return;
                if (sinceChange.Elapsed < unused) unused = sinceChange.Elapsed;
                bool rest = unused >= limit && (resting || !held && !blinking);
                if (rest != resting)
                {
                    resting = rest;
                    SendKeyboard(wanted);
                }
                TimeSpan left = limit - unused;
                Start(watch, rest || left < LookEvery ? LookEvery : left);
            }
        }

        /// <summary>Only the keyboard, so that the effect of the logo does not start over. Nothing is sent during a blink: all the lights go after it.</summary>
        private void SendKeyboard(LightSettings wanted)
        {
            if (held || blinking) return;
            var reports = LightReport.Build(wanted, mode.Value, resting);
            // These take the place of messages that are still waiting, so then they must bring all the lights.
            if (!keeper.Busy) reports.RemoveAll(report => report[1] != LightReport.Keyboard);
            dark = resting;
            keeper.Send(reports, resting ? "nobody types" : "a key was pressed", false);
        }

        /// <summary>Anemos is about to end. The chip keeps its last message, so the keyboard must not stay dark.</summary>
        public void Close()
        {
            var wanted = settings();
            lock (gate)
            {
                if (closing) return;
                closing = true;
                if (!dark || !wanted.Enabled || mode == null) return;
                dark = false;
                keeper.Send(LightReport.Build(wanted, mode.Value), "Anemos closes", false);       // also during a blink: there is no later
            }
        }

        public void Dispose()
        {
            Close();
            afterBlink.Dispose();
            watch.Dispose();
            keeper.WaitIdle(TimeSpan.FromSeconds(1));
        }
    }
}
