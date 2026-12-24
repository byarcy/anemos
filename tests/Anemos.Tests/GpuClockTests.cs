using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>A GPU that holds a lock, or not. With a lock that holds, the clock under load stays a step below it.</summary>
    internal sealed class FakeGpu : IGpuClock
    {
        private readonly object gate = new object();
        public readonly List<string> Calls = new List<string>();
        public int Clock = 1800, Load, Locked;
        public bool Holds = true, FailLock, FailReset, FailRead;
        /// <summary>The limit is set, but nobody says so.</summary>
        public bool Silent, Throws;

        public bool Asleep { get; set; }

        public GpuClockResult Lock(int maxMhz)
        {
            GpuClockRule.Check(maxMhz);
            lock (gate) Calls.Add("lock " + maxMhz);
            if (FailLock) return GpuClockResult.Failed("not supported");
            Locked = maxMhz;
            if (Throws) throw new InvalidOperationException("the tool broke");
            return Silent ? GpuClockResult.Failed("no answer in time", true) : GpuClockResult.Done();
        }

        public GpuClockResult Reset()
        {
            lock (gate) Calls.Add("reset");
            if (FailReset) return GpuClockResult.Failed("failed");
            Locked = 0;
            return GpuClockResult.Done();
        }

        public GpuClockResult Read()
        {
            lock (gate) Calls.Add("read");
            if (FailRead) return GpuClockResult.Failed("no answer");
            return GpuClockResult.Reading(Locked > 0 && Holds ? Math.Min(Clock, Locked - 15) : Clock, Load);
        }

        public int Count(string call) { lock (gate) return Calls.Count(c => c == call); }

        public int CountStarting(string prefix) { lock (gate) return Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal)); }
    }

    public static class GpuClockTests
    {
        /// <summary>A keeper whose answers come back at once, with a clock that moves 3 s per pass, like the fans.</summary>
        private sealed class Bench
        {
            public readonly FakeGpu Gpu = new FakeGpu();
            public readonly List<string> Logs = new List<string>(), Notices = new List<string>();
            public readonly GpuClockKeeper Keeper;
            public bool Marker;
            public DateTime Now = new DateTime(2026, 12, 17, 22, 0, 0);

            public Bench(bool leftOver = false)
            {
                Marker = leftOver;
                Keeper = new GpuClockKeeper(Gpu, leftOver, action => action(), text => { lock (Logs) Logs.Add(text); }, text => { lock (Notices) Notices.Add(text); }, on => Marker = on);
            }

            public void Passes(int count, bool awake)
            {
                for (int i = 0; i < count; i++)
                {
                    Keeper.Pass(Now, awake);
                    Keeper.WaitIdle();
                    Now = Now.AddSeconds(FanController.StepSeconds);
                }
            }

            public bool Logged(string start) { lock (Logs) return Logs.Any(l => l.StartsWith(start, StringComparison.Ordinal)); }
        }

        public static void TheConfigKeepsTheGpuClockLimit()
        {
            var settings = new Settings();
            foreach (var mode in Settings.AllModes) Check.Equal(0, settings.Get(mode).GpuClock, $"no limit in {mode} until the user chooses one");
            var daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1500;
            settings.Set(ModeId.Daily, daily);
            Check.Equal(1500, Settings.FromJson(settings.ToJson()).Get(ModeId.Daily).GpuClock, "round trip");
            int Load(string value) => Settings.FromJson("{\"modes\":[{\"name\":\"Daily\",\"gpuClock\":" + value + "}]}").Get(ModeId.Daily).GpuClock;
            Check.Equal(900, Load("900"), "the lowest");
            Check.Equal(900, Load("850"), "below the range");
            Check.Equal(2500, Load("3090"), "above the range");
            Check.Equal(1550, Load("1525"), "steps of 50 MHz");
            Check.Equal(1500, Load("1499"), "steps of 50 MHz");
            Check.Equal(0, Load("-5"), "negative is no limit");
            Check.Equal(0, Load("0"), "no limit");
            Check.Equal(0, Settings.FromJson("{\"modes\":[{\"name\":\"Daily\"}]}").Get(ModeId.Daily).GpuClock, "an older file has no limit");
        }

        public static void TheRuleRefusesClocksOutsideItsRange()
        {
            foreach (int wrong in new[] { 899, 2501, 0, -1, 3090 })
            {
                bool refused = false;
                try { new NvidiaSmi(false).Lock(wrong); }
                catch (ArgumentOutOfRangeException) { refused = true; }
                Check.That(refused, $"{wrong} MHz is refused before nvidia-smi runs");
            }
            GpuClockRule.Check(900);
            GpuClockRule.Check(2500);
            Check.That(!new NvidiaSmi(true).Lock(1500).Ok && !new NvidiaSmi(true).Reset().Ok, "a read-only session writes nothing");
        }

        public static void TheAnswersOfNvidiaSmiAreRead()
        {
            var reading = NvidiaSmi.ParseReading("1485, 98\r\n");
            Check.That(reading.Ok && reading.Clock == 1485 && reading.Load == 98, "clock and load");
            var idle = NvidiaSmi.ParseReading("0, 0\r\n");
            Check.That(idle.Ok && idle.Clock == 0 && idle.Load == 0, "an idle GPU that is awake reads 0, 0");
            foreach (string wrong in new[] { "[N/A], 98", "1485", "", "1485, 101", "No devices were found" })
                Check.That(!NvidiaSmi.ParseReading(wrong).Ok, "not a reading: " + wrong);
            Check.Equal(180, NvidiaSmi.ParseLowest("3090\r\n1500\r\n180\r\n210\r\n"), "lowest supported clock");
            Check.Equal(0, NvidiaSmi.ParseLowest("[N/A]\r\n"), "no clocks");
            Check.That(NvidiaSmi.Refused("Changing power management limit is not supported in current scope for GPU: 00000000:01:00.0."), "not supported");
            Check.That(NvidiaSmi.Refused("Insufficient Permissions"), "not elevated");
            Check.That(!NvidiaSmi.Refused("All done."), "done");
        }

        public static void NoLimitNeverCallsTheGpu()
        {
            var bench = new Bench();
            bench.Passes(20, true);
            bench.Passes(20, false);
            Check.Equal(0, bench.Gpu.Calls.Count, "calls without a limit, which would wake the GPU");
            bench.Keeper.ResetNow();
            Check.Equal(0, bench.Gpu.Calls.Count, "calls on exit without a limit");
        }

        public static void ALimitWaitsForTheGpuAndIsProvedUnderLoad()
        {
            var bench = new Bench();
            bench.Keeper.Want(1500);
            bench.Passes(20, false);
            Check.Equal(0, bench.Gpu.Calls.Count, "calls while the GPU sleeps");
            bench.Passes(1, true);
            Check.Equal("lock 1500", bench.Gpu.Calls.Single(), "the limit once the GPU wakes");
            Check.That(bench.Marker && bench.Logged("GPU clock limited to 1500 MHz."), "marker and log");
            bench.Passes(10, true);
            Check.That(bench.Gpu.Count("read") >= 1 && !bench.Keeper.Held, "a reading without load proves nothing");
            bench.Gpu.Load = 98;
            bench.Passes(8, true);
            Check.That(bench.Keeper.Held && bench.Logged("The GPU clock limit of 1500 MHz holds: 1485 MHz at 98 % load."), "held under load");
            int reads = bench.Gpu.Count("read");
            bench.Passes(20, true);
            Check.Between(bench.Gpu.Count("read") - reads, 1, 1, "readings in one minute once held");
            Check.Equal(1, bench.Gpu.Count("lock 1500"), "locks while the GPU stays awake");
            Check.Equal(0, bench.Notices.Count, "notices");
            bench.Keeper.ResetNow();
            Check.That(bench.Gpu.Calls.Last() == "reset" && !bench.Marker && bench.Keeper.Applied == 0, "removed on exit, marker gone");
        }

        /// <summary>nvidia-smi may set the limit and then not answer in time.</summary>
        public static void ALimitWithoutAnAnswerIsRemoved()
        {
            foreach (bool throws in new[] { false, true })
            {
                var bench = new Bench();
                bench.Gpu.Silent = !throws;
                bench.Gpu.Throws = throws;
                bench.Keeper.Want(1500);
                bench.Passes(1, true);
                Check.That(bench.Gpu.Locked == 1500 && bench.Keeper.MaybeLocked && bench.Marker, "it may be there, so the marker stays");
                bench.Passes(1, true);
                Check.Equal("lock 1500, reset", string.Join(", ", bench.Gpu.Calls), "removed in the next pass");
                Check.That(bench.Gpu.Locked == 0 && !bench.Keeper.MaybeLocked && !bench.Marker, "nothing is left");
                bench.Passes(20, true);
                Check.That(bench.Gpu.Calls.Count == 2 && bench.Notices.Count == 1, "no more calls, one notice");
            }

            var refused = new Bench();
            refused.Gpu.FailLock = true;
            refused.Keeper.Want(1500);
            refused.Passes(5, true);
            Check.That(refused.Gpu.Calls.Single() == "lock 1500" && !refused.Marker, "a clear refusal leaves nothing to remove");

            var closed = new Bench();
            closed.Gpu.Silent = true;
            closed.Keeper.Want(1500);
            closed.Passes(1, true);
            closed.Keeper.ResetNow();
            Check.That(closed.Gpu.Locked == 0 && !closed.Marker, "also when Anemos ends before the next pass");
        }

        public static void AnIdleGpuKeepsItsLimit()
        {
            var bench = new Bench();
            bench.Gpu.Clock = 0;
            bench.Keeper.Want(1000);
            bench.Passes(40, true);
            Check.That(bench.Gpu.Count("read") >= 3, "read while idle");
            Check.That(bench.Gpu.Count("reset") == 0 && bench.Keeper.Applied == 1000 && bench.Marker && bench.Notices.Count == 0, "the limit stays, no notice");
            bench.Gpu.Clock = 1800;
            bench.Gpu.Load = 97;
            bench.Passes(8, true);
            Check.That(bench.Keeper.Held && bench.Logged("The GPU clock limit of 1000 MHz holds: 985 MHz at 97 % load."), "proved once a game starts");
        }

        public static void ASleepingGpuIsNotCheckedWhileTheSensorIsLate()
        {
            foreach (bool automatic in new[] { false, true })
            {
                var bench = new Bench();
                bench.Keeper.Choose(automatic);
                bench.Keeper.Want(1000);
                bench.Gpu.Asleep = true;
                bench.Passes(40, true);
                Check.Equal(0, bench.Gpu.Calls.Count, "Windows says that it sleeps: not even the first limit, whatever the sensor shows");
                bench.Gpu.Asleep = false;
                bench.Passes(1, true);
                Check.Equal("lock 1000", bench.Gpu.Calls.Single(), "the limit once it wakes");
                bench.Passes(10, true);
                int calls = bench.Gpu.Calls.Count;
                bench.Gpu.Asleep = true;
                bench.Passes(100, true);        // five minutes with a sensor that still shows a temperature
                Check.Equal(calls, bench.Gpu.Calls.Count, "calls while it sleeps, each of which would wake it");
                Check.That(bench.Keeper.Applied == 1000 && bench.Marker && bench.Notices.Count == 0, "the limit stays");
                bench.Gpu.Asleep = false;
                bench.Gpu.Load = 97;
                bench.Passes(8, true);
                Check.That(bench.Gpu.Count("lock 1000") == 2 && bench.Keeper.Held, "a game wakes it: set again and proved");
                bench.Gpu.Asleep = true;
                bench.Keeper.Want(0);
                bench.Passes(1, true);
                Check.Equal("reset", bench.Gpu.Calls.Last(), "a removal does not wait for it");
            }
        }

        public static void TheSleepOfTheGpuIsReadFromWindows()
        {
            byte[] Power(int state) => BitConverter.GetBytes(56).Concat(BitConverter.GetBytes(state)).Concat(new byte[48]).ToArray();
            Check.That(GpuPower.Parse(Power(4), 56) == true, "D3 sleeps");
            foreach (int state in new[] { 1, 2, 3 }) Check.That(GpuPower.Parse(Power(state), 56) == false, $"state {state} does not");
            foreach (int state in new[] { 0, 5, -1 }) Check.That(GpuPower.Parse(Power(state), 56) == null, $"state {state} says nothing");
            Check.That(GpuPower.Parse(Power(4), 4) == null && GpuPower.Parse(null, 0) == null && GpuPower.Parse(new byte[4], 56) == null, "cut short");
        }

        public static void AnIdleReadingKeepsTheLastClockForTheGovernor()
        {
            var bench = new Bench();
            bench.Keeper.Choose(true);
            bench.Gpu.Load = 95;
            bench.Passes(10, true);
            bench.Gpu.Clock = 0;
            bench.Gpu.Load = 0;
            bench.Passes(10, true);
            Check.That(bench.Keeper.LastClock == 1800 && !bench.Keeper.Busy(bench.Now), "idle: not busy, the last real clock kept");
            Check.That(bench.Gpu.Count("reset") == 0 && bench.Notices.Count == 0, "the automatic limit stays on");
        }

        public static void ALimitIsSetAgainWhenTheGpuWakes()
        {
            var bench = new Bench();
            bench.Keeper.Want(1500);
            bench.Passes(1, true);
            bench.Passes(4, false);         // asleep 12 s after the lock
            bench.Passes(1, true);
            Check.Equal(1, bench.Gpu.Count("lock 1500"), "a wake soon after a lock waits");
            bench.Passes(10, true);
            Check.Equal(2, bench.Gpu.Count("lock 1500"), "then the limit goes again");
            bench.Passes(30, false);
            bench.Passes(1, true);
            Check.Equal(3, bench.Gpu.Count("lock 1500"), "a later wake sets it again at once");
            Check.Equal(0, bench.Gpu.Count("reset"), "resets");
        }

        public static void ALimitThatDoesNotHoldIsSetAgainThenRemoved()
        {
            var bench = new Bench();
            bench.Gpu.Holds = false;
            bench.Gpu.Load = 97;
            bench.Keeper.Want(1500);
            bench.Passes(60, true);
            Check.Equal(GpuClockKeeper.MaxMisses, bench.Gpu.Count("lock 1500"), "the limit is tried again after each miss");
            Check.Equal(1, bench.Gpu.Count("reset"), "then removed");
            Check.That(bench.Logged("The GPU ran at 1800 MHz at 97 % load, above its limit of 1500 MHz."), "log of a miss");
            Check.That(bench.Notices.Single().StartsWith("The GPU clock limit did not hold", StringComparison.Ordinal), "notice");
            int calls = bench.Gpu.Calls.Count;
            bench.Passes(40, true);
            Check.Equal(calls, bench.Gpu.Calls.Count, "Anemos gives up until the mode changes");
            Check.That(!bench.Marker, "no marker after the reset");
            bench.Keeper.Want(0);
            bench.Keeper.Want(1500);
            bench.Passes(1, true);
            Check.Equal(GpuClockKeeper.MaxMisses + 1, bench.Gpu.Count("lock 1500"), "a new choice tries again");
        }

        public static void AReadingThatFailsRemovesTheLimit()
        {
            var bench = new Bench();
            bench.Gpu.FailRead = true;
            bench.Keeper.Want(1500);
            bench.Passes(8, true);
            Check.Equal(1, bench.Gpu.Count("reset"), "removed when it cannot be checked");
            Check.That(bench.Notices.Single() == "The GPU clock could not be checked, so its limit was removed." && !bench.Marker, "notice and marker");
        }

        public static void LeavingTheModeRemovesTheLimitAtOnce()
        {
            var bench = new Bench();
            bench.Keeper.Want(1500);
            bench.Passes(2, true);
            bench.Keeper.Want(0);
            bench.Passes(1, false);
            Check.Equal("reset", bench.Gpu.Calls.Last(), "removed at once, also with the GPU asleep");
            bench.Passes(20, false);
            bench.Passes(20, true);
            Check.Equal(1, bench.Gpu.Count("reset"), "only once");
            Check.That(bench.Logged("GPU clock limit removed.") && !bench.Marker, "log and marker");
        }

        public static void ALimitLeftByAKilledRunIsRemoved()
        {
            var bench = new Bench(leftOver: true);
            bench.Passes(1, false);
            Check.Equal("reset", bench.Gpu.Calls.Single(), "reset at the first pass");
            Check.That(!bench.Marker, "marker deleted");
            var next = new Bench(leftOver: true);
            next.Keeper.ResetNow();
            Check.Equal("reset", next.Gpu.Calls.Single(), "or on exit, if that comes first");
        }

        public static void AfterSleepTheLimitIsSetAgain()
        {
            var bench = new Bench();
            bench.Keeper.Want(1500);
            bench.Passes(1, true);
            bench.Keeper.ResetNow();        // before hibernation
            bench.Keeper.Resumed();
            bench.Passes(1, true);
            Check.Equal(2, bench.Gpu.Count("lock 1500"), "the limit comes back");
            Check.That(bench.Marker, "marker again");
        }

        public static void ARefusedLimitLeavesNothingBehind()
        {
            var bench = new Bench();
            bench.Gpu.FailLock = true;
            bench.Keeper.Want(1500);
            bench.Passes(20, true);
            Check.Equal(1, bench.Gpu.Count("lock 1500"), "tried once");
            Check.Equal(0, bench.Gpu.Count("reset"), "nothing to remove");
            Check.That(!bench.Marker && bench.Notices.Single() == "The GPU clock limit could not be set.", "no marker, one notice");
        }

        public static void ALimitThatCannotBeRemovedIsTriedAFewTimes()
        {
            var bench = new Bench();
            bench.Keeper.Want(1500);
            bench.Passes(1, true);
            bench.Gpu.FailReset = true;
            bench.Keeper.Want(0);
            bench.Passes(200, true);       // ten minutes
            Check.Equal(3, bench.Gpu.Count("reset"), "attempts, one minute apart");
            Check.That(bench.Notices.Single().StartsWith("The GPU clock limit could not be removed", StringComparison.Ordinal) && bench.Marker, "one notice, marker kept");
        }

        public static void TheModesSetAndRemoveTheGpuClockLimit()
        {
            var laptop = new FakeLaptop { Cpu = 70, Gpu = 60 };
            var gpu = new FakeGpu();
            var settings = new Settings();
            var daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1500;
            settings.Set(ModeId.Daily, daily);
            var logs = new List<string>();
            bool marker = false;
            Snapshot last = null;
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, settings, s => { }, text => { lock (logs) logs.Add(text); }, null,
                null, null, gpu, false, on => marker = on))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.GpuClock == 1500, "the limit of Daily");
                Check.That(marker, "marker");
                lock (logs) Check.That(logs.Any(l => l.StartsWith("Mode Daily:", StringComparison.Ordinal) && l.EndsWith(", GPU clock up to 1500 MHz.", StringComparison.Ordinal)), "the mode's log names the limit");
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => gpu.Count("reset") == 1 && last.GpuClock == 0, "removed in Games");
                manager.SwitchMode(ModeId.Daily);
                WaitFor(() => gpu.Count("lock 1500") == 2, "back in Daily");
            }
            Check.Equal(2, gpu.Count("reset"), "removed on exit");
            Check.That(!marker, "marker deleted on exit");
        }

        public static void AReadOnlySessionLeavesTheGpuClockAlone()
        {
            var gpu = new FakeGpu();
            var settings = new Settings();
            var daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1500;
            settings.Set(ModeId.Daily, daily);
            Snapshot last = null;
            using (var manager = new ModeManager(() => new FakeLaptop { ReadOnly = true }, new FakePower(), new FakeLights(), () => 50, settings, s => { }, text => { }, "Read only",
                null, null, gpu, true, on => { }))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Mode == ModeId.Daily, "Daily");
                Thread.Sleep(500);
            }
            Check.Equal(0, gpu.Calls.Count, "calls in a read-only session");
        }

        public static void TheEditorOffersNoLimitFixedAndAutomatic()
        {
            var editor = new ModeEditor();
            editor.Load(ModeSettings.Default(ModeId.Daily));
            var row = editor.GpuRows.Single();
            Check.That(editor.GpuChoice == GpuClockChoice.None && !row.Enabled, "a mode without a limit: the slider is dimmed");
            Check.Equal(0, editor.ToSettings().GpuClock, "saved as no limit");
            editor.GpuChoice = GpuClockChoice.Fixed;
            row.Value = 1500;
            Check.That(row.Enabled && row.Label == "Clock limit" && row.Text == "1500 MHz", "fixed");
            var saved = editor.ToSettings();
            Check.That(saved.GpuClock == 1500 && !saved.GpuClockAuto, "saved fixed");
            editor.GpuChoice = GpuClockChoice.Automatic;
            row.Value = 1200;
            Check.Equal("Lowest clock", row.Label, "label of the automatic limit");
            saved = editor.ToSettings();
            Check.That(saved.GpuClock == 1200 && saved.GpuClockAuto, "saved automatic");
            editor.Load(saved);
            Check.That(editor.GpuChoice == GpuClockChoice.Automatic && row.Int == 1200, "loaded automatic");
            row.Value = row.Minimum;
            Check.Equal(900, editor.ToSettings().GpuClock, "the lowest");
            row.Value = row.Maximum;
            Check.Equal(2500, editor.ToSettings().GpuClock, "the highest");
            editor.GpuChoice = GpuClockChoice.None;
            Check.That(editor.ToSettings().GpuClock == 0 && !editor.ToSettings().GpuClockAuto, "no limit again");
        }

        public static void TheConfigKeepsTheAutomaticLimit()
        {
            var settings = new Settings();
            var daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1200;
            daily.GpuClockAuto = true;
            settings.Set(ModeId.Daily, daily);
            var back = Settings.FromJson(settings.ToJson()).Get(ModeId.Daily);
            Check.That(back.GpuClock == 1200 && back.GpuClockAuto, "round trip");
            var none = Settings.FromJson("{\"modes\":[{\"name\":\"Daily\",\"gpuClock\":0,\"gpuClockAuto\":true}]}").Get(ModeId.Daily);
            Check.That(none.GpuClock == 0 && !none.GpuClockAuto, "automatic without a lowest clock is no limit");
            Check.That(!Settings.FromJson("{\"modes\":[{\"name\":\"Daily\",\"gpuClock\":1500}]}").Get(ModeId.Daily).GpuClockAuto, "an older file is fixed");
        }

        /// <summary>The governor with readings every 3 s, as the fans get them.</summary>
        private static int Run(GpuClockGovernor governor, int seconds, double cpu, double gpu, int boost, int ceiling, bool busy, int clock)
        {
            int limit = governor.Limit;
            for (int i = 0; i < seconds / 3; i++) limit = governor.Step(cpu, gpu, 3, boost, ceiling, busy, clock);
            return limit;
        }

        public static void TheGovernorWaitsForTheFans()
        {
            Check.Equal(0, Run(new GpuClockGovernor(72, 1200), 120, 80, 70, 40, 50, true, 1800), "fans below their ceiling: the fans go first");
            Check.Equal(0, Run(new GpuClockGovernor(72, 1200), 120, 80, 70, 50, 50, false, 1800), "an idle GPU is not the cause");
            Check.Equal(0, Run(new GpuClockGovernor(72, 1200), 120, 72.5, 70, 50, 50, true, 1800), "at the target");
        }

        public static void TheGovernorLowersFromTheClockNowDownToTheLowest()
        {
            var governor = new GpuClockGovernor(72, 1200);
            int first = Run(governor, 15, 73.4, 70, 50, 50, true, 1777);
            Check.Equal(1700, first, "the first limit starts under the clock now (1750), 50 MHz per 1.5 C");
            int later = Run(governor, 60, 84, 74, 50, 50, true, 1680);
            Check.That(later < first - 300, $"far from the target it goes faster: {later}");
            Check.Equal(1200, Run(governor, 600, 84, 74, 60, 50, true, 1200), "never under the lowest clock");
        }

        public static void TheGovernorRaisesWhenThereIsRoomAndThenRemovesTheLimit()
        {
            var governor = new GpuClockGovernor(72, 1200);
            Run(governor, 600, 84, 74, 50, 50, true, 1200);
            Check.Equal(1200, Run(governor, 30, 71.5, 66, 50, 50, true, 1200), "at the target with the fans at the ceiling: it holds");
            int raised = Run(governor, 60, 71, 66, 30, 50, true, 1200);
            Check.That(raised > 1200 && raised <= 1400, $"fans with room: it climbs slowly: {raised}");
            Check.Equal(0, Run(governor, 900, 60, 0, 0, 50, false, 0), "with the GPU asleep and cool, the limit goes away");
        }

        public static void TheGovernorAloneHoldsTheTargetWithFactoryFans()
        {
            var governor = new GpuClockGovernor(72, 1000);
            Check.That(Run(governor, 60, 80, 70, 0, 0, true, 1800) > 0, "with a ceiling of 0, the fans count as full");
        }

        public static void AnAutomaticLimitReadsTheClockWithoutALimit()
        {
            var bench = new Bench();
            bench.Keeper.Choose(true);
            bench.Passes(10, false);
            Check.Equal(0, bench.Gpu.Calls.Count, "nothing while the GPU sleeps");
            bench.Gpu.Load = 95;
            bench.Passes(10, true);
            Check.That(bench.Gpu.Count("read") >= 2 && bench.Keeper.LastClock == 1800 && bench.Keeper.Busy(bench.Now), "readings for the governor");
            Check.Equal(0, bench.Gpu.Count("reset"), "no reset without a limit");
            bench.Keeper.Want(1700);
            bench.Passes(1, true);
            bench.Keeper.Want(1650);
            bench.Passes(1, true);
            Check.That(bench.Logged("GPU clock limit 1700 MHz (automatic).") && bench.Logged("GPU clock limit 1650 MHz (automatic)."), "each change is logged");
            bench.Passes(10, true);
            bench.Keeper.Want(1600);
            bench.Passes(10, true);
            lock (bench.Logs) Check.Equal(1, bench.Logs.Count(l => l.Contains("holds")), "an automatic limit says once that it holds");
            bench.Keeper.Want(0);
            bench.Passes(1, true);
            Check.That(bench.Gpu.Calls.Last() == "reset" && !bench.Marker, "the governor's removal");
        }

        public static void AnAutomaticLimitThatDoesNotHoldStaysOffUntilTheModeChanges()
        {
            var bench = new Bench();
            bench.Gpu.Holds = false;
            bench.Gpu.Load = 97;
            bench.Keeper.Choose(true);
            int limit = 1750;
            for (int i = 0; i < 40; i++) { bench.Keeper.Want(limit); bench.Passes(5, true); limit -= 50; }
            Check.Equal(1, bench.Gpu.Count("reset"), "removed after the misses, although the limit kept changing");
            int calls = bench.Gpu.Calls.Count;
            bench.Keeper.Want(1000);
            bench.Passes(20, true);
            Check.Equal(calls, bench.Gpu.Calls.Count, "off until the mode changes");
            bench.Keeper.Choose(true);
            bench.Passes(1, true);
            Check.That(bench.Gpu.Calls.Count > calls, "a new mode tries again");
        }

        public static void AnAutomaticModeStartsTheGovernor()
        {
            var laptop = new FakeLaptop { Cpu = 70, Gpu = 60 };
            var gpu = new FakeGpu { Load = 90 };
            var settings = new Settings();
            var daily = settings.Get(ModeId.Daily);
            daily.GpuClock = 1200;
            daily.GpuClockAuto = true;
            settings.Set(ModeId.Daily, daily);
            var logs = new List<string>();
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, settings, s => { }, text => { lock (logs) logs.Add(text); }, null,
                null, null, gpu, false, on => { }))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => gpu.Count("read") >= 1, "the clock read for the governor");
                lock (logs) Check.That(logs.Any(l => l.StartsWith("Mode Daily:", StringComparison.Ordinal) && l.EndsWith(", GPU clock automatic down to 1200 MHz.", StringComparison.Ordinal)), "the mode's log");
                Check.Equal(0, gpu.CountStarting("lock"), "cool: no limit");
            }
            Check.Equal(0, gpu.Count("reset"), "nothing to remove on exit");
        }

        private static void WaitFor(Func<bool> condition, string what, int seconds = 8)
        {
            for (int i = 0; i < 20 * seconds; i++) { if (condition()) return; Thread.Sleep(50); }
            throw new Exception("timed out: " + what);
        }
    }
}
