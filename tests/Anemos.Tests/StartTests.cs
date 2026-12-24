using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.Setup;

namespace Anemos.Tests
{
    /// <summary>How Anemos starts and ends: the first mode, the safe values, the guard, and the limits that keep the laptop usable.</summary>
    public static class StartTests
    {
        private const string SignIn = "134264477490000000";
        private const long Boot = 1797623300;
        private const string SafeValues = "48=35 47=50 49=1 66=16 32006=92";

        private static void WaitFor(Func<bool> condition, string what)
        {
            for (int i = 0; i < 160; i++)
            {
                if (condition()) return;
                Thread.Sleep(50);
            }
            throw new Exception("Not seen in time: " + what);
        }

        private sealed class Run : IDisposable
        {
            public readonly FakeLaptop Laptop = new FakeLaptop();
            public readonly ModeManager Manager;
            public volatile Snapshot Last;
            public readonly FakePower Power = new FakePower();
            public bool Battery;

            public Run(Settings settings, bool battery = false, bool unexpected = false, bool wait = false, string readOnly = null)
            {
                Battery = battery;
                Laptop.ReadOnly = readOnly != null;
                Manager = new ModeManager(() => Laptop, Power, new FakeLights(), () => 50, settings, s => { }, text => { }, readOnly, () => Battery) { StartInDaily = unexpected };
                Manager.Updated += s => Last = s;
                if (wait) Manager.StartWaiting(); else Manager.Start(TimeSpan.Zero);
            }

            public string LastLimits { get { lock (Power.Applied) return Power.Applied.LastOrDefault()?.ToString(); } }

            public ModeId FirstMode()
            {
                WaitFor(() => Last?.Mode != null, "a first mode");
                return Last.Mode.Value;
            }

            public void Dispose() => Manager.Dispose();
        }

        public static void TheLastModeComesBack()
        {
            var settings = new Settings();
            using (var run = new Run(settings))
            {
                Check.Equal(ModeId.Daily, run.FirstMode(), "first mode of a new configuration");
                run.Manager.SwitchMode(ModeId.Games);
                WaitFor(() => run.Last.Mode == ModeId.Games, "Games");
            }
            settings = Settings.FromJson(settings.ToJson());
            Check.Equal(ModeId.Games, settings.LastMode, "chosen mode, in the file");
            using (var run = new Run(settings)) Check.Equal(ModeId.Daily, run.FirstMode(), "without the option");

            settings.RememberMode = true;
            settings = Settings.FromJson(settings.ToJson());
            using (var run = new Run(settings))
            {
                Check.Equal(ModeId.Games, run.FirstMode(), "with the option");
                Check.That(run.Last.RememberMode, "the window knows it");
                Check.That(run.Laptop.Modes.All(mode => mode == LaptopMode.Balanced), "no other mode on the way");
                run.Manager.UseLastMode(false);
                WaitFor(() => !run.Last.RememberMode, "the option off");
            }
            using (var run = new Run(settings)) Check.Equal(ModeId.Daily, run.FirstMode(), "after turning it off");
        }

        /// <summary>The last mode could be what went wrong.</summary>
        public static void AfterAFailureItStartsInDaily()
        {
            var settings = new Settings { RememberMode = true, LastMode = ModeId.Maximum };
            using (var run = new Run(settings, unexpected: true))
            {
                Check.Equal(ModeId.Daily, run.FirstMode(), "first mode");
                Check.That(!run.Laptop.Modes.Contains(LaptopMode.Turbo), "Maximum was never set");
            }
            Check.Equal(ModeId.Maximum, settings.LastMode, "the choice of the user stays for the next start");
        }

