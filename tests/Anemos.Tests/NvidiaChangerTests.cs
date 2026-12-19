using System;
using System.Collections.Generic;
using System.Linq;
using Anemos.Display;

namespace Anemos.Tests
{
    /// <summary>Adding and removing on the NVIDIA GPU, with a simulated driver.</summary>
    public static class NvidiaChangerTests
    {
        internal sealed class FakeNvidia : IScreen, INvidiaTimings
        {
            public readonly List<string> Steps = new List<string>();
            public readonly List<byte[]> Stored = new List<byte[]>();
            public string FailAt, Gpu = @"PCI\VEN_10DE&DEV_1\test";
            public byte[] Edid = EdidTests.Factory();
            public int Refusals, RefusedRate, Desktop = 240;
            public bool UsesItsOwn, HidesFromWindows, NeedsRefresh, OwnByRealRate, Dynamic;
            private byte[] trial;

            /// <summary>The real driver answers a request for 120 Hz with its own variable one. How it recognizes the rate is not known.</summary>
            private bool Replaced => trial != null && (UsesItsOwn || new[] { 100, 120 }.Any(hz => BitConverter.ToUInt16(trial, 44 + 36) == hz ||
                OwnByRealRate && Math.Abs(BitConverter.ToUInt32(trial, 44 + 40) / 1000.0 - hz) < 0.5));

            private void Step(string name)
            {
                Steps.Add(name);
                if (FailAt == name) throw new InvalidOperationException("simulated failure: " + name);
            }

            public Panel ActivePanel() => new Panel { InstanceId = @"DISPLAY\SDC41AB\test", GpuId = Gpu, Edid = Edid };

            /// <summary>Like the real driver: its own 100 and 120 Hz keep the factory timing.</summary>
            public Signal ReadSignal()
            {
                int lines = trial != null && !Replaced ? NvidiaTiming.Lines(trial) : Desktop == 100 || Desktop == 120 || Desktop == 240 || Replaced ? 1776 : 1125280000 / 2640 / Desktop;
                return new Signal { Width = 2560, Height = 1600, TotalWidth = 2640, TotalHeight = lines, ClockHz = 1125280000,
                    Hz = trial != null ? 1125280000.0 / 2640 / NvidiaTiming.Lines(trial) : Dynamic ? Desktop / 2 : Desktop };
            }

            public int ChosenRate() => Desktop;
            public bool IsDynamic() => Dynamic;

            public IReadOnlyList<int> OfferedRates() =>
                new[] { 100, 120, 240 }.Concat(HidesFromWindows || NeedsRefresh ? new int[0] : Stored.Select(NvidiaTiming.Rate).Where(hz => hz != 0)).Distinct().OrderBy(hz => hz).ToArray();

            public IReadOnlyList<int> HiddenRates() => HidesFromWindows ? Stored.Select(NvidiaTiming.Rate).Where(hz => hz != 0).ToArray() : new int[0];

            public void RefreshModes()
            {
                Step("refresh");
                Check.That(trial == null, "refreshed during a trial");
                NeedsRefresh = false;
            }

            public void SetRate(int hz)
            {
                Step("rate " + hz);
                if (!OfferedRates().Contains(hz)) throw new InvalidOperationException("not offered");
                Desktop = hz;
                trial = null;
            }

            public byte[][] ReadOverride(string id) => null;
            public void WriteOverride(string id, byte[][] blocks) => throw new InvalidOperationException("The registry must not be used on this GPU.");
            public void DeleteOverride(string id) => throw new InvalidOperationException("The registry must not be used on this GPU.");
            public void RestartGpu(string id) => throw new InvalidOperationException("The driver must not be restarted on this GPU.");

            /// <summary>Like the real driver: it describes the timing that is on the screen, also when the factory one is asked for.</summary>
            public byte[] FactoryTiming()
            {
                byte[] timing = EdidTests.Bytes(Recorded.NvidiaFactory);
                BitConverter.GetBytes((ushort)ReadSignal().TotalHeight).CopyTo(timing, 20);
                return timing;
            }

            public IReadOnlyList<byte[]> Saved() => Stored.Select(custom => (byte[])custom.Clone()).ToArray();

            public void Try(byte[] custom)
            {
                int hz = NvidiaTiming.Rate(custom);
                Step("try " + hz);
                if (Refusals > 0 && (RefusedRate == 0 || RefusedRate == hz))
                {
                    Refusals--;
                    throw new InvalidOperationException("simulated refusal");
                }
                trial = custom;
            }

