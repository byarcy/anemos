using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Anemos.Display;

namespace Anemos.Tests
{
    public static class EdidTests
    {
        private static readonly int[] All = { 60, 75, 100, 120, 144, 165 };

        internal static byte[] Factory() => Bytes(Recorded.Factory);

        internal static byte[] Bytes(string text)
        {
            string hex = text.Replace(" ", "");
            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }

        private static int Sum(IEnumerable<byte> bytes) => bytes.Sum(b => b) & 0xFF;

        public static void FactoryEdidIsUnderstood()
        {
            var panel = PanelEdid.Parse(Factory());
            Check.Equal(1125275, panel.Native.ClockKhz, "clock");
            Check.Equal(2640, panel.Native.TotalWidth, "total width");
            Check.Equal(1776, panel.Native.TotalHeight, "total height");
            Check.Equal(60, panel.MinHz, "lowest rate");
            Check.Equal(240, panel.MaxHz, "highest rate");
        }

        public static void TimingsMatchTheOnesThatWorked()
        {
            var native = PanelEdid.Parse(Factory()).Native;
            var before = new byte[Timing.Size];
            native.CopyTo(before, 0);
            foreach (int[] row in Recorded.Working)
            {
                Timing timing = native.AtRate(row[0]);
                var after = new byte[Timing.Size];
                timing.CopyTo(after, 0);
                Check.Equal(row[1], timing.TotalHeight, $"lines at {row[0]} Hz");
                Check.Equal(row[2], (after[16] | after[17] << 8) + 1, $"front porch at {row[0]} Hz");
                Check.Equal(0x05, after[3], "options");
                for (int i = 0; i < Timing.Size; i++)
                    Check.That(before[i] == after[i] || i == 3 || i >= 14 && i <= 17, $"byte {i} changed at {row[0]} Hz");
                Check.That(Math.Abs(timing.Hz - row[0]) < 0.05 && timing.Hz >= 60, $"{row[0]} Hz gives {timing.Hz}");
            }
        }

        public static void EveryCombinationGivesValidBlocks()
        {
            var panel = PanelEdid.Parse(Factory());
            for (int bits = 1; bits < 1 << All.Length; bits++)
            {
                int[] rates = All.Where((hz, i) => (bits >> i & 1) != 0).ToArray();
                byte[][] blocks = EdidOverride.Build(panel, rates);
                int extra = blocks.Length - 2;
                Check.Equal(rates.Length > 5 ? 2 : 1, extra, "extra blocks");
                Check.Equal(1 + extra, blocks[0][126], "block count");
                Check.Equal(extra, blocks[1][4], "section count");
                Check.That(blocks.All(block => block.Length == 128 && Sum(block) == 0), "block checksum");

                var found = new List<int>();
                for (int b = 1; b < blocks.Length; b++)
                {
                    byte[] block = blocks[b];
                    Check.Equal(0x70, block[0], "block type");
                    Check.Equal(0, Sum(block.Skip(1).Take(5 + block[2])), "section checksum");
                    Check.That(block[2] <= 121, "section length");
                    if (b == 1) continue;
                    Check.That(block[3] == 0 && block[4] == 0, "header of an extra section");
                    Check.Equal(block[2] - 3, block[7], "timing block length");
                    for (int at = 8; at < 8 + block[7]; at += Timing.Size)
                    {
                        var timing = new Timing(block, at);
                        Check.That(!timing.IsPreferred, "240 Hz must stay the preferred rate");
                        found.Add((int)Math.Round(timing.Hz));
                    }
                }
                Check.That(found.SequenceEqual(rates), "rates in the blocks: " + string.Join(", ", found));
            }
        }

        public static void FactoryBlocksKeepEverythingElse()
        {
            byte[] factory = Factory();
            byte[][] blocks = EdidOverride.Build(PanelEdid.Parse(factory), All);
            int[] mayChange = { 126, 127, 128 + 4, 128 + 126, 128 + 127 };
            for (int i = 0; i < 256; i++)
                Check.That(factory[i] == blocks[i / 128][i % 128] || mayChange.Contains(i), $"byte {i} of the factory EDID changed");
        }

