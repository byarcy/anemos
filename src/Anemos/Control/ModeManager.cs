using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>What the window and the tray icon show. Never changes after it is published.</summary>
    public sealed class Snapshot
    {
        public ModeId? Mode { get; set; }
        public ModeSettings Settings { get; set; }
        public Reading Reading { get; set; }
        /// <summary>The temperatures for the screen, which come down little by little, or 0 when there is no reading.</summary>
        public int ShownCpu { get; set; }
        public int ShownGpu { get; set; }
        public FanState Fans { get; set; }
        /// <summary>The laptop keeps answering the same CPU temperature: ShownCpu is 0, because that number says nothing.</summary>
        public bool SensorStuck { get; set; }
        public int Boost { get; set; }
        public PowerState Power { get; set; }
        public PowerLimits Active { get; set; }
        /// <summary>When the active limits were read from the processor.</summary>
        public DateTime? ReadAt { get; set; }
        public string PowerError { get; set; }
        public bool LimitedByTemperature { get; set; }
        public int EffectiveLimit { get; set; }
        /// <summary>In the time of <see cref="SteadyClock"/>, like <see cref="StartsAt"/>.</summary>
        public DateTime? ConfirmBefore { get; set; }
        public int PreviousLimit { get; set; }
        /// <summary>When the first mode comes, and which one. Null after it.</summary>
        public DateTime? StartsAt { get; set; }
        public ModeId? StartsWith { get; set; }
        public string ReadOnlyReason { get; set; }
        /// <summary>Why Anemos controls nothing now, for the user: the laptop does not answer yet, or the control ended. Null when all is well.</summary>
        public string Trouble { get; set; }
        /// <summary>The control ended because of errors. Only a new start of Anemos brings it back.</summary>
        public bool Stopped { get; set; }
        /// <summary>The laptop's own mode the last time it was read, or null when it is not known.</summary>
        public LaptopMode? Laptop { get; set; }
        /// <summary>True when the battery stops at 80 %, false at 100 %, null when it is not known or not supported.</summary>
        public bool? BatteryLimit { get; set; }
        public bool DailyOnBattery { get; set; }
        /// <summary>Start in the last mode that the user chose, and not in Daily.</summary>
        public bool RememberMode { get; set; }
        public bool ActivityLogged { get; set; }
        public bool FramesLogged { get; set; }
        /// <summary>The mode that returns when the charger is plugged in, or null when Anemos did not change it.</summary>
        public ModeId? ModeBefore { get; set; }
        /// <summary>The graphics mode for the next start of Windows, and the one in use since this start. Null when not known.</summary>
        public GraphicsMode? Graphics { get; set; }
        public GraphicsMode? GraphicsInUse { get; set; }
        /// <summary>The GPU clock limit that Anemos set last, or 0, and whether a reading under load proved it.</summary>
        public int GpuClock { get; set; }
        public bool GpuClockHeld { get; set; }
    }

    /// <summary>
    /// Owns the current mode and puts the parts together. One thread does all the work: user actions arrive through a queue and run between
    /// fan passes. Each part is in a file of its own: fans (FanLoop), CPU limits (CpuLimits), GPU clock (GpuClockKeeper), lights (LightControl),
    /// battery limit (BatteryControl), charger (ChargerFollower) and graphics mode (GraphicsControl). Here stay the laptop's own mode, the settings and the snapshot.
    /// </summary>
    public sealed class ModeManager : IDisposable
    {
        /// <summary>
        /// From the start of Anemos with Windows to the first mode. Windows loads its programs with the limits of the factory, Acer's program for the lights has time
        /// to finish with the keyboard, and there is a way out of a mode that is too slow (docs/DESIGN.md).
        /// </summary>
        public static readonly TimeSpan WaitAfterSignIn = TimeSpan.FromSeconds(15);

        /// <summary>Windows waits five seconds for a program at the end of a session, and then shows its name to the user.</summary>
        private static readonly TimeSpan LongestSignOut = TimeSpan.FromSeconds(3.5);
        private static readonly TimeSpan WaitForLights = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan PassEvery = TimeSpan.FromSeconds(FanController.StepSeconds);
        private static readonly TimeSpan ReportEvery = TimeSpan.FromMinutes(1);

        /// <summary>From one try to open the laptop to the next: Windows may start Anemos before Acer's interface works.</summary>
        internal static readonly TimeSpan OpenAgain = TimeSpan.FromSeconds(3), OpenAgainLater = TimeSpan.FromSeconds(30);
        private const int QuickTries = 20, TriesBeforeNotice = 5;
        /// <summary>Passes that fail in a row before the control ends. The errors of the fans do not count here: <see cref="FanLoop"/> has its own rule.</summary>
        internal const int FailedPassesAllowed = 5;

        private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        private readonly Func<ILaptop> openLaptop;
        private readonly CpuLimits limits;
        private readonly LightControl lights;
        private readonly GraphicsControl graphics;
        private readonly BatteryControl battery;
        private readonly ChargerFollower charger;
        private readonly Func<double?> readPower;
        private readonly FrozenSensor sensorWatch;
        private readonly Action<string> log;
        private readonly Action<Settings> save;
        private readonly Settings settings;
        private readonly string readOnlyReason;
        private readonly Func<DateTime> steadyNow;
        private readonly GpuClockKeeper gpuClock;
        private GpuClockGovernor governor;      // only in a mode with an automatic GPU clock limit
        private readonly SteadyTemperature steadyCpu = new SteadyTemperature(), steadyGpu = new SteadyTemperature();
        private readonly BlinkPause blink = new BlinkPause();
        private readonly Thread thread;

        private ILaptop laptop;
        private LaptopMode? laptopMode, laptopFound;     // the one that Anemos set, and the last one read
        private FanLoop fans;
        private ModeId? mode;
        private int timesTaken, shownCpu, shownGpu;
        private Reading steadied;
        private bool stopping, passNow, unsaved, sensorStuck, waiting;
        private bool modeInDoubt;       // something may have changed the laptop's own mode in a way that cannot be read
        private DateTime? startsAt;
        private readonly ManualResetEventSlim closing = new ManualResetEventSlim();     // not disposed: the thread may still look at it
        private volatile string trouble;
        private volatile bool stopped;
        private DateTime lastReport = DateTime.MinValue, lastPassAt = DateTime.MinValue, wokeAt = DateTime.MinValue;

        /// <param name="clock">Only for the tests.</param>
        public ModeManager(Func<ILaptop> openLaptop, IPowerControl power, ILights lights, Func<double?> readLoad, Settings settings,
            Action<Settings> save, Action<string> log, string readOnlyReason, Func<bool> onBattery = null, Func<DateTime> bootTime = null,
            IGpuClock gpu = null, bool gpuClockLeftOver = false, Action<bool> keepGpuClockMarker = null,
            Func<double?> readPower = null, FrozenSensor sensorWatch = null, Action<string> traceLights = null, IKeyboardUse keyboard = null,
            Func<DateTime> clock = null)
        {
            steadyNow = clock ?? (() => SteadyClock.Now);
            this.openLaptop = openLaptop;
            this.lights = new LightControl(lights, GetLights, readOnlyReason != null, log, traceLights, keyboard);
            this.lights.Failed += () => Tell("The lights could not be changed.");
            this.readPower = readPower;
            this.sensorWatch = sensorWatch;
            this.settings = settings;
            this.save = save;
            this.log = log;
            this.readOnlyReason = readOnlyReason;
            limits = new CpuLimits(power, settings, () => mode, readLoad, readOnlyReason != null, action => Post(action), Persist, UseFans, log, Tell, blink, steadyNow);
            graphics = new GraphicsControl(() => laptop, settings, Persist, bootTime, readOnlyReason != null, log, Tell);
            battery = new BatteryControl(() => laptop, settings, Persist, readOnlyReason != null, log, Tell);
            charger = new ChargerFollower(onBattery ?? (() => false), settings, Persist, () => mode, next => Activate(next, false), log, Tell);
            thread = new Thread(Run) { IsBackground = true, Name = "Anemos control", Priority = ThreadPriority.AboveNormal };
            // A read-only session never sets or removes a limit.
            gpuClock = new GpuClockKeeper(gpu ?? new NoGpuClock(), gpuClockLeftOver && readOnlyReason == null, action => Post(action), log,
                Tell, keepGpuClockMarker ?? (on => { }));
        }

        private sealed class NoGpuClock : IGpuClock
        {
            public bool Asleep => false;
            public GpuClockResult Lock(int maxMhz) => GpuClockResult.Failed("There is no GPU clock control.");
            public GpuClockResult Reset() => GpuClockResult.Done();
            public GpuClockResult Read() => GpuClockResult.Failed("There is no GPU clock control.");
        }

        /// <summary>Raised on the control thread after every pass and every change.</summary>
        public event Action<Snapshot> Updated;

        /// <summary>Short message for the user. Raised on any thread.</summary>
        public event Action<string> Notice;

        private void Tell(string text) => Notice?.Invoke(text);

        /// <summary>The notice of a change of mode. The interface compares with it to show an icon instead of a message.</summary>
        public static string ChangedTo(ModeId mode) => $"{mode} mode";

        /// <summary>The last run ended and nobody asked for it, so this one starts in Daily, whatever the mode of before. Set before <see cref="Start"/>.</summary>
        public bool StartInDaily { get; set; }

        public void Start(TimeSpan delay)
        {
            startsAt = steadyNow() + delay;
            thread.Start();
        }

        public ModeSettings GetSettings(ModeId which) { lock (settings) return settings.Get(which); }

        public bool MetersShown { get { lock (settings) return settings.TrayMeters; } }

        public void ShowMeters(bool show) => Post(() =>
        {
            lock (settings) settings.TrayMeters = show;
            Persist();
        });

        public OverlayView OverlayView { get { lock (settings) return settings.Overlay; } }

        public OverlayCorner OverlayCorner { get { lock (settings) return settings.OverlayCorner; } }

        public void SetOverlay(OverlayView view, OverlayCorner corner) => Post(() =>
        {
            lock (settings) { settings.Overlay = view; settings.OverlayCorner = corner; }
            Persist();
        });

        public bool ActivityLogged { get { lock (settings) return settings.ActivityLog; } }

        public void LogActivity(bool on) => Post(() =>
        {
            lock (settings) settings.ActivityLog = on;
            Persist();
            log($"Activity log {(on ? "on" : "off")}.");
        });

        public bool FramesLogged { get { lock (settings) return settings.FrameRates; } }

        public void LogFrames(bool on) => Post(() =>
        {
            lock (settings) settings.FrameRates = on;
            Persist();
            log($"Frame rates in the activity log {(on ? "on" : "off")}.");
        });

        public Shortcut ShortcutFor(ShortcutUse use) { lock (settings) return use == ShortcutUse.View ? settings.OverlayShortcut : use == ShortcutUse.Position ? settings.PositionShortcut : settings.FnLockShortcut; }

        public void SetShortcut(ShortcutUse use, Shortcut shortcut) => Post(() =>
        {
            lock (settings)
            {
                if (use == ShortcutUse.View) settings.OverlayShortcut = shortcut;
                else if (use == ShortcutUse.Position) settings.PositionShortcut = shortcut;
                else settings.FnLockShortcut = shortcut;
            }
            Persist();
        });

        /// <summary>Never in a session that writes nothing: some of those keys change the screen.</summary>
        public bool FnLock { get { lock (settings) return settings.FnLock && CanLockFn; } }

        public bool CanLockFn => readOnlyReason == null;

        public void SetFnLock(bool on) => Post(() =>
        {
            lock (settings) settings.FnLock = on;
            Persist();
        });

        public bool FnLockShown { get { lock (settings) return settings.TrayFnLock; } }

        public void ShowFnLock(bool show) => Post(() =>
        {
            lock (settings) settings.TrayFnLock = show;
            Persist();
        });

        public bool KeyNotices { get { lock (settings) return settings.KeyNotices; } }

        public PredatorUse PredatorKey { get { lock (settings) return settings.PredatorKey; } }

        public void SetKeys(PredatorUse predatorKey, bool notices) => Post(() =>
        {
            lock (settings) { settings.PredatorKey = predatorKey; settings.KeyNotices = notices; }
            Persist();
        });

        public ScreenSettings ScreenSettings { get { lock (settings) return settings.Screen; } }

        /// <summary>The file is written when this returns.</summary>
        public void KeepScreenSettings(ScreenSettings value)
        {
            lock (settings) settings.Screen = value;
            Persist();
        }

        public void SwitchMode(ModeId next) => Ask(() => Activate(next, true));

        /// <summary>The laptop's mode key: Daily, Games, Maximum and Daily again.</summary>
        public void NextMode() => Ask(() =>
        {
            ModeId next = mode == null ? ModeId.Daily : Settings.AllModes[(Array.IndexOf(Settings.AllModes, mode.Value) + 1) % Settings.AllModes.Length];
            log("Mode key pressed.");
            Activate(next, true);
        });

        public void SaveMode(ModeId which, ModeSettings value) => Post(() =>
        {
            lock (settings) settings.Set(which, value);
            Persist();
            log($"{which} edited: {Describe(which)}.");
            if (mode == which) Activate(which, false);
        });

        public IReadOnlyList<Profile> Profiles { get { lock (settings) return settings.Profiles; } }

        /// <summary>Keeps these values under a name. No mode changes. False without a name or without room.</summary>
        public bool SaveProfile(string name, ModeSettings values)
        {
            if (readOnlyReason != null) return false;
            var profile = new Profile(name, values);
            lock (settings) if (!settings.KeepProfile(profile.Name, profile.Values)) return false;
            Post(() =>
            {
                Persist();
                log($"Profile \"{profile.Name}\" saved: {Describe(profile.Values)}.");
            });
            return true;
        }

        public void DeleteProfile(string name)
        {
            if (readOnlyReason != null) return;
            lock (settings) if (!settings.RemoveProfile(name)) return;
            Post(() =>
            {
                Persist();
                log($"Profile \"{Profile.CleanName(name)}\" deleted.");
            });
        }

        public void ConfirmLimit() => Post(limits.Confirm);

        public void RevertLimit() => Post(() => limits.Revert("The previous CPU temperature limit was restored."));

        public LightSettings GetLights() { lock (settings) return settings.Lights; }

        /// <summary>Changes the lights at once, without waiting for the fans. The file is written with the next pass.</summary>
        public void SetLights(LightSettings value)
        {
            if (readOnlyReason != null) return;
            LightSettings before;
            lock (settings)
            {
                before = settings.Lights;
                settings.Lights = value;
            }
            lights.Choose(before, value);
            bool leaveKey = before.Enabled && before.ModeKey && !(value.Enabled && value.ModeKey);
            Post(() =>
            {
                unsaved = true;
                // The laptop puts its own color on the mode key when its mode is written, also if it is the same one.
                if (leaveKey && mode != null) SetLaptopMode(GetSettings(mode.Value).Laptop);
            });
        }

        /// <summary>Chooses between charging to 80 % (true) and to 100 % (false).</summary>
        public void LimitBattery(bool on) => Post(() => battery.Choose(on));

        /// <summary>Reads the battery limit again, for example when the window opens.</summary>
        public void CheckBattery() => Post(() => battery.Keep(false));

        /// <summary>Reads the graphics mode again, for example when the window opens, because another program may have changed it.</summary>
        public void CheckGraphics() => Post(graphics.Read);

        /// <summary>Asks for a graphics mode at the next start of Windows.</summary>
        public void SetGraphics(GraphicsMode wanted) => Post(() => graphics.Choose(wanted));

        /// <summary>
        /// Reads the CPU limits and the laptop's own mode again when the window opens, because something else may have changed them.
        /// It only reads: if they are others, the window says so and the user decides.
        /// </summary>
        public void CheckLimits() => Post(() =>
        {
            if (mode == null && readOnlyReason == null) return;
            try { laptopFound = laptop.ReadLaptopMode(); }
            catch (Exception error) { log($"The laptop's own mode could not be read: {error.Message}"); }
            limits.ReadAgain();
        });

        /// <summary>Windows says that the laptop is back. On this laptop it says so only after hibernation, see <see cref="AfterSleep"/>.</summary>
        public void Resumed() => Post(AfterSleep);

        /// <summary>
        /// After sleep the firmware may have dropped the fan control, the CPU limits or the battery limit. Windows says nothing about the usual sleep of this
        /// laptop (Modern Standby), so a gap between two passes counts as one too. After hibernation both come, in any order, and only the first one counts.
        /// </summary>
        private void AfterSleep()
        {
            DateTime now = steadyNow();
            if (now - wokeAt < FanLoop.SleepGap) return;
            wokeAt = now;
            log("Back from sleep.");
            if (mode != null) { modeInDoubt = true; limits.CheckLater(now, true); }
            battery.Keep(false);
            gpuClock.Resumed();
        }

        /// <summary>Before hibernation: the GPU clock limit goes away, and comes back after it. Waits a few seconds at most.</summary>
        public void Suspending()
        {
            var done = new ManualResetEventSlim();      // not disposed: the queue may still run the action after the wait
            if (Post(() => { log("Going to sleep."); wokeAt = DateTime.MinValue; gpuClock.ResetNow(); done.Set(); })) done.Wait(TimeSpan.FromSeconds(5));
        }

        /// <summary>The charger was plugged in or unplugged.</summary>
        public void ChargerChanged() => Post(() =>
        {
            fans?.ChargerChanged(steadyNow());
            charger.Follow();
        });

        /// <summary>Turns the option on or off. It works at once, also when the laptop already runs on battery.</summary>
        public void UseDailyOnBattery(bool on) => Post(() => charger.Choose(on));

        /// <summary>Chooses between starting in the last mode (true) and always in Daily (false).</summary>
        public void UseLastMode(bool on) => Post(() =>
        {
            lock (settings)
            {
                settings.RememberMode = on;
                if (on) settings.LastMode = charger.ModeBefore ?? mode ?? settings.LastMode;
            }
            Persist();
            log($"Mode at start: {(on ? "the last one used" : "Daily")}.");
        });

        /// <summary>The mode that the user wants at the start.</summary>
        private ModeId WantedFirst()
        {
            lock (settings) return settings.RememberMode ? settings.LastMode ?? ModeId.Daily : ModeId.Daily;
        }

        private ModeId FirstMode()
        {
            ModeId wanted = WantedFirst();
            if (wanted == ModeId.Daily || !StartInDaily) return wanted;
            log($"The last mode was {wanted}, but Anemos did not end properly: starting in Daily.");
            return ModeId.Daily;
        }

        /// <summary>Only the fans come before the first mode. The laptop's own mode, the lights and the limits wait for it.</summary>
        private void UseFansEarly()
        {
            var first = GetSettings(charger.First(StartInDaily ? ModeId.Daily : WantedFirst()));
            fans.Use(first.Fans, first.TargetTemp, (int)PowerLimits.Factory[PowerLimits.ThermalLimit], first.BaseBoost, first.MaxBoost);
        }

        /// <summary>The last run did not end properly: the laptop gets the safe values and no mode, until <see cref="Begin"/> or until the user chooses one.</summary>
        public void StartWaiting()
        {
            waiting = true;
            thread.Start();
        }

        /// <summary>The user answered: Daily starts now.</summary>
        /// <param name="testedValues">The three modes get the values that Anemos brings. The lights, the screen and the rest stay.</param>
        public void Begin(bool testedValues) => Post(() =>
        {
            if (testedValues)
            {
                lock (settings) settings.UseTestedModes();
                Persist();
                log("The three modes have the tested values again.");
            }
            if (mode == null) charger.Start(ModeId.Daily);
            else if (testedValues) Activate(mode.Value, false);
        });

        /// <summary>Windows ends the session: there is little time, and a restart removes the CPU limits by itself. Set before <see cref="Dispose"/>.</summary>
        public bool SessionEnds { get; set; }

        /// <summary>The session ends without a restart: the processor would keep the CPU limits of the mode, and Windows would be slow at the next sign-in. Set before <see cref="Dispose"/>.</summary>
        public bool SignsOut { get; set; }

        /// <summary>The last run ended with a sign-out, since the same start of Windows. Set before <see cref="Start"/>.</summary>
        public bool AfterSignOut { get; set; }

        /// <summary>After <see cref="Dispose"/>: the laptop has the safe values, and nothing of a mode is left.</summary>
        public bool LeftSafe { get; private set; }

        /// <returns>False when nobody will do it: Anemos closes, or the control ended.</returns>
        private bool Post(Action action)
        {
            try { queue.Add(action); return true; }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>For a change of mode by the user, who is told when it cannot come now.</summary>
        private void Ask(Action action)
        {
            Post(action);
            if (trouble is string reason) Tell(reason);
        }

        /// <summary>One thing that goes wrong is written down, and it does not end the control of the fans.</summary>
        private bool Try(Action step, string what)
        {
            try { step(); return true; }
            catch (Exception error) { log($"ERROR in {what}: {error}"); return false; }
        }

        /// <summary>Tries until the laptop answers. False when Anemos closes before.</summary>
        private bool Open()
        {
            for (int tries = 1; ; tries++)
            {
                try
                {
                    laptop = openLaptop();
                    fans = new FanLoop(laptop, log, Thread.Sleep, readPower, sensorWatch);
                    // A previous run that was killed leaves its last boost in place.
                    if (!laptop.ReadOnly && laptop.ReadFanMode() == FanMode.Custom) fans.RestoreAuto();
                    if (tries > 1) log($"The laptop answers now, after {tries} tries.");
                    trouble = null;
                    return true;
                }
                catch (Exception error)
                {
                    if (tries == 1 || tries == QuickTries) log($"The laptop does not answer (try {tries}): {error.Message}");
                    Try(() => (laptop as IDisposable)?.Dispose(), "the interface of the laptop");
                    laptop = null;
                    fans = null;
                }
                trouble = "The laptop does not answer. Anemos controls nothing until it does, and keeps trying.";
                if (tries == TriesBeforeNotice) Try(() => Tell(trouble), "a notice");
                Try(Publish, "the window");
                if (closing.Wait(tries < QuickTries ? OpenAgain : OpenAgainLater)) return false;
            }
        }

        /// <summary>Too many errors: from now on Anemos only says so.</summary>
        private void Stop(bool fansInAuto)
        {
            stopped = true;
            queue.CompleteAdding();
            fans = null;
            mode = null;
            startsAt = null;
            shownCpu = shownGpu = 0;
            trouble = "Anemos had to stop because of repeated errors. " +
                (fansInAuto ? "The laptop controls the fans. Quit Anemos and open it again." : "The fans could not be given back to the laptop. Save your work and restart it.");
            Try(() => Tell(trouble), "a notice");
            Try(Publish, "the window");
        }

        private void Run()
        {
            bool failed = false;
            try
            {
                if (!Open()) return;

                if (waiting && readOnlyReason == null)
                {
                    SetLaptopMode(LaptopMode.Balanced);
                    limits.UseSafe();
                }

                if (startsAt > steadyNow() && readOnlyReason == null) UseFansEarly();
                if (AfterSignOut) limits.ReadAfterSignOut();

                CheckBattery();     // after the first pass: the fans come first
                CheckGraphics();

                var clock = Stopwatch.StartNew();
                TimeSpan next = TimeSpan.Zero;
                int failedPasses = 0;
                while (!stopping)
                {
                    // A mode change must be heard at once, not at the next pass.
                    if (passNow) { passNow = false; next = clock.Elapsed; }
                    TimeSpan left = next - clock.Elapsed;
                    if (left > TimeSpan.Zero && queue.TryTake(out Action action, left))
                    {
                        if (!Try(action, "a change")) Try(() => Tell("Anemos could not finish the last change. Its log says why."), "a notice");
                    }
                    else if (left <= TimeSpan.Zero)
                    {
                        next = clock.Elapsed + PassEvery;
                        failedPasses = Try(() => Pass(steadyNow()), "a pass") ? 0 : failedPasses + 1;
                        if (failedPasses == FailedPassesAllowed) throw new InvalidOperationException($"{failedPasses} passes in a row failed.");
                    }
                    Try(Publish, "the window");
                }
            }
            catch (Exception error)
            {
                log($"ERROR: control stopped. {error}");
                failed = true;
            }
            finally
            {
                var ending = Stopwatch.StartNew();
                Try(lights.Close, "the lights");        // before the laptop's own mode is written, because the keyboard blinks then
                // A laptop that never answered may still have the boost of a run that was killed: then the guard tries later.
                bool safe = fans == null ? readOnlyReason != null : !fans.Controlling || fans.RestoreAuto();
                if (failed) Stop(safe);         // the user knows it at once, and the rest takes some seconds
                if (SignsOut) limits.SendSafe();        // XTU gets ready and writes while the GPU clock is reset
                Try(gpuClock.ResetNow, "the GPU clock limit");
                safe &= !gpuClock.MaybeLocked;
                if (unsaved) Persist();
                if (SignsOut) limits.WaitSent(LongestSignOut - ending.Elapsed);     // before the keyboard blinks, or XTU would wait for it
                if (laptopMode != null)
                {
                    SetLaptopMode(LaptopMode.Balanced);      // nobody else would change it
                    safe &= laptopMode != null;
                }
                Try(lights.Dispose, "the lights");      // after the last change of mode, which uses it
                Try(() => (laptop as IDisposable)?.Dispose(), "the interface of the laptop");
                // The slowest one: about six seconds. The fans are already in Auto.
                LeftSafe = (SessionEnds ? !limits.Touched : limits.LeaveSafe()) && safe;
                if (failed) Try(Publish, "the window");         // with the safe limits
            }
        }

        private void Pass(DateTime now)
        {
            double seconds = lastPassAt == DateTime.MinValue ? 0 : Math.Min((now - lastPassAt).TotalSeconds, 2 * FanController.StepSeconds);
            bool slept = lastPassAt != DateTime.MinValue && now - lastPassAt > FanLoop.SleepGap;
            lastPassAt = now;
            if (slept) AfterSleep();
            if (mode == null && startsAt != null && now >= startsAt) charger.Start(FirstMode());

            fans.Pass(now);
            TellStuckSensor();
            bool known = fans.State != FanState.NoSensor && !fans.SensorStuck;     // nothing else may follow a temperature that says nothing
            if (governor != null && mode != null && known && fans.Last != null)
            {
                var m = GetSettings(mode.Value);
                int ceiling = m.Fans == FanSetting.Auto ? 0 : m.MaxBoost;     // with the factory's fans, the clock is the only step
                gpuClock.Want(governor.Step(fans.Last.Cpu, fans.Last.Gpu, seconds, fans.Boost, ceiling, gpuClock.Busy(now), gpuClock.LastClock));
            }
            gpuClock.Pass(now, fans.State != FanState.NoSensor && fans.Last != null && fans.Last.Gpu > 0);
            if (steadied != fans.Last)      // the same one again: the sensors did not answer this time
            {
                steadied = fans.Last;
                shownCpu = steadyCpu.Add(steadied.Cpu, now);
                shownGpu = steadyGpu.Add(steadied.Gpu, now);
            }

            // The laptop's own mode also sets CPU limits.
            if (fans.TimesTaken != timesTaken)
            {
                timesTaken = fans.TimesTaken;
                modeInDoubt |= !fans.TakenByCharger;
                if (mode != null && readOnlyReason == null)
                {
                    log("The laptop's own mode may have changed: checking the CPU limits.");
                    limits.CheckLater(now, true);
                }
            }

            if (limits.Due(now) && mode != null)
            {
                KeepLaptopMode(GetSettings(mode.Value).Laptop);
                limits.Apply();
            }
            if (unsaved) { unsaved = false; Persist(); }
            limits.Pass(now);
            if (mode != null && known) limits.Watch(fans.Last, fans.Boost, seconds);
            if (mode != null && now - lastReport >= ReportEvery) { lastReport = now; Report(); }
        }

        private void TellStuckSensor()
        {
            if (fans.SensorStuck == sensorStuck) return;
            sensorStuck = fans.SensorStuck;
            Tell(sensorStuck
                ? $"The CPU temperature is stuck at {fans.Last.Cpu} °C.{(fans.State == FanState.StuckSensor ? " The fans run faster to be safe." : "")} Save your work and shut down the laptop."
                : "The CPU temperature moves again. The fans are back to normal.");
        }

        private void Activate(ModeId next, bool byUser)
        {
            // Leaving a mode with an unconfirmed limit means that the limit was not accepted.
            if (next != mode) limits.Revert(null);
            bool changed = next != mode;
            mode = next;
            if (changed || byUser) charger.Forget();
            if (byUser) RememberMode(next);
            startsAt = null;
            limits.Restart();
            SetLaptopMode(GetSettings(next).Laptop);
            if (readOnlyReason == null) ChooseGpuClock(GetSettings(next), changed);
            UseFans();
            lights.Follow(next);
            if (changed) log($"Mode {next}: {Describe(next)}.");
            if (changed && byUser) Tell(ChangedTo(next));
            limits.Apply();
        }

        /// <summary>Also without the option, so that it works from the moment it is turned on.</summary>
        private void RememberMode(ModeId chosen)
        {
            lock (settings)
            {
                if (settings.LastMode == chosen) return;
                settings.LastMode = chosen;
            }
            unsaved = true;
        }

        /// <summary>A fixed limit, or the governor's. The same automatic mode again keeps the governor, so its limit does not start over.</summary>
        private void ChooseGpuClock(ModeSettings m, bool changed)
        {
            if (!changed && governor != null && m.GpuClockAuto && governor.Matches(m.TargetTemp, m.GpuClock)) return;
            gpuClock.Choose(m.GpuClockAuto);
            governor = m.GpuClockAuto ? new GpuClockGovernor(m.TargetTemp, m.GpuClock) : null;
            gpuClock.Want(m.GpuClockAuto ? 0 : m.GpuClock);
        }

        /// <summary>Makes sure that the laptop is still in this mode. It only writes when there is a reason, because the keyboard blinks every time.</summary>
        private void KeepLaptopMode(LaptopMode wanted)
        {
            bool write = modeInDoubt || laptopMode != wanted;
            modeInDoubt = false;
            if (!write && readOnlyReason == null)
            {
                try
                {
                    LaptopMode? found = laptop.ReadLaptopMode();
                    write = found != wanted;
                    if (write) log($"The laptop's own mode was {found?.ToString() ?? "another one"}: setting {wanted} again.");
                }
                catch (Exception error) { log($"The laptop's own mode could not be read: {error.Message}"); }
            }
            if (write) SetLaptopMode(wanted);
        }

        private void SetLaptopMode(LaptopMode wanted)
        {
            if (readOnlyReason != null) return;
            try
            {
                // The keyboard blinks now, so nothing else may be half done: a write of the CPU limits takes about 0.2 s, and the lights 0.2 s.
                if (!blink.BeforeBlink() | !lights.Hold(WaitForLights)) log("The laptop's own mode did not wait longer for another write.");
                try { laptop.SetLaptopMode(wanted); }
                finally { blink.Start(); lights.Release(); }        // it may have been written, whatever the laptop answers
                lights.LaptopModeWritten(wanted);
                if (wanted == laptopMode && wanted == laptopFound) return;
                laptopMode = laptopFound = wanted;
                log($"Laptop mode {wanted}.");
                // The laptop must never keep CPU limits of its own over ours: look again when it has had time to settle.
                limits.CheckLater(steadyNow(), false);
            }
            catch (Exception error)
            {
                laptopMode = laptopFound = null;
                log($"The laptop's own mode could not be set to {wanted}: {error.Message}");
                Tell("The laptop's own mode could not be changed. Fan control and CPU limits keep working.");
            }
        }

        private void UseFans()
        {
            var value = GetSettings(mode.Value);
            fans.Use(value.Fans, value.TargetTemp, limits.Wanted(), value.BaseBoost, value.MaxBoost);
            passNow = true;
        }

        private void Report()
        {
            var r = fans.Last;
            log($"{mode}: CPU {r.Cpu} °C, GPU {r.Gpu} °C, boost {fans.Boost} %, {r.CpuFan} / {r.GpuFan} RPM, {fans.State}{(limits.Held ? ", limited by temperature" : "")}{(gpuClock.Applied > 0 ? $", GPU up to {gpuClock.Applied} MHz" : "")}.");
        }

        private string Describe(ModeId which) => Describe(GetSettings(which));

        private static string Describe(ModeSettings m)
        {
            string fan = m.Fans == FanSetting.Auto ? "fans in Auto" : $"target {m.TargetTemp} °C, boost {m.BaseBoost} to {m.MaxBoost} %";
            return $"{PowerLimits.From(m, m.ThermalLimit).Describe()}, {fan}, laptop in {m.Laptop}{GpuClockText(m)}";
        }

        private static string GpuClockText(ModeSettings m)
        {
            if (m.GpuClock == 0) return "";
            return m.GpuClockAuto ? $", GPU clock automatic down to {m.GpuClock} MHz" : $", GPU clock up to {m.GpuClock} MHz";
        }

        private void Persist()
        {
            if (readOnlyReason != null) return;
            try { lock (settings) save(settings); }
            catch (Exception error)
            {
                log($"The configuration could not be saved: {error.Message}");
                Tell("The configuration could not be saved.");
            }
        }

        private void Publish()
        {
            var handler = Updated;
            if (handler == null) return;
            ModeSettings current = null;
            int previous = 0;
            bool daily, remember, stuck = fans?.SensorStuck == true;
            lock (settings) { daily = settings.DailyOnBattery; remember = settings.RememberMode; }
            if (mode != null)
                lock (settings) { current = settings.Get(mode.Value); previous = settings.ConfirmedLimit(mode.Value); }
            handler(new Snapshot
            {
                Mode = mode, Settings = current, Reading = fans?.Last ?? new Reading(), SensorStuck = stuck, ShownCpu = stuck ? 0 : shownCpu, ShownGpu = shownGpu, Fans = fans?.State ?? FanState.Starting, Boost = fans?.Boost ?? 0,
                Power = limits.State, Active = limits.Active, ReadAt = limits.ReadAt, PowerError = limits.Error, LimitedByTemperature = limits.Held,
                EffectiveLimit = mode == null ? 0 : limits.Wanted(), ConfirmBefore = limits.ConfirmBefore, PreviousLimit = previous,
                Trouble = trouble, Stopped = stopped,
                StartsAt = mode == null && fans != null ? startsAt : null, StartsWith = mode == null && startsAt != null ? charger.First(StartInDaily ? ModeId.Daily : WantedFirst()) : (ModeId?)null, ReadOnlyReason = readOnlyReason, Laptop = laptopFound, BatteryLimit = battery.Limit,
                DailyOnBattery = daily, RememberMode = remember, ModeBefore = charger.ModeBefore, ActivityLogged = ActivityLogged, FramesLogged = FramesLogged,
                Graphics = graphics.Next, GraphicsInUse = graphics.InUse, GpuClock = gpuClock.Applied, GpuClockHeld = gpuClock.Held
            });
        }

        /// <summary>Stops the loop and waits until the fans are back in Auto.</summary>
        public void Dispose()
        {
            Post(() => stopping = true);
            queue.CompleteAdding();
            closing.Set();
            if (thread.IsAlive && !thread.Join(TimeSpan.FromSeconds(SessionEnds ? 30 : 90))) log("ERROR: the control thread did not stop in time.");
        }
    }
}