            public void Save()
            {
                Step("save");
                Check.That(trial != null && !Replaced, "saved without its own timing on the screen");
                byte[] kept = (byte[])trial.Clone();
                Array.Clear(kept, 100, 40);                 // the driver may change the name
                Stored.Add(kept);
            }

            public void Revert()
            {
                Step("revert");
                trial = null;
            }

            public void Delete(byte[] saved)
            {
                Check.That(trial == null && NvidiaTiming.Rate(saved) != Desktop, "deleted the rate in use");
                Step("delete " + NvidiaTiming.Rate(saved));
                Check.Equal(1, Stored.RemoveAll(custom => custom.SequenceEqual(saved)), "deleted timings");
            }

            public NvidiaChanger Changer() => new NvidiaChanger(this, this, message => { }, ms => { });
            public void Expect(string steps) => Check.Equal(steps, string.Join(" > ", Steps), "steps");

            public void IsAt(int hz, int stored)
            {
                Check.That(trial == null && Desktop == hz, "the screen did not return to its rate");
                Check.Equal(stored, Stored.Count, "timings in the driver");
            }
        }

        /// <summary>A timing made by hand in the NVIDIA Control Panel: another size.</summary>
        private static byte[] Foreign()
        {
            byte[] custom = NvidiaTiming.Custom(EdidTests.Bytes(Recorded.NvidiaFactory), 60);
            BitConverter.GetBytes(1920u).CopyTo(custom, 4);
            return custom;
        }

        private static readonly int[] Rates = { 60, 120, 165 };

        public static void ConfirmedRatesStayInTheDriver()
        {
            var fake = new FakeNvidia();
            Check.That(fake.Changer().Add(Rates, missing => missing.Count == 0), "rates kept");
            fake.Expect("try 60 > save > revert > try 165 > save > revert > try 120 > revert > try 120 > save > revert");
            fake.IsAt(240, 3);
            Check.Equal("60, 120, 165", string.Join(", ", fake.Changer().Added()), "added rates");
        }

        public static void WithoutAnAnswerTheDriverIsCleanAgain()
        {
            var fake = new FakeNvidia();
            fake.Stored.Add(Foreign());
            Check.That(!fake.Changer().Add(Rates, missing => false), "rates removed");
            Check.Equal("delete 60 > delete 165 > delete 120", string.Join(" > ", fake.Steps.Skip(fake.Steps.Count - 3)), "last steps");
            fake.IsAt(240, 1);
            Check.That(fake.Stored[0].SequenceEqual(Foreign()), "the timing of somebody else is gone");
        }

        public static void ItReturnsToTheRateInUse()
        {
            var fake = new FakeNvidia { Desktop = 120 };
            fake.Changer().Add(Rates, missing => true);
            fake.IsAt(120, 3);
        }

        public static void ASingleRefusalIsTriedAgain()
        {
            var fake = new FakeNvidia { Refusals = 1 };
            Check.That(fake.Changer().Add(new[] { 60 }, missing => missing.Count == 0), "rates kept");
            fake.Expect("try 60 > try 60 > save > revert");
        }

        public static void ARefusedRateUndoesTheOthers()
        {
            var fake = new FakeNvidia { Refusals = 2, RefusedRate = 165 };
            Check.Throws<InvalidOperationException>(() => fake.Changer().Add(Rates, missing => true), "refused rate");
            Check.Equal("try 165 > try 165 > delete 60", string.Join(" > ", fake.Steps.Skip(fake.Steps.Count - 3)), "last steps");
            fake.IsAt(240, 0);
        }

        public static void AnotherTimingIsNotSaved()
        {
            var fake = new FakeNvidia { UsesItsOwn = true };
            Check.Throws<InvalidOperationException>(() => fake.Changer().Add(Rates, missing => true), "another timing");
            fake.Expect("try 60 > revert");
            fake.IsAt(240, 0);
        }

        public static void EveryFailureReturnsTheScreen()
        {
            var save = new FakeNvidia { FailAt = "save" };
            Check.Throws<InvalidOperationException>(() => save.Changer().Add(Rates, missing => true), "failed save");
            save.IsAt(240, 0);

            var revert = new FakeNvidia { FailAt = "revert" };
            Check.That(revert.Changer().Add(new[] { 60 }, missing => true), "failed return");
            revert.Expect("try 60 > save > revert > rate 240");
            revert.IsAt(240, 1);

            var question = new FakeNvidia();
            Check.Throws<InvalidOperationException>(() => question.Changer().Add(Rates, missing => throw new InvalidOperationException("no window")), "failed question");
            question.IsAt(240, 0);
        }