        public static void OnBatteryTheLastModeWaitsForTheCharger()
        {
            var settings = new Settings { RememberMode = true, LastMode = ModeId.Games };
            using (var run = new Run(settings, battery: true))
            {
                Check.Equal(ModeId.Daily, run.FirstMode(), "first mode on battery");
                WaitFor(() => run.Last.ModeBefore == ModeId.Games, "Games is waiting");
                Check.That(!run.Laptop.Modes.Contains(LaptopMode.Balanced), "Games was not set on battery");
                run.Battery = false;
                run.Manager.ChargerChanged();
                WaitFor(() => run.Last.Mode == ModeId.Games, "Games with the charger");
                run.Battery = true;
                run.Manager.ChargerChanged();
                WaitFor(() => run.Last.Mode == ModeId.Daily, "Daily without it");
            }
            Check.Equal(ModeId.Games, settings.LastMode, "the charger does not change what the user chose");
            settings.DailyOnBattery = false;
            using (var run = new Run(settings, battery: true)) Check.Equal(ModeId.Games, run.FirstMode(), "with Daily on battery turned off");
        }

        public static void WrongValuesOfTheFileStartInDaily()
        {
            var settings = Settings.FromJson("{\"rememberMode\":true,\"lastMode\":\"Maximum\"}");
            Check.That(settings.RememberMode && settings.LastMode == ModeId.Maximum, "good values");
            Check.That(!Settings.FromJson("{}").RememberMode && Settings.FromJson("{}").LastMode == null, "an older file");
            foreach (string wrong in new[] { "\"2\"", "\"maximum\"", "\"Turbo\"", "\"Daily, Games\"", "\"\"" })
                Check.That(Settings.FromJson("{\"rememberMode\":true,\"lastMode\":" + wrong + "}").LastMode == null, "wrong mode " + wrong);
            using (var run = new Run(new Settings { RememberMode = true })) Check.Equal(ModeId.Daily, run.FirstMode(), "the option without a known mode");
        }

        /// <summary>A laptop that is too slow cannot raise its own limits, so no mode may be set under what was proved in use.</summary>
        public static void NoModeCanBeTooSlow()
        {
            var value = ModeSettings.Default(ModeId.Daily);
            value.SustainedWatts = 10;
            value.ShortWatts = 10;
            var settings = new Settings();
            settings.Set(ModeId.Daily, value);
            Check.Equal(15, settings.Get(ModeId.Daily).SustainedWatts, "sustained power, edited");
            Check.Equal(25, settings.Get(ModeId.Daily).ShortWatts, "peak power, edited");
            var read = Settings.FromJson("{\"modes\":[{\"name\":\"Daily\",\"sustainedWatts\":1,\"shortWatts\":2}]}").Get(ModeId.Daily);
            Check.That(read.SustainedWatts == 15 && read.ShortWatts == 25, "values of a file written by hand");
            Check.Throws<ArgumentOutOfRangeException>(() => PowerLimits.Parse("48=14 47=25 49=1 66=8 32006=84".Split(' ')).Validate(), "14 W before the hardware");
            Check.Throws<ArgumentOutOfRangeException>(() => PowerLimits.Parse("48=15 47=24 49=1 66=8 32006=84".Split(' ')).Validate(), "a peak of 24 W before the hardware");
            PowerLimits.Parse("48=15 47=25 49=1 66=8 32006=84".Split(' ')).Validate();
            Check.Throws<ArgumentOutOfRangeException>(() => PowerLimits.Parse("48=66 47=140 49=1 66=8 32006=84".Split(' ')).Validate(), "more than the factory");
        }

