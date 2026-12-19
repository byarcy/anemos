using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
            public bool Fail;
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
                return Fail ? XtuResult.Failed("no XTU") : new XtuResult { Ok = true, Changes = 4, Active = wanted };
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
}
