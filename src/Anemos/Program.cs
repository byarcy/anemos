using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.Setup;
using Anemos.UI;
using Microsoft.Win32;

// Every library that Anemos calls belongs to Windows. Without this, Windows looks first in the folder of the program.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Anemos
{
    /// <summary>
    /// Start-up options:
    ///   (none)            starts the app, or shows the window if it is already running. A copy that is not the installed one offers to install itself, see Welcome
    ///   --logon           starts hidden and applies the first mode some seconds later, see ModeManager.WaitAfterSignIn (used at the start of Windows)
    ///   --guard           sets the safe values if Anemos ended and could not do it, see Guard
    ///   --mode <name>     asks the running copy to switch to Daily, Games or Maximum
    ///   --read-only       shows the sensors and blocks every hardware write
    ///   --probe           writes a read-only report to the data folder
    ///   --hardware-test   checks the fans, the CPU limits, the battery limit or the lights step by step, see HardwareTest
    ///   --install, --uninstall
    /// Any other copy than the installed one works from a safe folder, see SafeCopy, and opens the app only with --read-only.
    /// </summary>
    internal static class Program
    {
        private const string ShowEventName = "Anemos.Show", QuitEventName = "Anemos.Quit", ClosingEventName = "Anemos.Closing";

        public static string Version
        {
            get
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                return version.ToString(version.Build > 0 ? 3 : 2);
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            if (!SafeCopy.IsThis) return PrepareFolder() ? SafeCopy.Run(args) : 1;

            string option = args.FirstOrDefault() ?? "";
            if (option == XtuWorker.Switch) return XtuWorker.Run(args.Skip(1).ToArray());
            if (option == ScreenWorker.Switch) return ScreenWorker.Run(args.Skip(1).ToArray());
            if (option == ScreenWorker.QuestionSwitch) return ScreenWorker.Ask(args.Skip(1).ToArray());

            if (option == Guard.Switch) return Guard.Run(ClosingEventName);

            if (!PrepareFolder()) return 1;
            switch (option)
            {
                case "--probe": return Probe.Run();
                case "--hardware-test": return HardwareTest.Run(args.ElementAtOrDefault(1));
                case "--install": return Installer.Install();
                case "--uninstall": return Installer.Uninstall();
                case "--mode": return AskForMode(args.ElementAtOrDefault(1));
                case "" when !Installer.IsInstalledCopy: return Welcome.Run();
                default: return RunApp(args.Contains("--logon"), args.Contains("--read-only") || !Installer.IsInstalledCopy);
            }
        }

        private static bool PrepareFolder()
        {
            try { Log.PrepareFolder(); return true; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                MessageBox.Show($"Anemos cannot use its data folder, {Log.Folder}. {error.Message}", "Anemos", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private static string ModeEventName(ModeId mode) => "Anemos.Mode." + mode;

        private static int AskForMode(string name)
        {
            foreach (ModeId mode in Settings.AllModes)
            {
                if (!string.Equals(name, mode.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                return NamedEvent.Send(ModeEventName(mode)) ? 0 : 2;       // 2: not running
            }
            return 1;
        }

        /// <summary>Asks a running copy to end and waits for it. Returns false if it is still there.</summary>
        public static bool StopRunningCopy()
        {
            NamedEvent.Send(QuitEventName);
            // The guard takes the same lock while it works. Both need some seconds for the CPU limits.
            for (int i = 0; i < 200; i++)
            {
                if (!RunLock.Taken && !Installer.InstalledCopyRuns) return true;
                Thread.Sleep(500);
            }
            return false;
        }

        /// <summary>Why this session must not write to the hardware, or null when it can.</summary>
        public static string BlockedReason()
        {
            string problem = Support.Problem();
            return problem == null ? null : "Read only. " + problem;
        }

        private static int RunApp(bool logon, bool readOnly)
        {
            using (var closing = NamedEvent.Listen(ClosingEventName, EventResetMode.ManualReset))
                return OpenCopyShows(closing, () => RunLock.Taken, () => NamedEvent.Send(ShowEventName)) ? 0 : RunAlone(closing, logon, readOnly);
        }

        /// <summary>The usual way when Anemos is already open: it hears it at once, before this copy tries to get the lock. False when this copy has to go on.</summary>
        /// <param name="taken">Somebody has the lock: another copy, the guard or the hardware test. Only a copy of Anemos hears <paramref name="askToShow"/>.</param>
        internal static bool OpenCopyShows(WaitHandle closing, Func<bool> taken, Func<bool> askToShow) =>
            !closing.WaitOne(0) && taken() && askToShow() && !closing.WaitOne(RunLock.Moment);       // it may be closing in this very moment, and then nobody hears it

        private static int RunAlone(EventWaitHandle closing, bool logon, bool readOnly)
        {
            using (var show = NamedEvent.Listen(ShowEventName, EventResetMode.AutoReset))
            using (var quit = NamedEvent.Listen(QuitEventName, EventResetMode.AutoReset))
            using (var only = RunLock.Take() ?? (closing.WaitOne(0) ? RunLock.Take(LongestEnd) : null))       // the last copy, or the guard, may still be setting the safe values
            {
                if (only == null)
                {
                    show.Dispose();     // so that only the other copy can have this event
                    if (closing.WaitOne(0)) Log.Write("Anemos did not open, because the last copy did not end in time.");
                    else if (!NamedEvent.Send(ShowEventName)) TellAboutOther(logon);
                    return 0;
                }
                closing.Reset();
                if (Installer.IsInstalledCopy) Installer.WaitForKey(false);

                string reason = readOnly ? "Read only: hardware writes are blocked in this session." : BlockedReason();
                string configuration = Settings.DefaultPath;
                Log.Write($"Anemos v{Version} started{(reason == null ? "" : ". " + reason)}");
                var settings = Settings.Load(configuration, Log.Write);

                // How the last run ended. A read-only session controls nothing, so it leaves no mark.
                var mark = reason == null ? new RunMark(RunMark.DefaultPath) : null;
                var left = mark?.Read();
                bool failed = left?.Unexpected == true, sessionEnds = false, safe;
                if (failed) Log.Write("The last run of Anemos ended and nobody asked for it.");

                string gpuClockMarker = Guard.GpuClockMarker;
                void KeepGpuClockMarker(bool on)
                {
                    try { if (on) File.WriteAllText(gpuClockMarker, DateTime.Now.ToString("s")); else File.Delete(gpuClockMarker); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Write($"The GPU clock marker could not be kept: {error.Message}"); }
                }

                // The first one, so that it ends the last: the fans go back to Auto before it.
                using (var frames = new FrameCounter(Installer.Folder, Log.Write))
                using (var load = Meter.Load(Log.Write))
                using (var power = Meter.CpuPower(Log.Write))
                using (var keyboard = new KeyboardUse(Log.Write))
                using (var manager = new ModeManager(() => new AcerWmi(reason != null), new XtuClient(reason != null, Log.Write, new XtuRestart(Path.Combine(Log.Folder, "xtu-restarted"), Log.Write)), new LightChip(reason != null), load.Read,
                    settings, s => s.Save(configuration), Log.Write, reason, OnBattery, null, new NvidiaSmi(reason != null), File.Exists(gpuClockMarker), KeepGpuClockMarker,
                    () => power.Read() / 1000, null, Log.WriteLights, keyboard))
                {
                    // Last resort: if anything fails outside the control loop, the fans still go back to Auto.
                    AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
                    {
                        Log.Write($"ERROR: {e.ExceptionObject}");
                        manager.Dispose();
                    };
                    var screens = new ScreenManager(new ScreenClient(reason != null, Log.Write), OnBattery, manager.ScreenSettings, manager.KeepScreenSettings, Log.Write);
                    using (var around = new SurroundingsReader(() => screens.View.State?.Chosen, Log.Write))
                    using (var vitals = new VitalsReader(new NvidiaSmi(true).ReadWatts, Log.Write))
                    using (var history = new HistoryKeeper(vitals.Read, Log.Write))
                    using (var activity = new ActivityLog(Log.ActivityFolder, () => reason == null && manager.ActivityLogged, () => AddVitals(around.Read(), history.Latest), game => frames.Measure(manager.FramesLogged ? game : null), Log.Write))
                    {
                        vitals.Watched = () => history.Watched;
                        manager.Updated += activity.Add;
                        manager.Updated += history.Add;
                        history.Start();
                        ThreadPool.QueueUserWorkItem(state =>
                        {
                            try { history.Load(Log.ActivityFolder, DateTime.Now); }
                            catch (Exception error) { Log.Write($"Charts: {error.Message}"); }
                        });
                        try { Log.PrepareActivityFolder(); activity.Start(); }
                        catch (Exception error) { Log.Write($"The activity log is not available: {error.Message}"); }
                        manager.StartInDaily = failed;
                        manager.AfterSignOut = left?.State == RunMark.State.SessionEnd && WindowsSession.SameBoot(left.Boot, WindowsSession.Boot);
                        mark?.Write(RunMark.State.Running);
                        if (mark != null) Installer.Watch(true);
                        // With the values that Anemos brings there is nothing to ask.
                        Action keepCopy = !failed || settings.ModesAreTested ? null : (Action)(() => KeepCopy(configuration));
                        bool byUser = RunInterface(manager, screens, keyboard, history, () => activity.LastRate?.Average, show, quit, !logon, logon ? ModeManager.WaitAfterSignIn : TimeSpan.Zero,
                            signsOut => { sessionEnds = true; manager.SessionEnds = true; manager.SignsOut = signsOut; mark?.Write(RunMark.State.SessionEnd); }, keepCopy,
                            settings.Damaged ? "The configuration could not be read. Anemos uses its tested values, and keeps a copy of the file." : null);
                        if (!sessionEnds)
                        {
                            closing.Set();      // who opens Anemos now waits for the end of this copy
                            // Not when an installer closed it, which replaces the files.
                            if (byUser && mark != null && manager.PredatorKey == PredatorUse.Open) Installer.WaitForKey(true);
                            mark?.Write(RunMark.State.Closing);
                        }
                    }
                    manager.Dispose();
                    safe = manager.LeftSafe;
                }
                // If something could not be set, the guard tries again.
                if (mark != null && !sessionEnds && safe)
                {
                    mark.Delete();
                    Installer.Watch(false);
                }
                Log.Write("Anemos ended.");
                return 0;
            }
        }

        private static readonly TimeSpan LongestEnd = TimeSpan.FromSeconds(100);

        /// <summary>Something else has the lock, and it has no window for this user.</summary>
        private static void TellAboutOther(bool logon)
        {
            const string reason = "Anemos did not open, because another copy of it is working. It may be a hardware test, or Anemos may be open for another user of this laptop.";
            Log.Write(reason);
            if (!logon) MessageBox.Show(reason, "Anemos", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>The values of the user, before the tested ones replace them.</summary>
        private static void KeepCopy(string configuration)
        {
            string copy = configuration + ".before-tested";
            try { File.Copy(configuration, copy, true); Log.Write($"The configuration of before is in {copy}."); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Write($"The configuration could not be copied: {error.Message}"); }
        }

        /// <summary>The activity log saves what the charts already read.</summary>
        private static Surroundings AddVitals(Surroundings around, HistoryPoint latest)
        {
            if (latest == null || DateTime.Now - latest.Time > TimeSpan.FromSeconds(3 * HistoryKeeper.Seconds)) return around;
            around.Ssd = latest.Ssd;
            around.GpuLoad = latest.GpuLoad;
            around.MemoryGb = latest.MemoryGb;
            return around;
        }

        private static bool OnBattery() =>
            System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline;

        internal static QuestionWindow AskAboutValues(Action<bool> answered)
        {
            var question = new QuestionWindow("Anemos did not end properly",
                "The last time, Anemos or the laptop stopped without closing it. If the laptop was too slow or too hot, use the tested values of Anemos for Daily, Games and Maximum. " +
                "The lights, the screen and the rest do not change.\n\nUntil you answer or choose a mode, the laptop has safe values: 35 / 50 W and 92 °C.",
                "Keep my values", "Use the tested ones");
            question.Answered += answered;
            question.Show();
            question.Activate();
            return question;
        }

        /// <summary>Returns true when the user closed Anemos, and false when it was an installer or Windows.</summary>
        private static bool RunInterface(ModeManager manager, ScreenManager screens, KeyboardUse keyboard, HistoryKeeper history, Func<double?> readFrames, EventWaitHandle show, EventWaitHandle quit, bool open, TimeSpan delay, Action<bool> sessionEnds, Action keepCopy, string news)
        {
            // Draw with the processor, before any window exists. Installed copies also have the empty d3d9.dll of the
            // NoDirect3D project, because this setting alone still loads the driver of the GPU that has the screen.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (sender, e) =>
            {
                Log.Write($"ERROR in the interface: {e.Exception}");
                e.Handled = true;       // the window is not worth losing the fan control
            };

            var window = new MainWindow(manager, screens) { History = history, AtLogon = Installer.AtLogon };
            var notice = new NoticeWindow();
            var keyNotice = new KeyNotice { Below = () => notice.IsVisible ? notice.ActualHeight : 0 };
            notice.IsVisibleChanged += (sender, e) => keyNotice.Place();
            notice.SizeChanged += (sender, e) => keyNotice.Place();
            var overlay = new OverlayWindow { ReadFrames = readFrames };
            window.Overlay = overlay;
            ModeId? mode = null;
            QuestionWindow question = null;
            bool byUser = true;

            // The Predator key: a window that is behind others comes to the front first.
            void OpenOrClose()
            {
                if (window.IsVisible && window.IsActive) window.Hide();
                else Open();
            }

            void Open()
            {
                window.Show();
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
            }

            using (var modeKey = new ModeKey(Log.Write))
            using (var keys = new KeyWatch(modeKey, keyboard, Log.Write))
            using (var hotkey = new Hotkey())
            using (var positionHotkey = new Hotkey())
            using (var fnHotkey = new Hotkey())
            using (var tray = new TrayIcon(manager.SwitchMode, Open, app.Shutdown, manager.MetersShown, manager.ShowMeters, manager.FnLockShown, manager.ShowFnLock, screens, overlay))
            {
                modeKey.Pressed += manager.NextMode;
                hotkey.Pressed += overlay.Next;
                positionHotkey.Pressed += overlay.NextCorner;
                keys.PredatorPressed += use => { if (use == PredatorUse.Overlay) overlay.Next(); else OpenOrClose(); };
                window.ShowKeys(manager.PredatorKey, manager.KeyNotices);
                window.ChooseKeys = (predator, notices) => { keys.Choose(predator, notices); manager.SetKeys(predator, notices); };
                Hotkey HotkeyFor(ShortcutUse use) => use == ShortcutUse.View ? hotkey : use == ShortcutUse.Position ? positionHotkey : fnHotkey;
                foreach (ShortcutUse use in Enum.GetValues(typeof(ShortcutUse)))
                    if (!HotkeyFor(use).Use(manager.ShortcutFor(use))) Log.Write($"Another program uses {manager.ShortcutFor(use)}, so that shortcut does not work.");
                window.UseShortcut = (use, shortcut) => HotkeyFor(use).Use(shortcut);
                // What the keys really do: another program may have taken them.
                void ShowFn() => window.FnLocked = tray.FnLocked = keys.FnLocked;
                void LockFn(bool on)
                {
                    if (!manager.CanLockFn) return;
                    keys.LockFn(on, true);
                    ShowFn();
                    manager.SetFnLock(keys.FnLocked);
                }
                fnHotkey.Pressed += () => LockFn(!keys.FnLocked);
                window.LockFn = LockFn;
                window.MetersShown = manager.MetersShown;
                window.ShowMeters = tray.ShowMeters;
                tray.MetersChanged += shown => window.MetersShown = shown;
                void OnDispatcher(Action action) => app.Dispatcher.BeginInvoke(action);

                keys.BrightnessChanged += level => OnDispatcher(() => keyNotice.DisplayBrightness(level, mode));
                keys.Happened += news => OnDispatcher(() => keyNotice.Display(news, mode));
                manager.Updated += snapshot => OnDispatcher(() =>
                {
                    mode = snapshot.Mode;
                    tray.Update(snapshot);
                    window.Update(snapshot);
                    overlay.Update(snapshot);
                    if (mode != null) question?.Close();        // a mode was chosen without answering
                });
                screens.Updated += view => OnDispatcher(() =>
                {
                    tray.Update(view);
                    window.Update(view);
                });
                screens.Failed += message => OnDispatcher(() => notice.Add(message, Palette.Mode(mode)));
                manager.Notice += message => OnDispatcher(() =>
                {
                    if (message == ChargerFollower.OnBattery) { keyNotice.Display(ModeId.Daily, "On battery"); return; }
                    foreach (ModeId one in Settings.AllModes)
                        if (message == ModeManager.ChangedTo(one)) { keyNotice.Display(one); return; }
                    notice.Add(message, Palette.Mode(mode));
                });

                var waitShow = ThreadPool.RegisterWaitForSingleObject(show, (state, timedOut) => OnDispatcher(Open), null, -1, false);
                var waitQuit = ThreadPool.RegisterWaitForSingleObject(quit, (state, timedOut) => OnDispatcher(() => { byUser = false; app.Shutdown(); }), null, -1, true);
                var modeEvents = Settings.AllModes.ToDictionary(m => m, m => NamedEvent.Listen(ModeEventName(m), EventResetMode.AutoReset));
                var modeWaits = modeEvents.Select(pair => ThreadPool.RegisterWaitForSingleObject(pair.Value, (state, timedOut) => manager.SwitchMode(pair.Key), null, -1, false)).ToList();
                PowerModeChangedEventHandler power = (sender, e) => { if (e.Mode == PowerModes.Suspend) manager.Suspending(); if (e.Mode == PowerModes.Resume) manager.Resumed(); if (screens.PowerChanged()) manager.ChargerChanged(); };
                SystemEvents.PowerModeChanged += power;
                EventHandler display = (sender, e) => { screens.Refresh(); OnDispatcher(window.FitScreen); };
                SystemEvents.DisplaySettingsChanged += display;
                // Windows says this when it changes between light and dark.
                UserPreferenceChangedEventHandler preferences = (sender, e) => { if (e.Category == UserPreferenceCategory.General) OnDispatcher(Look.Refresh); };
                SystemEvents.UserPreferenceChanged += preferences;
                // Windows may end the process right after this event, so the fans go back to Auto here.
                // It may also cancel the restart later and leave the session open: the guard then sets the safe values.
                app.SessionEnding += (sender, e) => { byUser = false; sessionEnds(e.ReasonSessionEnding == ReasonSessionEnding.Logoff); manager.Dispose(); };

                app.Startup += (sender, e) =>
                {
                    if (keepCopy == null) manager.Start(delay);
                    else
                    {
                        manager.StartWaiting();
                        question = AskAboutValues(tested =>
                        {
                            if (tested) keepCopy();
                            manager.Begin(tested);
                        });
                    }
                    screens.Start();
                    keys.Choose(manager.PredatorKey, manager.KeyNotices);
                    keys.LockFn(manager.FnLock, false);
                    ShowFn();
                    if (open) Open();
                    if (news != null) notice.Display(news, Palette.Mode(ModeId.Daily));
                    overlay.Choose(manager.OverlayView, manager.OverlayCorner);
                    overlay.Save = manager.SetOverlay;      // after the choice that was read, which needs no saving
                };
                app.Run();

                SystemEvents.PowerModeChanged -= power;
                SystemEvents.DisplaySettingsChanged -= display;
                SystemEvents.UserPreferenceChanged -= preferences;
                waitShow.Unregister(null);
                waitQuit.Unregister(null);
                modeWaits.ForEach(wait => wait.Unregister(null));
                foreach (var request in modeEvents.Values) request.Dispose();
                window.Quitting = true;
            }
            return byUser;
        }
    }
}