        public static void OtherPanelsAndOtherStatesAreRefused()
        {
            void Refused(Func<byte[], byte[]> change, string what) => Check.Throws<NotSupportedException>(() => PanelEdid.Parse(change(Factory())), what);
            byte[] With(byte[] edid, int at, int value, bool fixChecksums)
            {
                edid[at] = (byte)value;
                if (!fixChecksums) return edid;
                int start = at / 128 * 128;
                if (start > 0) edid[254] = (byte)-edid.Skip(129).Take(125).Sum(b => b);
                edid[start + 127] = (byte)-edid.Skip(start).Take(127).Sum(b => b);
                return edid;
            }
            Check.Throws<NotSupportedException>(() => PanelEdid.Parse(null), "no EDID");
            Refused(e => e.Take(128).ToArray(), "half an EDID");
            Refused(e => e.Concat(new byte[256]).ToArray(), "an EDID with extra blocks");
            Refused(e => With(e, 10, 0xAC, true), "another product");
            Refused(e => With(e, 0x72, 0x42, true), "another panel name");
            Refused(e => With(e, 0x40, 1, false), "a damaged first block");
            Refused(e => With(e, 0xA0, 1, false), "a damaged second block");
            Refused(e => With(e, 0xC4, 0x10, true), "another clock");
            Refused(e => With(e, 0xEA, 48, true), "another range");
            Check.That(PanelEdid.Parse(With(Factory(), 0x92, 0x01, true)) != null, "the checksum helper of this test is wrong");
        }

        public static void OtherRatesAreRefused()
        {
            var panel = PanelEdid.Parse(Factory());
            foreach (int hz in new[] { int.MinValue, 0, 30, 48, 59, 61, 90, 239, 241, 300 })
                Check.Throws<ArgumentException>(() => EdidOverride.Build(panel, new[] { 60, hz }), $"{hz} Hz");
            Check.Throws<ArgumentException>(() => EdidOverride.Build(panel, new[] { 240 }), "nothing to add");
            Check.Equal(3, EdidOverride.Build(panel, new[] { 120, 60, 120, 240 }).Length, "blocks with repeated rates");
        }
    }

    public static class ChangerTests
    {
        internal sealed class FakeScreen : IScreen, IUndoTask
        {
            public readonly List<string> Steps = new List<string>();
            public byte[][] Stored;
            public byte[] Edid = EdidTests.Factory();
            public string FailAt;
            public bool Corrupt, OffersLess;
            public int BadReads, GoneRestarts;       // failed readings after each restart, and restarts after which the panel stays off
            private int bad, restarts;
            private byte[][] inUse;

            public FakeScreen(byte[][] stored = null) => Stored = inUse = stored;

            private void Step(string name)
            {
                Steps.Add(name);
                if (FailAt == name) throw new InvalidOperationException("simulated failure: " + name);
            }

            public Panel ActivePanel()
            {
                if (bad > 0 && bad-- % 2 == 0) throw new System.ComponentModel.Win32Exception(87);
                return restarts > 0 && restarts <= GoneRestarts ? null : new Panel { InstanceId = @"DISPLAY\SDC41AB\test", GpuId = @"PCI\VEN_8086&DEV_1\test", Edid = Edid };
            }

            public Signal ReadSignal() => new Signal();
            public int ChosenRate() => 240;
            public bool IsDynamic() => false;
            public IReadOnlyList<int> OfferedRates() => inUse == null || OffersLess ? new[] { 240 } : new[] { 60, 120, 165, 240 };
            public void SetRate(int hz) => Step("rate");
            public IReadOnlyList<int> HiddenRates() => new int[0];
            public void RefreshModes() => Step("refresh");
            public byte[][] ReadOverride(string id) => Stored;

            public void WriteOverride(string id, byte[][] blocks)
            {
                Stored = Corrupt ? blocks.Take(1).ToArray() : blocks;
                Step("write");
            }

            public void DeleteOverride(string id)
            {
                Step("delete");
                Stored = null;
            }

            public void RestartGpu(string id)
            {
                Step("restart");
                restarts++;
                bad = BadReads;
                inUse = Stored;
            }

            public bool Armed { get; set; }
            public void ArmNow(Panel panel, TimeSpan wait) => Arm("arm");
            private void Arm(string name) { Step(name); Armed = true; }
            public void Disarm() { Step("disarm"); Armed = false; }