        public static void RatesThatWindowsHidesAreReported()
        {
            var fake = new FakeNvidia { HidesFromWindows = true };
            Check.That(!fake.Changer().Add(Rates, missing => { Check.Equal("60, 165", string.Join(", ", missing), "missing"); return false; }), "rates removed");
            fake.IsAt(240, 0);
        }

        public static void WindowsIsAskedToReadTheListAgain()
        {
            var fake = new FakeNvidia { NeedsRefresh = true };
            Check.That(fake.Changer().Add(new[] { 60 }, missing => missing.Count == 0), "rates kept");
            fake.Expect("try 60 > save > revert > refresh");
            fake.IsAt(240, 1);

            var failed = new FakeNvidia { NeedsRefresh = true, FailAt = "refresh" };
            Check.Throws<InvalidOperationException>(() => failed.Changer().Add(new[] { 60 }, missing => true), "failed refresh");
            failed.IsAt(240, 0);
        }

        public static void AFixed120NextToTheSavedRates()
        {
            foreach (bool byRealRate in new[] { false, true })
            {
                var fake = new FakeNvidia { OwnByRealRate = byRealRate };
                fake.Changer().Add(new[] { 60, 75 }, missing => true);
                fake.SetRate(75);
                fake.Steps.Clear();
                Check.That(fake.Changer().Add(new[] { 60, 120 }, missing => true), "rate kept");
                fake.Expect("rate 240 > " + (byRealRate ? "try 120 > revert > try 120 > revert > try 120 > save > revert" : "try 120 > revert > try 120 > save > revert") + " > rate 75");
                fake.IsAt(75, 3);
                Check.Equal("60, 75, 120", string.Join(", ", fake.Changer().Added()), "added rates");
                Check.Equal(byRealRate ? 3581 : 3552, NvidiaTiming.Lines(fake.Stored[2]), "lines");

                fake.Changer().Remove();
                fake.IsAt(240, 0);
            }
        }

        public static void DynamicRefreshRateDoesNotHideTheChosenRate()
        {
            var fake = new FakeNvidia();
            fake.Changer().Add(Rates, missing => true);
            fake.SetRate(120);
            fake.Dynamic = true;                // nothing moves, so the signal is at 60 Hz
            fake.Changer().Add(new[] { 144 }, missing => true);
            fake.IsAt(120, 4);
            fake.Steps.Clear();
            fake.Changer().Remove();
            fake.Expect("rate 240 > delete 60 > delete 165 > delete 120 > delete 144");
            fake.IsAt(240, 0);
        }

        public static void AnErrorReturnsToTheRateInUse()
        {
            var fake = new FakeNvidia();
            fake.Changer().Add(new[] { 60, 75 }, missing => true);
            fake.SetRate(75);
            fake.FailAt = "save";
            Check.Throws<InvalidOperationException>(() => fake.Changer().Add(new[] { 144 }, missing => true), "add");
            fake.IsAt(75, 2);
            fake.FailAt = null;
            fake.Steps.Clear();
            fake.Changer().Show(144, 1);
            fake.Expect("rate 240 > try 144 > revert > rate 75");
            fake.IsAt(75, 2);
        }

        public static void ANewRateIsUndoneAlone()
        {
            var fake = new FakeNvidia();
            fake.Changer().Add(new[] { 60, 75 }, missing => true);
            fake.SetRate(75);
            Check.That(!fake.Changer().Add(new[] { 120 }, missing => false), "rate removed");
            fake.IsAt(75, 2);
        }

        public static void WithoutAFixed120TheOthersStay()
        {
            var fake = new FakeNvidia { Refusals = 99, RefusedRate = 120 };
            Check.That(fake.Changer().Add(Rates, missing => true), "rates kept");
            fake.IsAt(240, 2);
            var alone = new FakeNvidia { Refusals = 99, RefusedRate = 120 };
            Check.Throws<InvalidOperationException>(() => alone.Changer().Add(new[] { 120 }, missing => true), "nothing kept");
            alone.IsAt(240, 0);
        }

