using System;
using System.Linq;
using System.Threading.Tasks;
using Anemos.Config;
using Anemos.Display;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>What the window and the tray menu show about the screen. Never changes after it is published.</summary>
    public sealed class ScreenView
    {
        /// <summary>Null while it has not been read, or when the laptop's screen is off.</summary>
        public ScreenState State { get; internal set; }
        public string Message { get; internal set; }
        /// <summary>Something that the user asked for is still running.</summary>
        public bool Busy { get; internal set; }
        public bool SlowOnBattery { get; internal set; }
        /// <summary>The Intel driver was restarted, which keeps the NVIDIA GPU awake until Windows restarts (docs/HARDWARE.md).</summary>
        public bool RestartAdvised { get; internal set; }
    }

    /// <summary>
    /// The refresh rates of the screen. Everything runs in a queue, one thing after the other, apart from the window and from the fans: adding rates can
    /// take minutes.
    /// </summary>
    public sealed class ScreenManager
    {
        private readonly object gate = new object();
        private readonly IScreenControl screen;
        private readonly Func<bool> onBattery;
        private readonly Action<ScreenSettings> save;
        private readonly Action<string> log;
        private readonly BatteryRate battery;       // only used inside the queue
        private Task queue = Task.CompletedTask;
        private ScreenState state;
        private string message = "Reading the screen...";
        private ScreenSettings saved;
        private bool slowOnBattery, wasOnBattery, restartAdvised;
        private int pending, asked;

        /// <param name="save">Must have written the file when it returns, so that a later start knows the way back.</param>
        public ScreenManager(IScreenControl screen, Func<bool> onBattery, ScreenSettings settings, Action<ScreenSettings> save, Action<string> log)
        {
            this.screen = screen;
            this.onBattery = onBattery;
            this.save = save;
            this.log = log;
            saved = settings;
            slowOnBattery = settings.SlowOnBattery;
            battery = new BatteryRate(settings.SlowOnBattery, settings.RateBefore, settings.DynamicBefore);
        }

        /// <summary>Raised on any thread.</summary>
        public event Action<ScreenView> Updated;

        /// <summary>Something did not work. Raised on any thread.</summary>
        public event Action<string> Failed;

        public ScreenView View
        {
            get { lock (gate) return new ScreenView { State = state, Message = message, Busy = asked > 0, SlowOnBattery = slowOnBattery, RestartAdvised = restartAdvised }; }
        }

        public void Start()
        {
            wasOnBattery = onBattery();
            Do(null, FollowPower);
        }

        /// <summary>Reads the screen again, because the window opens or because Windows changed the mode. What is running now ends with a reading anyway.</summary>
        public void Refresh()
        {
            lock (gate) if (pending > 0) return;
            Do(null, () => null);
        }

        /// <summary>Windows also tells this when only the charge changes, and the source can change during sleep.</summary>
        /// <returns>True when the charger was plugged in or unplugged since the last call.</returns>
        public bool PowerChanged()
        {
            bool now = onBattery();
            lock (gate)
            {
                if (now == wasOnBattery) return false;
                wasOnBattery = now;
            }
            Do(null, FollowPower);
            return true;
        }

        public void Choose(int hz)
        {
            ScreenState now = View.State;
            if (now != null && now.Chosen == hz && !now.Dynamic) return;
            Do($"Changing to {hz} Hz...", () => { screen.SetRate(hz); return null; });
        }

        public void SlowOnBattery(bool enabled)
        {
            lock (gate) slowOnBattery = enabled;
            Do("", () =>
            {
                battery.Enable(enabled);
                return FollowPower();
            });
        }

        public void Add(int[] rates)
        {
            string list = string.Join(", ", rates);
            Do($"Adding {list} Hz. Press Keep when Anemos asks.", () =>
            {
                bool kept = screen.Add(rates);
                DriverRestarted();
                return kept ? $"{list} Hz added." : "Nothing was added, because nobody pressed Keep.";
            });
        }

        public void Remove() => Do("Removing the added rates...", () =>
        {
            if (!screen.Remove()) return "There was nothing to remove.";
            DriverRestarted();
            return "The added rates are gone.";
        });

        /// <summary>Adding and removing restart the driver of the Intel GPU, but not the one of the NVIDIA GPU.</summary>
        private void DriverRestarted()
        {
            lock (gate) restartAdvised |= state?.Gpu == "Intel";
        }

        private string FollowPower()
        {
            ScreenState now = screen.Read();
            if (now == null) return null;
            bool unplugged = onBattery();
            int hz = battery.Next(unplugged, now);
            var next = new ScreenSettings { SlowOnBattery = battery.Enabled, RateBefore = battery.Before, DynamicBefore = battery.DynamicBefore };
            if (!next.SameAs(saved)) save(saved = next);        // before the change
            if (hz == 0)
            {
                if (!battery.Enabled || !unplugged || !now.SlowsDownSmoothly || now.Chosen == BatteryRate.Hz) return null;
                if (!now.Offered.Contains(BatteryRate.Hz)) return "60 Hz is not available, so nothing changes on battery.";
                return BatteryRate.IsSmoothFrom(now.Chosen) ? null : $"{now.Chosen} Hz stays on battery, because the screen would go dark for a moment.";
            }
            if (hz == BatteryRate.Hz) screen.SlowDown(hz);
            else screen.SpeedUp(hz, battery.DynamicBefore);
            string result = $"{hz} Hz, because the laptop {(unplugged ? "runs on battery" : "does not run on battery any more")}.";
            log("Screen: " + result);
            return result;
        }

        /// <param name="doing">Shown while it runs, or null for things that the user did not ask for.</param>
        /// <param name="work">Returns what to say afterwards, or null.</param>
        private void Do(string doing, Func<string> work)
        {
            lock (gate)
            {
                pending++;
                if (doing != null)
                {
                    asked++;
                    message = doing;
                }
                queue = queue.ContinueWith(earlier => Execute(doing != null, work), TaskScheduler.Default);
            }
            Updated?.Invoke(View);
        }

        private void Execute(bool byUser, Func<string> work)
        {
            string result = null, error = null;
            ScreenState now = null;
            try { result = work(); }
            catch (Exception problem) { error = problem.Message; }
            try { now = screen.Read(); }
            catch (Exception problem) { error = error ?? problem.Message; }
            if (error != null) log($"ERROR: {error}");
            lock (gate)
            {
                pending--;
                if (byUser) asked--;
                bool same = now?.Chosen == state?.Chosen && now?.Offered.Count == state?.Offered.Count;
                state = now;
                // A reading by itself does not hide the last message.
                if (byUser || result != null || error != null || !same) message = error ?? result ?? "";
            }
            Updated?.Invoke(View);
            if (error != null) Failed?.Invoke(error);
        }
    }
}
