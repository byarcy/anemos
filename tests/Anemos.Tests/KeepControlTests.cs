using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.Setup;

namespace Anemos.Tests
{
    /// <summary>What must not end the control of the fans: a laptop that answers late, one error, and a change of the clock of Windows.</summary>
    public static class KeepControlTests
    {
        private static void WaitFor(Func<bool> condition, string what, int seconds = 10)
        {
            for (int i = 0; i < 20 * seconds; i++) { if (condition()) return; Thread.Sleep(50); }
            throw new Exception("Not seen in time: " + what);
        }

        private sealed class Run : IDisposable
        {
            public readonly FakeLaptop Laptop = new FakeLaptop { Cpu = 80 };
            public readonly FakePower Power = new FakePower();
            public readonly FakeGpu Gpu = new FakeGpu();
            public readonly ModeManager Manager;
            public volatile Snapshot Last;
            public volatile bool FailBattery;       // an action fails
            public volatile int FailedPasses;       // so many passes will fail
            public volatile int Ahead;              // seconds that the clock of the control is ahead: the time asleep
            private readonly List<string> notices = new List<string>(), log = new List<string>();

            /// <param name="failures">So many times the laptop does not open.</param>
            /// <param name="settings">Or else the ones that Anemos brings.</param>
            public Run(int failures = 0, Settings settings = null)
            {
                Manager = new ModeManager(() => failures-- > 0 ? throw new InvalidOperationException("no WMI yet") : Laptop, Power, new FakeLights(), Load, settings ?? new Settings(), s => { },
                    text => { lock (log) log.Add(text); }, null, () => FailBattery ? throw new InvalidOperationException("no battery") : false,
                    gpu: Gpu, clock: () => SteadyClock.Now + TimeSpan.FromSeconds(Ahead));
                Manager.Updated += s => Last = s;
                Manager.Notice += text => { lock (notices) notices.Add(text); };
                Manager.Start(TimeSpan.Zero);
            }

            private double? Load()
            {
                if (FailedPasses <= 0) return 50;
                FailedPasses--;
                throw new InvalidOperationException("no load");
            }

            public int Told(string text) { lock (notices) return notices.Count(notice => notice.Contains(text)); }

            public int Logged(string text) { lock (log) return log.Count(line => line.Contains(text)); }

            public void WaitForDaily() => WaitFor(() => Last?.Mode == ModeId.Daily && Last.Power == PowerState.Applied && Laptop.Mode == FanMode.Custom, "Daily");

            public void Dispose() => Manager.Dispose();
        }

        public static void TheClockOnlyCounts()
        {
            Check.That(Math.Abs((SteadyClock.Now - DateTime.Now).TotalSeconds) < 5, "it starts with the time of Windows");
            var watch = Stopwatch.StartNew();
            DateTime start = SteadyClock.Now, before = start;
            while (watch.ElapsedMilliseconds < 300)
            {
                DateTime now = SteadyClock.Now;
                Check.That(now >= before, "it went back");
                before = now;
            }
            Check.Between((SteadyClock.Now - start).TotalMilliseconds, 295, 500, "ms after 300 ms");
        }

        public static void ALaptopThatAnswersLateIsWaitedFor()
        {
            FakeLaptop laptop;
            using (var run = new Run(2))
            {
                laptop = run.Laptop;
                WaitFor(() => run.Last?.Trouble != null, "the reason");
                Check.That(run.Last.Trouble.Contains("does not answer") && !run.Last.Stopped && run.Last.StartsAt == null && run.Last.Fans == FanState.Starting, $"while it waits: {run.Last.Trouble}");
                run.Manager.SwitchMode(ModeId.Games);
                Check.Equal(1, run.Told("does not answer"), "the user is told why the mode does not come");
                WaitFor(() => run.Last.Mode == ModeId.Games && run.Last.Power == PowerState.Applied && run.Laptop.Mode == FanMode.Custom, "the mode chosen while it waited", 15);
                Check.Equal(null, run.Last.Trouble, "trouble at the end");
                Check.Equal(1, run.Logged("answers now, after 3 tries"), "lines in the log");
            }
            Check.Equal(FanMode.Auto, laptop.Mode, "fans after closing");
        }