        public static void ItLeavesSafeValuesWhenItEnds()
        {
            Check.Equal(SafeValues, PowerLimits.Safe.ToString(), "safe values");
            PowerLimits.Safe.Validate();
            PowerLimits.Factory.Validate();

            // Also when the user's own Games has other values.
            var settings = new Settings();
            var own = settings.Get(ModeId.Games);
            own.SustainedWatts = 15;
            own.ShortWatts = 25;
            settings.Set(ModeId.Games, own);
            var run = new Run(settings);
            run.FirstMode();
            run.Manager.SwitchMode(ModeId.Games);
            WaitFor(() => run.LastLimits?.StartsWith("48=15 47=25 ") == true, "the limits of the user");
            run.Dispose();
            Check.Equal(SafeValues, run.LastLimits, "CPU limits after the end");
            Check.That(run.Manager.LeftSafe && run.Laptop.Mode == FanMode.Auto && run.Laptop.LastMode == LaptopMode.Balanced, "fans and mode after the end");

            run = new Run(new Settings());
            run.FirstMode();
            WaitFor(() => run.LastLimits != null, "Daily's limits");
            run.Manager.SessionEnds = true;
            run.Dispose();
            Check.That(run.LastLimits != SafeValues && !run.Manager.LeftSafe, "no time for the CPU limits when Windows ends the session");
            Check.Equal(FanMode.Auto, run.Laptop.Mode, "fans when Windows ends the session");

            run = new Run(new Settings());
            run.FirstMode();
            WaitFor(() => run.LastLimits != null, "Daily's limits");
            run.Power.Fail = true;
            run.Dispose();
            Check.That(!run.Manager.LeftSafe, "XTU did not answer, so the guard has work");

            run = new Run(new Settings(), readOnly: "only reading");
            run.FirstMode();
            run.Dispose();
            Check.That(run.LastLimits == null && run.Manager.LeftSafe && run.Laptop.Writes == 0, "a read-only session changes nothing");
        }

        private static Settings WithOwnDaily()
        {
            var settings = new Settings { Overlay = OverlayView.Compact };
            var own = settings.Get(ModeId.Daily);
            own.SustainedWatts = 15;
            own.ShortWatts = 25;
            own.ThermalLimit = 78;
            own.TargetTemp = 68;
            settings.Set(ModeId.Daily, own);
            settings.ConfirmLimit(ModeId.Daily);
            return settings;
        }

        public static void AfterAFailureItAsksWithTheSafeValues()
        {
            var settings = WithOwnDaily();
            Check.That(!settings.ModesAreTested && new Settings().ModesAreTested, "own values");
            using (var run = new Run(settings, unexpected: true, wait: true))
            {
                WaitFor(() => run.LastLimits == SafeValues, "the safe values");
                WaitFor(() => run.Last != null, "the temperatures");
                Thread.Sleep(300);
                Check.That(run.Last.Mode == null && run.Laptop.Mode == FanMode.Auto && run.Laptop.LastMode == LaptopMode.Balanced, "no mode until the answer");
                run.Manager.Begin(false);
                Check.Equal(ModeId.Daily, run.FirstMode(), "mode after the answer");
                WaitFor(() => run.LastLimits?.StartsWith("48=15 47=25 ") == true, "the values of the user");
            }
            using (var run = new Run(settings, unexpected: true, wait: true))
            {
                run.Manager.Begin(true);
                Check.Equal(ModeId.Daily, run.FirstMode(), "mode after the other answer");
                WaitFor(() => run.LastLimits?.StartsWith("48=25 47=35 ") == true, "the tested values");
            }
            Check.That(settings.ModesAreTested && !settings.NeedsConfirmation(ModeId.Daily), "the three modes");
            Check.Equal(OverlayView.Compact, settings.Overlay, "the rest does not change");

            using (var run = new Run(WithOwnDaily(), unexpected: true, wait: true))
            {
                run.Manager.SwitchMode(ModeId.Games);
                Check.Equal(ModeId.Games, run.FirstMode(), "a mode chosen without answering");
                run.Manager.Begin(false);
                Thread.Sleep(300);
                Check.Equal(ModeId.Games, run.Last.Mode.Value, "a late answer does not change it");
            }
        }

        public static void ADamagedFileGivesTheTestedValues()
        {
            string path = Path.Combine(Path.GetTempPath(), "anemos-config-" + Guid.NewGuid().ToString("N"));
            try
            {
                Check.That(!Settings.Load(path, text => { }).Damaged, "no file yet");
                File.WriteAllText(path, WithOwnDaily().ToJson());
                Check.That(!Settings.Load(path, text => { }).Damaged && !Settings.Load(path, text => { }).ModesAreTested, "a good file");
                File.WriteAllText(path, "{ \"modes\": [");
                var settings = Settings.Load(path, text => { });
                Check.That(settings.Damaged && settings.ModesAreTested && File.Exists(path + ".bad"), "half a file");
            }
            finally { File.Delete(path); File.Delete(path + ".bad"); }
        }

