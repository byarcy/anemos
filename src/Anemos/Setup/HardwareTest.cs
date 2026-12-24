using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Setup
{
    /// <summary>
    /// Guided check of the real writes: "--hardware-test fans", "power", "battery", "lights" or "all" (fans and power). It ends with the fans in Auto
    /// and the Daily limits. The result goes to hardware-test.txt. It does not start while Anemos is open. If it fails or is killed, the guard sets the safe values.
    /// </summary>
    internal static class HardwareTest
    {
        private const int MaxTemp = 90;

        public static int Run(string part)
        {
            var report = new StringBuilder();
            void Line(string text)
            {
                report.AppendLine($"{DateTime.Now:HH:mm:ss}  {text}");
                Log.Write("Hardware test: " + text);
            }

            bool passed = false;
            try
            {
                string blocked = Program.BlockedReason();
                if (blocked != null) throw new InvalidOperationException(blocked);
                Func<bool> test = part == "fans" ? () => Fans(Line)
                    : part == "power" ? () => Power(Line)
                    : part == "battery" ? () => Battery(Line)
                    : part == "lights" ? () => Lights(Line)
                    : part == "all" ? () => Fans(Line) & Power(Line)      // both always run
                    : (Func<bool>)null;
                if (test == null) Line("Expected 'fans', 'power', 'battery', 'lights' or 'all'.");
                else
                    using (var only = RunLock.Take())
                    {
                        if (only == null || Installer.InstalledCopyRuns) throw new InvalidOperationException("Anemos is open. Quit it and try again.");
                        passed = Marked(new RunMark(RunMark.DefaultPath), Installer.Watch, test);
                    }
            }
            catch (Exception error) { Line("STOPPED: " + error.Message); }
            Line(passed ? "PASSED" : "FAILED");
            File.WriteAllText(Path.Combine(Log.Folder, "hardware-test.txt"), report.ToString(), new UTF8Encoding(false));
            return passed ? 0 : 1;
        }

        /// <summary>
        /// Leaves a mark until the test passes, so that the guard sets the safe values when it does not. It is the one of a copy that the user is closing: the
        /// guard says nothing then, and the next start has nothing to ask. If an earlier run failed, that question stays.
        /// </summary>
        internal static bool Marked(RunMark mark, Action<bool> watch, Func<bool> test)
        {
            var before = mark.Read();
            mark.Write(before?.Unexpected == true ? RunMark.State.Running : RunMark.State.Closing);
            watch(true);
            if (!test()) return false;
            if (before != null) { mark.Write(before); return true; }       // the guard still has work of an earlier run
            mark.Delete();
            watch(false);
            return true;
        }

        /// <summary>Auto, 30 % and 60 % boost, then Auto again. About one minute.</summary>
        private static bool Fans(Action<string> line)
        {
            using (var laptop = new AcerWmi(false))
            {
                var loop = new FanLoop(laptop, line, Thread.Sleep);
                int[] Measure(string label, int seconds)
                {
                    for (int i = 0; i < seconds; i += 2)
                    {
                        Thread.Sleep(2000);
                        int cpu = laptop.ReadSensor(Sensor.CpuTemp);
                        if (cpu >= MaxTemp) throw new InvalidOperationException($"CPU at {cpu} °C, too hot for this test.");
                    }
                    var speeds = new[] { laptop.ReadSensor(Sensor.CpuFan), laptop.ReadSensor(Sensor.GpuFan) };
                    line($"{label}: {speeds[0]} / {speeds[1]} RPM, CPU {laptop.ReadSensor(Sensor.CpuTemp)} °C, mode {laptop.ReadFanMode()}, " +
                         $"GetGamingFanSpeed 0x{laptop.ReadRaw("GetGamingFanSpeed", 1):X} / 0x{laptop.ReadRaw("GetGamingFanSpeed", 4):X}");
                    return speeds;
                }

                bool obeyed = false, restored = false;
                try
                {
                    if (!loop.RestoreAuto()) return false;
                    int[] auto = Measure("Auto", 12);
                    laptop.SetBoost(30, true);
                    int[] low = Measure("Boost 30 %", 14);
                    laptop.SetBoost(60, false);
                    int[] high = Measure("Boost 60 %", 14);
                    obeyed = Enumerable.Range(0, 2).All(fan => low[fan] - auto[fan] >= 300 && high[fan] - low[fan] >= 300);
                    line(obeyed ? "Both fans obey." : "The fans did not follow the boost as expected.");
                }
                finally { restored = loop.RestoreAuto(); }
                Measure("Auto again", 12);
                return obeyed && restored;
            }
        }

        /// <summary>
        /// Shows each effect for a few seconds, with its name on the screen. The chip cannot be read back, so the person at the laptop has to
        /// say what each step looked like. It ends with the lights that Acer's own program has saved.
        /// </summary>
        private static bool Lights(Action<string> line)
        {
            const int brightness = 60, speed = 5, red = 0xFF0000, green = 0x00FF00, blue = 0x0000FF, orange = 0xFF5000;
            byte[] Keys(LightEffect effect, int color, bool left = false) => LightReport.KeyboardReport(effect, brightness, speed, left, color);
            byte[] Zone(int number, int color) => LightReport.KeyboardReport(LightEffect.Static, brightness, 0, false, color, (byte)(1 << number));
            byte[] One(byte target, int color) => LightReport.OneLight(target, LightEffect.Static, brightness, 0, color);
            var steps = new (string Text, byte[][] Reports)[]
            {
                ("Four zones: red, green, blue, white", new[] { Zone(0, red), Zone(1, green), Zone(2, blue), Zone(3, 0xFFFFFF) }),
                ("Breathing, sent in red", new[] { Keys(LightEffect.Breathing, red) }),
                ("Meteor, sent in green", new[] { Keys(LightEffect.Meteor, green) }),
                ("Twinkle, sent in blue", new[] { Keys(LightEffect.Twinkle, blue) }),
                ("Zoom, sent in orange", new[] { Keys(LightEffect.Zoom, orange) }),
                ("Wave to the right", new[] { Keys(LightEffect.Wave, 0) }),
                ("Wave to the left", new[] { Keys(LightEffect.Wave, 0, true) }),
                ("Neon", new[] { Keys(LightEffect.Neon, 0) }),
                ("Lid logo red, mode key green", new[] { One(LightReport.Logo, red), One(LightReport.ModeKey, green) })
            };

            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var chip = new LightChip(false);
            line("Lights of the chip: " + BitConverter.ToString(LightChip.ReadTargets()));
            var notice = new NoticeWindow();
            try
            {
                for (int i = 0; i < steps.Length; i++)
                {
                    notice.Display($"Step {i + 1} of {steps.Length}. {steps[i].Text}", Palette.NoMode);
                    chip.Send(steps[i].Reports);
                    line($"Step {i + 1}: {steps[i].Text}");
                    Wait(6);
                }
            }
            finally
            {
                chip.Send(FactoryLights.Read());
                line("The saved lights were sent again.");
            }
            notice.Display("The test ended. The lights are back to the saved ones.", Palette.NoMode);
            Wait(5);
            notice.Close();
            return true;
        }

        private static void Wait(int seconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (sender, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        /// <summary>Changes the battery charge limit to the other value and back. Each write is read back. A few seconds.</summary>
        private static bool Battery(Action<string> line)
        {
            using (var laptop = new AcerWmi(false))
            {
                string Describe(bool? on) => on == null ? "not supported" : on.Value ? "80 %" : "100 %";
                bool? before = laptop.ReadBatteryLimit();
                line($"Before: {Describe(before)}");
                if (before == null) return false;
                try
                {
                    laptop.SetBatteryLimit(!before.Value);
                    line($"Changed: {Describe(laptop.ReadBatteryLimit())}");
                    Thread.Sleep(3000);
                }
                finally { laptop.SetBatteryLimit(before.Value); }
                bool? after = laptop.ReadBatteryLimit();
                line($"Restored: {Describe(after)}");
                return after == before;
            }
        }

        /// <summary>Applies and verifies the default limits of the three modes, ending in Daily.</summary>
        private static bool Power(Action<string> line)
        {
            var xtu = new XtuClient(false);
            var before = xtu.Read();
            line(before.Ok ? $"Before: {before.Active.Describe()}" : $"Before: {before.Error}");
            if (!before.Ok) return false;

            bool passed = true;
            foreach (ModeId mode in new[] { ModeId.Games, ModeId.Maximum, ModeId.Daily })
            {
                var values = ModeSettings.Default(mode);
                var wanted = PowerLimits.From(values, values.ThermalLimit);
                var result = xtu.Apply(wanted);
                bool right = result.Ok && !wanted.DifferentFrom(result.Active).Any();
                line(result.Ok ? $"{mode}: {result.Active.Describe()} ({result.Changes} changed){(right ? "" : " WRONG VALUES")}" : $"{mode}: {result.Error}");
                passed &= right;
            }
            return passed;
        }
    }
}