        public static void ABoostOfBeforeIsRemovedAlsoWhenTheFirstReadingFails()
        {
            var laptop = new FakeLaptop { Mode = FanMode.Custom, FailedFanModes = 1 };
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                manager.StartWaiting();     // no mode takes the fans
                WaitFor(() => laptop.Mode == FanMode.Auto, "fans in Auto");
            }
        }

        public static void ClosingDoesNotWaitForTheLaptop()
        {
            var run = new Run(int.MaxValue);
            WaitFor(() => run.Last?.Trouble != null, "the reason");
            var watch = Stopwatch.StartNew();
            run.Dispose();
            Check.That(watch.ElapsedMilliseconds < 2000, $"closing took {watch.ElapsedMilliseconds} ms");
            Check.Equal(0, run.Laptop.Writes, "writes");
            Check.That(!run.Manager.LeftSafe, "nobody knows how the fans are, so the guard has to look");
        }

        public static void AnActionThatFailsDoesNotEndTheControl()
        {
            using (var run = new Run())
            {
                run.WaitForDaily();
                run.FailBattery = true;
                for (int i = 0; i < 2 * ModeManager.FailedPassesAllowed; i++) run.Manager.ChargerChanged();
                WaitFor(() => run.Told("could not finish the last change") == 2 * ModeManager.FailedPassesAllowed, "the notices");
                run.FailBattery = false;
                run.Manager.SwitchMode(ModeId.Games);
                WaitFor(() => run.Last.Mode == ModeId.Games && run.Last.Power == PowerState.Applied, "Games after the errors");
                Check.That(!run.Last.Stopped && run.Laptop.Mode == FanMode.Custom, "the control ended");
            }
        }