        /// <summary>An antivirus or a backup may have the file open when Anemos starts.</summary>
        public static void AFileInUseIsNotLost()
        {
            string path = Path.Combine(Path.GetTempPath(), "anemos-config-" + Guid.NewGuid().ToString("N")), copy = path + ".bad";
            string own = WithOwnDaily().ToJson();
            FileStream Hold() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            try
            {
                File.WriteAllText(path, own);
                var held = Hold();
                var free = System.Threading.Tasks.Task.Run(() => { Thread.Sleep(300); held.Dispose(); });
                var settings = Settings.Load(path, text => { });
                free.Wait();
                Check.That(!settings.Damaged && !settings.ModesAreTested && !File.Exists(copy), "in use for a moment");

                using (Hold())
                {
                    settings = Settings.Load(path, text => { });
                    Check.That(settings.Damaged && settings.ModesAreTested && !File.Exists(copy), "in use all the time: no values and no copy");
                    Check.Throws<IOException>(() => settings.Save(path), "it cannot be replaced yet");
                }
                Check.Equal(own, File.ReadAllText(path), "the values of the user are still there");
                settings.Save(path);
                Check.That(File.ReadAllText(copy) == own && File.ReadAllText(path) == settings.ToJson() && !File.Exists(path + ".tmp"), "a copy first, and then the new values");
                settings.Save(path);
                Check.Equal(own, File.ReadAllText(copy), "the copy is made once");
            }
            finally { foreach (string file in new[] { path, copy, path + ".tmp" }) File.Delete(file); }
        }

        /// <summary>What the guard does in the place of Anemos.</summary>
        public static void TheSafeValuesAreSetWithoutAnemos()
        {
            var laptop = new FakeLaptop { Mode = FanMode.Custom };
            var power = new FakePower();
            var gpu = new FakeGpu { Locked = 1000 };
            bool freed = false;
            bool Set(bool limited) => SafeSettings.Set(laptop, power, gpu, limited, () => freed = true, text => { }, ms => { });

            Check.That(Set(true), "everything works");
            Check.That(laptop.Mode == FanMode.Auto && laptop.LastMode == LaptopMode.Balanced && gpu.Locked == 0 && freed, "fans, mode and GPU");
            Check.Equal(SafeValues, power.Applied.Last().ToString(), "CPU limits");
            gpu.Calls.Clear();
            Check.That(Set(false) && gpu.Calls.Count == 0, "a GPU without a limit is not woken");

            laptop.FailLaptopMode = true;
            laptop.Mode = FanMode.Custom;
            power.Applied.Clear();
            Check.That(!Set(false) && laptop.Mode == FanMode.Auto && power.Applied.Count == 1, "one step fails and the others are done");
            laptop.FailLaptopMode = false;
            gpu.FailReset = true;
            freed = false;
            Check.That(!Set(true) && !freed, "the GPU keeps its limit");
            gpu.FailReset = false;
            power.Fail = true;
            Check.That(!Set(true), "XTU does not answer");
        }