        public static void RemoveLeavesTheRateInUseFirst()
        {
            var fake = new FakeNvidia();
            fake.Stored.Add(Foreign());
            fake.Changer().Add(Rates, missing => true);
            fake.SetRate(60);
            fake.Steps.Clear();
            Check.That(fake.Changer().Remove(), "something removed");
            fake.Expect("rate 240 > delete 60 > delete 165 > delete 120");
            fake.IsAt(240, 1);
            Check.That(!fake.Changer().Remove(), "nothing left to remove");
        }

        public static void ShowingARateKeepsNothing()
        {
            var fake = new FakeNvidia();
            Check.That(Math.Abs(fake.Changer().Show(165, 6000).Hz - 165) < 0.05, "rate shown");
            fake.Expect("try 165 > revert");
            fake.IsAt(240, 0);
        }

        public static void NothingHappensInAnotherState()
        {
            var intel = new FakeNvidia { Gpu = @"PCI\VEN_8086&DEV_1\test" };
            var panel = new FakeNvidia { Edid = new byte[256] };
            var twice = new FakeNvidia();
            twice.Changer().Add(new[] { 60 }, missing => true);
            twice.Steps.Clear();
            foreach (var fake in new[] { intel, panel, twice })
            {
                Check.Throws<Exception>(() => fake.Changer().Add(new[] { 60 }, missing => true), "add");
                fake.Expect("");
            }
            Check.Throws<Exception>(() => intel.Changer().Remove(), "remove");
            Check.Throws<Exception>(() => intel.Changer().Show(60, 1), "show");

            var present = new FakeNvidia();
            Check.Throws<ArgumentException>(() => present.Changer().Add(new[] { 61 }, missing => true), "unknown rate");
            present.Expect("");
        }

        public static void OnlyTheseTimingsAreRecognized()
        {
            byte[] factory = EdidTests.Bytes(Recorded.NvidiaFactory);
            foreach (int[] row in Recorded.Working)
            {
                Check.Equal(row[0], NvidiaTiming.Rate(NvidiaTiming.Custom(factory, row[0])), "rate");
                byte[] slower = NvidiaTiming.Custom(factory, row[0]);
                BitConverter.GetBytes(28132u).CopyTo(slower, 72);           // the low clock of the NVIDIA Control Panel
                Check.Equal(0, NvidiaTiming.Rate(slower), "another clock");
            }
            Check.Throws<ArgumentException>(() => NvidiaTiming.Describe(Foreign()), "a timing of somebody else");
            Check.Equal(0, NvidiaTiming.Rate(Foreign()), "another size");
            Check.Equal(0, NvidiaTiming.Rate(new byte[144]), "an empty block");
            Check.Equal(0, NvidiaTiming.Rate(null), "nothing");
        }

        /// <summary>Read on the laptop after choosing each rate in Windows Settings. "Dynamic refresh rate" was off.</summary>
        public static void ARateIsChosenWithTheSameNumbersAsInSettings()
        {
            byte[] factory = EdidTests.Bytes(Recorded.NvidiaFactory);
            foreach (uint[] row in new[] { new uint[] { 120, 3552, 120001 }, new uint[] { 144, 2960, 144001 }, new uint[] { 165, 2583, 165018 } })
            {
                Signal signal = NvidiaTiming.Describe(NvidiaTiming.Custom(factory, (int)row[0]));
                byte[] paths = Enumerable.Repeat((byte)0xEE, 144).ToArray(), modes = Enumerable.Repeat((byte)0xEE, 192).ToArray();
                BitConverter.GetBytes(0x19u).CopyTo(paths, 72 + 68);        // in use, with virtual modes and with dynamic refresh rate
                byte[] expectedPaths = (byte[])paths.Clone(), expectedModes = (byte[])modes.Clone();
                Numbers(row[2], 1000).CopyTo(expectedPaths, 72 + 48);
                Numbers(0x9).CopyTo(expectedPaths, 72 + 68);
                Numbers(1125280000, 0, 1125280000, 2640, row[2], 1000, 2560, 1600, 2640, row[1]).CopyTo(expectedModes, 64 + 16);
                DisplayConfig.Write(signal, paths, 72, modes, 64);
                Check.Equal(BitConverter.ToString(expectedPaths), BitConverter.ToString(paths), $"path at {row[0]} Hz");
                Check.Equal(BitConverter.ToString(expectedModes), BitConverter.ToString(modes), $"mode at {row[0]} Hz");
            }
        }

        private static byte[] Numbers(params uint[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
    }
}