            public RateChanger Changer() => new RateChanger(this, this, (panel, present) => Step("backup"), message => { }, ms => { });
            public void Expect(string steps) => Check.Equal(steps, string.Join(" > ", Steps), "steps");
            public void IsFactory()
            {
                Check.That(Stored == null && inUse == null, "not in the factory state");
                Check.That(!Armed, "the undo task is still there");
            }
        }

        private static readonly int[] Rates = { 60, 120, 165 };

        public static void ConfirmedRatesStay()
        {
            var screen = new FakeScreen();
            Check.That(screen.Changer().Add(Rates, missing => missing.Count == 0), "rates kept");
            screen.Expect("backup > arm > write > restart > disarm");
            Check.Equal(3, screen.Stored.Length, "blocks");
            Check.That(!screen.Armed, "the undo task is still there");
        }

        public static void WithoutAnAnswerEverythingIsUndone()
        {
            var screen = new FakeScreen();
            Check.That(!screen.Changer().Add(Rates, missing => { Check.That(screen.Armed, "question without the undo task"); return false; }), "rates removed");
            screen.Expect("backup > arm > write > restart > delete > restart > disarm");
            screen.IsFactory();
        }

        public static void NothingIsWrittenWithoutBackupAndUndoTask()
        {
            foreach (string step in new[] { "backup", "arm" })
            {
                var screen = new FakeScreen { FailAt = step };
                Check.Throws<InvalidOperationException>(() => screen.Changer().Add(Rates, missing => true), step + " failure");
                Check.That(!screen.Steps.Contains("write"), "written after a failed " + step);
                screen.IsFactory();
            }
        }

        public static void AFailedWriteIsUndoneWithoutARestart()
        {
            foreach (var screen in new[] { new FakeScreen { FailAt = "write" }, new FakeScreen { Corrupt = true } })
            {
                Check.Throws<InvalidOperationException>(() => screen.Changer().Add(Rates, missing => true), "a failed write");
                screen.Expect("backup > arm > write > delete > disarm");
                screen.IsFactory();
            }
        }

        public static void AFailedQuestionIsUndone()
        {
            var screen = new FakeScreen();
            Check.Throws<DivideByZeroException>(() => screen.Changer().Add(Rates, missing => throw new DivideByZeroException()), "a failed question");
            screen.IsFactory();
        }

        public static void AScreenThatDoesNotComeBackIsUndone()
        {
            var screen = new FakeScreen { GoneRestarts = 1 };
            Check.Throws<TimeoutException>(() => screen.Changer().Add(Rates, missing => true), "a lost screen");
            screen.IsFactory();

            screen = new FakeScreen { GoneRestarts = 2 };
            Check.Throws<TimeoutException>(() => screen.Changer().Add(Rates, missing => true), "a screen that the undo does not recover");
            Check.That(screen.Stored == null && screen.Armed, "the undo task must try again");
        }

        // Found on the laptop in the first real test: Windows answers with errors while the driver comes back.
        public static void PassingErrorsAfterARestartAreNotAFailure()
        {
            foreach (bool answer in new[] { true, false })
            {
                var screen = new FakeScreen { BadReads = 12 };
                bool asked = false;
                Check.Equal(answer, screen.Changer().Add(Rates, missing => { asked = true; return answer; }), "answer");
                Check.That(asked, "the question was never shown");
                if (!answer) screen.IsFactory();
            }
            var removed = new FakeScreen(new[] { new byte[128] }) { BadReads = 12 };
            Check.That(removed.Changer().Remove(true), "removed");
        }

        public static void TheUndoTaskStaysWhenTheUndoFails()
        {
            foreach (string step in new[] { "delete", "restart" })
            {
                var screen = new FakeScreen { FailAt = step };
                Check.Throws<InvalidOperationException>(() => screen.Changer().Add(Rates, missing => false), step + " failure");
                Check.That(screen.Armed, "the undo task was removed after a failed " + step);
            }
        }

        public static void ALateAnswerIsNotAYes()
        {
            var screen = new FakeScreen();
            Check.That(!screen.Changer().Add(Rates, missing => { screen.Stored = null; return true; }), "late answer");
        }

