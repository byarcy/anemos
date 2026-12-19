using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;

namespace Anemos.Tests
{
    /// <summary>The activity log, in a temporary folder and with its own clock.</summary>
    public static class ActivityTests
    {
        private sealed class Bench : IDisposable
        {
            public readonly string Folder = Path.Combine(Path.GetTempPath(), "anemos-activity-" + Guid.NewGuid().ToString("N"));
            public readonly List<string> Messages = new List<string>();
            public readonly ActivityLog Log;
            public DateTime Now = new DateTime(2026, 12, 17, 10, 0, 0);
            public bool Enabled = true;
            public readonly List<int?> Measured = new List<int?>();
            public FrameRate Rate;
            public Surroundings Around = new Surroundings { Program = "chrome.exe", IdleSeconds = 4, Load = 12.4, CpuWatts = 17.25, OnBattery = false, BatteryPercent = 80, ScreenHz = 240, Ssd = 48, GpuLoad = 96.6, MemoryGb = 13.46 };

            public Bench()
            {
                Directory.CreateDirectory(Folder);
                Log = new ActivityLog(Folder, () => Enabled, () => Around, process => { Measured.Add(process); return process == null ? null : Rate; }, Messages.Add);
            }

            /// <summary>Ten seconds with these temperatures of the CPU.</summary>
            public void Step(params int[] cpu)
            {
                foreach (int value in cpu) Log.Add(Moment(value));
                Log.Tick(Now);
                Now = Now.AddSeconds(ActivityLog.Seconds);
            }

            public string[] Read(string name) => File.ReadAllLines(Path.Combine(Folder, name));
            public void Dispose() { Log.Dispose(); Directory.Delete(Folder, true); }
        }

        private static Snapshot Moment(int cpu, int gpu = 0) => new Snapshot
        {
            Mode = ModeId.Daily, Laptop = LaptopMode.Quiet, Boost = 15, Fans = FanState.Holding, Reading = new Reading { Cpu = cpu, Gpu = gpu, CpuFan = 2500, GpuFan = 2400, Chassis = 47 },
            Active = PowerLimits.From(ModeSettings.Default(ModeId.Daily), 84)
        };

        public static void WritesTheAveragesOfTenSeconds()
        {
            using (var bench = new Bench())
            {
                bench.Step(90);             // the first moment has no ten seconds before it
                bench.Log.Add(Moment(50, 44));
                bench.Log.Add(Moment(70, 0));
                bench.Step(60);
                var same = Moment(40);
                bench.Log.Add(same);
                bench.Log.Add(same);
                bench.Around = new Surroundings { Program = null, IdleSeconds = 300, OnBattery = true, BatteryPercent = 61, BatteryWatts = 14.04 };
                bench.Step(80);
                bench.Log.Dispose();
                var lines = bench.Read("activity-2026-12-17.csv");
                Check.Equal(3, lines.Length, "lines");
                Check.Equal(ActivityLog.Header, lines[0], "columns");
                Check.Equal("2026-12-17 10:00:10,chrome.exe,4,Daily,Quiet,60,70,44,2500,2400,15,Holding,12,17.3,25,no,charger,80,,240,,,47,48,97,13.5", lines[1], "with the charger");
                Check.Equal("2026-12-17 10:00:20,,300,Daily,Quiet,60,80,,2500,2400,15,Holding,,,25,no,battery,61,14.0,,,,47,,,", lines[2], "on battery, with unknown values");
                Check.Equal((byte)0xEF, File.ReadAllBytes(Path.Combine(bench.Folder, "activity-2026-12-17.csv"))[0], "Excel finds the degree sign");
                Check.That(lines.All(line => line.Split(',').Length == ActivityLog.Header.Split(',').Length), "every line has every column");
            }
        }

        public static void AGameAddsItsFrameRateWhileTheGpuWorks()
        {
            using (var bench = new Bench { Rate = new FrameRate { Average = 75.43, Low = 61.96 } })
            {
                void Step(int gpu) { bench.Log.Add(Moment(80, gpu)); bench.Step(); }
                bench.Around.Game = 18872;
                Step(0);                    // a film in full screen, with the GPU asleep
                Step(75);
                bench.Rate = null;          // too few frames, or it was not possible
                Step(75);
                bench.Around.Game = null;
                Step(75);
                bench.Enabled = false;
                bench.Around.Game = 18872;
                Step(75);
                bench.Log.Dispose();
                Check.Equal("-,18872,18872,-,-", string.Join(",", bench.Measured.Select(process => process?.ToString() ?? "-")), "what is measured");
                Check.Equal("75.4,62.0|,|,", string.Join("|", bench.Read("activity-2026-12-17.csv").Skip(1).Select(line => string.Join(",", line.Split(',').Skip(20).Take(2)))), "frame rates");
            }
        }