        public static void TheGuardWorksOnlyWhenAnemosCouldNot()
        {
            RunMark.Left Mark(RunMark.State state, int tries = 0, long boot = Boot) => new RunMark.Left { State = state, Boot = boot, SignIn = SignIn, Tries = tries };
            Guard.Step Decide(RunMark.Left left, bool open = false, bool away = false) => Guard.Decide(left, Boot + 5, open, away);

            Check.Equal(Guard.Step.Wait, Decide(Mark(RunMark.State.Running), open: true), "Anemos is open");
            Check.Equal(Guard.Step.Done, Decide(null), "the user quit it");
            Check.Equal(Guard.Step.SetSafe, Decide(Mark(RunMark.State.Running)), "it failed");
            Check.Equal(Guard.Step.SetSafe, Decide(Mark(RunMark.State.Closing)), "XTU did not answer while it closed");
            Check.Equal(Guard.Step.SetSafe, Decide(Mark(RunMark.State.SessionEnd)), "Windows canceled the restart");
            Check.Equal(Guard.Step.Wait, Decide(Mark(RunMark.State.SessionEnd), away: true), "Windows is still closing, or the screen is locked");
            Check.Equal(Guard.Step.Done, Decide(Mark(RunMark.State.SessionEnd, boot: Boot - 3600)), "Windows really restarted");
            Check.Equal(Guard.Step.Done, Decide(Mark(RunMark.State.Running, boot: Boot - 3600)), "the laptop lost its power");
            Check.Equal(Guard.Step.Done, Decide(Mark(RunMark.State.MadeSafe)), "it is done");
            Check.Equal(Guard.Step.SetSafe, Decide(Mark(RunMark.State.Running, 2)), "the last try");
            Check.Equal(Guard.Step.Done, Decide(Mark(RunMark.State.Running, 3)), "no more tries");

            var failed = Guard.After(Mark(RunMark.State.Running), true);
            Check.That(failed.State == RunMark.State.MadeSafe && failed.Unexpected && failed.Boot == Boot, "the next start still has to ask");
            Check.That(Guard.After(Mark(RunMark.State.Closing), true) == null && Guard.After(Mark(RunMark.State.SessionEnd), true) == null, "nothing to ask");
            var again = Guard.After(Mark(RunMark.State.Closing, 1), false);
            Check.That(again.State == RunMark.State.Closing && again.Tries == 2, "another try");

            string News(RunMark.State state, bool safe = true, int tries = 0, string signIn = SignIn) => Guard.News(Mark(state, tries), safe, signIn);
            Check.That(News(RunMark.State.Running).StartsWith("Anemos closed by itself"), "news of a failure");
            Check.That(News(RunMark.State.SessionEnd).StartsWith("Windows did not restart"), "news of a canceled restart");
            Check.That(News(RunMark.State.SessionEnd, signIn: "1") == null && News(RunMark.State.SessionEnd, signIn: "") == null, "the user signed out and in");
            Check.That(News(RunMark.State.Closing) == null, "who closed Anemos knows it");
            Check.That(News(RunMark.State.Running, false) == null && News(RunMark.State.Running, false, 2).Contains("Restart Windows"), "only the last try tells a problem");
        }

        public static void TheMarkSaysHowItEnded()
        {
            string path = Path.Combine(Path.GetTempPath(), "anemos-mark-" + Guid.NewGuid().ToString("N"));
            var mark = new RunMark(path);
            try
            {
                Check.That(mark.Read() == null, "nothing yet");
                mark.Write(RunMark.State.Running);
                Check.That(mark.Read().Unexpected && mark.Read().SignIn == WindowsSession.SignIn() && WindowsSession.SameBoot(mark.Read().Boot, WindowsSession.Boot), "still running, or killed");
                mark.Write(RunMark.State.SessionEnd);
                Check.That(!mark.Read().Unexpected, "Windows ended the session");
                mark.Write(new RunMark.Left { State = RunMark.State.MadeSafe, Boot = Boot, SignIn = SignIn, Tries = 2 });
                var left = mark.Read();
                Check.That(left.State == RunMark.State.MadeSafe && left.Unexpected && left.Boot == Boot && left.SignIn == SignIn && left.Tries == 2, "everything is kept");
                // The second one is a mark of an older version.
                foreach (string damaged in new[] { "", "running\r\n134420969490347332", "Running", "7\r\n1\r\n1\r\n0", "Running\r\nx\r\n1\r\n0", "Running\r\n1\r\n1\r\n-1" })
                {
                    File.WriteAllText(path, damaged);
                    Check.That(mark.Read() == null, "a damaged mark: " + damaged);
                }
                mark.Delete();
                Check.That(!File.Exists(path) && mark.Read() == null, "the user quit it");
                mark.Delete();
            }
            finally { File.Delete(path); }
        }