        public static void MissingRatesAreReported()
        {
            var screen = new FakeScreen { OffersLess = true };
            IReadOnlyList<int> told = null;
            screen.Changer().Add(Rates, missing => { told = missing; return false; });
            Check.That(told.SequenceEqual(Rates), "missing rates: " + string.Join(", ", told));
        }

        public static void RatesOfAnotherToolAreNotOverwritten()
        {
            var screen = new FakeScreen(new[] { new byte[128] });
            Check.Throws<InvalidOperationException>(() => screen.Changer().Add(Rates, missing => true), "a second override");
            screen.Expect("");
        }

        public static void RemoveReturnsToTheFactoryState()
        {
            var screen = new FakeScreen(new[] { new byte[128] });
            Check.That(screen.Changer().Remove(true), "removed");
            screen.Expect("backup > delete > restart");
            screen.IsFactory();
            Check.That(!screen.Changer().Remove(true), "nothing left to remove");

            screen = new FakeScreen(new[] { new byte[128] });
            Check.That(screen.Changer().Remove(false), "removed without a restart");
            screen.Expect("backup > delete");
        }
    }

    public static class NvidiaTests
    {
        public static void CustomTimingsHaveTheSameLinesAsOnIntel()
        {
            byte[] factory = EdidTests.Bytes(Recorded.NvidiaFactory);
            foreach (int[] row in Recorded.Working)
            {
                byte[] custom = NvidiaTiming.Custom(factory, row[0]);
                Check.Equal(144, custom.Length, "size");
                Check.Equal(0x10090u, BitConverter.ToUInt32(custom, 0), "version");
                Check.That(BitConverter.ToUInt32(custom, 4) == 2560 && BitConverter.ToUInt32(custom, 8) == 1600, "resolution");
                var t = custom.Skip(44).Take(96).ToArray();
                int Word(int at) => BitConverter.ToUInt16(t, at);
                Check.Equal(row[1], Word(20), $"lines at {row[0]} Hz");
                Check.Equal(Word(20), Word(12) + Word(16) + Word(18) + 10, "front porch, sync and back porch");
                Check.Equal(row[0], Word(36), "rate");
                double hz = BitConverter.ToUInt32(t, 28) * 10000.0 / (Word(8) * Word(20));
                Check.That(hz >= 60 && Math.Abs(hz - row[0]) < 0.05, $"{row[0]} Hz gives {hz}");
                Check.That(Math.Abs(BitConverter.ToUInt32(t, 40) / 1000.0 - hz) < 0.001, "rate in thousandths");
                var free = new[] { 16, 17, 20, 21 }.Concat(Enumerable.Range(32, 12)).Concat(Enumerable.Range(52, 44));
                for (int i = 0; i < t.Length; i++) Check.That(t[i] == factory[i] || free.Contains(i), $"byte {i} changed");
            }
        }

        public static void OtherRatesAndOtherTimingsAreRefused()
        {
            byte[] factory = EdidTests.Bytes(Recorded.NvidiaFactory);
            foreach (int hz in new[] { 0, 48, 59, 90, 240, 241 }) Check.Throws<ArgumentException>(() => NvidiaTiming.Custom(factory, hz), $"{hz} Hz");
            foreach (int at in new[] { 1, 9, 13, 21, 24, 29 })
            {
                byte[] other = (byte[])factory.Clone();
                other[at]++;
                Check.Throws<NotSupportedException>(() => NvidiaTiming.Custom(other, 60), $"another timing (byte {at})");
            }
            Check.Throws<ArgumentException>(() => NvidiaTiming.Custom(new byte[10], 60), "a short timing");
        }
    }

    public static class ScreenFileTests
    {
        public static void VariableRefreshIsToldApart()
        {
            var signal = new Signal { Width = 2560, Height = 1600, TotalWidth = 2640, TotalHeight = 1776, ClockHz = 1125275000, Hz = 120 };
            Check.That(signal.ToString().EndsWith("with variable refresh over a timing of 240 Hz"), signal.ToString());
            signal.TotalHeight = 3552;
            Check.That(signal.ToString().EndsWith("2640x3552)"), signal.ToString());
        }