        public static void SkipsSleepAndWhatIsTurnedOff()
        {
            using (var bench = new Bench())
            {
                bench.Step(50);
                bench.Step(51);
                bench.Now = bench.Now.AddHours(3);
                bench.Step(52);             // the first one after sleep
                bench.Step(53);
                bench.Enabled = false;
                bench.Step(54);
                bench.Around = null;        // not even looked at
                bench.Step(55);
                bench.Around = new Surroundings();
                bench.Enabled = true;
                bench.Step(56);
                bench.Step(57);
                bench.Step();               // nothing was read
                bench.Log.Dispose();
                Check.Equal("51,53,57", string.Join(",", bench.Read("activity-2026-12-17.csv").Skip(1).Select(line => line.Split(',')[5])), "temperatures");
                Check.Equal(0, bench.Messages.Count, "messages");
            }
        }

        public static void OneFilePerDayAndNoneOlderThanThirtyDays()
        {
            using (var bench = new Bench())
            {
                foreach (string name in new[] { "activity-2026-11-16.csv", "activity-2026-11-16-2.csv", "activity-2026-11-17.csv", "activity-notes.csv", "other-2020-01-01.csv" })
                    File.WriteAllText(Path.Combine(bench.Folder, name), "x");
                File.WriteAllText(Path.Combine(bench.Folder, "activity-2026-12-18.csv"), "Other,Columns\r\n1,2\r\n");
                bench.Now = new DateTime(2026, 12, 17, 23, 59, 35);
                for (int i = 0; i < 6; i++) bench.Step(50 + i);
                bench.Log.Dispose();
                var names = Directory.GetFiles(bench.Folder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal);
                // 17 November is 30 days before 17 December and 31 before the 18th, so it went at midnight.
                Check.Equal("activity-2026-12-17.csv activity-2026-12-18-2.csv activity-2026-12-18.csv activity-notes.csv other-2020-01-01.csv", string.Join(" ", names), "files");
                Check.Equal(3, bench.Read("activity-2026-12-17.csv").Length, "lines of the first day");
                Check.Equal(4, bench.Read("activity-2026-12-18-2.csv").Length, "lines of the second day");
                Check.Equal(2, bench.Read("activity-2026-12-18.csv").Length, "the file of another version stays as it is");
            }
        }

        public static void KeepsTheLinesWhileTheFileIsOpenInExcel()
        {
            using (var bench = new Bench())
            {
                for (int i = 0; i < 7; i++) bench.Step(50);
                string path = Path.Combine(bench.Folder, "activity-2026-12-17.csv");
                Check.Equal(7, File.ReadAllLines(path).Length, "written once a minute");
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    for (int i = 0; i < 20; i++) bench.Step(60);
                Check.Equal(1, bench.Messages.Count, "the problem is logged once");
                for (int i = 0; i < 6; i++) bench.Step(70);
                bench.Log.Dispose();
                Check.Equal(1 + 6 + 20 + 6, File.ReadAllLines(path).Length, "nothing was lost");
            }
        }

        public static void NamesCannotBreakTheFile()
        {
            using (var bench = new Bench())
            {
                bench.Step(50);
                foreach (string name in new[] { "a,b\"c.exe", "=1+1.exe", "-x.exe", "Año 2 (x64).exe" })
                {
                    bench.Around.Program = name;
                    bench.Step(50);
                }
                bench.Log.Dispose();
                Check.Equal("a_b_c.exe|_1_1.exe|x.exe|Año 2 (x64).exe", string.Join("|", bench.Read("activity-2026-12-17.csv").Skip(1).Select(line => line.Split(',')[1])), "names");
            }
        }

        public static void AFailureDoesNotEndTheProgram()
        {
            var messages = new List<string>();
            using (var log = new ActivityLog(Path.GetTempPath(), () => true, () => throw new InvalidOperationException("broken"), process => null, messages.Add))
            {
                log.Tick(new DateTime(2026, 1, 1));
                log.Tick(new DateTime(2026, 1, 1, 0, 0, 10));
            }
            Check.Equal("Activity log: broken", string.Join("|", messages), "messages");
        }

        public static void TheOptionIsSaved()
        {
            Check.That(new Settings().ActivityLog && Settings.FromJson("{}").ActivityLog, "on at first, also after an update");
            Check.That(!Settings.FromJson(new Settings { ActivityLog = false }.ToJson()).ActivityLog, "off in the file");
        }

        /// <summary>The only test that asks Windows. It reads and changes nothing.</summary>
        public static void ReadsThisComputer()
        {
            var messages = new List<string>();
            using (var reader = new SurroundingsReader(() => 60, messages.Add))
            {
                reader.Read();
                System.Threading.Thread.Sleep(3000);
                Surroundings now = reader.Read();
                Check.Equal("", string.Join("|", messages), "messages");
                Check.Between(now.IdleSeconds, 0, 10 * 86400, "idle seconds");
                Check.That(now.Program == null || now.Program.IndexOfAny(new[] { '\\', ':' }) < 0, "only the name of the program");
                Check.That(now.OnBattery != null, "power source");
                if (now.BatteryPercent != null) Check.Between(now.BatteryPercent.Value, 1, 110, "battery");
                if (now.Load != null) Check.Between(now.Load.Value, 0, 400, "load");
                if (now.CpuWatts != null) Check.Between(now.CpuWatts.Value, 0.1, 300, "processor power");
            }
        }
    }
}
