using System;
using System.Threading.Tasks;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// Keeps the GPU clock limit of the current mode (the GPU clock rule of docs/SAFETY.md). It runs on the control thread; the calls to
    /// the GPU run apart and come back through <c>post</c>.
    /// - Every call to nvidia-smi wakes the GPU, so a limit is set and checked only while the GPU is awake: for the laptop's sensor and for
    ///   Windows. The sensor alone is late, and then each check would wake the GPU before the sensor shows that it sleeps.
    ///   Removing a limit cannot wait: that goes at once.
    /// - A limit may not survive the GPU's own sleep, Windows' sleep or a restart of the driver, so it is set again each time the GPU wakes.
    /// - No reading shows the limit itself: only the clock under load proves it. If it cannot be read, the limit is removed.
    /// - In an automatic mode the limit comes from <see cref="GpuClockGovernor"/> and may change every 15 s. The clock is then read also
    ///   without a limit, while the GPU is awake, because the governor starts from it.
    /// </summary>
    public sealed class GpuClockKeeper
    {
        /// <summary>A reading this much above the limit still counts as held: the clock moves in steps of about 15 MHz.</summary>
        public const int Tolerance = 30;
        /// <summary>GPU load in percent from which a reading shows whether the limit holds.</summary>
        public const int BusyLoad = 50;
        /// <summary>Readings above the limit in a row before Anemos removes it.</summary>
        public const int MaxMisses = 3;
        private const int ResetAttempts = 3;
        private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(10), CheckUnproved = TimeSpan.FromSeconds(20), CheckHeld = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan WakeAgain = TimeSpan.FromSeconds(30), ResetRetry = TimeSpan.FromSeconds(60);

        private readonly IGpuClock gpu;
        private readonly Action<Action> post;
        private readonly Action<string> log, notice;
        private readonly Action<bool> keepMarker;
        private Task running;
        private int wanted, applied, misses, resetsFailed, generation, lastClock, lastLoad;
        private bool maybeLocked, held, awake, gaveUp, busy, automatic, provedOnce;
        private DateTime lastReadAt = DateTime.MinValue;
        private DateTime nextCheck, lockedAt = DateTime.MinValue, wokeAt = DateTime.MinValue, resetRetryAt = DateTime.MinValue, lastPass = DateTime.MinValue;

        /// <param name="leftOver">A file says that an earlier run set a limit and did not remove it: the run was killed.</param>
        /// <param name="keepMarker">Writes that file before a limit is set, and deletes it when the limit is removed.</param>
        public GpuClockKeeper(IGpuClock gpu, bool leftOver, Action<Action> post, Action<string> log, Action<string> notice, Action<bool> keepMarker)
        {
            this.gpu = gpu;
            this.post = post;
            this.log = log;
            this.notice = notice;
            this.keepMarker = keepMarker;
            maybeLocked = leftOver;
        }

        /// <summary>The limit of the current mode in MHz, or 0 for none.</summary>
        public int Wanted => wanted;

        /// <summary>The limit that Anemos set last, or 0. Not proof that it still holds.</summary>
        public int Applied => applied;

        /// <summary>A reading under load showed the clock at or below the limit, since it was set.</summary>
        public bool Held => held;

        /// <summary>A limit of Anemos may still be in the GPU.</summary>
        public bool MaybeLocked => maybeLocked;

        /// <summary>The last graphics clock read, in MHz, or 0.</summary>
        public int LastClock => lastClock;

        /// <summary>A reading of the last 45 s showed the GPU at <see cref="BusyLoad"/> or more.</summary>
        public bool Busy(DateTime now) => lastLoad >= BusyLoad && now - lastReadAt <= TimeSpan.FromSeconds(45);

        /// <summary>At each change of mode: a fixed limit, or one that the governor moves. A failure of the last mode is forgotten.</summary>
        public void Choose(bool automaticLimit)
        {
            automatic = automaticLimit;
            misses = resetsFailed = 0;
            gaveUp = held = provedOnce = false;
        }

        public void Want(int mhz)
        {
            if (mhz == wanted) return;
            wanted = mhz;
            held = false;
            if (automatic) return;     // the governor moves it often: only a change of mode forgets a failure
            misses = resetsFailed = 0;
            gaveUp = false;
        }

        /// <summary>Back from sleep: whatever was set before may be gone.</summary>
        public void Resumed()
        {
            applied = misses = resetsFailed = 0;
            held = awake = gaveUp = false;
        }

        /// <param name="gpuAwake">The laptop's sensor shows a GPU temperature. Asleep, it shows 0.</param>
        public void Pass(DateTime now, bool gpuAwake)
        {
            lastPass = now;     // the time of the answers, which come between passes
            gpuAwake = gpuAwake && !gpu.Asleep;
            if (gpuAwake && !awake) wokeAt = now;
            awake = gpuAwake;
            if (busy) return;
            if (wanted == 0 || gaveUp)
            {
                if (maybeLocked && resetsFailed < ResetAttempts && now >= resetRetryAt) Start(gpu.Reset, ResetDone);
                else if (automatic && !gaveUp && !maybeLocked && gpuAwake && now >= nextCheck) Start(gpu.Read, Watched);
                return;
            }
            if (!gpuAwake) return;
            // A wake soon after a lock waits a little, so that a GPU that wakes often is not locked at every wake.
            if (applied != wanted || (wokeAt > lockedAt && now - lockedAt >= WakeAgain)) SetLimit(wanted);
            else if (now >= nextCheck)
            {
                int limit = applied;
                Start(gpu.Read, result => ReadDone(result, limit));
            }
        }

        /// <summary>On exit and before hibernation. Waits for a call in flight, so that a limit cannot land after the reset.</summary>
        public void ResetNow()
        {
            generation++;
            if (running != null && !running.IsCompleted && !running.Wait(TimeSpan.FromSeconds(12))) log("A call to the GPU did not end in time.");
            busy = false;
            if (!maybeLocked) return;
            GpuClockResult result;
            try { result = gpu.Reset(); }
            catch (Exception error) { result = GpuClockResult.Failed(error.Message); }
            ResetDone(result);
        }

        /// <summary>For the tests: waits for the call in flight.</summary>
        internal void WaitIdle()
        {
            // An answer may start the next call, so wait until none is left.
            for (int i = 0; i < 10 && running != null && !running.IsCompleted; i++) running.Wait(TimeSpan.FromSeconds(12));
        }

        private void SetLimit(int limit)
        {
            bool before = maybeLocked;
            if (!maybeLocked) keepMarker(true);
            maybeLocked = true;
            Start(() => gpu.Lock(limit), result => LockDone(result, limit, before));
        }

        private void Start(Func<GpuClockResult> call, Action<GpuClockResult> done)
        {
            busy = true;
            int mine = generation;
            running = Task.Run(() =>
            {
                GpuClockResult result;
                try { result = call(); }
                catch (Exception error) { result = GpuClockResult.Failed(error.Message, true); }
                post(() =>
                {
                    if (mine != generation) return;     // ResetNow came first and took over
                    busy = false;
                    done(result);
                });
            });
        }

        private void LockDone(GpuClockResult result, int limit, bool lockedBefore)
        {
            var now = lastPass;
            if (!result.Ok)
            {
                // A refused lock changes nothing, so a marker of this call alone goes away. Without a clear answer it stays, and the next pass removes the limit.
                if (!lockedBefore && !result.Unknown) { maybeLocked = false; keepMarker(false); }
                log($"The GPU clock limit of {limit} MHz could not be set: {result.Error}");
                notice("The GPU clock limit could not be set.");
                GiveUp();
                return;
            }
            if (applied != limit) log(automatic ? $"GPU clock limit {limit} MHz (automatic)." : $"GPU clock limited to {limit} MHz.");
            applied = limit;
            lockedAt = now;
            nextCheck = now + FirstCheck;
        }

        private void ReadDone(GpuClockResult result, int limit)
        {
            var now = lastPass;
            if (result.Ok) Remember(result, now);
            if (limit != applied || limit != wanted) return;    // the limit changed meanwhile
            if (!result.Ok)
            {
                log($"The GPU clock could not be read, so its limit is removed: {result.Error}");
                notice("The GPU clock could not be checked, so its limit was removed.");
                GiveUp();
                return;
            }
            // The governor needs fresh readings, so an automatic limit is read as often as an unproved one.
            var again = held && !automatic ? CheckHeld : CheckUnproved;
            if (result.Load < BusyLoad)
            {
                nextCheck = now + again;
                return;
            }
            if (result.Clock <= limit + Tolerance)
            {
                if (!held && !provedOnce) log($"The GPU clock limit of {limit} MHz holds: {result.Clock} MHz at {result.Load} % load.");
                held = true;
                provedOnce = automatic;     // an automatic limit says it once per mode, not at every change
                misses = 0;
                nextCheck = now + (automatic ? CheckUnproved : CheckHeld);
                return;
            }
            misses++;
            held = false;
            log($"The GPU ran at {result.Clock} MHz at {result.Load} % load, above its limit of {limit} MHz.");
            if (misses >= MaxMisses)
            {
                notice("The GPU clock limit did not hold, so Anemos removed it. Another program may be setting the GPU clocks.");
                GiveUp();
                return;
            }
            SetLimit(limit);        // a restart of the driver or another program may have removed it
        }

        /// <summary>A reading without a limit, for the governor.</summary>
        private void Watched(GpuClockResult result)
        {
            if (result.Ok)
            {
                Remember(result, lastPass);
                nextCheck = lastPass + CheckUnproved;
                return;
            }
            log($"The GPU clock could not be read, so the automatic limit is off: {result.Error}");
            notice("The GPU clock could not be read, so its automatic limit is off.");
            GiveUp();
        }

        private void Remember(GpuClockResult reading, DateTime now)
        {
            if (reading.Clock > 0) lastClock = reading.Clock;      // an idle GPU reads 0 MHz: the governor starts from the last real clock
            lastLoad = reading.Load;
            lastReadAt = now;
        }

        private void ResetDone(GpuClockResult result)
        {
            if (result.Ok)
            {
                log("GPU clock limit removed.");
                maybeLocked = held = false;
                applied = resetsFailed = 0;
                keepMarker(false);
                return;
            }
            resetsFailed++;
            resetRetryAt = lastPass + ResetRetry;
            log($"The GPU clock limit could not be removed: {result.Error}");
            if (resetsFailed == 1) notice("The GPU clock limit could not be removed. A restart of Windows removes it.");
        }

        private void GiveUp()
        {
            gaveUp = true;
            held = false;
        }
    }
}
