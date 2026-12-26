using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>Changed: they were applied, but a later reading found other values.</summary>
    public enum PowerState { NotApplied, Applying, Applied, Failed, Changed }

    /// <summary>
    /// The CPU limits of the current mode: applies them, tries again, notices when something else changed them, asks about a new temperature limit and
    /// raises one that holds the CPU back. Everything runs on the control thread, except the calls to XTU: they run apart, because they can take
    /// minutes and must never delay the fans.
    /// </summary>
    internal sealed class CpuLimits
    {
        public static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan CheckAfterChange = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan FreshReading = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan CallInFlight = TimeSpan.FromSeconds(30);
        public const int Attempts = 4;

        private readonly IPowerControl power;
        private readonly Settings settings;
        private readonly Func<ModeId?> mode;
        private readonly Func<double?> readLoad;
        private readonly bool readOnly;
        private readonly Action<Action> post;
        private readonly Action save, limitChanged;
        private readonly Action<string> log, notice;
        private readonly Func<DateTime> clock;
        private readonly BlinkPause blink;
        private readonly StuckGuard guard = new StuckGuard();

        private int raisedBy, attempt;
        private bool applying, applyAgain, touched;
        private bool trusted;       // the last answer of XTU was good, and nothing said since then that the limits may be others
        private Task<XtuResult> running;
        private DateTime? checkAt, readAt;      // like every time that is compared here, from SteadyClock

        // A call to XTU asks for its values when it is ready. Until then newer ones take their place.
        private readonly object gate = new object();
        private PowerLimits next;
        private Action<XtuResult> whenDone;
        private bool taken, leaving, gaveSafe;
        private readonly ManualResetEventSlim sent = new ManualResetEventSlim();

        /// <param name="settings">Locked while it is read or changed, because the window reads it too.</param>
        /// <param name="mode">The current mode, or null before the first one.</param>
        /// <param name="readLoad">Processor utility in percent, or null when it is not known.</param>
        /// <param name="post">Runs an action on the control thread.</param>
        /// <param name="limitChanged">The temperature limit is another one, and the fans must know it.</param>
        /// <param name="blink">When the limits must not be written.</param>
        /// <param name="clock">Only for the tests.</param>
        public CpuLimits(IPowerControl power, Settings settings, Func<ModeId?> mode, Func<double?> readLoad, bool readOnly, Action<Action> post,
            Action save, Action limitChanged, Action<string> log, Action<string> notice, BlinkPause blink = null, Func<DateTime> clock = null)
        {
            this.blink = blink ?? new BlinkPause();
            this.power = power;
            this.settings = settings;
            this.mode = mode;
            this.readLoad = readLoad;
            this.readOnly = readOnly;
            this.post = post;
            this.save = save;
            this.limitChanged = limitChanged;
            this.log = log;
            this.notice = notice;
            this.clock = clock ?? (() => SteadyClock.Now);
        }

        public PowerState State { get; private set; }

        /// <summary>The limits that the processor had the last time they were read, or null.</summary>
        public PowerLimits Active { get; private set; }

        /// <summary>For the user, so in the time of Windows.</summary>
        public DateTime? ReadAt { get; private set; }

        public string Error { get; private set; }

        /// <summary>Until when the user can keep a new temperature limit, in the time of <see cref="SteadyClock"/>, or null when there is nothing to ask.</summary>
        public DateTime? ConfirmBefore { get; private set; }

        /// <summary>The CPU is slowing down now because of its temperature limit.</summary>
        public bool Held => guard.Limited;

        /// <summary>The temperature limit of the current mode, with what was raised.</summary>
        public int Wanted()
        {
            lock (settings) return Math.Min(Ranges.MaxLimit, settings.Get(mode().Value).ThermalLimit + raisedBy);
        }

        /// <summary>Another mode, or other values in the same one. A new temperature limit gets its own time to answer once it is applied.</summary>
        public void Restart()
        {
            ConfirmBefore = null;
            raisedBy = 0;
            attempt = 0;
            guard.Reset();
        }

        /// <summary>Something may have changed the limits: they are applied again when it has had time to finish.</summary>
        /// <param name="startOver">All the attempts count again.</param>
        public void CheckLater(DateTime now, bool startOver)
        {
            if (startOver) { attempt = 0; trusted = false; }
            checkAt = now + CheckAfterChange;
        }

        /// <summary>True once when it is time to apply them again.</summary>
        public bool Due(DateTime now)
        {
            if (checkAt == null || now < checkAt) return false;
            checkAt = null;
            return true;
        }

        public void Apply()
        {
            if (readOnly)
            {
                // Show the real limits, but never change them.
                if (Active == null && !applying) Read(Applied);
                return;
            }
            State = PowerState.Applying;
            Write(OfTheMode(), Applied);
        }

        private void Write(PowerLimits wanted, Action<XtuResult> done)
        {
            touched = true;
            lock (gate)
            {
                next = wanted;
                // Quick changes of mode write the limits only once, the last ones.
                if (applying && !taken) { whenDone = done; return; }
            }
            if (applying) { applyAgain = true; return; }
            var known = Known(wanted);
            Run(() => power.Apply(known, WhenReady, Written), done, false);
        }

        /// <summary>The limits that the processor has now, or null when XTU must read them before it writes.</summary>
        private PowerLimits Known(PowerLimits wanted) => trusted && !applying && wanted.DifferentFrom(Active).Any() ? Active : null;

        /// <summary>XTU asks this right before each write. It writes when the keyboard does not blink, with the values of that moment.</summary>
        private PowerLimits WhenReady()
        {
            while (true)
            {
                int wait;
                lock (gate)
                {
                    wait = (int)Math.Ceiling(blink.BeginWrite().TotalMilliseconds);
                    if (wait <= 0) { taken = true; gaveSafe = leaving; return next; }
                }
                Thread.Sleep(Math.Min(wait, 100));      // the keyboard may blink again in the meantime
            }
        }

        /// <summary>While no mode is chosen: the limits of an earlier run may still be there.</summary>
        public void UseSafe()
        {
            if (readOnly || applying) return;
            Write(PowerLimits.Safe, result =>
            {
                if (!result.Ok) { log($"The safe CPU limits could not be set: {result.Error}"); return; }
                log($"Safe CPU limits until a mode is chosen: {Active.Describe()}.");
            });
        }

        /// <summary>The last step of Anemos, so it waits here. False when something of the last mode may stay.</summary>
        public bool LeaveSafe()
        {
            if (readOnly || !touched) return true;
            bool inTime;
            lock (gate)
            {
                next = PowerLimits.Safe;
                inTime = applying && !taken;        // the call in flight takes these values
            }
            // Two calls at once would mix their values.
            if (applying && !running.Wait(CallInFlight)) { log("The CPU limits stay as they are: a call to XTU did not end in time."); return false; }
            var result = inTime ? running.Result : null;
            if (result == null || !result.Ok)
            {
                // The answer of a call that was in flight is not in Active yet, so then XTU reads first.
                result = Call(() => power.Apply(Known(PowerLimits.Safe), WhenReady, Written));
            }
            log(result.Ok ? $"Safe CPU limits: {result.Active.Describe()}." : $"The safe CPU limits could not be set: {result.Error}");
            State = PowerState.NotApplied;
            Active = result.Ok ? result.Active : null;
            return result.Ok;
        }

        /// <summary>
        /// The user signs out: the processor keeps its limits, but there is no time to wait for the checks of XTU. This only starts the write, because XTU needs a
        /// second to get ready. The next run reads the limits (<see cref="ReadAfterSignOut"/>).
        /// </summary>
        public void SendSafe()
        {
            if (readOnly || !touched) return;
            bool inTime;
            lock (gate)
            {
                next = PowerLimits.Safe;
                leaving = true;
                inTime = applying && !taken;        // the call in flight takes these values
            }
            var before = running;
            var known = Known(PowerLimits.Safe);
            Task.Run(() =>
            {
                if (before != null) before.Wait();
                var result = inTime ? before.Result : Call(() => power.Apply(known, WhenReady, Written));
                sent.Set();
                log(result.Ok ? $"Safe CPU limits: {result.Active.Describe()}." : $"The safe CPU limits could not be set: {result.Error}");
            });
        }

        /// <summary>After <see cref="SendSafe"/>: waits until XTU has written.</summary>
        public void WaitSent(TimeSpan longest)
        {
            if (!leaving) return;
            if (sent.Wait(longest > TimeSpan.Zero ? longest : TimeSpan.Zero)) log("The session ends: the safe CPU limits were sent, and the next start of Anemos reads them.");
            else log("The session ends, and XTU had no time for the safe CPU limits.");
        }

        private void Written()
        {
            blink.Written();
            lock (gate) if (gaveSafe) sent.Set();
        }

        /// <summary>What the last run sent when the user signed out, without time to read it back.</summary>
        public void ReadAfterSignOut()
        {
            if (readOnly || applying) return;
            Read(result => log(!result.Ok ? $"The CPU limits after the sign-out could not be read: {result.Error}"
                : $"CPU limits after the sign-out{(PowerLimits.Safe.DifferentFrom(Active).Any() ? ", which are not the safe ones" : "")}: {Active.Describe()}."));
        }

        /// <summary>Anemos changed the CPU limits in this run.</summary>
        public bool Touched => touched;

        /// <summary>Only reads them, because something else may have changed them. The window says so and the user decides.</summary>
        public void ReadAgain()
        {
            // While they are being applied, they come with their own reading.
            if (!applying && !(clock() - readAt < FreshReading)) Read(WereRead);
        }

        /// <summary>The user keeps the new temperature limit.</summary>
        public void Confirm()
        {
            if (ConfirmBefore == null) return;
            ConfirmBefore = null;
            lock (settings) settings.ConfirmLimit(mode().Value);
            save();
            log($"{mode()} thermal limit confirmed.");
        }

        /// <summary>Back to the last temperature limit that the user confirmed, if the one of this mode is not.</summary>
        /// <param name="message">For the user, or null when the mode is about to change: then nothing is applied.</param>
        public void Revert(string message)
        {
            ConfirmBefore = null;
            int limit;
            lock (settings)
            {
                if (mode() == null || !settings.NeedsConfirmation(mode().Value)) return;
                settings.RevertLimit(mode().Value);
                limit = settings.Get(mode().Value).ThermalLimit;
            }
            save();
            log($"{mode()} thermal limit reverted to {limit} °C.");
            if (message == null) return;
            limitChanged();
            Apply();
            notice(message);
        }

        /// <summary>A new limit without an answer goes away.</summary>
        public void Pass(DateTime now)
        {
            if (ConfirmBefore != null && now >= ConfirmBefore) Revert("The new CPU temperature limit was not confirmed, so the previous one was restored.");
        }

        /// <summary>Raises the limit when the CPU is stuck at it without doing real work, and nothing else can help.</summary>
        public void Watch(Reading reading, int boost, double seconds)
        {
            if (Active == null) return;
            int limit = (int)Active[PowerLimits.ThermalLimit];
            bool raise = guard.Step(reading.Cpu, limit, readLoad(), seconds, boost >= 100, reading.Gpu > 0);
            if (!raise || readOnly || State != PowerState.Applied || Wanted() >= Ranges.MaxLimit) return;
            raisedBy += StuckGuard.RaiseBy;
            log($"The CPU was stuck at its limit with a low load: raising it to {Wanted()} °C.");
            limitChanged();
            Apply();
            notice($"The CPU was held back by its temperature limit. Anemos raised it to {Wanted()} °C until you change mode.");
        }

        private PowerLimits OfTheMode()
        {
            ModeSettings current;
            lock (settings) current = settings.Get(mode().Value);
            return PowerLimits.From(current, Wanted());
        }

        private XtuResult Call(Func<XtuResult> call)
        {
            try { return call(); }
            catch (Exception error) { return XtuResult.Failed(error.Message); }
            finally { Written(); }        // also when XTU failed before it could say so
        }

        private void Read(Action<XtuResult> done) => Run(power.Read, done, true);

        /// <param name="alone">This call takes no values: new ones wait for its end.</param>
        private void Run(Func<XtuResult> call, Action<XtuResult> done, bool alone)
        {
            applying = true;
            lock (gate)
            {
                taken = alone;
                whenDone = done;
            }
            running = Task.Run(() =>
            {
                var result = Call(call);
                post(() =>
                {
                    applying = false;
                    trusted = result.Ok;
                    if (result.Ok) { Active = result.Active; ReadAt = DateTime.Now; readAt = clock(); }
                    if (applyAgain) { applyAgain = false; Apply(); return; }
                    Action<XtuResult> tell;
                    lock (gate) tell = whenDone;
                    tell(result);
                });
                return result;
            });
        }

        private void Applied(XtuResult result)
        {
            if (result.Ok)
            {
                Error = null;
                attempt = 0;
                if (readOnly) { log($"Active limits: {Active.Describe()}."); return; }
                State = PowerState.Applied;
                log($"CPU limits verified ({result.Changes} changed): {Active.Describe()}.");
                bool ask;
                lock (settings) ask = settings.NeedsConfirmation(mode().Value);
                if (ask && ConfirmBefore == null) ConfirmBefore = clock() + ConfirmTime;
                return;
            }

            Error = result.Error;
            attempt++;
            log($"CPU limits, attempt {attempt} of {Attempts}: {result.Error}");
            if (readOnly) return;
            if (result.Restarted)
            {
                log("The service of Intel XTU was started again: the CPU limits get all their attempts again.");
                attempt = 0;
            }
            if (attempt < Attempts) { checkAt = clock() + RetryAfter; return; }
            State = PowerState.Failed;
            notice("The CPU power limits could not be applied. Fan control keeps working.");
        }

        private void WereRead(XtuResult result)
        {
            if (!result.Ok) { log($"The CPU limits could not be read again: {result.Error}"); return; }
            if (readOnly || (State != PowerState.Applied && State != PowerState.Changed)) return;
            bool same = !OfTheMode().DifferentFrom(Active).Any();
            if (same != (State == PowerState.Applied)) log(same ? "The CPU limits are those of the mode again." : $"Something else changed the CPU limits: {Active.Describe()}.");
            State = same ? PowerState.Applied : PowerState.Changed;
        }
    }
}