        public static void SomePassesThatFailDoNotEndTheControl()
        {
            using (var run = new Run())
            {
                run.WaitForDaily();
                run.FailedPasses = ModeManager.FailedPassesAllowed - 1;
                WaitFor(() => { run.Manager.SwitchMode(ModeId.Daily); return run.FailedPasses == 0; }, "the failed passes");      // choosing a mode brings the next pass at once
                WaitFor(() => run.Logged("ERROR in a pass") == ModeManager.FailedPassesAllowed - 1, "the lines in the log");
                run.Manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => run.Last.Mode == ModeId.Maximum && run.Last.Power == PowerState.Applied, "Maximum after the errors");
                Check.That(!run.Last.Stopped && run.Laptop.Mode == FanMode.Custom, "the control ended");
            }
        }

        public static void ManyPassesThatFailLeaveTheLaptopSafe()
        {
            using (var run = new Run())
            {
                run.WaitForDaily();
                run.FailedPasses = int.MaxValue;
                WaitFor(() => { run.Manager.SwitchMode(ModeId.Daily); return run.Last.Stopped; }, "the end of the control");
                Check.Equal(FanMode.Auto, run.Laptop.Mode, "fans");
                WaitFor(() => run.Manager.LeftSafe, "the safe values");
                WaitFor(() => run.Last.Active?[PowerLimits.ThermalLimit] == PowerLimits.Safe[PowerLimits.ThermalLimit], "the safe limits in the window");
                Check.Equal(LaptopMode.Balanced, run.Laptop.LastMode.Value, "the laptop's own mode");
                var last = run.Last;
                Check.That(last.Mode == null && last.ShownCpu == 0 && last.Reading.Cpu == 0 && last.Boost == 0 && last.Power == PowerState.NotApplied, "something of the last mode is still shown");
                Check.That(last.Trouble.Contains("The laptop controls the fans. Quit Anemos"), $"reason: {last.Trouble}");

                int told = run.Told("had to stop"), writes = run.Laptop.Writes;
                run.Manager.NextMode();
                Check.Equal(told + 1, run.Told("had to stop"), "the mode key says why nothing happens");
                var watch = Stopwatch.StartNew();
                run.Manager.Suspending();
                Check.That(watch.ElapsedMilliseconds < 1000, "the sleep of Windows waits for nobody");
                Check.Equal(writes, run.Laptop.Writes, "writes after the end");
            }
        }

        /// <summary>Windows tells programs that it hibernates, but not that this laptop sleeps (Modern Standby). Only the gap between two passes shows it.</summary>
        public static void ASleepThatWindowsDoesNotTellIsNoticed()
        {
            var settings = new Settings { BatteryLimit = true };
            ModeSettings daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1500;
            settings.Set(ModeId.Daily, daily);
            using (var run = new Run(settings: settings))
            {
                run.WaitForDaily();
                WaitFor(() => run.Gpu.Count("lock 1500") == 1, "the GPU clock limit");
                run.Ahead += 12;
                WaitFor(() => run.Power.Count == 2, "the check after the change of mode");
                WaitFor(() => run.Last.Power == PowerState.Applied, "its end");
                Check.Equal(0, run.Logged("Back from sleep"), "a pass that comes late is not a sleep");

                int modes = run.Laptop.Modes.Count;
                var factory = PowerLimits.Parse("48=25 47=35 49=1 66=8 32006=97".Split(' '));
                run.Power.SetByOthers = factory;
                run.Laptop.BatteryLimit = false;
                run.Ahead += 95;
                WaitFor(() => run.Logged("Back from sleep") == 1, "the sleep");
                WaitFor(() => run.Laptop.BatteryLimit == true, "the battery limit");
                WaitFor(() => run.Gpu.Count("lock 1500") == 2, "the GPU clock limit again");
                Check.Equal(2, run.Power.Count, "the laptop has time to finish before the CPU limits are written");
                run.Ahead += 12;
                WaitFor(() => run.Power.Count == 3, "the CPU limits again");
                Check.That(run.Power.Known.Last() == null, "XTU reads first, because the limits may be others");
                Check.Equal((decimal)daily.ThermalLimit, run.Power.LastLimit, "temperature limit");
                Check.Equal(modes + 1, run.Laptop.Modes.Count, "the laptop's own mode is written again, once");
                Check.Equal(1, run.Logged("Back from sleep"), "sleeps");
            }
        }

        public static void AHibernationCountsOnce()
        {
            using (var run = new Run())
            {
                run.WaitForDaily();
                run.Manager.Suspending();
                run.Ahead += 3600;
                run.Manager.Resumed();
                WaitFor(() => run.Logged("Back from sleep") > 0, "the first one");
                Thread.Sleep(3500);         // one more pass
                Check.Equal(1, run.Logged("Back from sleep"), "Windows and the gap tell the same one");

                run.Manager.Suspending();
                run.Ahead += 3600;
                WaitFor(() => run.Logged("Back from sleep") == 2, "the gap comes first");
                run.Manager.Resumed();
                run.Manager.SwitchMode(ModeId.Games);
                WaitFor(() => run.Last.Mode == ModeId.Games, "the mode after it");
                Check.Equal(2, run.Logged("Back from sleep"), "and Windows tells it later");
            }
        }

        public static void TheWindowSaysThatTheControlEnded()
        {
            MonitorTests.WithWindow((window, manager) =>
            {
                string Warning() => ((TextBlock)window.FindName("WarningText")).Text;
                bool Enabled(string name) => ((System.Windows.UIElement)window.FindName(name)).IsEnabled;
                window.Update(new Snapshot { Reading = new Reading(), Trouble = "The laptop does not answer." });
                Check.That(Warning() == "The laptop does not answer." && Enabled("GamesButton"), "while the laptop does not answer");
                window.Update(new Snapshot { Reading = new Reading(), Trouble = "Anemos had to stop.", Stopped = true });
                Check.Equal("Anemos had to stop.", Warning(), "warning");
                Check.That(!Enabled("DailyButton") && !Enabled("GamesButton") && !Enabled("MaximumButton") && !Enabled("SaveButton") && !Enabled("DailyOptions"), "something can still be chosen");
                Check.Equal("Fans: not controlled by Anemos", (string)((ContentControl)window.FindName("FanStateText")).Content, "fans");
                window.Update(new Snapshot { Reading = new Reading(), Trouble = "It does not answer.", ReadOnlyReason = "Read only." });
                Check.Equal("Read only. It does not answer.", Warning(), "both reasons");
            });
        }

        public static void TheModelIsReadWithoutWmi()
        {
            Check.That(!string.IsNullOrWhiteSpace(Support.ModelName()), "no model");
            Check.That(!string.IsNullOrWhiteSpace(Support.ProcessorName()), "no processor");
        }
    }
}
