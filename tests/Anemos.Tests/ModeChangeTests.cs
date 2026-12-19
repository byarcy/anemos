using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>The order of a change of mode: the keyboard, the CPU limits and the lights never at the same time.</summary>
    public static class ModeChangeTests
    {
        internal const string ChildSwitch = "--child";

        private static void WaitFor(Func<bool> condition, string what, int seconds = 12)
        {
            for (int i = 0; i < seconds * 20; i++)
            {
                if (condition()) return;
                Thread.Sleep(50);
            }
            throw new Exception("Not seen in time: " + what);
        }

        private static double Seconds(long from, long to) => (to - from) / (double)Stopwatch.Frequency;

        private sealed class TimedLights : ILights
        {
            public readonly List<long> Times = new List<long>();
            /// <summary>When the last message of each group was written.</summary>
            public readonly List<long> Ends = new List<long>();
            public int Count { get { lock (Times) return Times.Count; } }
            public volatile int Duration;

            public int Send(IReadOnlyList<byte[]> reports, Func<bool> outdated = null)
            {
                lock (Times) Times.Add(Stopwatch.GetTimestamp());
                if (Duration > 0) Thread.Sleep(Duration);
                lock (Times) Ends.Add(Stopwatch.GetTimestamp());
                return reports.Count;
            }

            public IReadOnlyList<byte[]> Factory() => new byte[0][];
        }

        private static ModeManager Create(FakeLaptop laptop, FakePower power, ILights lights, Settings settings = null, List<string> log = null) =>
            new ModeManager(() => laptop, power, lights, () => 50, settings ?? new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Neon } }, s => { },
                text => { if (log != null) lock (log) log.Add(text); }, null);

        public static void TheLimitsKeepAwayFromTheKeyboard()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            var lights = new TimedLights();
            using (var manager = Create(laptop, power, lights))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => lights.Count == 1 && power.Count == 1, "the first mode");
                Thread.Sleep(1000);
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => lights.Count == 2 && power.Count == 2, "a change of mode");
                lock (laptop.Modes)
                {
                    Check.Equal(2, laptop.Modes.Count, "the laptop's own mode is written once per change");
                    for (int i = 0; i < 2; i++)
                    {
                        Check.Between(Seconds(laptop.ModeTimes[i], power.Times[i]), 2.2, 2.75, "seconds from the blink to the CPU limits");
                        Check.Between(Seconds(laptop.ModeTimes[i], lights.Times[i]), 2.9, 3.6, "seconds from the blink to the lights");
                    }
                }
            }
        }

        public static void QuickChangesWriteTheLimitsOnce()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            using (var manager = Create(laptop, power, new TimedLights()))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => power.Count == 1, "the first mode");
                Thread.Sleep(300);
                foreach (var next in new[] { ModeId.Games, ModeId.Maximum, ModeId.Daily, ModeId.Games }) { manager.SwitchMode(next); Thread.Sleep(600); }
                WaitFor(() => power.Count == 2, "the limits of the last one");
                Thread.Sleep(2500);
                Check.Equal(2, power.Count, "the modes in between write nothing");
                var games = ModeSettings.Default(ModeId.Games);
                lock (power.Applied) Check.That(!PowerLimits.From(games, games.ThermalLimit).DifferentFrom(power.Applied.Last()).Any(), "the limits are those of the last mode");
                long blink;
                lock (laptop.Modes) blink = laptop.ModeTimes.Last();
                Check.Between(Seconds(blink, power.Times.Last()), 2.2, 2.75, "seconds from the last blink to the CPU limits");
            }
        }

        /// <summary>The mode key works again when the blink ends, which is also when XTU writes.</summary>
        public static void TheKeyboardDoesNotBlinkWhileXtuWrites()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower { WriteTime = 400, CheckTime = 2500 };
            var lights = new TimedLights();
            using (var manager = Create(laptop, power, lights))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => laptop.Modes.Count == 1, "the first mode");
                Thread.Sleep(2400);         // XTU has its answer since 2.25 s and writes until 2.65 s
                var watch = Stopwatch.StartNew();
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => laptop.Modes.Count == 2, "the second mode");
                Check.That(watch.ElapsedMilliseconds < 800, $"it only waits for the write, not for the checks: {watch.ElapsedMilliseconds} ms");
                lock (laptop.Modes) lock (power.Applied) Check.That(laptop.ModeTimes[1] >= power.Times[0], "the write of XTU ended before the keyboard blinked again");
                WaitFor(() => power.Count == 2, "the limits of the second mode");
                lock (laptop.Modes) lock (power.Applied) Check.That(Seconds(laptop.ModeTimes[1], power.Times[1]) >= 2.2, "and its own write came after that blink");
                WaitFor(() => lights.Count == 1, "the lights after the limits");
                lock (laptop.Modes) lock (lights.Times) Check.That(Seconds(laptop.ModeTimes[1], lights.Times[0]) >= 2.9, "only the lights of the second mode");
            }

            // An XTU that does not end cannot stop the modes.
            laptop = new FakeLaptop();
            power = new FakePower { WriteTime = 3500 };
            using (var manager = Create(laptop, power, new TimedLights()))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => laptop.Modes.Count == 1, "the first mode");
                Thread.Sleep(2500);
                var watch = Stopwatch.StartNew();
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => laptop.Modes.Count == 2, "the second mode");
                Check.Between(watch.ElapsedMilliseconds, 400, 1100, "the longest wait is one second from the answer, in ms");
                power.WriteTime = 0;
            }
        }

        public static void TheKeyboardDoesNotBlinkWhileTheLightsAreSent()
        {
            var laptop = new FakeLaptop();
            var lights = new TimedLights { Duration = 600 };
            using (var manager = Create(laptop, new FakePower(), lights))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => lights.Count == 1, "the lights of the first mode are on their way");
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => laptop.Modes.Count == 2, "the second mode");
                lock (laptop.Modes) lock (lights.Times) Check.That(lights.Ends.Count == 1 && laptop.ModeTimes[1] >= lights.Ends[0], "the messages ended before the keyboard blinked again");
                WaitFor(() => lights.Count == 2, "the lights of the second mode");
                lock (laptop.Modes) lock (lights.Times) Check.Between(Seconds(laptop.ModeTimes[1], lights.Times[1]), 2.9, 3.6, "seconds from the blink to its lights");
                Thread.Sleep(1500);
                Check.Equal(2, lights.Count, "each mode sends them once");

                // A refused write may blink too, so the lights go again after it.
                laptop.FailLaptopMode = true;
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => lights.Count == 3, "the lights after a write that failed");
            }
        }

        public static void ThePauseHasTwoParts()
        {
            double Left(double since) => BlinkPause.LeftAfter(TimeSpan.FromSeconds(since)).TotalSeconds;
            Check.Equal(TimeSpan.Zero, new BlinkPause().Left, "the laptop's mode was never written");
            Check.Between(Left(0), 2.25, 2.25, "the whole blink");
            Check.Between(Left(2), 0.24, 0.26, "the end of the blink");
            Check.Equal(0.0, Left(2.25), "after the blink");
            Check.Equal(0.0, Left(2.7), "before the lights");
            Check.Between(Left(2.9), 0.84, 0.86, "the lights are about to go");
            Check.Between(Left(3.3), 0.44, 0.46, "the lights are going");
            Check.Equal(0.0, Left(3.75), "after the lights");
            Check.Equal(0.0, Left(5000), "long after");
            for (double t = 0; t < 5; t += 0.01) Check.Between(Left(t + Left(t) + 0.001), 0, 0, $"one wait is enough from {t:0.00} s");
        }

        public static void ClosingUsesTheCallInFlight()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            var manager = Create(laptop, power, new TimedLights());
            manager.Start(TimeSpan.Zero);
            WaitFor(() => power.Count == 1, "the first mode");
            Thread.Sleep(300);
            manager.SwitchMode(ModeId.Maximum);
            Thread.Sleep(500);
            manager.Dispose();
            Check.That(manager.LeftSafe, "the safe values are confirmed");
            Check.Equal(2, power.Count, "the limits of the mode that was left are never written");
            Check.Equal(PowerLimits.Safe.ToString(), power.Applied.Last().ToString(), "safe values");
            Check.Between(Seconds(laptop.ModeTimes.Last(), power.Times.Last()), 2.2, 2.75, "also after the blink");
        }

        public static void ASignOutSendsTheSafeValues()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            var log = new List<string>();
            bool Logged(string text) { lock (log) return log.Any(line => line.Contains(text)); }
            var manager = Create(laptop, power, new TimedLights(), null, log);
            void SignOut(double most, string what)
            {
                var watch = Stopwatch.StartNew();
                manager.SessionEnds = manager.SignsOut = true;
                manager.Dispose();
                Check.Between(watch.Elapsed.TotalSeconds, 0, most, what);
                Check.That(laptop.Mode == FanMode.Auto && laptop.LastMode == LaptopMode.Balanced, "fans and mode after a sign-out");
                Check.That(!manager.LeftSafe, "nobody read the limits back, so the mark stays");
            }

            manager.Start(TimeSpan.Zero);
            WaitFor(() => Logged("CPU limits verified"), "the first mode");
            Thread.Sleep(2000);
            power.ReadyTime = 1000;
            power.CheckTime = 4000;
            SignOut(1.9, "seconds: it waits for the write and not for the checks");
            lock (power.Applied)
            {
                Check.Equal(PowerLimits.Safe.ToString(), power.Applied.Last().ToString(), "limits after a sign-out");
                Check.That(power.Known.Last() != null, "without the first reading, which takes two seconds");
                Check.That(power.Times.Last() <= laptop.ModeTimes.Last(), "the limits go before the keyboard blinks");
            }
            Check.That(Logged("the safe CPU limits were sent"), "the log says it");

            // Right after a change of mode: the call that waits for the keyboard takes the safe values.
            laptop = new FakeLaptop();
            power = new FakePower();
            manager = Create(laptop, power, new TimedLights());
            manager.Start(TimeSpan.Zero);
            WaitFor(() => laptop.Modes.Count == 1, "the first mode");
            Thread.Sleep(500);
            SignOut(3.4, "seconds right after a change of mode");
            Check.Equal(PowerLimits.Safe.ToString(), power.Applied.Single().ToString(), "only the safe values are written");

            // An XTU that is too slow does not hold Windows.
            laptop = new FakeLaptop();
            power = new FakePower();
            log.Clear();
            manager = Create(laptop, power, new TimedLights(), null, log);
            manager.Start(TimeSpan.Zero);
            WaitFor(() => Logged("CPU limits verified"), "the first mode");
            power.ReadyTime = 8000;
            SignOut(4.3, "seconds with a slow XTU");
            Check.That(Logged("XTU had no time"), "the log says that too");

            // A restart does not need it.
            laptop = new FakeLaptop();
            power = new FakePower();
            manager = Create(laptop, power, new TimedLights());
            manager.Start(TimeSpan.Zero);
            WaitFor(() => power.Count == 1, "the first mode");
            manager.SessionEnds = true;
            manager.Dispose();
            Check.Equal(1, power.Count, "a restart writes no limits");
        }

        public static void TheNextSignInReadsWhatWasSent()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            var log = new List<string>();
            bool Logged(string text) { lock (log) return log.Any(line => line.Contains(text)); }
            using (var manager = Create(laptop, power, new TimedLights(), null, log))
            {
                manager.AfterSignOut = true;
                manager.Start(TimeSpan.FromSeconds(2));
                WaitFor(() => Logged("CPU limits after the sign-out"), "the reading", 2);
                Check.That(power.Reads == 1 && power.Count == 0 && laptop.Modes.Count == 0, "it only reads");
                WaitFor(() => power.Count == 1, "the first mode");
                lock (power.Applied) Check.That(power.Known[0] != null, "the first mode needs no other reading");
            }
        }

        public static void OnlyTheFansComeBeforeTheFirstMode()
        {
            var laptop = new FakeLaptop { Cpu = 85 };
            var power = new FakePower();
            var lights = new TimedLights();
            var log = new List<string>();
            var settings = new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Neon }, RememberMode = true, LastMode = ModeId.Games };
            Snapshot last = null;
            using (var manager = Create(laptop, power, lights, settings, log))
            {
                manager.Updated += s => last = s;
                var watch = Stopwatch.StartNew();
                manager.Start(TimeSpan.FromSeconds(5));
                WaitFor(() => laptop.Mode == FanMode.Custom, "the fans", 2);
                WaitFor(() => last?.StartsWith != null, "the window knows the mode", 2);
                Check.Equal(ModeId.Games, last.StartsWith.Value, "the mode that comes");
                Thread.Sleep(2500);
                Check.That(last.Mode == null && last.Boost >= 15 && last.Settings == null, $"the fans of Games work without a mode: {last.Boost} %");
                Check.That(laptop.Modes.Count == 0 && power.Count == 0 && lights.Count == 0, "the laptop's own mode, the limits and the lights wait");
                WaitFor(() => last.Mode == ModeId.Games, "the first mode", 6);
                Check.That(watch.Elapsed.TotalSeconds >= 4.9, "not before its time");
                Check.That(last.StartsWith == null && laptop.Mode == FanMode.Custom, "the fans go on");
                lock (log) Check.Equal(1, log.Count(line => line.StartsWith("Fans under control")), "they are taken once");
            }
            Check.Equal(FanMode.Auto, laptop.Mode, "fans at the end");

            // On battery the first mode is Daily, so the fans are those of Daily too. Closing before the first mode leaves the laptop as it was.
            laptop = new FakeLaptop();
            power = new FakePower();
            using (var manager = new ModeManager(() => laptop, power, lights, () => 50, settings, s => { }, text => { }, null, () => true))
            {
                manager.Updated += s => last = s;
                last = null;
                manager.Start(TimeSpan.FromSeconds(60));
                WaitFor(() => last?.StartsWith != null && laptop.Mode == FanMode.Custom, "the fans on battery", 3);
                Check.Equal(ModeId.Daily, last.StartsWith.Value, "the mode on battery");
            }
            Check.That(laptop.Mode == FanMode.Auto && laptop.Modes.Count == 0 && power.Count == 0, "only the fans were touched, and they are back in Auto");

            var auto = settings.Get(ModeId.Games).Clone();
            auto.Fans = FanSetting.Auto;
            settings.Set(ModeId.Games, auto);
            laptop = new FakeLaptop();
            using (var manager = Create(laptop, power, lights, settings))
            {
                manager.Start(TimeSpan.FromSeconds(60));
                Thread.Sleep(1000);
                Check.Equal(FanMode.Auto, laptop.Mode, "a mode that leaves the fans to the laptop");
            }
        }

        public static void AMinimizedWindowRests()
        {
            var laptop = new FakeLaptop { Cpu = 60 };
            var power = new FakePower();
            using (var manager = Create(laptop, power, new TimedLights()))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { AtLogon = new MonitorTests.FakeLogonStart(), WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                var number = (TextBlock)window.FindName("CpuTemp");
                void Show(int cpu) => window.Update(new Snapshot { Mode = ModeId.Daily, Settings = manager.GetSettings(ModeId.Daily), ShownCpu = cpu, Reading = new Reading { Cpu = cpu } });
                try
                {
                    window.Show();
                    Show(60);
                    Check.Equal("60 °C", number.Text, "an open window");
                    window.WindowState = WindowState.Minimized;
                    Show(70);
                    Check.Equal("60 °C", number.Text, "nothing is drawn while it is minimized");
                    int before = power.Reads;
                    window.WindowState = WindowState.Normal;
                    Check.Equal("70 °C", number.Text, "the last values when it comes back");
                    Show(75);
                    Check.Equal("75 °C", number.Text, "and the new ones");
                    Check.Equal(before, power.Reads, "coming back asks nothing from XTU");
                }
                finally { window.Quitting = true; window.Close(); }
                manager.Start(TimeSpan.Zero);
            }
        }

        /// <summary>The other side of <see cref="AChildAsksForItsValues"/>, in a process of its own.</summary>
        internal static int Child(string what) => ChildProcess.Answer((log, ask, written) =>
        {
            log("ready");
            if (what == "silent") return "nothing asked";
            string first = ask();
            written();
            return $"got {first}, then {ask()}";
        });

        public static void AChildAsksForItsValues()
        {
            int asked = 0, writes = 0;
            var log = new List<string>();
            string answer = ChildProcess.Run(ChildSwitch + " ask", 20000, "The child", log.Add, out string error, () => { Thread.Sleep(300); return asked++ == 0 ? PowerLimits.Safe.ToString() : PowerLimits.Factory.ToString(); }, () => writes++);
            Check.Equal($"got {PowerLimits.Safe}, then {PowerLimits.Factory}", answer, "each question gets the values of its moment, " + error);
            Check.Equal("ready", log.Single(), "its log");
            Check.Equal(1, writes, "it says when it has written");
            Check.That(ChildProcess.Run(ChildSwitch + " ask", 20000, "The child", null, out error, () => throw new InvalidOperationException("too many watts")) == null && error == "too many watts",
                "values that are refused: " + error);
            Check.Equal("nothing asked", ChildProcess.Run(ChildSwitch + " silent", 20000, "The child", null, out error, () => "x"), "a child that does not ask");
        }

        public static void EachWriteComesRightAfterAQuestion()
        {
            var steps = new List<string>();
            PowerLimits safe = PowerLimits.Safe, factory = PowerLimits.Factory, inProcessor = factory;
            Func<PowerLimits> answer = () => safe;
            int failures = 0;
            bool refuse = false;
            string Go(PowerLimits known)
            {
                steps.Clear();
                return PowerSteps.Run(known, () => { steps.Add("read"); return inProcessor; }, () => { steps.Add("ask"); return answer(); }, (wanted, pending) =>
                {
                    steps.Add("write " + pending.Length);
                    if (refuse) throw new InvalidOperationException("XTU said no");
                    return () =>
                    {
                        steps.Add("check");
                        if (failures-- > 0) throw new UnconfirmedException("not confirmed");
                        inProcessor = wanted;
                        return $"1 {wanted}";
                    };
                }, () => steps.Add("written"), text => steps.Add("log"), ms => steps.Add("pause"));
            }
            string Steps() => string.Join(", ", steps);
            int all = safe.DifferentFrom(factory).Count();

            Check.Equal($"1 {safe}", Go(null), "answer");
            Check.Equal($"read, ask, write {all}, written, check", Steps(), "nothing known: the long reading comes before the question, not between it and the write");
            answer = () => factory;
            Go(safe);
            Check.Equal($"ask, write {all}, written, check", Steps(), "limits known: no reading");
            Check.Equal($"0 {factory}", Go(factory), "the same values");
            Check.Equal("ask, written, read, ask, written", Steps(), "nothing different: it makes sure and writes nothing");
            answer = () => safe;
            failures = 1;
            Go(factory);
            Check.Equal($"ask, write {all}, written, check, log, read, ask, write {all}, written, check", Steps(), "what was known was wrong: it reads and asks again");
            answer = () => factory;
            failures = 1;
            Go(null);
            Check.Equal($"read, ask, write {all}, written, check, pause, read, ask, write {all}, written, check", Steps(), "a write that is not confirmed");
            answer = () => safe;
            failures = 9;
            Check.Throws<UnconfirmedException>(() => Go(factory), "three writes without a result");
            Check.Equal(3, steps.Count(step => step.StartsWith("write")), "writes before it gives up");
            for (int i = 1; i < steps.Count; i++) Check.That(!steps[i].StartsWith("write") || steps[i - 1] == "ask", "a question right before each write: " + Steps());
            failures = 0;
            refuse = true;
            Check.Throws<InvalidOperationException>(() => Go(null), "XTU refused the values");
            Check.Equal($"read, ask, write {all}, written", Steps(), "a refusal lets the rest go on too");
            refuse = false;
            answer = () => throw new InvalidOperationException("Anemos ended");
            Check.Throws<InvalidOperationException>(() => Go(factory), "Anemos ended");
            Check.Equal("ask", Steps(), "without an answer nothing is written");
        }

        public static void TheLogOfXtuTellsWhenItHasWritten()
        {
            // As XTU writes them, shortened.
            var lines = new[]
            {
                "2026/12/18-19:06:26.7741|IMP] Activating Proposed Changes; ForceReboot = False",
                "2026/12/18-19:06:26.7761|IMP] Proposal changes 4 control(s), and does not require a reboot",
                "2026/12/18-19:06:26.7761|IMP] - [0xE0000002|SPECIAL-Write Op Start Indicator] -> 0",
                "2026/12/18-19:06:26.8326|IMP] - [0x00000030|TurboPackageTdpExtended] -> 65.000",
                "2026/12/18-19:06:26.9001|IMP] << Write from hardware device IronCity.HardwareAccess.ThrottleTemperatureControl reported Success",
                "2026/12/18-19:06:26.9109|IMP] - [0xE0000004|SPECIAL-Write Op End Indicator] -> 0",
                "2026/12/18-19:06:27.0942|IMP] OC Mailbox Tuning Initialized"
            };
            for (int seen = 0; seen <= lines.Length; seen++)
                Check.Equal(seen >= 6, ServiceLog.WriteEnded(string.Join("\r\n", lines.Take(seen))), $"after {seen} lines");
            Check.That(!ServiceLog.WriteEnded(lines[5] + "\r\n" + lines[1]), "the end of the change before does not count");
        }

        public static void ASecondAttemptWaitsForTheKeyboardToo()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            using (var manager = Create(laptop, power, new TimedLights()))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => power.Count == 1, "the first mode");
                power.AskAgainAfter = 1000;
                manager.SwitchMode(ModeId.Games);
                Thread.Sleep(2700);         // the first write of Games failed at 2.25 s, and the next one would be at 3.25 s
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => power.Count >= 2, "the second attempt");       // a check with the same values comes right after it
                long blink;
                lock (laptop.Modes) blink = laptop.ModeTimes.Last();
                lock (power.Applied)
                {
                    Check.Between(Seconds(blink, power.Times[1]), 2.2, 2.75, "seconds from the last blink to the second attempt");
                    Check.Equal(ModeSettings.Default(ModeId.Maximum).SustainedWatts, (int)power.Applied[1][PowerLimits.Sustained], "with the values of the last mode");
                }
            }
        }
    }
}