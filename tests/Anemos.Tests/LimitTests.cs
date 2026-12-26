using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;

namespace Anemos.Tests
{
    /// <summary>The CPU limits by themselves, with a clock that the test moves: what takes minutes on the laptop takes no time here.</summary>
    public static class LimitTests
    {
        private sealed class Bench : IPowerControl
        {
            public readonly Settings Settings = new Settings();
            public readonly List<string> Log = new List<string>(), Notices = new List<string>();
            public readonly List<PowerLimits> Writes = new List<PowerLimits>();
            public readonly CpuLimits Limits;
            public ModeId? Mode = ModeId.Daily;
            public DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0);
            public bool Fail, Restarted;
            public int Saves, FansTold;
            private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();

            public Bench(bool readOnly = false) =>
                Limits = new CpuLimits(this, Settings, () => Mode, () => 5, readOnly, queue.Add, () => Saves++, () => FansTold++, Log.Add, Notices.Add, null, () => Now);

            public XtuResult Read() => new XtuResult { Ok = true, Active = PowerLimits.Parse("48=25 47=35 49=1 66=8 32006=80".Split(' ')) };

            public PowerLimits Known;

            public XtuResult Apply(PowerLimits known, Func<PowerLimits> ask, Action written)
            {
                Known = known;
                var wanted = ask();
                lock (Writes) Writes.Add(wanted);
                written();
                return Fail ? new XtuResult { Error = "no XTU", Restarted = Restarted } : new XtuResult { Ok = true, Changes = 4, Active = wanted };
            }

            /// <summary>Waits for the call to XTU, which runs apart, and gives its answer to the limits.</summary>
            public void Answer()
            {
                if (!queue.TryTake(out Action action, 5000)) throw new Exception("XTU was not called");
                action();
            }

            public bool Quiet => !queue.TryTake(out Action action, 200);

            public decimal LastLimit => Writes.Last()[PowerLimits.ThermalLimit];

            public void Edit(int thermalLimit)
            {
                var value = Settings.Get(Mode.Value);
                value.ThermalLimit = thermalLimit;
                Settings.Set(Mode.Value, value);
                Limits.Restart();
                Limits.Apply();
                Answer();
            }
        }

        public static void TheFirstReadingIsOnlyLeftOutWhenTheLimitsAreKnown()
        {
            var bench = new Bench();
            void Change(ModeId mode) { bench.Mode = mode; bench.Limits.Restart(); bench.Limits.Apply(); bench.Answer(); }
            Change(ModeId.Daily);
            Check.That(bench.Known == null, "the first time nothing is known");
            var daily = bench.Writes.Last();
            Change(ModeId.Games);
            Check.Equal(daily.ToString(), bench.Known?.ToString(), "a change of mode starts from what was read after the last one");
            bench.Limits.Apply();
            bench.Answer();
            Check.That(bench.Known == null, "the check some seconds later reads first: there is nothing different to write");

            bench.Limits.CheckLater(bench.Now, true);
            Change(ModeId.Maximum);
            Check.That(bench.Known == null, "after sleep, or when something took the fans, the limits may be others");
            Change(ModeId.Daily);
            Check.That(bench.Known != null, "they are known again");
            bench.Fail = true;
            Change(ModeId.Games);
            bench.Fail = false;
            Change(ModeId.Games);
            Check.That(bench.Known == null, "after a failure nobody knows what was written");
        }

        public static void ClosingNeverStartsFromOldValues()
        {
            var bench = new Bench();
            bench.Limits.Apply();
            bench.Answer();
            Check.That(bench.Limits.LeaveSafe() && bench.Known != null, "nothing in flight: the last reading is good");

            bench = new Bench();
            bench.Limits.Apply();
            bench.Answer();
            bench.Mode = ModeId.Games;
            bench.Limits.Apply();
            for (int i = 0; i < 100 && bench.Writes.Count < 2; i++) System.Threading.Thread.Sleep(20);
            Check.That(bench.Limits.LeaveSafe(), "closing right after XTU wrote another mode");
            Check.That(bench.Known == null, "that answer was not seen yet, so XTU reads first");
            Check.Equal(PowerLimits.Safe.ToString(), bench.Writes.Last().ToString(), "safe values");
        }