        public static void TheQuestionHasTwoAnswers()
        {
            foreach (bool tested in new[] { false, true })
            {
                var answers = new System.Collections.Generic.List<bool>();
                var window = Program.AskAboutValues(answers.Add);
                window.Left = -5000;
                Screenshot.Wait(0.3);
                Check.That(window.IsVisible && answers.Count == 0, "the question is on the screen");
                Screenshot.Button(window, tested ? "Use the tested ones" : "Keep my values").RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check.That(!window.IsVisible && answers.Count == 1 && answers[0] == tested, "answer " + tested);
                window.Close();     // the mode that follows closes it again
            }
            var closed = new System.Collections.Generic.List<bool>();
            var other = Program.AskAboutValues(closed.Add);
            other.Close();
            Check.That(closed.Count == 0, "closing it is no answer");
        }

        /// <summary>Windows reads the descriptions of the tasks and registers nothing.</summary>
        public static void WindowsAcceptsTheTasks()
        {
            TaskScheduler.Check("Anemos test", Installer.GuardXml());
            TaskScheduler.Check("Anemos test", Installer.TaskXml("--logon"));
            TaskScheduler.Check("Anemos test", Installer.KeyXml());
            Check.That(Installer.KeyXml().Contains("AnemosStart.exe<") && Installer.KeyXml().Contains(">LeastPrivilege<"), "the key needs no administrator rights");
            Check.That(!TaskScheduler.Exists("Anemos test"), "nothing was registered");
            Check.That(Installer.GuardXml().Contains("<StateChange>SessionUnlock</StateChange>") && Installer.GuardXml().Contains(">--guard<"), "what the guard needs");
            bool refused = false;
            try { TaskScheduler.Check("Anemos test", Installer.GuardXml().Replace("SessionUnlock", "SessionOpen")); }
            catch (Exception) { refused = true; }
            Check.That(refused, "a wrong description is noticed");
        }

        public static void TheSignInHasATime()
        {
            string current = WindowsSession.SignIn();
            Check.That(current.Length > 0 && current == WindowsSession.SignIn(), "always the same");
            var at = DateTime.FromFileTime(long.Parse(current));
            Check.That(at < DateTime.Now && at > DateTime.Now.AddDays(-60), $"a time that makes sense: {at}");
            var boot = DateTimeOffset.FromUnixTimeSeconds(WindowsSession.Boot).LocalDateTime;
            Check.That(boot < at.AddMinutes(1) && WindowsSession.SameBoot(WindowsSession.Boot, WindowsSession.Boot + 60) && !WindowsSession.SameBoot(WindowsSession.Boot, WindowsSession.Boot + 300), $"Windows started before: {boot}");
            Check.That(!WindowsSession.ShuttingDown, "the session is not ending");
        }

        public static void TheFirstModeIsChosenInAbout()
        {
            MonitorTests.WithWindow((window, manager) =>
            {
                manager.Updated += snapshot => window.Dispatcher.BeginInvoke(new Action(() => window.Update(snapshot)));
                manager.Start(TimeSpan.Zero);
                ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("AboutTab");
                Screenshot.Wait(0.5);
                var daily = (RadioButton)window.FindName("StartDaily");
                var last = (RadioButton)window.FindName("StartLast");
                Check.That(daily.IsVisible && daily.IsChecked == true && last.IsChecked == false, "Daily until the user chooses");
                MonitorTests.Press(window, last, "Last used");
                Screenshot.Wait(0.5);
                Check.That(last.IsChecked == true && daily.IsChecked == false, "the last one");
                MonitorTests.Press(window, daily, "Daily");
                Screenshot.Wait(0.5);
                Check.That(daily.IsChecked == true, "Daily again");
            });
        }
    }
}
