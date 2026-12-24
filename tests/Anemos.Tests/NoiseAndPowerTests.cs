using System;
using System.Linq;
using System.Windows.Controls;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    public static class NoiseAndPowerTests
    {
        public static void TheNoiseFollowsTheMeasurements()
        {
            // Measured with a phone at the place of the user (docs/HARDWARE.md).
            foreach (var one in new[] { (2700, 35), (3850, 44), (5940, 56), (6490, 58) })
                Check.Between(Noise.Of(one.Item1, one.Item1).Value, one.Item2 - 1, one.Item2 + 1, $"dB at {one.Item1} RPM");
            Check.Equal(null, Noise.Of(-1, 2000), "a speed that was not read");
            Check.Equal(Noise.Quietest, Noise.Of(0, 0), "fans that stand still");
            Check.Equal(Noise.Quietest, Noise.Of(1500, 1500), "slow fans");
            Check.That(Noise.Of(5000, 3000) < Noise.Of(5000, 5000) && Noise.Of(5000, 3000) > Noise.Of(3000, 3000), "each fan adds its part");
            Check.Equal(Noise.Of(5000, 3000), Noise.Of(3000, 5000), "both fans are the same");
            int before = 0;
            for (int speed = 0; speed <= Noise.FullSpeed; speed += 50)
            {
                int now = Noise.Of(speed, speed).Value;
                Check.That(now >= before, $"faster is never quieter: {speed} RPM");
                before = now;
            }
            Check.Equal("under 26 dB", Noise.Text(Noise.Quietest), "very quiet");
            Check.Equal("about 44 dB", Noise.Text(44), "text");
            Check.Equal("almost silent, quiet, noticeable, loud, very loud", string.Join(", ", new[] { 25, 35, 44, 50, 58 }.Select(Noise.Describe)), "words");
        }

        public static void TheSlidersSayTheNoise()
        {
            Check.Equal(Noise.Of(Noise.FullSpeed, Noise.FullSpeed), Noise.WithExtra(100, true), "everything");
            Check.Equal(Noise.WithExtra(100, false), Noise.WithExtra(100, true), "full speed is the same for both");
            Check.That(Noise.WithExtra(0, false) < Noise.WithExtra(0, true), "a cool laptop is quieter");
            var editor = new ModeEditor();
            editor.Load(new ModeSettings { BaseBoost = 10, MaxBoost = 60, Fans = FanSetting.Target, TargetTemp = 72, ThermalLimit = 84, SustainedWatts = 25, ShortWatts = 35, WindowSeconds = 8 });
            Check.Equal($"10 %, about {Noise.WithExtra(10, false)} dB", editor.FanRows[1].Text, "minimum");
            Check.Equal($"60 %, about {Noise.WithExtra(60, true)} dB", editor.FanRows[2].Text, "maximum");
            editor.Load(new ModeSettings { BaseBoost = 0, MaxBoost = 60, Fans = FanSetting.Target, TargetTemp = 72, ThermalLimit = 84, SustainedWatts = 25, ShortWatts = 35, WindowSeconds = 8 });
            Check.Equal("0 %, under 26 dB", editor.FanRows[1].Text, "a noise that is lost in the room");
        }

        private static HistoryPoint Point(double? cpu, double? gpuTemperature, double? load, double? gpu, bool? plugged, double? battery) =>
            new HistoryPoint { CpuWatts = cpu, Gpu = gpuTemperature, GpuLoad = load, GpuWatts = gpu, Plugged = plugged, BatteryWatts = battery };

        public static void ThePowerIsMeasuredOnBatteryAndEstimatedOnTheCharger()
        {
            var use = PowerUse.Of(Point(7, null, null, null, false, -14.5));
            Check.That(use.Measured && use.Total == 14.5 && use.Gpu == 0 && use.Rest == 7.5, "on battery with the GPU asleep");
            use = PowerUse.Of(Point(20, null, null, null, true, 0));
            Check.That(!use.Measured && use.Total == 20 + PowerUse.RestWatts && use.Gpu == 0, "on the charger");
            use = PowerUse.Of(Point(20, null, null, null, true, 45));
            Check.Equal(20 + PowerUse.RestWatts, use.Total, "what charges the battery is not used by the laptop");
            use = PowerUse.Of(Point(12, 45, 0, null, true, 0));
            Check.That(use.Gpu == PowerUse.IdleGpuWatts && !use.GpuMeasured, "awake with nothing to do");
            use = PowerUse.Of(Point(30, 70, 98, 95, true, 0));
            Check.That(use.Total == 125 + PowerUse.RestWatts && use.GpuMeasured, "in a game");
            use = PowerUse.Of(Point(10, 60, 80, null, false, -50));
            Check.That(use.Measured && use.Gpu == 50 - 10 - PowerUse.RestWatts && !use.GpuMeasured, "on battery, the rest of a busy GPU is known");
            Check.That(PowerUse.Of(null) == null && PowerUse.Of(Point(null, null, null, null, true, 0)) == null, "no readings");
            Check.That(PowerUse.Of(Point(30, 70, 98, null, true, 0)) == null, "a busy GPU that did not say its power yet");
            Check.That(PowerUse.Of(Point(10, null, null, null, false, null)) == null, "a battery that does not know");
            use = PowerUse.Of(Point(20, null, null, null, false, -15));
            Check.That(use.Rest == 0 && use.Total == 15, "never less than nothing");
        }

        public static void TheGpuIsOnlyAskedWhileItWorks()
        {
            int asked = 0;
            double? answer = 80;
            var watts = new GpuWatts(() => { asked++; return answer; });
            var time = new DateTime(2026, 1, 1);
            Check.Equal(null, watts.Read(null, time), "nobody looks, or it sleeps");
            Check.Equal(null, watts.Read(0, time), "nothing to do");
            Check.Equal(0, asked, "it was not asked");
            Check.Equal(80.0, watts.Read(60, time), "it works");
            answer = 90;
            Check.Equal(80.0, watts.Read(60, time.AddSeconds(2)), "the last answer");
            Check.Equal(1, asked, "not at every reading");
            Check.Equal(90.0, watts.Read(60, time.Add(GpuWatts.Between)), "again later");
            Check.Equal(null, watts.Read(1, time.AddSeconds(8)), "the game ended");
            Check.Equal(90.0, watts.Read(60, time.AddSeconds(9)), "and began again");
            Check.Equal(2, asked, "a load that comes and goes does not make it ask more");
            answer = null;
            Check.Equal(null, watts.Read(60, time.AddSeconds(20)), "no answer");
            Check.Equal(null, watts.Read(60, time.AddSeconds(22)), "still none");
            Check.Equal(3, asked, "without an answer it also waits");
            Check.Equal(14.72, NvidiaSmi.ParseWatts("14.72\r\n"), "answer of the tool");
            Check.That(NvidiaSmi.ParseWatts("[N/A]") == null && NvidiaSmi.ParseWatts(null) == null && NvidiaSmi.ParseWatts("") == null && NvidiaSmi.ParseWatts("-3") == null && NvidiaSmi.ParseWatts("9999") == null, "answers that say nothing");
        }

        public static void TheDialKeepsItsScale()
        {
            Check.Equal(60, PowerDial.ScaleFor(24, 60), "light use");
            Check.Equal(120, PowerDial.ScaleFor(60, 60), "more");
            Check.Equal(120, PowerDial.ScaleFor(52, 120), "it does not jump back at once");
            Check.Equal(60, PowerDial.ScaleFor(40, 120), "but it goes back");
            Check.Equal(240, PowerDial.ScaleFor(400, 60), "never over the last one");
        }

        public static void TheWindowShowsThePowerAndTheNoise()
        {
            MonitorTests.WithWindow((window, manager) =>
            {
                string Text(string name) => ((TextBlock)window.FindName(name)).Text;
                var now = Point(20.4, null, null, null, true, 38.4);
                now.BatteryPercent = 72;
                window.ShowPower(now);
                Check.Equal("20 W, asleep, about 9 W", $"{Text("CpuWattsNow")}, {Text("GpuWattsNow")}, {Text("RestWattsNow")}", "parts");
                Check.That(Text("PowerSource") == "On the charger" && Text("PowerNote").StartsWith("Estimated"), "it says that it is an estimate");
                Check.Equal("Power use: about 29 W", System.Windows.Automation.AutomationProperties.GetName((PowerDial)window.FindName("PowerNow")), "total");
                Check.Equal("72 %, On the charger, charging with 38.4 W", $"{Text("BatteryPercentNow")}, {Text("BatteryStateNow")}", "battery");
                now = Point(7, null, null, null, false, -14.5);
                window.ShowPower(now);
                Check.Equal("Power use: 15 W", System.Windows.Automation.AutomationProperties.GetName((PowerDial)window.FindName("PowerNow")), "measured");
                Check.That(Text("PowerSource") == "On battery" && Text("PowerNote").Contains("measures"), "measured by the battery");
                Check.Equal("On battery, giving 14.5 W", Text("BatteryStateNow"), "battery that gives power");
                window.ShowPower(null);
                Check.That(Text("CpuWattsNow") == "-" && Text("BatteryPercentNow") == "-", "nothing is known");

                window.Update(new Snapshot { Mode = ModeId.Games, Settings = ModeSettings.Default(ModeId.Games), ShownCpu = 80, Fans = FanState.Holding, Reading = new Reading { Cpu = 80, CpuFan = 3850, GpuFan = 3850 } });
                Check.Equal("Noise about 44 dB noticeable", $"{Text("NoiseNow")} {Text("NoiseWord")}", "noise");
                window.Update(new Snapshot { Mode = ModeId.Games, Settings = ModeSettings.Default(ModeId.Games), Trouble = "Test", Reading = new Reading { CpuFan = 3850, GpuFan = 3850 } });
                Check.That(!((System.Windows.UIElement)window.FindName("NoiseRow")).IsVisible, "no noise from speeds that nobody reads");
            });
        }

        /// <summary>The icons and the picture of the fan come from another thread, before the window opens.</summary>
        public static void TheDrawingsAreMadeAhead()
        {
            const double size = 333;
            Check.That(!FanPicture.IsMade(ColorSet.Cyberpunk, size), "not made yet");
            DrawAhead.Start(ColorSet.Cyberpunk, size);
            for (int i = 0; i < 100 && !FanPicture.IsMade(ColorSet.Cyberpunk, size); i++) System.Threading.Thread.Sleep(50);
            Check.That(FanPicture.IsMade(ColorSet.Cyberpunk, size), "made in time");
            var picture = FanPicture.Of(ColorSet.Cyberpunk, size);
            Check.That(picture.IsFrozen && picture.Width == size && IconSet.Find(IconSet.Home).Body.IsFrozen, "this thread can use them");
            var image = new Image { Source = picture, Width = size, Height = size };
            image.Measure(new System.Windows.Size(size, size));
            Check.Equal(size, image.DesiredSize.Width, "in a window");
        }

        /// <summary>A theme is one change for the window, and the color of the mode is only set when it changes.</summary>
        public static void AThemeIsMadeOnce()
        {
            foreach (var theme in new[] { ColorSet.Synthwave, ColorSet.Cyberpunk, ColorSet.WindowsDark, ColorSet.WindowsLight })
            {
                Check.That(theme.Resources == theme.Resources, "the same dictionary");
                foreach (object value in theme.Resources.Values)
                    if (value is System.Windows.Freezable brush) Check.That(brush.IsFrozen, $"{theme.Name}: {brush} can change");
            }
            MonitorTests.WithWindow((window, manager) =>
            {
                Check.That(window.Resources.MergedDictionaries.Single() == Look.Colors.Resources, "the window uses it");
                var snapshot = new Snapshot { Mode = ModeId.Games, Settings = ModeSettings.Default(ModeId.Games), Reading = new Reading() };
                window.Update(snapshot);
                object accent = window.Resources["Accent"];
                window.Update(snapshot);
                Check.That(window.Resources["Accent"] == accent && ((System.Windows.Media.SolidColorBrush)accent).Color == Look.Colors.Games, "the color of the mode");
                var before = Look.Choice;
                try
                {
                    Look.Use(ThemeChoice.Cyberpunk);
                    Check.That(window.Resources.MergedDictionaries.Single() == ColorSet.Cyberpunk.Resources && ((System.Windows.Media.SolidColorBrush)window.Resources["Accent"]).Color == ColorSet.Cyberpunk.Games, "another theme");
                }
                finally { Look.Use(before); }
                var fan = FanPicture.Of(Look.Colors, 180);
                Check.That(fan.IsFrozen && fan == FanPicture.Of(Look.Colors, 180.2) && fan != FanPicture.Of(ColorSet.WindowsLight, 180), "one picture of the fan for each theme and size");
            });
        }
    }
}