        public static void FourAttemptsAndThenItTellsTheUser()
        {
            var bench = new Bench { Fail = true };
            bench.Limits.Apply();
            for (int attempt = 1; attempt <= CpuLimits.Attempts; attempt++)
            {
                Check.Equal(PowerState.Applying, bench.Limits.State, $"state before the answer {attempt}");
                bench.Answer();
                Check.Equal(attempt, bench.Writes.Count, "calls");
                if (attempt == CpuLimits.Attempts) break;
                Check.Equal(0, bench.Notices.Count, "notices while there are attempts left");
                Check.That(!bench.Limits.Due(bench.Now + CpuLimits.RetryAfter - TimeSpan.FromSeconds(1)), "too early");
                bench.Now += CpuLimits.RetryAfter;
                Check.That(bench.Limits.Due(bench.Now), "time to try again");
                Check.That(!bench.Limits.Due(bench.Now), "only once");
                bench.Limits.Apply();
            }
            Check.Equal(PowerState.Failed, bench.Limits.State, "state after the last one");
            Check.Equal("no XTU", bench.Limits.Error, "error");
            Check.Equal(1, bench.Notices.Count, "notices");
            Check.That(!bench.Limits.Due(bench.Now.AddHours(1)), "no more attempts by itself");

            bench.Fail = false;
            bench.Limits.CheckLater(bench.Now, true);
            Check.That(!bench.Limits.Due(bench.Now) && bench.Limits.Due(bench.Now + CpuLimits.CheckAfterChange), "checked again after a change");
            bench.Limits.Apply();
            bench.Answer();
            Check.That(bench.Limits.State == PowerState.Applied && bench.Limits.Error == null, "works again");
        }

        public static void AfterARestartOfXtuAllTheAttemptsCountAgain()
        {
            var bench = new Bench { Fail = true };
            bench.Limits.Apply();
            for (int call = 1; call <= CpuLimits.Attempts + 2; call++)
            {
                bench.Answer();
                if (call == CpuLimits.Attempts + 2) break;
                Check.That(bench.Limits.State == PowerState.Applying && bench.Notices.Count == 0, $"still trying after the call {call}");
                Check.That(!bench.Limits.Due(bench.Now), "XTU gets time to be ready");
                bench.Now += CpuLimits.RetryAfter;
                Check.That(bench.Limits.Due(bench.Now), "time to try again");
                bench.Restarted = call + 1 == 2;
                bench.Limits.Apply();
            }
            Check.That(bench.Limits.State == PowerState.Failed && bench.Notices.Count == 1, "four attempts after the restart, and then it tells the user");
        }

        public static void ANewLimitWithoutAnAnswerGoesAway()
        {
            var bench = new Bench();
            int before = bench.Settings.Get(ModeId.Daily).ThermalLimit;
            bench.Limits.Apply();
            bench.Answer();
            Check.That(bench.Limits.ConfirmBefore == null, "nothing to ask about the usual limit");

            bench.Edit(before - 4);
            Check.Equal(bench.Now + CpuLimits.ConfirmTime, bench.Limits.ConfirmBefore.Value, "time to answer");
            bench.Limits.Pass(bench.Now + CpuLimits.ConfirmTime - TimeSpan.FromSeconds(1));
            Check.Equal((decimal)(before - 4), bench.LastLimit, "limit while it waits");
            bench.Limits.Pass(bench.Now + CpuLimits.ConfirmTime);
            bench.Answer();
            Check.Equal((decimal)before, bench.LastLimit, "limit without an answer");
            Check.Equal(before, bench.Settings.Get(ModeId.Daily).ThermalLimit, "saved limit");
            Check.That(bench.Limits.ConfirmBefore == null && bench.Saves == 1 && bench.FansTold == 1 && bench.Notices.Count == 1, $"told: {bench.Saves} saves, {bench.FansTold} to the fans, {bench.Notices.Count} notices");

            bench.Edit(before + 2);
            bench.Limits.Confirm();
            bench.Limits.Pass(bench.Now.AddHours(1));
            bench.Limits.Revert("too late");
            Check.That(bench.Quiet && bench.Settings.Get(ModeId.Daily).ThermalLimit == before + 2, "a limit that the user kept stays");
        }

        public static void ACpuHeldBackGetsAHigherLimit()
        {
            var bench = new Bench();
            bench.Limits.Apply();
            bench.Answer();
            int limit = bench.Limits.Wanted();
            var hot = new Reading { Cpu = limit, Gpu = 0 };
            for (int i = 0; i < 40; i++) bench.Limits.Watch(hot, 60, 3);
            Check.That(bench.Limits.Held && bench.Limits.Wanted() == limit, "the fans can still turn faster");
            for (int i = 0; i < 20; i++) bench.Limits.Watch(hot, 100, 3);
            bench.Answer();
            Check.Equal(limit + StuckGuard.RaiseBy, bench.Limits.Wanted(), "limit after a minute at full speed");
            Check.Equal((decimal)(limit + StuckGuard.RaiseBy), bench.LastLimit, "limit in the processor");
            Check.That(bench.FansTold == 1 && bench.Notices.Count == 1, "told to the fans and to the user");
            bench.Limits.Restart();
            Check.That(bench.Limits.Wanted() == limit && !bench.Limits.Held, "another mode starts with its own limit");
        }