        private const string Panel = @"DISPLAY\SDC41AB\4&1a2b3c4&1&UID1234567", Gpu = @"PCI\VEN_8086&DEV_7D67&SUBSYS_18711025&REV_06\3&11583659&0&10";

        public static void UndoTaskOnlyUsesWindowsPrograms()
        {
            var xml = XDocument.Parse(UndoTask.Xml("Anemos Undo", Panel, Gpu, "<BootTrigger />").Substring("<?xml version=\"1.0\" encoding=\"UTF-16\"?>".Length));
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            string[] commands = xml.Descendants(ns + "Command").Select(e => e.Value.ToLowerInvariant()).ToArray();
            string[] arguments = xml.Descendants(ns + "Arguments").Select(e => e.Value).ToArray();
            string system = Environment.SystemDirectory.ToLowerInvariant();
            Check.Equal($@"{system}\reg.exe|{system}\pnputil.exe|{system}\schtasks.exe", string.Join("|", commands), "programs");
            Check.Equal($@"delete ""HKLM\SYSTEM\CurrentControlSet\Enum\{Panel}\Device Parameters\EDID_OVERRIDE"" /f", arguments[0], "delete");
            Check.Equal($@"/restart-device ""{Gpu}""", arguments[1], "restart");
        }

        /// <summary>The year is 2569 in the calendar of Thailand, and Finnish writes the time with points.</summary>
        public static void TheDateOfTheUndoTaskIsTheSameInAllLanguages()
        {
            var before = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string language in new[] { "en-US", "th-TH", "ar-SA", "fi-FI" })
                {
                    Thread.CurrentThread.CurrentCulture = new CultureInfo(language);
                    Check.Equal("<TimeTrigger><StartBoundary>2026-01-31T09:05:07</StartBoundary></TimeTrigger><BootTrigger />", UndoTask.Triggers(new DateTime(2026, 1, 31, 9, 5, 7)), language);
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = before; }
        }

        public static void BackupFilesRestoreTheKey()
        {
            string key = $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\{Panel}\Device Parameters\EDID_OVERRIDE";
            string none = Backup.RegFile(Panel, null), some = Backup.RegFile(Panel, new[] { new byte[] { 0, 255 }, new byte[] { 16 } });
            Check.Equal($"Windows Registry Editor Version 5.00\r\n\r\n[-{key}]\r\n", none, "without rates");
            Check.Equal($"{none}\r\n[{key}]\r\n\"0\"=hex:00,ff\r\n\"1\"=hex:10\r\n", some, "with rates");
        }

        public static void RatesBelowThePanelsRangeAreNeverSet()
        {
            foreach (int hz in new[] { 0, 48, 59, 61, 241 })
            {
                Check.That(!RefreshRates.Allowed(hz), $"{hz} Hz is allowed");
                Check.Throws<ArgumentOutOfRangeException>(() => new WindowsScreen(true, message => { }).SetRate(hz), $"{hz} Hz");
            }
            foreach (int hz in new[] { 60, 75, 100, 120, 144, 165, 240 }) Check.That(RefreshRates.Allowed(hz), $"{hz} Hz is not allowed");
        }

        public static void OnlyThePanelCanBeTouched()
        {
            var screen = new WindowsScreen(true, message => { });
            foreach (string id in new[] { null, "", @"DISPLAY\SDC41AC\1", @"PCI\VEN_8086\1", @"DISPLAY\SDC41AB\1\Device Parameters" })
                Check.Throws<ArgumentException>(() => screen.ReadOverride(id), $"'{id}'");
            Check.Throws<InvalidOperationException>(() => screen.DeleteOverride(Panel), "a delete in a read-only session");
            Check.Throws<InvalidOperationException>(() => screen.WriteOverride(Panel, new byte[0][]), "a write in a read-only session");
            Check.Throws<InvalidOperationException>(() => screen.RestartGpu(Gpu), "a restart in a read-only session");
        }

        public static void InterfacePathsBecomeInstanceIds() =>
            Check.Equal(Panel, DisplayConfig.InstanceId(@"\\?\DISPLAY#SDC41AB#4&1a2b3c4&1&UID1234567#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"), "instance id");
    }
}