        public static void ReadOnlyLimitsAreOnlyRead()
        {
            var bench = new Bench(true) { Mode = null };
            bench.Limits.ReadAgain();
            bench.Answer();
            Check.Equal(80m, bench.Limits.Active[PowerLimits.ThermalLimit], "the limit of the laptop");
            bench.Mode = ModeId.Games;
            bench.Limits.Restart();
            bench.Limits.Apply();
            Check.That(bench.Quiet && bench.Writes.Count == 0 && bench.Limits.State == PowerState.NotApplied, "nothing is applied");
        }
    }
    public static class XtuRestartTests
    {
        // As XTU writes them, shortened.
        private const string Start = "2026/01/01-10:00:01.0000|IMP] *** LOG FILE STARTED ***\r\n",
            NoAnswer = "2026/01/01-10:01:00.0000|!CRI] Ipf.TimeoutException: Timed out waiting for Platform.SOC.Overclocking::ExecuteCommand\r\n",
            NoValue = "2026/01/01-10:05:00.0000|WARN] Timed out waiting for Platform.SOC.Overclocking.Info.OverclockingLockEnabled::GetValue\r\n",
            Ready = "2026/01/01-10:00:10.0000|IMP] Initializing XTU tuning system\r\n",
            Change = "2026/01/01-10:10:00.0000|IMP] Proposal changes 4 control(s), and does not require a reboot\r\n";

        public static void OnlyAServiceThatNeverGotReadyHangs()
        {
            Check.That(ServiceLog.NeverReady(Start + NoAnswer + NoAnswer), "two waits in vain");
            Check.That(ServiceLog.NeverReady(Start + NoAnswer + NoValue), "two waits of different kinds");
            foreach (var other in new Dictionary<string, string>
            {
                ["no log"] = "", ["it starts"] = Start, ["one wait"] = Start + NoAnswer, ["ready"] = Start + Ready, ["ready after the waits"] = Start + NoAnswer + NoAnswer + Ready,
                ["waits after it got ready"] = Start + Ready + NoValue + NoValue, ["it has written something"] = Start + NoAnswer + NoAnswer + Change
            })
                Check.That(!ServiceLog.NeverReady(other.Value), other.Key);
        }

        public static void XtuIsStartedAgainOncePerStartOfWindows()
        {
            string folder = Path.Combine(Path.GetTempPath(), "anemos-xtu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string text = Start + Ready, problem = null;
                long boot = 1000000;
                int restarts = 0;
                var log = new List<string>();
                XtuResult After(string marker) => new XtuRestart(Path.Combine(folder, marker), log.Add, () => text, () => { restarts++; return problem; }, () => boot).After(XtuResult.Failed("no XTU"));

                var result = After("mark");
                Check.That(!result.Restarted && result.Error == "no XTU" && restarts == 0 && log.Count == 0, "another problem: XTU stays as it is");

                text = Start + NoAnswer + NoAnswer;
                result = After("mark");
                Check.That(result.Restarted && !result.Ok && restarts == 1, "it hangs, so it starts again");
                boot += 3;          // Windows corrected its clock
                result = After("mark");
                Check.That(!result.Restarted && result.Error == XtuRestart.Hangs && restarts == 1, "not twice in the same start of Windows, also when Anemos was opened again");

                boot += 3600;
                problem = "Its process did not end.";
                result = After("mark");
                Check.That(!result.Restarted && result.Error == "no XTU" && restarts == 2 && log.Last().Contains(problem), "the next start of Windows, and it could not be done");
                Check.Equal(XtuRestart.Hangs, After("mark").Error, "that also counts as the only time");

                problem = null;
                Directory.CreateDirectory(Path.Combine(folder, "taken"));
                Check.That(!After("taken").Restarted && restarts == 2, "never without a mark, or it could happen again and again");
            }
            finally { Directory.Delete(folder, true); }
        }

        public static void OnlyTheServiceThatHangsIsClosed()
        {
            var started = new DateTime(2026, 1, 1, 10, 0, 0);
            string hangs = Start + NoAnswer + NoValue;
            Check.That(XtuRestart.WhyNot(XtuWorker.ServiceProgram, started, started.AddSeconds(1), hangs) == null, "the service of XTU, and it hangs");
            Check.That(XtuRestart.WhyNot(@"C:\Windows\System32\svchost.exe", started, started.AddSeconds(1), hangs) != null, "another program");
            Check.That(XtuRestart.WhyNot(XtuWorker.ServiceProgram, started, started.AddSeconds(-1), hangs) != null, "the log of an earlier start");
            Check.That(XtuRestart.WhyNot(XtuWorker.ServiceProgram, started, started.AddSeconds(1), hangs + Ready) != null, "it got ready in the meantime");
        }
    }
}
