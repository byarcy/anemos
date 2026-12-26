using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>Runs every public static method of the test classes. None of them touches the hardware.</summary>
    internal static class Runner
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Look.Use(ColorSet.WindowsDark);         // the same colors on every PC
            if (args.Length == 2 && args[0] == ModeChangeTests.ChildSwitch) return ModeChangeTests.Child(args[1]);
            if (args.Length >= 2 && args[0] == "--screenshots") return Screenshot.Run(args[1], args.ElementAtOrDefault(2));
            if (args.Length >= 1 && args[0] == "--measure") return Measure.Run(args.ElementAtOrDefault(1) == "open");
            // "--only Name" runs one test. "--part 2 4" runs the second of four parts. build.ps1 runs them at the same time.
            int part = args.Length == 3 && args[0] == "--part" ? int.Parse(args[1]) - 1 : 0, parts = args.Length == 3 && args[0] == "--part" ? int.Parse(args[2]) : 1;
            int failed = 0, total = 0;
            foreach (var test in new[] { typeof(ConfigTests), typeof(ControllerTests), typeof(LoopTests), typeof(SteadyTests), typeof(ManagerTests), typeof(ActivityTests), typeof(FrameTests), typeof(LightTests), typeof(WindowTests), typeof(InstallerTests), typeof(LookTests),
                typeof(EdidTests), typeof(ChangerTests), typeof(ScreenFileTests), typeof(NvidiaTests), typeof(NvidiaChangerTests), typeof(ScreenStateTests), typeof(ScreenManagerTests), typeof(GpuClockTests), typeof(MonitorTests), typeof(LimitTests), typeof(ModeChangeTests), typeof(StartTests), typeof(ProfileTests), typeof(WelcomeTests), typeof(SafeFolderTests), typeof(KeepControlTests), typeof(RunLockTests), typeof(KeyTests), typeof(NoiseAndPowerTests), typeof(XtuRestartTests) }
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)).Where((method, i) => args.Length == 2 && args[0] == "--only" ? method.Name == args[1] : i % parts == part))
            {
                total++;
                try
                {
                    test.Invoke(null, null);
                    Console.WriteLine($"  ok    {test.DeclaringType.Name}.{test.Name}");
                }
                catch (TargetInvocationException error)
                {
                    failed++;
                    Console.WriteLine($"  FAIL  {test.DeclaringType.Name}.{test.Name}: {error.InnerException.Message}");
                }
            }
            Console.WriteLine($"{total - failed} of {total} tests passed.");
            return failed == 0 ? 0 : 1;
        }
    }

    internal static class Check
    {
        public static void That(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        public static void Equal<T>(T expected, T actual, string what) =>
            That(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");

        public static void Between(double value, double min, double max, string what) =>
            That(value >= min && value <= max, $"{what}: {value:0.0} is not between {min} and {max}");

        public static void Throws(Action action, string what)
        {
            try { action(); }
            catch (Exception) { return; }
            throw new Exception(what + " was accepted");
        }

        public static void Throws<T>(Action action, string what) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception(what + " was accepted");
        }
    }

    public static class ConfigTests
    {
        public static void DefaultsAreInsideTheRanges()
        {
            foreach (ModeId mode in Settings.AllModes)
                Check.That(ModeSettings.Default(mode).SameAs(Ranges.Clamp(ModeSettings.Default(mode))), $"{mode} changes when clamped");
        }

        public static void AnyValueEndsInsideTheRanges()
        {
            var random = new Random(1);
            int[] extremes = { int.MinValue, -1, 0, 1, 42, 65, 78, 97, 105, 1000, int.MaxValue };
            int Any() => random.Next(2) == 0 ? extremes[random.Next(extremes.Length)] : random.Next(-50, 250);
            for (int i = 0; i < 20000; i++)
            {
                var m = Ranges.Clamp(new ModeSettings { SustainedWatts = Any(), ShortWatts = Any(), WindowSeconds = Any(), TargetTemp = Any(), ThermalLimit = Any(), BaseBoost = Any(), MaxBoost = Any(), Fans = (FanSetting)random.Next(-1, 4), Laptop = (LaptopMode)random.Next(-2, 9) });
                Check.That(m.SustainedWatts >= 15 && m.SustainedWatts <= 65, "sustained power");
                Check.That(m.ShortWatts >= 25 && m.ShortWatts >= m.SustainedWatts && m.ShortWatts <= 140, "short power");
                Check.That(Ranges.Windows.Contains(m.WindowSeconds), "time window");
                Check.That(m.TargetTemp >= 65 && m.TargetTemp <= 85, "target");
                Check.That(m.ThermalLimit >= 78 && m.ThermalLimit <= 97, "thermal limit");
                Check.That(m.ThermalLimit - m.TargetTemp >= 8, "margin");
                Check.That(m.MaxBoost >= 20 && m.MaxBoost <= 100 && m.MaxBoost % 5 == 0, "boost");
                Check.That(m.BaseBoost >= 0 && m.BaseBoost <= m.MaxBoost && m.BaseBoost % 5 == 0, "base boost");
                Check.That(Enum.IsDefined(typeof(LaptopMode), m.Laptop), "laptop mode");
                PowerLimits.From(m, m.ThermalLimit).Validate();
            }
        }

        public static void JsonKeepsTheValues()
        {
            var settings = new Settings();
            settings.Set(ModeId.Games, new ModeSettings { SustainedWatts = 50, ShortWatts = 70, WindowSeconds = 28, TargetTemp = 80, ThermalLimit = 92, BaseBoost = 25, MaxBoost = 60, Fans = FanSetting.Auto, Laptop = LaptopMode.Performance });
            settings.ConfirmLimit(ModeId.Games);
            var copy = Settings.FromJson(settings.ToJson());
            foreach (ModeId mode in Settings.AllModes) Check.That(settings.Get(mode).SameAs(copy.Get(mode)), $"{mode} changed");
            Check.That(copy.TrayMeters, "the meters are on by default");
            settings.TrayMeters = false;
            Check.That(!Settings.FromJson(settings.ToJson()).TrayMeters, "hidden meters stay hidden");
            Check.That(Settings.FromJson("{}").TrayMeters, "an older file shows the meters");
            Check.That(Settings.FromJson("{}").BatteryLimit == null, "an older file leaves the battery as it is");
            Check.That(Settings.FromJson("{}").Overlay == OverlayView.Off && Settings.FromJson(new Settings { Overlay = OverlayView.Full }.ToJson()).Overlay == OverlayView.Full, "the overlay is off until it is chosen, and stays on");
            var eco = new Settings();
            var daily = eco.Get(ModeId.Daily);
            daily.Laptop = LaptopMode.Eco;
            eco.Set(ModeId.Daily, daily);
            Check.That(Settings.FromJson(eco.ToJson()).Get(ModeId.Daily).Laptop == LaptopMode.Eco, "a test configuration can choose Eco");
            Check.That(Settings.FromJson("{}").OverlayCorner == OverlayCorner.TopRight, "the overlay starts top right");
            Check.That(Settings.FromJson(new Settings { OverlayCorner = OverlayCorner.BottomLeft }.ToJson()).OverlayCorner == OverlayCorner.BottomLeft, "its corner is kept");
            foreach (string wrong in new[] { "\"bottomleft\"", "\"5\"", "\"TopLeft, BottomRight\"", "\"\"" })
                Check.That(Settings.FromJson("{\"overlayCorner\":" + wrong + "}").OverlayCorner == OverlayCorner.TopRight, $"a wrong corner {wrong} gives top right");
            var graphics = new Settings();
            graphics.SetGraphicsInUse(GraphicsMode.Automatic, new DateTime(2026, 12, 17, 16, 31, 11, 500, DateTimeKind.Utc));
            var back = Settings.FromJson(graphics.ToJson());
            Check.Equal(GraphicsMode.Automatic, back.GraphicsInUse, "graphics mode in use");
            Check.Equal(new DateTime(2026, 12, 17, 16, 31, 11, DateTimeKind.Utc), back.GraphicsBoot.Value, "start of Windows, in whole seconds");
            Check.That(Settings.FromJson("{}").GraphicsInUse == null, "an older file knows no graphics mode");
            foreach (string wrong in new[] { "{\"graphicsInUse\":\"2\",\"graphicsBoot\":1797000000}", "{\"graphicsInUse\":\"Turbo\",\"graphicsBoot\":1797000000}",
                "{\"graphicsInUse\":\"optimus\",\"graphicsBoot\":1797000000}", "{\"graphicsInUse\":\"Optimus\",\"graphicsBoot\":-5}", "{\"graphicsInUse\":\"Optimus\"}" })
                Check.That(Settings.FromJson(wrong).GraphicsInUse == null && Settings.FromJson(wrong).GraphicsBoot == null, "wrong graphics values: " + wrong);
            Check.That(!settings.ToJson().Contains("batteryLimit"), "no battery limit is written until the user chooses one");
            foreach (bool on in new[] { true, false })
            {
                settings.BatteryLimit = on;
                Check.That(Settings.FromJson(settings.ToJson()).BatteryLimit == on, "battery limit");
            }
            Check.Equal(15, Settings.FromJson("{\"modes\":[{\"name\":\"Games\",\"maxBoost\":80}]}").Get(ModeId.Games).BaseBoost, "base boost of an older file");
            string Laptop(string text) => Settings.FromJson("{\"modes\":[{\"name\":\"Maximum\"" + text + "}]}").Get(ModeId.Maximum).Laptop.ToString();
            Check.Equal("Turbo", Laptop(""), "laptop mode of an older file");
            Check.Equal("Quiet", Laptop(",\"laptopMode\":\"quiet\""), "laptop mode");
            Check.Equal("Eco", Laptop(",\"laptopMode\":\"Eco\""), "Eco, which only a test configuration chooses");
            Check.Equal("Turbo", Laptop(",\"laptopMode\":\"Silent\""), "unknown laptop mode");
            Check.Equal("Balanced", Laptop(",\"laptopMode\":\"3\""), "impossible laptop mode");
        }

        public static void UnsafeFileIsClamped()
        {
            var m = Settings.FromJson("{\"modes\":[{\"name\":\"Daily\",\"thermalLimit\":65,\"confirmedLimit\":65,\"targetTemp\":40,\"sustainedWatts\":500,\"shortWatts\":1}]}").Get(ModeId.Daily);
            Check.Equal(78, m.ThermalLimit, "limit");
            Check.Equal(65, m.TargetTemp, "target");
            Check.Equal(65, m.SustainedWatts, "sustained");
            Check.Equal(65, m.ShortWatts, "short");
            Check.Equal(8, m.WindowSeconds, "missing value keeps the default");
        }

        public static void UnconfirmedLimitDoesNotSurviveARestart()
        {
            var settings = new Settings();
            var daily = settings.Get(ModeId.Daily);
            daily.ThermalLimit = 80;
            settings.Set(ModeId.Daily, daily);
            Check.That(settings.NeedsConfirmation(ModeId.Daily), "should need confirmation");
            Check.Equal(84, Settings.FromJson(settings.ToJson()).Get(ModeId.Daily).ThermalLimit, "limit after a restart");
        }

        public static void PowerLimitsRefuseUnsafeValues()
        {
            Check.Throws(() => PowerLimits.Parse("48=25 47=35 49=1 66=8 32006=65".Split(' ')).Validate(), "65 C limit");
            Check.Throws(() => PowerLimits.Parse("48=25 47=200 49=1 66=8 32006=84".Split(' ')).Validate(), "200 W");
            Check.Throws(() => PowerLimits.Parse("48=25 47=35 49=1 66=8".Split(' ')).Validate(), "missing limit");
            Check.Throws(() => PowerLimits.Parse(new[] { "34=0.1" }), "unknown control");
            PowerLimits.Parse("48=25 47=35 49=1 66=8 32006=84".Split(' ')).Validate();
        }
    }

    /// <summary>The thermal model of docs/HARDWARE.md, fitted to the recorded fan test.</summary>
    internal sealed class ThermalModel
    {
        public const double Room = 25, MaxRpm = 6800;
        public double Cooler = 32, Rpm = 2000, Firmware = 2000, Cpu = 60;

        public void Second(double cpuWatts, double gpuWatts, double perWatt, int boost, double limit)
        {
            Cpu = Room + perWatt * cpuWatts + Cooler;
            if (Cpu > limit)
            {
                cpuWatts = Math.Max(5, (limit - Room - Cooler) / perWatt);
                Cpu = Math.Min(limit, Room + perWatt * cpuWatts + Cooler);
            }
            Cooler += (cpuWatts + gpuWatts - 1.6 * Math.Pow(Rpm / 3000, 0.6) * Cooler) / 160;
            if (Cpu >= 84) Firmware = 3170;
            else if (Cpu < 80 && Cpu >= 72) Firmware = 2550;
            else if (Cpu < 69) Firmware = 2000;
            Rpm += (Firmware + boost / 100.0 * (MaxRpm - Firmware) - Rpm) / 6;
        }
    }

    public static class ControllerTests
    {
        private sealed class Outcome
        {
            public double Mean, Rpm;
            public int Changes, MaxBoost;
            public bool Missed;
        }

        // 25 minutes; the results cover the last ten.
        private static Outcome Simulate(ModeId mode, Func<int, double> cpuWatts, double gpuWatts, double perWatt)
        {
            var m = ModeSettings.Default(mode);
            var controller = new FanController(m.TargetTemp, m.ThermalLimit, m.BaseBoost, m.MaxBoost);
            var model = new ThermalModel();
            var random = new Random(7);
            var result = new Outcome();
            const int total = 1500, counted = 600;
            int boost = 0;
            for (int s = 0; s < total; s++)
            {
                model.Second(cpuWatts(s), gpuWatts, perWatt, boost, m.ThermalLimit);
                if (s % 3 == 0)
                {
                    int next = controller.Step(Math.Round(model.Cpu + random.NextDouble() * 2 - 1), 0, 3);
                    if (next != boost && s >= total - counted) result.Changes++;
                    boost = next;
                }
                if (s < total - counted) continue;
                result.Mean += model.Cpu / counted;
                result.Rpm += model.Rpm / counted;
                result.MaxBoost = Math.Max(result.MaxBoost, boost);
            }
            result.Missed = controller.TargetMissed;
            Console.WriteLine($"        {mode}: {result.Mean:0.0} C, {result.Rpm:0} RPM, boost up to {result.MaxBoost} %, {result.Changes} changes in 10 min");
            return result;
        }

        public static void GamesHoldsItsTargetAt45W()
        {
            var result = Simulate(ModeId.Games, s => 45, 19, 0.42);
            Check.Between(result.Mean, 80, 84, "mean temperature");
            Check.That(result.Changes <= 10, $"{result.Changes} fan changes in ten minutes");
        }

        public static void DailyStaysQuietWithBursts()
        {
            var result = Simulate(ModeId.Daily, s => s % 40 < 6 ? 30 : 17, 19, 1.2);
            Check.Between(result.Mean, 68, 74, "mean temperature");
            Check.That(result.Changes <= 10, $"{result.Changes} fan changes in ten minutes");
            Check.That(result.MaxBoost <= 50, "noise ceiling");
        }

        public static void MaximumStaysUnderItsLimitAfterTheBurst()
        {
            var result = Simulate(ModeId.Maximum, s => s < 56 ? 140 : 65, 19, 0.42);
            Check.Between(result.Mean, 83, 90, "mean temperature");
        }

        public static void ImpossibleTargetIsReported()
        {
            var controller = new FanController(72, 84, 0, 50);
            for (int i = 0; i < 200; i++) controller.Step(78, 0, 3);
            Check.Equal(50, controller.Boost, "boost");
            Check.That(controller.TargetMissed, "the missed target was not reported");
        }

        public static void CoolLaptopGoesBackToZero()
        {
            var controller = new FanController(72, 84, 0, 50);
            for (int i = 0; i < 100; i++) controller.Step(80, 0, 3);
            Check.That(controller.Boost > 0, "no boost while hot");
            for (int i = 0; i < 200; i++) controller.Step(60, 0, 3);
            Check.Equal(0, controller.Boost, "boost while cold");
        }

        public static void EmergencyIgnoresTheCeilingAndEnds()
        {
            var controller = new FanController(72, 84, 0, 50);
            for (int i = 0; i < 20; i++) controller.Step(82, 0, 3);
            Check.That(!controller.Emergency && controller.Boost <= 50, "emergency below the limit");
            controller.Step(96, 0, 3);
            Check.That(!controller.Emergency, "emergency after one reading");
            Check.Equal(100, controller.Step(96, 0, 3), "boost when very hot");
            for (int i = 0; i < 60; i++) controller.Step(70, 0, 3);
            Check.That(!controller.Emergency && controller.Boost <= 50, "the emergency did not end");
        }

        public static void AHighLimitMovesTheEmergency()
        {
            var controller = new FanController(85, 97, 0, 20);
            for (int i = 0; i < 2; i++) controller.Step(97, 0, 3);
            Check.That(!controller.Emergency, "emergency at the limit that the user chose");
            for (int i = 0; i < 2; i++) controller.Step(99, 0, 3);
            Check.Equal(100, controller.Boost, "boost above the limit");
        }

        public static void VeryHotGpuIsAnEmergency()
        {
            var controller = new FanController(82, 92, 15, 60);
            for (int i = 0; i < 20; i++) controller.Step(80, 87, 3);
            Check.That(!controller.Emergency, "87 C is where the GPU holds itself");
            for (int i = 0; i < 2; i++) controller.Step(80, 88, 3);
            Check.Equal(100, controller.Boost, "boost with the GPU at 88 C");
        }

        public static void NoiseCeilingHoldsBelowTheLimit()
        {
            // A heavy game in Games: 87 C at the 60 % ceiling. A fight can add a few degrees.
            var controller = new FanController(82, 92, 15, 60);
            for (int i = 0; i < 600; i++) Check.That(controller.Step(i % 10 == 0 ? 92 : 89, 78, 3) <= 60, "above the ceiling");
            Check.Equal(60, controller.Boost, "boost");
            Check.That(controller.TargetMissed, "the missed target was not reported");
        }

        public static void CeilingIsLiftedOnlyAsMuchAsNeeded()
        {
            var controller = new FanController(82, 92, 15, 60);
            double cpu = 80;
            int lifts = 0;
            void Minutes(double minutes, double load)
            {
                for (int i = 0; i < minutes * 20; i++)
                {
                    cpu = Math.Min(92, cpu + (load - 0.15 * controller.Boost - cpu) / 10);
                    bool before = controller.CeilingLifted;
                    controller.Step(Math.Round(cpu), 78, 3);
                    if (controller.CeilingLifted && !before) lifts++;
                }
            }
            Minutes(20, 99);        // without the limit, 60 % would give 90 C
            Check.Equal(0, lifts, "lifts when the ceiling is enough");
            Minutes(20, 101.5);     // 92.5 C
            Check.Equal(1, lifts, "lifts at the limit");
            Check.That(controller.CeilingLifted && !controller.Emergency, "the ceiling was not lifted");
            Check.Between(cpu, 85, 89, "CPU with the ceiling lifted");
            Check.Between(controller.Boost, 80, 99, "boost with the ceiling lifted");
            Minutes(20, 95);        // 86 C
            Check.That(!controller.CeilingLifted && controller.Boost <= 60, $"still at {controller.Boost} % with less load");
            Check.Equal(1, lifts, "lifts in total: the fans must not go up and down");
        }

        public static void LowerModeIsNotAnEmergency()
        {
            var controller = new FanController(85, 95, 30, 100);
            for (int i = 0; i < 100; i++) controller.Step(88, 0, 3);
            controller.Retarget(72, 84, 0, 50);
            for (int i = 0; i < 5; i++) controller.Step(88, 0, 3);     // XTU needs a while to apply the new limit
            Check.That(!controller.Emergency && controller.Boost <= 50, $"{controller.Boost} % after changing to Daily");
        }

        public static void HotGpuAlsoCounts()
        {
            var controller = new FanController(85, 95, 0, 100);
            for (int i = 0; i < 100; i++) controller.Step(70, 84, 3);
            Check.That(controller.Boost > 20, "the GPU is above its 80 C target and the fans did not react");
        }

        public static void BaseBoostIsHeardAtOnceAndNeverLeft()
        {
            var controller = new FanController(72, 84, 0, 50);
            for (int i = 0; i < 100; i++) controller.Step(65, 0, 3);
            Check.Equal(0, controller.Boost, "Daily while cool");
            controller.Retarget(85, 95, 30, 100);
            Check.Equal(30, controller.Step(65, 0, 0.1), "Maximum, first pass");
            for (int i = 0; i < 200; i++) Check.That(controller.Step(60, 0, 3) == 30, "left the base while cool");
            for (int i = 0; i < 200; i++) controller.Step(90, 0, 3);
            Check.That(controller.Boost > 30, "no extra boost while hot");
            for (int i = 0; i < 400; i++) controller.Step(65, 0, 3);
            Check.Equal(30, controller.Boost, "boost after cooling down");
            controller.Retarget(72, 84, 0, 50);
            Check.Equal(0, controller.Step(65, 0, 0.1), "back in Daily, first pass");
        }

        public static void LowerModeStaysFastWhileHot()
        {
            var controller = new FanController(85, 95, 30, 100);
            for (int i = 0; i < 100; i++) controller.Step(83, 0, 3);
            controller.Retarget(72, 84, 0, 50);
            Check.Between(controller.Step(83, 0, 0.1), 25, 35, "boost in Daily at 83 C");
        }

        public static void LowerModeKeepsTheCoolingOfALongLoad()
        {
            var controller = new FanController(85, 95, 30, 100);
            for (int i = 0; i < 150; i++) controller.Step(87, 0, 3);
            for (int i = 0; i < 60; i++) controller.Step(85, 0, 3);
            int before = controller.Boost;
            Check.That(before >= 50, $"only {before} % after a long load");
            controller.Retarget(78, 90, 15, 80);
            Check.Between(controller.Boost, Math.Min(before, 80) - 20, Math.Min(before, 80) - 5, "boost in Games");
        }

        public static void EmergencyEndsWhenTheTargetIsOutOfReach()
        {
            // A heavy game: 82 C with the fans at 70 % and also at 100 %.
            var controller = new FanController(78, 90, 15, 80);
            for (int i = 0; i < 6; i++) controller.Step(97, 0, 3);
            Check.Equal(100, controller.Boost, "boost when very hot");
            for (int i = 0; i < 60; i++) controller.Step(82, 74, 3);
            Check.That(!controller.Emergency, "the emergency did not end");
            Check.Between(controller.Boost, 15, 80, "boost after the emergency");
        }

        public static void HigherModeNeverSlowsDown()
        {
            var controller = new FanController(78, 90, 15, 80);
            for (int i = 0; i < 200; i++) controller.Step(82, 0, 3);
            int before = controller.Boost;
            Check.That(before > 30, "no boost while hot");
            controller.Retarget(85, 95, 30, 100);
            Check.Equal(before, controller.Boost, "boost after the change");
        }

        public static void SameBaseMakesNoJump()
        {
            var controller = new FanController(78, 90, 0, 80);
            for (int i = 0; i < 300; i++) controller.Step(79, 0, 3);
            int before = controller.Boost;
            controller.Retarget(72, 84, 0, 50);
            controller.Step(79, 0, 3);
            Check.That(Math.Abs(controller.Boost - before) <= 10, $"jump from {before} to {controller.Boost}");
        }
    }

    internal sealed class FakeLaptop : ILaptop
    {
        public int Cpu = 70, Gpu = 60, Chassis = 47, Boost = -1, Writes, BatteryWrites;
        public bool? BatteryLimit = true;
        public FanMode Mode = FanMode.Auto;
        public bool FailWrites, IgnoreCustom, FailSensors, FailLaptopMode, FailBattery;
        public readonly List<LaptopMode> Modes = new List<LaptopMode>();
        public readonly List<long> ModeTimes = new List<long>();

        public bool ReadOnly { get; set; }

        public int ReadSensor(Sensor sensor)
        {
            if (Delay > 0 && sensor == Sensor.CpuTemp) Thread.Sleep(Delay);
            if (FailSensors) throw new InvalidOperationException("sensor failure");
            return sensor == Sensor.CpuTemp ? Cpu : sensor == Sensor.GpuTemp ? Gpu : sensor == Sensor.ChassisTemp ? Chassis : 2500;
        }

        /// <summary>So many readings of the mode of the fans will fail.</summary>
        public int FailedFanModes;

        public FanMode ReadFanMode() => FailedFanModes-- > 0 ? throw new InvalidOperationException("read failure") : Mode;

        public void SetBoost(int percent, bool takeControl)
        {
            Writes++;
            if (ReadOnly || FailWrites) throw new InvalidOperationException("write failure");
            if (takeControl && !IgnoreCustom) Mode = FanMode.Custom;
            Boost = percent;
        }

        public void SetAuto()
        {
            Writes++;
            if (ReadOnly) throw new InvalidOperationException("write failure");
            Mode = FanMode.Auto;
        }

        public void SetLaptopMode(LaptopMode mode)
        {
            Writes++;
            if (ReadOnly || FailLaptopMode) throw new InvalidOperationException("write failure");
            SetByOthers = null;
            lock (Modes) { Modes.Add(mode); ModeTimes.Add(System.Diagnostics.Stopwatch.GetTimestamp()); }
        }

        public LaptopMode? SetByOthers;

        public LaptopMode? ReadLaptopMode() => SetByOthers ?? LastMode;

        public bool? ReadBatteryLimit() => BatteryLimit;

        public volatile int Delay;

        public void SetBatteryLimit(bool on)
        {
            Writes++;
            BatteryWrites++;
            if (ReadOnly || FailBattery) throw new InvalidOperationException("write failure");
            BatteryLimit = on;
        }

        public GraphicsMode? NextGraphics = GraphicsMode.Optimus;
        public int GraphicsWrites;
        public bool FailGraphics;

        public GraphicsMode? ReadGraphicsMode() => FailGraphics ? throw new InvalidOperationException("read failure") : NextGraphics;

        public void SetGraphicsMode(GraphicsMode mode)
        {
            Writes++;
            GraphicsWrites++;
            if (ReadOnly || FailGraphics || !Graphics.Tested(mode)) throw new InvalidOperationException("write failure");
            NextGraphics = mode;
        }

        public LaptopMode? LastMode { get { lock (Modes) return Modes.Count == 0 ? (LaptopMode?)null : Modes[Modes.Count - 1]; } }
    }

    public static class LoopTests
    {
        private static DateTime now;

        private static FanLoop Start(FakeLaptop laptop)
        {
            now = new DateTime(2026, 1, 1);
            var loop = new FanLoop(laptop, text => { }, ms => { });
            loop.Use(FanSetting.Target, 72, 84, 0, 50);
            return loop;
        }

        private static void Passes(FanLoop loop, int count)
        {
            for (int i = 0; i < count; i++) { now = now.AddSeconds(3); loop.Pass(now); }
        }

        public static void TakesControlAndLeavesItInAuto()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 10);
            Check.Equal(FanMode.Custom, laptop.Mode, "mode while running");
            Check.That(laptop.Boost > 0, "no boost at 80 C");
            Check.That(loop.RestoreAuto() && laptop.Mode == FanMode.Auto, "not in Auto at the end");
        }

        public static void AutoSettingNeverWrites()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            loop.Use(FanSetting.Auto, 72, 84, 0, 50);
            Passes(loop, 20);
            Check.Equal(0, laptop.Writes, "writes");
        }

        public static void ReadOnlyNeverWrites()
        {
            var laptop = new FakeLaptop { Cpu = 95, ReadOnly = true };
            Passes(Start(laptop), 20);
            Check.Equal(0, laptop.Writes, "writes");
        }

        public static void LostTemperatureGivesTheFansBack()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 5);
            laptop.Cpu = 0;
            Passes(loop, 2);
            Check.Equal(FanMode.Custom, laptop.Mode, "mode after two bad readings");
            Passes(loop, 1);
            Check.Equal(FanMode.Auto, laptop.Mode, "mode after three bad readings");
            Check.Equal(FanState.NoSensor, loop.State, "state");
            laptop.Cpu = 80;
            Passes(loop, 6);
            Check.Equal(FanMode.Custom, laptop.Mode, "mode after the sensor is back");
        }

        /// <summary>Runs passes of 3 s. The power changes between two values every 30 s.</summary>
        private static FanLoop StartWatched(FakeLaptop laptop, double low, double high, List<string> logs = null, FanSetting fans = FanSetting.Target)
        {
            now = new DateTime(2026, 1, 1);
            DateTime start = now;
            var loop = new FanLoop(laptop, text => logs?.Add(text), ms => { }, () => (int)(now - start).TotalSeconds / 30 % 2 == 0 ? low : high);
            loop.Use(fans, 72, 84, 5, 35);
            return loop;
        }

        public static void AStuckTemperatureTurnsTheFansUp()
        {
            var laptop = new FakeLaptop { Cpu = 25, Gpu = 0 };
            var logs = new List<string>();
            var loop = StartWatched(laptop, 8, 14, logs);
            Passes(loop, 48);
            Check.That(!loop.SensorStuck && laptop.Boost == 5, $"too early: boost {laptop.Boost}");
            Passes(loop, 6);
            Check.That(loop.SensorStuck, "not noticed after 162 s");
            Check.Equal(FanLoop.StuckBoost, laptop.Boost, "boost");
            Check.Equal(FanState.StuckSensor, loop.State, "state");
            laptop.Cpu = 26;
            Passes(loop, 100);
            Check.That(loop.SensorStuck && laptop.Boost == 60, "one degree is not a sensor that works again");
            Check.Equal(1, logs.Count(text => text.Contains("looks stuck")), "lines in the log");

            laptop.Cpu = 61;
            Passes(loop, 1);
            Check.That(!loop.SensorStuck && loop.State == FanState.Holding, $"after it moved: {loop.State}");
            Check.Equal(1, logs.Count(text => text.Contains("moves again")), "lines when it moves");
            Passes(loop, 20);
            Check.That(laptop.Boost < 60, $"the fans stay at {laptop.Boost} %");
        }

        public static void ANormalTemperatureIsNotCalledStuck()
        {
            var still = StartWatched(new FakeLaptop { Cpu = 75 }, 14.8, 15.2);
            Passes(still, 400);
            Check.That(!still.SensorStuck, "the same work for 20 minutes");

            var held = StartWatched(new FakeLaptop { Cpu = 83 }, 20, 35);
            Passes(held, 400);
            Check.That(!held.SensorStuck, "a CPU held at its limit");

            var laptop = new FakeLaptop { Cpu = 50 };
            var moving = StartWatched(laptop, 5, 30);
            for (int i = 0; i < 10; i++)
            {
                Passes(moving, 45);
                laptop.Cpu = laptop.Cpu == 50 ? 51 : 50;
                Check.That(!moving.SensorStuck, "a temperature that moves every 135 s");
            }

            now = new DateTime(2026, 1, 1);
            var blind = new FanLoop(new FakeLaptop { Cpu = 25 }, text => { }, ms => { });
            blind.Use(FanSetting.Target, 72, 84, 5, 35);
            Passes(blind, 400);
            Check.That(!blind.SensorStuck, "without the power there is no evidence");
        }

        public static void AStuckTemperatureAlsoInAutoAndReadOnly()
        {
            var laptop = new FakeLaptop { Cpu = 25 };
            var loop = StartWatched(laptop, 8, 14, null, FanSetting.Auto);
            Passes(loop, 45);
            Check.Equal(0, laptop.Writes, "writes before");
            Passes(loop, 10);
            Check.That(laptop.Mode == FanMode.Custom && laptop.Boost == 60, "the laptop's own control follows the same sensor");
            laptop.Cpu = 55;
            Passes(loop, 1);
            Check.Equal(FanMode.Auto, laptop.Mode, "the mode leaves the fans to the laptop again");

            laptop = new FakeLaptop { Cpu = 25, ReadOnly = true };
            loop = StartWatched(laptop, 8, 14);
            Passes(loop, 70);
            Check.That(loop.SensorStuck && laptop.Writes == 0, $"{laptop.Writes} writes in a read-only session");
        }

        public static void SensorErrorsGiveTheFansBack()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 5);
            laptop.FailSensors = true;
            Passes(loop, 3);
            Check.Equal(FanMode.Auto, laptop.Mode, "mode");
        }

        public static void WriteErrorsStopAfterFive()
        {
            var laptop = new FakeLaptop { Cpu = 80, FailWrites = true };
            var loop = Start(laptop);
            Passes(loop, 30);
            Check.Equal(FanState.Failed, loop.State, "state");
            Check.Equal(FanMode.Auto, laptop.Mode, "mode");
        }

        public static void ChangeThatDoesNotHappenIsAnError()
        {
            var laptop = new FakeLaptop { Cpu = 80, IgnoreCustom = true };
            var loop = Start(laptop);
            Passes(loop, 30);
            Check.Equal(FanState.Failed, loop.State, "state");
        }

        public static void TheChargerIsNotAnotherProgram()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 2);
            for (int i = 1; i <= 12; i++)
            {
                laptop.Mode = FanMode.Auto;
                loop.ChargerChanged(now);
                Passes(loop, 8);
                Check.Equal(FanMode.Custom, laptop.Mode, $"mode after change {i}");
                Check.Equal(FanState.Holding, loop.State, $"state after change {i}");
                Check.Equal(i, loop.TimesTaken, "the CPU limits are checked again");
            }
            for (int i = 0; i < 40; i++) { Passes(loop, 1); if (i % 3 == 2) laptop.Mode = FanMode.Max; }
            Check.Equal(FanState.HandedOver, loop.State, "another program is still noticed");
        }

        public static void TheFansComeBackAtTheNextPassAfterTheCharger()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 12);
            loop.ChargerChanged(now);
            for (int i = 1; i <= 8; i++)
            {
                laptop.Mode = FanMode.Auto;
                Passes(loop, 1);
                Check.Equal(FanMode.Custom, laptop.Mode, $"fans at pass {i} after the charger");
            }
            Passes(loop, 12);
            laptop.Mode = FanMode.Auto;
            Passes(loop, 1);
            Check.Equal(FanMode.Auto, laptop.Mode, "later it looks every 15 s again");
        }

        public static void TheFansComeBackAtTheNextPassAfterAModeChange()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 20);
            loop.Use(FanSetting.Target, 85, 95, 30, 100);
            Passes(loop, 1);
            laptop.Mode = FanMode.Auto;     // what PredatorSense does with the same key
            Passes(loop, 1);
            Check.Equal(FanMode.Custom, laptop.Mode, "fans at the next pass");
            Check.That(!loop.TakenByCharger, "it was another program");
            loop.ChargerChanged(now);
            laptop.Mode = FanMode.Auto;
            Passes(loop, 1);
            Check.That(loop.TakenByCharger && laptop.Mode == FanMode.Custom, "this time it was the charger");
        }

        public static void StopsInsistingWhenAnotherProgramTakesTheFans()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            for (int i = 0; i < 40; i++) { Passes(loop, 1); if (i % 3 == 2) laptop.Mode = FanMode.Max; }
            Check.Equal(FanState.HandedOver, loop.State, "state");
            Check.Equal(FanMode.Max, laptop.Mode, "the other program's mode must stay");
            loop.Use(FanSetting.Target, 72, 84, 0, 50);
            Passes(loop, 2);
            Check.Equal(FanMode.Custom, laptop.Mode, "mode after selecting a mode again");
        }

        public static void CountsWhenTheLaptopTakesTheFans()
        {
            var laptop = new FakeLaptop();
            var loop = Start(laptop);
            Passes(loop, 5);
            laptop.Mode = FanMode.Auto;     // what a change of the laptop's own mode does
            Passes(loop, 6);
            Check.Equal(FanMode.Custom, laptop.Mode, "mode after taking control again");
            Check.Equal(1, loop.TimesTaken, "times taken");
            laptop.Mode = FanMode.Auto;
            now = now.AddHours(1);
            Passes(loop, 2);
            Check.Equal(1, loop.TimesTaken, "times taken after sleep");
        }

        public static void TakesControlAgainAfterSleep()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var loop = Start(laptop);
            Passes(loop, 5);
            for (int i = 0; i < 8; i++)
            {
                laptop.Mode = FanMode.Auto;
                now = now.AddHours(1);
                Passes(loop, 2);
                Check.Equal(FanMode.Custom, laptop.Mode, "mode after sleep " + i);
            }
        }

        public static void ShortGpuDropoutIsIgnored()
        {
            var laptop = new FakeLaptop { Cpu = 60, Gpu = 70 };
            var loop = Start(laptop);
            Passes(loop, 3);
            laptop.Gpu = 0;
            Passes(loop, 4);
            Check.Equal(70, loop.Last.Gpu, "GPU during a short dropout");
            Passes(loop, 4);
            Check.Equal(0, loop.Last.Gpu, "GPU after a long dropout");
        }

        public static void StuckGuardNeedsAMinuteOfLowLoad()
        {
            var guard = new StuckGuard();
            for (int i = 0; i < 19; i++) Check.That(!guard.Step(84, 84, 10, 3, true, false), "too early");
            Check.That(guard.Step(84, 84, 10, 3, true, false), "not detected after 60 s");
            for (int i = 0; i < 100; i++) Check.That(!guard.Step(84, 84, 90, 3, true, false), "raised under real load");
            Check.That(guard.Limited, "not reported as limited");
            guard.Step(75, 84, 10, 3, true, false);
            Check.That(!guard.Limited, "still reported as limited");

            // A game in Daily: little processor utility, but the heat came from the GPU.
            for (int i = 0; i < 100; i++) Check.That(!guard.Step(84, 84, 20, 3, true, true), "raised while the NVIDIA GPU is awake");
            for (int i = 0; i < 100; i++) Check.That(!guard.Step(84, 84, 20, 3, false, false), "raised before the fans are at full speed");
            Check.That(guard.Limited, "a limited CPU is still reported");
            for (int i = 0; i < 19; i++) guard.Step(84, 84, 20, 3, false, false);
            for (int i = 0; i < 19; i++) Check.That(!guard.Step(84, 84, 20, 3, true, false), "the minute counts only from full speed");
            Check.That(guard.Step(84, 84, 20, 3, true, false), "not detected after a minute at full speed");

            // Windows does not say the load: that is not a low one, and it does not forget the time before.
            for (int i = 0; i < 100; i++) Check.That(!guard.Step(84, 84, null, 3, true, false), "raised without knowing the load");
            Check.That(guard.Limited, "limited, whatever the load");
            for (int i = 0; i < 19; i++) Check.That(!guard.Step(84, 84, 10, 3, true, false), "only the known time counts");
            Check.That(!guard.Step(84, 84, null, 3, true, false) && guard.Step(84, 84, 10, 3, true, false), "one reading was missing");
        }
    }

    internal sealed class FakePower : IPowerControl
    {
        public readonly List<PowerLimits> Applied = new List<PowerLimits>();
        public int Reads;

        public volatile PowerLimits SetByOthers;
        public volatile bool Fail;

        public XtuResult Read()
        {
            Reads++;
            lock (Applied) return new XtuResult { Ok = true, Active = SetByOthers ?? Applied.LastOrDefault() ?? PowerLimits.Parse("48=25 47=35 49=1 66=8 32006=80".Split(' ')) };
        }

        /// <summary>When each change was written.</summary>
        public readonly List<long> Times = new List<long>();
        /// <summary>The next write is not confirmed, so XTU asks again after this time, in milliseconds.</summary>
        public volatile int AskAgainAfter;
        /// <summary>From the answer to the end of the write, and from there to the end of the checks, in milliseconds.</summary>
        public volatile int WriteTime, CheckTime;
        /// <summary>From the start to the question, in milliseconds.</summary>
        public volatile int ReadyTime;
        public readonly List<PowerLimits> Known = new List<PowerLimits>();

        public XtuResult Apply(PowerLimits known, Func<PowerLimits> ask, Action written)
        {
            lock (Applied) Known.Add(known);
            if (ReadyTime > 0) Thread.Sleep(ReadyTime);
            var wanted = ask();
            int again = AskAgainAfter;
            if (again > 0)
            {
                AskAgainAfter = 0;
                written();
                Thread.Sleep(again);
                wanted = ask();
            }
            if (WriteTime > 0) Thread.Sleep(WriteTime);
            lock (Applied)
            {
                Times.Add(System.Diagnostics.Stopwatch.GetTimestamp());
                Applied.Add(wanted);
            }
            written();
            if (CheckTime > 0) Thread.Sleep(CheckTime);
            SetByOthers = null;
            if (Fail) return XtuResult.Failed("no XTU");
            return new XtuResult { Ok = true, Changes = 5, Active = wanted };
        }

        public int Count { get { lock (Applied) return Applied.Count; } }

        public decimal LastLimit { get { lock (Applied) return Applied.Last()[PowerLimits.ThermalLimit]; } }
    }

    internal sealed class FakeLights : ILights
    {
        private readonly List<byte[][]> sent = new List<byte[][]>();
        public volatile bool Fail;

        public int Count { get { lock (sent) return sent.Count; } }
        public byte[][] Last { get { lock (sent) return sent.LastOrDefault(); } }

        /// <summary>Effect and brightness of the keyboard in every message since the one with this number, without repeating equal ones.</summary>
        public string Keyboard(int from)
        {
            var shown = new List<string>();
            lock (sent)
                foreach (var report in sent.Skip(from).SelectMany(group => group).Where(report => report[1] == LightReport.Keyboard))
                {
                    string text = $"{report[2]:X2} {report[3]}";
                    if (text != shown.LastOrDefault()) shown.Add(text);
                }
            return string.Join(" | ", shown);
        }

        public IReadOnlyList<byte[]> Factory() => FactoryLights.Parse(new string[0]);

        public int Send(IReadOnlyList<byte[]> reports, Func<bool> outdated = null)
        {
            foreach (var report in reports) LightReport.Check(report);
            lock (sent) sent.Add(reports.ToArray());
            if (Fail) throw new InvalidOperationException("light failure");
            return reports.Count;
        }
    }

    public static class LightTests
    {
        private static string Text(byte[] report) => BitConverter.ToString(report).Replace('-', ' ');

        private static void WaitFor(Func<bool> condition, string what, int seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!condition())
            {
                Check.That(clock.Elapsed.TotalSeconds < seconds, $"{what}: not in {seconds} s");
                Thread.Sleep(20);
            }
        }

        public static void MessagesMatchTheOnesThatAcerSends()
        {
            var lights = new LightSettings { Effect = LightEffect.Static, Brightness = 100, ModeColor = false, ModeKey = false };
            for (int i = 0; i < lights.Colors.Length; i++) lights.Colors[i] = 0xFF0000;
            var reports = LightReport.Build(lights, ModeId.Daily);
            Check.Equal(2, reports.Count, "one color needs one keyboard message, plus the logo");
            Check.Equal("A4 21 02 64 00 01 FF 00 00 0F 00", Text(reports[0]), "red keyboard");
            Check.Equal("A4 83 02 64 00 01 FF 00 00 01 00", Text(reports[1]), "red logo");

            lights.Colors[1] = 0x0000FF;
            Check.Equal("A4 21 02 64 00 01 00 00 FF 02 00", Text(LightReport.Build(lights, ModeId.Daily)[1]), "blue second zone");
            Check.Equal("A4 21 07 64 05 02 FF 00 00 0F 00", Text(LightReport.KeyboardReport(LightEffect.Wave, 100, 5, true, 0xFF0000)), "wave to the left");
            Check.Equal("A4 21 04 19 05 01 00 AE C7 0F 00", Text(LightReport.KeyboardReport(LightEffect.Breathing, 25, 5, true, 0x00AEC7)), "breathing: only the wave can go to the left");
            Check.Equal("A4 83 04 64 03 01 FF FF FF 01 00", Text(LightReport.OneLight(LightReport.Logo, LightEffect.Breathing, 100, 3, 0xFFFFFF)), "breathing logo");
        }

        public static void AnySettingMakesOnlyKnownMessages()
        {
            var random = new Random(2);
            int[] extremes = { int.MinValue, -1, 0, 1, 9, 10, 100, 101, 255, 256, int.MaxValue };
            int Any() => extremes[random.Next(extremes.Length)];
            for (int i = 0; i < 20000; i++)
            {
                var lights = new LightSettings
                {
                    Effect = (LightEffect)random.Next(-2, 12), Brightness = Any(), Speed = Any(), RightToLeft = random.Next(2) == 0,
                    ModeColor = random.Next(2) == 0, ModeKey = random.Next(2) == 0, LogoEffect = (LightEffect)random.Next(-2, 12), LogoSpeed = Any(), RestAfter = Any(), KeyboardRests = random.Next(2) == 0
                };
                Check.That(LightSettings.RestTimes.Contains(lights.Clean().RestAfter), "time until the keyboard rests");
                for (int c = 0; c < lights.Colors.Length; c++) lights.Colors[c] = Any();
                var mode = Settings.AllModes[random.Next(3)];
                foreach (var report in LightReport.Build(lights, mode, random.Next(2) == 0)) LightReport.Check(report);
            }
        }

        public static void UnsafeMessagesAreRefused()
        {
            byte[] Good() => LightReport.KeyboardReport(LightEffect.Static, 50, 0, false, 0xFF0000);
            LightReport.Check(Good());
            void Refused(int index, byte wrong)
            {
                var report = Good();
                report[index] = wrong;
                Check.Throws(() => LightReport.Check(report), $"byte {index} = {wrong:X2}");
            }
            foreach (byte effect in new byte[] { 0x00, 0x01, 0x03, 0x06, 0x08, 0x0C, 0xFF }) Refused(2, effect);
            Refused(0, 0xA2);
            Refused(1, 0x22);
            Refused(1, LightReport.Logo);       // the logo has no four zones
            Refused(3, 101);
            Refused(4, 10);
            Refused(5, 3);
            Refused(9, 0);
            Refused(9, 0x10);
            Refused(10, 1);
            Check.Throws(() => LightReport.Check(new byte[10]), "a short message");
            byte[] Logo() => LightReport.OneLight(LightReport.Logo, LightEffect.Neon, 50, LightSettings.MaxLogoSpeed, 0);
            LightReport.Check(Logo());
            foreach (var (index, wrong) in new (int, byte)[] { (2, 0x01), (2, 0x03), (2, 0x06), (2, 0x07), (2, 0x09), (2, 0x0A), (2, 0x0B), (4, 6), (9, 0x0F) })
            {
                var report = Logo();
                report[index] = wrong;
                Check.Throws(() => LightReport.Check(report), $"logo, byte {index} = {wrong:X2}");
            }
        }

        public static void TheLogoHasItsOwnEffect()
        {
            string Logo(LightSettings lights) => Text(LightReport.Build(lights, ModeId.Daily).Single(report => report[1] == LightReport.Logo));
            var chosen = new LightSettings { Effect = LightEffect.Wave, Speed = 9, Brightness = 40, ModeColor = false, LogoEffect = LightEffect.Neon, LogoSpeed = 2 };
            chosen.Colors[LightSettings.LogoColor] = 0x112233;
            Check.Equal("A4 83 05 28 02 01 11 22 33 01 00", Logo(chosen), "neon with a wave on the keyboard");
            chosen.LogoEffect = LightEffect.Static;
            Check.Equal("A4 83 02 28 00 01 11 22 33 01 00", Logo(chosen), "static");
            chosen.LogoEffect = LightEffect.Off;
            Check.Equal("A4 83 02 00 00 01 00 00 00 01 00", Logo(chosen), "off");
            chosen.LogoEffect = LightEffect.Breathing;
            chosen.Effect = LightEffect.Off;
            Check.Equal("A4 83 04 28 02 01 11 22 33 01 00", Logo(chosen), "breathing with the keyboard off");
            chosen.LogoEffect = LightEffect.Meteor;
            Check.Equal("A4 83 02 28 00 01 11 22 33 01 00", Logo(chosen), "an effect that a single light does not have");

            // Files of v0.12 and before: the logo was on or off, and followed the breathing and the neon of the keyboard.
            foreach (var (effect, logo, expected) in new[]
            {
                ("Neon", "true", LightEffect.Neon), ("Breathing", "true", LightEffect.Breathing), ("Wave", "true", LightEffect.Static), ("Off", "true", LightEffect.Static),
                ("Static", "true", LightEffect.Static), ("Neon", "false", LightEffect.Off)
            })
            {
                var old = Settings.FromJson($"{{\"lights\":{{\"enabled\":true,\"effect\":\"{effect}\",\"speed\":9,\"logo\":{logo}}}}}");
                Check.Equal(expected, old.Lights.LogoEffect, $"{effect} with the logo {logo}");
                Check.Equal(5, old.Lights.LogoSpeed, "speed of the logo");
                Check.That(!old.Lights.KeyboardRests && old.Lights.RestAfter == 30, "the keyboard never rests");
                Check.That(!old.ToJson().Contains("\"logo\""), "the old value leaves the file");
                Check.Equal(expected, Settings.FromJson(old.ToJson()).Lights.LogoEffect, "after saving");
            }
            // v0.13 had only the time, and 0 was never.
            foreach (var (time, rests, after) in new[] { (0, false, 30), (30, true, 30), (900, true, 900) })
            {
                var read = Settings.FromJson($"{{\"lights\":{{\"enabled\":true,\"keyboardRest\":{time}}}}}").Lights;
                Check.Equal($"{rests} {after}", $"{read.KeyboardRests} {read.RestAfter}", $"a file of v0.13 with {time}");
            }
        }

        private sealed class FakeKeyboard : IKeyboardUse
        {
            private readonly System.Diagnostics.Stopwatch unused = System.Diagnostics.Stopwatch.StartNew();
            public volatile bool Listens;
            public TimeSpan Unused { get { lock (unused) return unused.Elapsed; } }
            public void Listen(bool on) => Listens = on;
            public void Press() { lock (unused) unused.Restart(); }
        }

        public static void OnlyKeysCountAsUse()
        {
            string problem = null;
            using (var keyboard = new KeyboardUse(text => problem = text))
            {
                Check.That(KeyboardUse.OnTheDesktop(), "this test needs an unlocked screen");
                Check.Equal(TimeSpan.Zero, keyboard.Unused, "it does not listen yet");
                keyboard.Listen(true);
                Screenshot.Wait(0.1);
                Check.Equal(null, problem, "Windows accepts it");
                var before = keyboard.Unused;
                Check.That(before > TimeSpan.Zero, "it listens");
                // Somebody may type during the test, so there are several tries. If the mouse counted, all of them would fail.
                int tries = 0;
                for (bool silent = false; !silent;)
                {
                    Check.That(++tries <= 60, "the mouse counts as use");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Screenshot.Wait(0.1);       // the clock of Windows goes in steps of 16 ms
                    MoveMouse();        // one step and back, sent as a real movement
                    Screenshot.Wait(0.2);
                    var moved = clock.Elapsed;
                    silent = keyboard.Unused >= moved;
                    Check.That(SurroundingsReader.Unused < moved, "Windows did not see the mouse");
                }
                if (tries > 1) Console.WriteLine($"        {tries} tries, because somebody types");
                SendMessage(keyboard.Handle, KeyboardUse.InputMessage, IntPtr.Zero, IntPtr.Zero);       // what Windows sends for a key
                Check.That(keyboard.Unused < TimeSpan.FromMilliseconds(100), "a key does not count as use");
                keyboard.Listen(false);
                Screenshot.Wait(0.1);
                Check.Equal(TimeSpan.Zero, keyboard.Unused, "it does not listen any more");
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr first, IntPtr second);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "mouse_event")]
        private static extern void MouseEvent(uint flags, int x, int y, uint data, IntPtr extra);

        private static void MoveMouse()
        {
            MouseEvent(1, 1, 0, 0, IntPtr.Zero);
            MouseEvent(1, -1, 0, 0, IntPtr.Zero);
        }

        public static void TheKeyboardRestsWhileNobodyTypes()
        {
            var chip = new FakeLights();
            var wanted = new LightSettings { Enabled = true, Effect = LightEffect.Neon, Brightness = 40, LogoEffect = LightEffect.Breathing, KeyboardRests = true, RestAfter = 1 };
            var keyboard = new FakeKeyboard();
            void Use() => keyboard.Press();
            var control = new Anemos.Control.LightControl(chip, () => wanted, false, text => { }, null, keyboard);
            Thread.Sleep(1500);
            Check.Equal(0, chip.Count, "nothing before the first mode");

            control.Follow(ModeId.Daily);
            for (int i = 0; i < 38; i++) { Use(); Thread.Sleep(100); }
            Check.Equal(1, chip.Count, "only the lights of the mode while the laptop is in use");
            WaitFor(() => chip.Count == 2, "the keyboard rests", 3);
            Check.Equal(1, chip.Last.Length, "only the keyboard");
            Check.Equal("A4 21 02 00 00 01 00 00 00 0F 00", Text(chip.Last[0]), "dark");
            Thread.Sleep(800);
            Check.Equal(2, chip.Count, "nothing more while it rests");
            Use();
            WaitFor(() => chip.Count == 3, "the next use", 1);
            Check.That(chip.Last.Length == 1 && chip.Last[0][1] == LightReport.Keyboard && chip.Last[0][2] == 0x05 && chip.Last[0][3] == 40, "the effect is back: " + Text(chip.Last[0]));
            Check.That(keyboard.Listens, "it listens to the keys");

            // Moving the slider of the time: nothing is sent, because no light changes.
            for (int time = 3; time <= 6; time++)
            {
                var previous = wanted;
                wanted = wanted.Clean();
                wanted.RestAfter = time;
                control.Choose(previous, wanted);
            }
            Thread.Sleep(1500);
            Check.Equal(3, chip.Count, "messages while the slider moves");
            var long_ = wanted;
            wanted = wanted.Clean();
            wanted.RestAfter = 1;
            control.Choose(long_, wanted);

            WaitFor(() => chip.Count == 4, "it rests again", 3);
            control.Follow(ModeId.Games);       // a change of mode lights it, also when it does not come from the user
            WaitFor(() => chip.Count == 5, "the lights of the new mode", 5);
            Check.Equal(3, chip.Last.Length, "all the lights after a change of mode");
            WaitFor(() => chip.Last[0][3] == 0, "dark after the change of mode", 3);

            int before = chip.Count;
            Use();
            control.Follow(ModeId.Daily);       // Anemos closes before the lights of this mode go
            control.Dispose();
            Check.Equal(before + 1, chip.Count, "closing lights the keyboard");
            Check.That(chip.Last[0][2] == 0x05 && chip.Last[0][3] == 40, "the effect stays after closing");

            // Without the option, with the keyboard off, or with the lights of the laptop.
            foreach (var other in new[]
            {
                new LightSettings { Enabled = true, RestAfter = 1 }, new LightSettings { Enabled = true, Effect = LightEffect.Off, KeyboardRests = true, RestAfter = 1 },
                new LightSettings { KeyboardRests = true, RestAfter = 1 }
            })
            {
                var still = new FakeLights();
                var silent = new FakeKeyboard { Listens = true };
                using (var plain = new Anemos.Control.LightControl(still, () => other, false, text => { }, null, silent))
                {
                    plain.Follow(ModeId.Daily);
                    Thread.Sleep(4500);
                }
                Check.That(!silent.Listens, "it does not listen to the keys without need");
                Check.Equal(other.Enabled ? 1 : 0, still.Count, "messages without a keyboard that rests");
            }
        }

        private static List<byte[]> FourZones(int brightness) =>
            LightReport.Build(new LightSettings { Enabled = true, ModeColor = false, Brightness = brightness }, ModeId.Daily);

        public static void MessagesNeverGoTogether()
        {
            var times = new List<long>();
            var written = new List<byte[]>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var pacer = new LightPacer();
            void Write(byte[] report) { times.Add(clock.ElapsedMilliseconds); written.Add(report); }

            pacer.Send(FourZones(50), Write, null);
            pacer.Send(FourZones(60), Write, () => false);
            Check.Equal(12, written.Count, "four zones, logo and mode key, twice");
            Check.That(times[0] < 50, $"the first message waited {times[0]} ms");
            for (int i = 1; i < times.Count; i++)
                Check.That(times[i] - times[i - 1] >= LightPacer.GapMilliseconds - 1, $"message {i} went {times[i] - times[i - 1]} ms after the one before");
        }

        public static void NewerLightsLeaveOutOnlyWholeLights()
        {
            var written = new List<byte[]>();
            new LightPacer().Send(FourZones(50), written.Add, () => true);
            Check.Equal("21 01 | 21 02 | 21 04 | 21 08", string.Join(" | ", written.Select(report => $"{report[1]:X2} {report[9]:X2}")), "messages when newer ones wait");
        }

        public static void AQuickHandAlwaysEndsWithTheLastChoice()
        {
            var chip = new PacedLights();
            var keeper = new Anemos.Control.LightKeeper(chip, text => { }, text => { });
            for (int brightness = 10; brightness <= 60; brightness++)
            {
                keeper.Send(FourZones(brightness), "test", true);
                Thread.Sleep(10);
            }
            Thread.Sleep(1800);
            lock (chip.Written)
            {
                Check.Equal("21 01 60 | 21 02 60 | 21 04 60 | 21 08 60 | 83 01 60 | 65 01 60",
                    string.Join(" | ", chip.Written.Skip(chip.Written.Count - 6).Select(report => $"{report[1]:X2} {report[9]:X2} {report[3]}")), "the last messages");
                Check.That(chip.Written.Count < 30, $"{chip.Written.Count} messages: they queue up");
            }
        }

        /// <summary>The real waits without the chip.</summary>
        private sealed class PacedLights : ILights
        {
            private readonly LightPacer pacer = new LightPacer();
            public readonly List<byte[]> Written = new List<byte[]>();

            public IReadOnlyList<byte[]> Factory() => FactoryLights.Parse(new string[0]);

            public int Send(IReadOnlyList<byte[]> reports, Func<bool> outdated = null) => pacer.Send(reports, report => { lock (Written) Written.Add(report); }, outdated);
        }

        public static void FactoryIsWhatAcerSaved()
        {
            string[] File(string keyboard, string logo) => new[]
            {
                "[RGBDevices]", "Count=2", "[AcerHIDCoverLogoLED Device]", "ActiveMode=" + logo, "Mode1=Direct", "Mode2=STATIC", "Mode3=BREATHING", "Mode4=NEON",
                "[AcerHIDCoverLogoLED Device_STATIC]", "brightness=25", "color=0Xc7ae00", "direction=1", "speed=0",
                "[AcerHIDCoverLogoLED Device_BREATHING]", "brightness=25", "color=0X1c7ae00", "direction=1", "speed=3",
                "[AcerHIDKeyboard Device]", "ActiveMode=" + keyboard, "Mode1=Direct", "Mode2=STATIC", "Mode3=BREATHING", "Mode4=NEON", "Mode5=OPMODE", "Mode6=WAVE", "Mode7=SHIFTING",
                "[AcerHIDKeyboard Device_STATIC]", "brightness=25", "color=0Xc7ae00", "direction=1", "speed=0",
                "[AcerHIDKeyboard Device_BREATHING]", "brightness=25", "color=0X1c7ae00", "direction=1", "speed=5"
            };
            string Messages(string[] lines)
            {
                var reports = FactoryLights.Parse(lines);
                foreach (var report in reports) LightReport.Check(report);
                return string.Join(" | ", reports.Select(Text));
            }
            const string wave = "A4 21 07 32 05 01 00 00 00 0F 00";
            Check.Equal("A4 21 02 19 00 01 00 AE C7 0F 00 | A4 83 02 19 00 01 00 AE C7 01 00", Messages(File("1", "1")), "static");
            Check.Equal("A4 21 04 19 05 01 00 AE C7 0F 00 | A4 83 04 19 03 01 00 AE C7 01 00", Messages(File("2", "2")), "breathing");
            Check.Equal(wave, Messages(File("6", "0")), "an effect that Anemos does not send");
            Check.Equal(wave, Messages(new string[0]), "without Acer's file");
            Messages(File("-5", "999999999999"));
            Messages(File("1", "1").Select(line => line.Replace("=25", "=2500").Replace("0Xc7ae00", "??")).ToArray());
        }

        public static void SettingsKeepTheLights()
        {
            var settings = Settings.FromJson("{}");
            Check.That(!settings.Lights.Enabled, "an older file leaves the lights alone");
            var lights = new LightSettings { Enabled = true, Effect = LightEffect.Meteor, Brightness = 35, Speed = 7, RightToLeft = true, ModeColor = false, LogoEffect = LightEffect.Breathing, LogoSpeed = 4, KeyboardRests = true, RestAfter = 300, ModeKey = false };
            lights.Colors[2] = 0x00ABCD;
            settings.Lights = lights;
            var read = Settings.FromJson(settings.ToJson()).Lights;
            Check.That(read.Enabled && read.Effect == LightEffect.Meteor && read.Brightness == 35 && read.Speed == 7 && read.RightToLeft
                && !read.ModeColor && read.LogoEffect == LightEffect.Breathing && read.LogoSpeed == 4 && read.KeyboardRests && read.RestAfter == 300 && !read.ModeKey && read.Colors.SequenceEqual(lights.Colors), "lights after saving");

            var broken = Settings.FromJson("{\"lights\":{\"enabled\":true,\"effect\":\"99\",\"brightness\":900,\"speed\":-4,\"colors\":[\"#12\",\"red\",null,\"#-12345\",\"#00FF00\",\"#FFFFFF\"]}}").Lights;
            var usual = new LightSettings();
            Check.Equal(LightEffect.Static, broken.Effect, "unknown effect");
            Check.Equal(100, broken.Brightness, "brightness");
            Check.Equal(1, broken.Speed, "speed");
            Check.That(broken.Colors.Take(4).SequenceEqual(usual.Colors.Take(4)) && broken.Colors[4] == 0x00FF00 && broken.Colors.Length == 5, "wrong colors keep the usual ones");
        }
    }

    public static class WindowTests
    {
        internal static IEnumerable<T> Inside<T>(System.Windows.DependencyObject parent) where T : System.Windows.DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T found) yield return found;
                foreach (var deeper in Inside<T>(child)) yield return deeper;
            }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        /// <summary>Windows would show it as a white sheet until then.</summary>
        public static void TheWindowIsOutOfSightUntilItIsDrawn()
        {
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { AtLogon = new MonitorTests.FakeLogonStart(), WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                bool OutOfSight()
                {
                    const int cloaked = 14;
                    Check.Equal(0, DwmGetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(window).Handle, cloaked, out int value, sizeof(int)), "Windows answers");
                    return value != 0;
                }
                foreach (string time in new[] { "the first time", "the second time", "the third time" })
                {
                    window.Show();
                    Check.That(window.IsVisible && OutOfSight(), $"not drawn yet, {time}");
                    Screenshot.Wait(0.7);
                    Check.That(!OutOfSight(), $"it can be seen, {time}");
                    window.Hide();
                }
                window.Show();
                window.Hide();
                window.Show();
                Screenshot.Wait(0.7);
                Check.That(!OutOfSight(), "it can be seen after it was closed before the first picture");
                window.Quitting = true;
                window.Close();
            }
        }

        public static void EveryTabFitsInTheFixedWindowInLightAndDark()
        {
            var settings = new Settings { Lights = new LightSettings { Enabled = true } };
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, settings, s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { AtLogon = new MonitorTests.FakeLogonStart(), WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                manager.Updated += snapshot => window.Dispatcher.BeginInvoke(new Action(() => window.Update(snapshot)));
                manager.Start(TimeSpan.Zero);
                window.Overlay = new OverlayWindow();
                window.Show();
                Screenshot.Wait(2);
                Check.Equal(System.Windows.ResizeMode.CanMinimize, window.ResizeMode, "the window is not resized by hand");
                var pages = (System.Windows.Controls.TabControl)window.FindName("Pages");
                double width = window.ActualWidth, height = window.ActualHeight;
                void Look_(string where)
                {
                    Check.That(Math.Abs(window.ActualWidth - width) < 1 && Math.Abs(window.ActualHeight - height) < 1, $"size in {where}: {window.ActualWidth} x {window.ActualHeight}, not {width} x {height}");
                    var scroll = (System.Windows.Controls.ScrollViewer)pages.Template.FindName("PageScroll", pages);
                    Check.That(scroll.ScrollableHeight < 1 && scroll.ScrollableWidth < 1, $"{where} does not fit: {scroll.ScrollableHeight} too long, {scroll.ScrollableWidth} too wide");
                    Check.That(scroll.ComputedVerticalScrollBarVisibility != System.Windows.Visibility.Visible, $"{where} shows a scroll bar: {scroll.ExtentHeight} in {scroll.ViewportHeight}");
                    var row = (System.Windows.FrameworkElement)window.FindName("RestRow");
                    var on = (System.Windows.FrameworkElement)window.FindName("RestOn");
                    var time = (System.Windows.FrameworkElement)window.FindName("RestTimeRow");
                    if (time.IsVisible) Check.That(on.TranslatePoint(new System.Windows.Point(0, on.ActualHeight), row).Y <= time.TranslatePoint(new System.Windows.Point(0, 0), row).Y, $"{where}: the time covers the choice");
                }
                try
                {
                    foreach (ColorSet colors in LookTests.Both)
                    {
                        Look.Use(colors);
                        foreach (System.Windows.Controls.TabItem tab in pages.Items)
                        {
                            pages.SelectedItem = tab;
                            Screenshot.Wait(tab.Name == "AboutTab" ? 1.5 : 0.3);
                            window.ShowPower(new HistoryPoint { CpuWatts = 45, Gpu = 70, GpuLoad = 90, GpuWatts = 110, Plugged = true, BatteryPercent = 72, BatteryWatts = 38.4 });
                            window.UpdateLayout();
                            Look_($"{tab.Header} in {colors.Name}");
                        }
                        // The longest page: every color, and the logo with its speed.
                        pages.SelectedItem = window.FindName("HomeTab");
                        manager.SetLights(new LightSettings { Enabled = true, ModeColor = false, LogoEffect = LightEffect.Breathing, KeyboardRests = true, RestAfter = 900 });
                        pages.SelectedItem = window.FindName("LightsTab");
                        Screenshot.Wait(0.4);
                        Look_($"Lights with every color in {colors.Name}");
                        manager.SetLights(new LightSettings());
                    }
                }
                finally { Look.Use(ColorSet.WindowsDark); }
                foreach (LightEffect effect in Enum.GetValues(typeof(LightEffect)))
                {
                    pages.SelectedItem = window.FindName("HomeTab");
                    manager.SetLights(new LightSettings { Enabled = true, Effect = effect, ModeColor = false, LogoEffect = LightEffect.Static });
                    Screenshot.Wait(0.5);
                    pages.SelectedItem = window.FindName("LightsTab");
                    Screenshot.Wait(0.3);
                    Look_($"Lights with {effect}");
                    foreach (System.Windows.Controls.Primitives.ButtonBase logo in ((System.Windows.Controls.Panel)window.FindName("LogoEffects")).Children)
                    {
                        ((System.Windows.Controls.RadioButton)logo).IsChecked = true;
                        logo.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        Screenshot.Wait(0.1);
                        Look_($"Lights with {effect} and the logo in {logo.Content}");
                    }
                }
                window.Quitting = true;
                window.Close();
            }
        }

        public static void ASmallScreenMakesTheWindowSmaller()
        {
            var large = MainWindow.Fit(new System.Windows.Size(1834, 1099));
            Check.That(large.Zoom == 1 && large.Content.Width == MainWindow.NormalWidth && large.Content.Height == MainWindow.NormalHeight, "the screen of this laptop");
            Check.That(MainWindow.Fit(new System.Windows.Size(1280, 752)).Zoom == 1, "a usual laptop screen");
            var low = MainWindow.Fit(new System.Windows.Size(1366, 598));
            Check.That(low.Zoom == 0.9 && low.Content.Height == 558 && low.Content.Width == 864, "a low screen");
            var narrow = MainWindow.Fit(new System.Windows.Size(864, 1000));
            Check.That(narrow.Zoom == 0.9 && narrow.Content.Width == 864, "a narrow screen");
            var tiny = MainWindow.Fit(new System.Windows.Size(1024, 500));
            Check.That(tiny.Zoom == 0.8 && tiny.Content.Height == 460, "under 80 % the tabs scroll");
            Check.Equal(MainWindow.NormalHeight + 60, MainWindow.Fit(new System.Windows.Size(1834, 1099), 60).Content.Height, "with a warning");
        }

        public static void TabsKeepWhatWasNotSaved()
        {
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                window.Show();
                var pages = (System.Windows.Controls.TabControl)window.FindName("Pages");
                void Open(string tab) { pages.SelectedItem = window.FindName(tab); Screenshot.Wait(0.3); }
                System.Windows.Controls.Slider Target() => Inside<System.Windows.Controls.Slider>((System.Windows.Controls.ItemsControl)window.FindName("FanRows")).First();

                Check.That(pages.SelectedItem == window.FindName("HomeTab"), "opens on Home");
                foreach (System.Windows.Controls.TabItem tab in pages.Items)
                    Check.That(tab.Header is string name && name.Length > 0 && Glyph.GetIcon(tab).Length == 1, "every tab has a name and an icon");

                Open("ModesTab");
                Check.Equal(72.0, Target().Value, "target of Daily");
                Target().Value = 70;
                Open("HomeTab");
                Open("ModesTab");
                Check.Equal(70.0, Target().Value, "value not saved, after another tab");
                Check.Equal(72, manager.GetSettings(ModeId.Daily).TargetTemp, "target in use");

                ((System.Windows.Controls.Primitives.ButtonBase)window.FindName("SaveButton")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                manager.Start(TimeSpan.Zero);
                Screenshot.Wait(1);
                Check.Equal(70, manager.GetSettings(ModeId.Daily).TargetTemp, "target after saving");
                var other = manager.GetSettings(ModeId.Daily);
                other.TargetTemp = 72;
                manager.SaveMode(ModeId.Daily, other);      // as when a limit is not confirmed: the values in use change after saving
                Screenshot.Wait(1);
                Open("HomeTab");
                Open("ModesTab");
                Check.Equal(72.0, Target().Value, "value in use, after saving another one");
                Target().Value = 70;

                window.Hide();
                window.Show();
                Screenshot.Wait(0.3);
                Check.That(pages.SelectedItem == window.FindName("HomeTab"), "opens on Home again");
                Open("ModesTab");
                Check.Equal(72.0, Target().Value, "value not saved, after closing the window");
                window.Quitting = true;
                window.Close();
            }
        }

        public static void TheOverlayNeverTakesTheMouseOrTheFocus()
        {
            var overlay = new OverlayWindow();
            overlay.Show();
            overlay.Update(new Snapshot { Mode = ModeId.Games, ShownCpu = 83, ShownGpu = 0, Reading = new Reading { CpuFan = 5330, GpuFan = 5080 } });
            Screenshot.Wait(0.3);
            int style = overlay.ExtendedStyle;
            Check.That((style & OverlayWindow.Transparent) != 0, "clicks go through it");
            Check.That((style & OverlayWindow.NoActivateStyle) != 0, "it never takes the focus");
            Check.That((style & OverlayWindow.ToolWindow) != 0, "it is not in Alt+Tab");
            Check.That(!overlay.IsActive && overlay.Topmost, "above the others, not active");
            overlay.Close();

            var saved = new List<string>();
            int changes = 0;
            overlay = new OverlayWindow { Save = (view, corner) => saved.Add($"{view} {corner}"), ReadFrames = () => 75.4 };
            overlay.Changed += () => changes++;
            overlay.Choose(OverlayView.Full, OverlayCorner.TopRight);
            overlay.Update(new Snapshot { Mode = ModeId.Games, ShownCpu = 83, ShownGpu = 73, Reading = new Reading { CpuFan = 5330, GpuFan = 5080, Chassis = 56 } });
            Check.Equal("Games CPU 83° GPU 73° SYS 56° 5330 RPM FPS 75", overlay.Shown, "full");
            Screenshot.Wait(0.3);
            var area = System.Windows.SystemParameters.WorkArea;
            Check.That(Math.Abs(overlay.Left + overlay.ActualWidth - (area.Right - 12)) < 1 && Math.Abs(overlay.Top - (area.Top + 12)) < 1, "top right, 12 from the edges");
            overlay.Choose(OverlayView.Full, OverlayCorner.BottomLeft);
            Screenshot.Wait(0.3);
            Check.That(Math.Abs(overlay.Left - (area.Left + 12)) < 1 && Math.Abs(overlay.Top + overlay.ActualHeight - (area.Bottom - 12)) < 1, "bottom left, 12 from the edges");
            overlay.Choose(OverlayView.Full, OverlayCorner.BottomLeft);
            Check.That(changes == 2 && string.Join(",", saved) == "Full TopRight,Full BottomLeft", "the same choice again saves nothing");
            overlay.Next();
            Check.Equal("CPU 83° GPU 73°", overlay.Shown, "compact");
            Screenshot.Wait(0.3);
            Check.That(Math.Abs(overlay.Left - (area.Left + 12)) < 1, "compact stays in its corner");
            overlay.Next();
            Check.That(!overlay.IsVisible && overlay.View == OverlayView.Off && changes == 4, "hidden when turned off");
            overlay.NextCorner();
            Check.That(!overlay.IsVisible && overlay.Corner == OverlayCorner.BottomLeft && changes == 4, "it does not move while it is off");
            overlay.Next();
            Check.That(overlay.IsVisible && overlay.View == OverlayView.Full, "and full again");
            var corners = new List<OverlayCorner>();
            for (int i = 0; i < 4; i++) { overlay.NextCorner(); corners.Add(overlay.Corner); }
            Check.Equal("TopLeft,TopRight,BottomRight,BottomLeft", string.Join(",", corners), "every corner, clockwise");
            Check.That(overlay.IsVisible && overlay.View == OverlayView.Full, "the same view after moving");
            overlay.Close();
        }

        public static void TheWindowChoosesTheOverlay()
        {
            var laptop = new FakeLaptop();
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                window.Show();
                ((System.Windows.Controls.TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LookTab");
                Screenshot.Wait(0.5);
                bool Shown(string name) => ((System.Windows.UIElement)window.FindName(name)).IsVisible;
                bool Ticked(string name) => ((System.Windows.Controls.RadioButton)window.FindName(name)).IsChecked == true;
                void Press(string name) => ((System.Windows.Controls.Primitives.ButtonBase)window.FindName(name)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check.That(!Shown("OverlayCard"), "no overlay card without an overlay");

                var overlay = new OverlayWindow();
                window.Overlay = overlay;
                Screenshot.Wait(0.3);
                Check.That(Shown("OverlayCard") && Ticked("OverlayOff") && Ticked("OverlayTopRight"), "off and top right at first");
                Press("OverlayFull");
                Check.That(overlay.View == OverlayView.Full && overlay.IsVisible, "Full shows it");
                Press("OverlayBottomRight");
                Check.That(overlay.Corner == OverlayCorner.BottomRight && overlay.View == OverlayView.Full, "a corner moves it and keeps it on");
                overlay.Choose(OverlayView.Off, OverlayCorner.TopLeft);     // as from the tray menu
                Check.That(Ticked("OverlayOff") && Ticked("OverlayTopLeft") && !Ticked("OverlayBottomRight"), "the window follows a change made elsewhere");
                overlay.Close();
                window.Quitting = true;
                window.Close();
            }
        }

        public static void GpuModeOffersARestart()
        {
            var laptop = new FakeLaptop();
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                int restarts = 0;
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false, RestartWindows = () => restarts++ };
                manager.Updated += snapshot => window.Dispatcher.BeginInvoke(new Action(() => window.Update(snapshot)));
                manager.Start(TimeSpan.Zero);
                window.Show();
                ((System.Windows.Controls.TabControl)window.FindName("Pages")).SelectedItem = window.FindName("ScreenTab");
                Screenshot.Wait(1);
                bool Shown(string name) => ((System.Windows.UIElement)window.FindName(name)).IsVisible;
                void Press(string name) => ((System.Windows.Controls.Primitives.ButtonBase)window.FindName(name)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check.That(!Shown("GraphicsRestartPanel") && Shown("GraphicsNote"), "no question while the mode in use is chosen");

                Press("GraphicsAutomatic");
                Screenshot.Wait(1);
                Check.That(Shown("GraphicsRestartPanel") && Shown("RestartNow") && !Shown("GraphicsNote"), "question after a change");
                Press("RestartLater");
                Screenshot.Wait(0.3);
                Check.That(Shown("GraphicsRestartPanel") && !Shown("RestartNow"), "Later keeps the line and hides the buttons");
                Check.That(((System.Windows.Controls.TextBlock)window.FindName("GraphicsRestart")).Text.Contains("Optimus stays"), "the line says which mode stays");

                Press("GraphicsOptimus");
                Screenshot.Wait(1);
                Check.That(!Shown("GraphicsRestartPanel"), "no question after going back to the mode in use");
                Press("GraphicsAutomatic");
                Screenshot.Wait(1);
                Check.That(Shown("RestartNow"), "a new change asks again");
                Press("GraphicsNvidia");
                Screenshot.Wait(1);
                Check.Equal(GraphicsMode.NvidiaOnly, laptop.NextGraphics, "NVIDIA only asked for");
                Check.That(Shown("RestartNow") && ((System.Windows.Controls.TextBlock)window.FindName("GraphicsRestart")).Text.StartsWith("NVIDIA only comes"), "question for NVIDIA only");
                Press("RestartNow");
                Check.Equal(1, restarts, "restarts asked for");
                window.Quitting = true;
                window.Close();
            }
        }

        public static void NvidiaOnlySaysThatTheCardStaysAwake()
        {
            var laptop = new FakeLaptop { NextGraphics = GraphicsMode.NvidiaOnly };
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                manager.Updated += snapshot => window.Dispatcher.BeginInvoke(new Action(() => window.Update(snapshot)));
                manager.Start(TimeSpan.Zero);
                window.Show();
                ((System.Windows.Controls.TabControl)window.FindName("Pages")).SelectedItem = window.FindName("ScreenTab");
                Screenshot.Wait(1);
                string Text(string name) => ((System.Windows.Controls.TextBlock)window.FindName(name)).Text;
                Check.Equal("In use: NVIDIA only", Text("GraphicsInUseText"), "mode in use");
                Check.That(Text("GraphicsNote").Contains("stays awake"), "the note says what it costs");
                Check.Equal(0, laptop.GraphicsWrites, "nothing is written by itself");
                window.Quitting = true;
                window.Close();
            }
        }

        public static void LightControlsAnswerWhileTheyMove()
        {
            var lights = new FakeLights();
            var settings = new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Breathing } };
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), lights, () => 50, settings, s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                manager.Start(TimeSpan.Zero);
                window.Show();
                var pages = (System.Windows.Controls.TabControl)window.FindName("Pages");
                pages.SelectedItem = window.FindName("LightsTab");
                Screenshot.Wait(0.5);
                foreach (int which in new[] { 0, 1 })
                {
                    var row = (System.Windows.Controls.ItemsControl)window.FindName(which == 0 ? "BrightnessRow" : "SpeedRow");
                    var slider = Inside<System.Windows.Controls.Slider>(row).Single();
                    for (int step = 1; step <= 3; step++)
                    {
                        slider.Value += slider.TickFrequency;
                        Screenshot.Wait(0.1);
                        Check.That(Inside<System.Windows.Controls.Slider>(row).Contains(slider), $"slider {which} was replaced while it moved");
                        Check.Equal((byte)slider.Value, lights.Last[0][3 + which], $"slider {which}, value sent within 0.1 s");
                    }
                }

                void Press(string name) => ((System.Windows.Controls.Primitives.ButtonBase)window.FindName(name)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                manager.SetLights(new LightSettings { Enabled = true, ModeColor = false, Brightness = 80, LogoEffect = LightEffect.Off });
                for (int i = 0; i < 5; i++) settings.Lights = WithColor(settings.Lights, i, 0xFFFFFF);
                pages.SelectedItem = window.FindName("HomeTab");
                pages.SelectedItem = window.FindName("LightsTab");
                Press("DefaultColors");
                var now = manager.GetLights();
                Check.That(now.Colors.SequenceEqual(new LightSettings().Colors) && now.Brightness == 80 && now.LogoEffect == LightEffect.Off && !now.ModeColor, "Default colors changes only the colors");
                Press("DefaultLights");
                now = manager.GetLights();
                Check.That(now.Enabled && now.Brightness == 50 && now.LogoEffect == LightEffect.Static && now.ModeColor, "Restore defaults");
                window.Quitting = true;
                window.Close();
            }
            LightSettings WithColor(LightSettings value, int index, int color) { value.Colors[index] = color; return value; }
        }
    }

    public static class InstallerTests
    {
        /// <summary>The name matters, and the library must stay empty: Windows loads it instead of Direct3D.</summary>
        public static void CarriesTheLibraryThatKeepsDirect3DOut()
        {
            var library = Assembly.ReflectionOnlyLoad(Anemos.Setup.Installer.NoDirect3DLibrary());
            Check.Equal("d3d9", library.GetName().Name, "name");
            Check.Equal(ProcessorArchitecture.Amd64, library.GetName().ProcessorArchitecture, "architecture");
            Check.Equal(0, library.GetExportedTypes().Length, "public types");
        }
    }

    /// <summary>The temperatures on the screen, with their own clock.</summary>
    public static class SteadyTests
    {
        private static readonly DateTime Start = new DateTime(2026, 1, 1);

        private static int Feed(SteadyTemperature steady, params (double At, int Value)[] readings)
        {
            int shown = -1;
            foreach (var reading in readings) shown = steady.Add(reading.Value, Start.AddSeconds(reading.At));
            return shown;
        }

        public static void ItGoesUpAtOnceAndComesDownLittleByLittle()
        {
            var steady = new SteadyTemperature();
            Check.Equal(60, Feed(steady, (0, 60)), "first reading");
            Check.Equal(82, Feed(steady, (3, 82)), "a rise");
            Check.Equal(73, Feed(steady, (6, 60)), "three seconds later");
            Check.Equal(64, Feed(steady, (9, 60)), "six seconds later");
            Check.Equal(60, Feed(steady, (12, 60), (15, 60)), "it arrives, and never goes under the reading");
            Check.Equal(57, Feed(steady, (18, 57)), "a small fall is shown as it is");
            Check.Equal(75, Feed(steady, (21, 75)), "another rise");
        }

        public static void TheExtraReadingOfAModeChangeDoesNotDropTheNumber()
        {
            var steady = new SteadyTemperature();
            Feed(steady, (0, 80), (3, 80));
            Check.Equal(79, Feed(steady, (3.2, 65)), "right after the change");
            // Many changes in a row take only the time that they last.
            Check.Equal(77, Feed(steady, (3.4, 65), (3.6, 65), (3.8, 65), (4, 65)), "after five changes in one second");
        }

        public static void AsleepAndAwakeAreShownAtOnce()
        {
            var steady = new SteadyTemperature();
            Check.Equal(0, Feed(steady, (0, 70), (3, 70), (6, 0)), "asleep");
            Check.Equal(45, Feed(steady, (9, 45)), "the first reading after it");
            Check.Equal(50, Feed(steady, (600, 50)), "after the laptop slept");
            Check.Equal(55, Feed(steady, (500, 55)), "after the clock went back");
            Check.Equal(55, Feed(steady, (500, 55)), "twice in the same moment");
        }
    }

    /// <summary>The real manager, with its thread and queue, on a simulated laptop.</summary>
    public static class ManagerTests
    {
        private static void WaitFor(Func<bool> condition, string what, int seconds = 5)
        {
            for (int i = 0; i < 20 * seconds; i++) { if (condition()) return; Thread.Sleep(50); }
            throw new Exception("timed out: " + what);
        }

        private static ModeManager Create(FakeLaptop laptop, FakePower power, Settings settings, string readOnly = null, FakeLights lights = null, Action<Settings> save = null, Action<string> log = null) =>
            new ModeManager(() => laptop, power, lights ?? new FakeLights(), () => 50, settings, save ?? (s => { }), log ?? (text => { }), readOnly);

        public static void StartsInDailyAndEndsInAuto()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var power = new FakePower();
            Snapshot last = null;
            using (var manager = Create(laptop, power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Power == PowerState.Applied && laptop.Mode == FanMode.Custom, "Daily applied");
                Check.Equal(ModeId.Daily, last.Mode.Value, "mode");
                Check.Equal(84m, power.LastLimit, "limit");
                laptop.Cpu = 60;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => laptop.Boost >= 30, "base boost of Maximum");
                Check.That(watch.ElapsedMilliseconds < 1000, $"the fans waited {watch.ElapsedMilliseconds} ms");
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => last.Mode == ModeId.Games && power.LastLimit == 92, "Games applied");
            }
            Check.Equal(FanMode.Auto, laptop.Mode, "fans after closing");
        }

        public static void AStuckTemperatureIsToldAndNotShown()
        {
            var laptop = new FakeLaptop { Cpu = 25, Gpu = 0 };
            var notices = new List<string>();
            Snapshot last = null;
            int reading = 0;
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null,
                readPower: () => reading++ % 2 == 0 ? 8 : 14, sensorWatch: new FrozenSensor(5, 1)))
            {
                manager.Updated += s => last = s;
                manager.Notice += text => { lock (notices) notices.Add(text); };
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.SensorStuck == true, "the stuck sensor", 20);
                Check.That(last.ShownCpu == 0 && last.Reading.Cpu == 25 && last.Fans == FanState.StuckSensor, $"shown {last.ShownCpu}, {last.Fans}");
                WaitFor(() => laptop.Boost == FanLoop.StuckBoost, "faster fans");
                lock (notices) Check.Equal(1, notices.Count(text => text.StartsWith("The CPU temperature is stuck at 25 °C. The fans run faster")), "notices");
                laptop.Cpu = 60;
                WaitFor(() => last.SensorStuck == false && last.ShownCpu > 0, "the sensor works again");
                lock (notices) Check.Equal(1, notices.Count(text => text.Contains("moves again")), "notices at the end");
            }
            Check.Equal(FanMode.Auto, laptop.Mode, "fans after closing");
        }

        public static void OnlyTheScreenComesDownLittleByLittle()
        {
            var laptop = new FakeLaptop { Cpu = 80, Gpu = 50 };
            Snapshot last = null;
            using (var manager = Create(laptop, new FakePower(), new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Mode == ModeId.Daily && last.ShownCpu == 80 && last.ShownGpu == 50, "the first reading");
                laptop.Cpu = 60;
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => last.Reading.Cpu == 60, "the direct reading");
                Check.Between(last.ShownCpu, 70, 80, "number on the screen after a fall");
                laptop.Cpu = 93;
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => last.Reading.Cpu == 93, "the direct reading after a rise");
                Check.Equal(93, last.ShownCpu, "number on the screen after a rise");
            }
        }

        public static void EachModeSetsTheLaptopModeAndClosingLeavesBalanced()
        {
            var laptop = new FakeLaptop { Cpu = 60 };
            Snapshot last = null;
            using (var manager = Create(laptop, new FakePower(), new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Laptop == LaptopMode.Quiet && laptop.LastMode == LaptopMode.Quiet, "Quiet with Daily");
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => last.Laptop == LaptopMode.Turbo && laptop.LastMode == LaptopMode.Turbo, "Turbo with Maximum");
                var edited = manager.GetSettings(ModeId.Maximum);
                edited.Laptop = LaptopMode.Performance;
                manager.SaveMode(ModeId.Maximum, edited);
                WaitFor(() => last.Laptop == LaptopMode.Performance && laptop.LastMode == LaptopMode.Performance, "edited laptop mode");
            }
            Check.Equal(LaptopMode.Balanced, laptop.LastMode.Value, "laptop mode after closing");
            Check.Equal(FanMode.Auto, laptop.Mode, "fans after closing");
        }

        public static void FansAndLimitsWorkWithoutTheLaptopMode()
        {
            var laptop = new FakeLaptop { Cpu = 60, FailLaptopMode = true };
            var power = new FakePower();
            string notice = null;
            Snapshot last = null;
            using (var manager = Create(laptop, power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Notice += text => notice = text;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Power == PowerState.Applied && laptop.Mode == FanMode.Custom, "Daily applied");
                Check.That(last.Laptop == null && notice != null && notice.Contains("own mode"), "the problem is not shown");
            }
        }

        public static void TheBatteryBringsDailyAndTheChargerTheEarlierMode()
        {
            bool battery = false;
            var laptop = new FakeLaptop { Cpu = 60 };
            var power = new FakePower();
            var settings = new Settings();
            var notices = new List<string>();
            Snapshot last = null;
            using (var manager = new ModeManager(() => laptop, power, new FakeLights(), () => 50, settings, s => { }, text => { }, null, () => battery))
            {
                manager.Updated += s => last = s;
                manager.Notice += text => { lock (notices) notices.Add(text); };
                void Charger(bool plugged) { battery = !plugged; manager.ChargerChanged(); }
                void Expect(ModeId mode, ModeId? before, string what) => WaitFor(() => last?.Mode == mode && last.ModeBefore == before && last.Power == PowerState.Applied, what);
                void Stays(ModeId mode, string what) { Thread.Sleep(300); Check.Equal(mode, last.Mode.Value, what); }

                battery = true;
                manager.ChargerChanged();       // before a mode is chosen
                manager.Start(TimeSpan.Zero);
                Expect(ModeId.Daily, null, "starts in Daily on battery");
                Charger(true);
                Stays(ModeId.Daily, "nothing to return to");

                manager.SwitchMode(ModeId.Games);
                Expect(ModeId.Games, null, "Games");
                Charger(false);
                Expect(ModeId.Daily, ModeId.Games, "Daily on battery");
                Check.Equal(LaptopMode.Quiet, laptop.LastMode.Value, "the laptop's own mode goes with it");
                manager.SaveMode(ModeId.Daily, manager.GetSettings(ModeId.Daily));
                manager.ChargerChanged();
                Expect(ModeId.Daily, ModeId.Games, "editing Daily keeps the way back");
                Charger(true);
                Expect(ModeId.Games, null, "Games with the charger");
                lock (notices) Check.Equal("Games mode|Daily mode, on battery|Games mode", string.Join("|", notices), "notices");

                Charger(false);
                Expect(ModeId.Daily, ModeId.Games, "Daily again");
                manager.SwitchMode(ModeId.Maximum);
                Expect(ModeId.Maximum, null, "chosen on battery");
                manager.ChargerChanged();
                Expect(ModeId.Daily, ModeId.Maximum, "another change of the charger");
                manager.SwitchMode(ModeId.Daily);
                Expect(ModeId.Daily, null, "Daily chosen by hand");
                Charger(true);
                Stays(ModeId.Daily, "Daily chosen by hand stays");

                manager.SwitchMode(ModeId.Games);
                Expect(ModeId.Games, null, "Games again");
                manager.UseDailyOnBattery(false);
                Charger(false);
                Stays(ModeId.Games, "the option is off");
                manager.UseDailyOnBattery(true);
                Expect(ModeId.Daily, ModeId.Games, "turned on while on battery");
                manager.UseDailyOnBattery(false);
                Expect(ModeId.Games, null, "turned off while on battery");
            }
            Check.That(!settings.DailyOnBattery && !Settings.FromJson(settings.ToJson()).DailyOnBattery, "saved");
            Check.That(Settings.FromJson("{}").DailyOnBattery, "a file from an earlier version");
        }

        public static void ModeKeyGoesThroughTheModes()
        {
            var laptop = new FakeLaptop { Cpu = 60 };
            var power = new FakePower();
            Snapshot last = null;
            using (var manager = Create(laptop, power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.FromMinutes(5));     // pressed while the app still waits after sign-in
                foreach (ModeId expected in new[] { ModeId.Daily, ModeId.Games, ModeId.Maximum, ModeId.Daily })
                {
                    manager.NextMode();
                    WaitFor(() => last?.Mode == expected && last.Power == PowerState.Applied, expected + " after the key");
                }
                // Presses in a row end in the last mode, with its own limits.
                for (int i = 0; i < 5; i++) manager.NextMode();
                WaitFor(() => last.Mode == ModeId.Maximum && last.Power == PowerState.Applied && power.LastLimit == 95, "Maximum after five presses");
            }
        }

        public static void ModeKeyIsToldApart()
        {
            int header = 24;
            byte[] Input(uint type, uint length, uint count, params byte[] reports) =>
                BitConverter.GetBytes(type).Concat(new byte[header - 4]).Concat(BitConverter.GetBytes(length)).Concat(BitConverter.GetBytes(count)).Concat(reports).ToArray();

            Check.Equal(1, ModeKey.CountPresses(Input(2, 3, 1, 0x04, 0x85, 0xFF), header), "the key");
            Check.Equal(2, ModeKey.CountPresses(Input(2, 3, 2, 0x04, 0x85, 0xFF, 0x04, 0x85, 0xFF), header), "two presses in one message");
            Check.Equal(0, ModeKey.CountPresses(Input(2, 3, 1, 0x04, 0x82, 0xFF), header), "another key of the same device");
            Check.Equal(0, ModeKey.CountPresses(Input(1, 3, 1, 0x04, 0x85, 0xFF), header), "a keyboard");
            Check.Equal(0, ModeKey.CountPresses(Input(2, 3, 9, 0x04, 0x85), header), "a cut message");
            Check.Equal(0, ModeKey.CountPresses(new byte[0], header), "nothing");
            new ModeKey(text => throw new Exception(text)).Dispose();       // Windows accepts the registration
        }

        /// <summary>Takes about 45 s: it waits for the real intervals.</summary>
        public static void ChecksTheLimitsWhenTheLaptopChangesItsMode()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            Snapshot last = null;
            using (var manager = Create(laptop, power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Power == PowerState.Applied && laptop.Mode == FanMode.Custom, "Daily applied");
                // The change to Daily also checks the limits once more, 10 s later.
                WaitFor(() => power.Count == 2, "second check after the laptop's mode", 20);
                Check.Equal(1, laptop.Modes.Count, "laptop modes written at a change: the keyboard blinks with each one");
                int before = power.Count;
                laptop.Mode = FanMode.Auto;
                WaitFor(() => power.Count > before, "limits applied again", 40);
                Check.Equal(FanMode.Custom, laptop.Mode, "fans");
                Check.Equal(before + 1, power.Count, "applications");
                Check.Equal(2, laptop.Modes.Count(m => m == LaptopMode.Quiet), "laptop mode written again, because another program may have changed it");

                manager.ChargerChanged();
                laptop.Mode = FanMode.Auto;
                WaitFor(() => power.Count == before + 2, "limits checked after the charger", 20);
                Check.Equal(2, laptop.Modes.Count, "the charger is no reason to write the mode");

                manager.ChargerChanged();
                laptop.Mode = FanMode.Auto;
                laptop.SetByOthers = LaptopMode.Turbo;
                WaitFor(() => power.Count == before + 3, "limits checked again", 20);
                Check.Equal(3, laptop.Modes.Count(m => m == LaptopMode.Quiet), "laptop mode written again, because another one was read");
            }
        }

        public static void NewLimitAsksAndGoesBack()
        {
            var power = new FakePower();
            Snapshot last = null;
            using (var manager = Create(new FakeLaptop(), power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Power == PowerState.Applied, "Daily applied");
                var edited = manager.GetSettings(ModeId.Daily);
                edited.ThermalLimit = 80;
                manager.SaveMode(ModeId.Daily, edited);
                WaitFor(() => last.ConfirmBefore != null, "question about the new limit");
                Check.Equal(80m, power.LastLimit, "limit on trial");
                Check.Between((last.ConfirmBefore.Value - SteadyClock.Now).TotalSeconds, 25, 30, "seconds to answer");
                manager.RevertLimit();
                WaitFor(() => power.LastLimit == 84 && last.ConfirmBefore == null, "previous limit");

                manager.SaveMode(ModeId.Daily, edited);
                WaitFor(() => last.ConfirmBefore != null, "second question");
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => last.Mode == ModeId.Games, "Games");
                Check.Equal(84, manager.GetSettings(ModeId.Daily).ThermalLimit, "unconfirmed limit after leaving the mode");
            }
        }

        public static void BatteryIsLeftAloneUntilTheUserChooses()
        {
            var laptop = new FakeLaptop();
            var settings = new Settings();
            Snapshot last = null;
            using (var manager = Create(laptop, new FakePower(), settings))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.BatteryLimit == true, "limit shown");
                laptop.BatteryLimit = false;
                manager.CheckBattery();
                WaitFor(() => last.BatteryLimit == false, "change from outside shown");
                Check.Equal(0, laptop.BatteryWrites, "writes before choosing");

                manager.LimitBattery(true);
                WaitFor(() => last.BatteryLimit == true, "limit chosen");
                Check.That(laptop.BatteryLimit == true && settings.BatteryLimit == true, "the laptop and the file have the limit");
                manager.LimitBattery(true);
                manager.CheckBattery();
                laptop.BatteryLimit = false;        // another program, or a firmware that forgets
                manager.Resumed();
                WaitFor(() => laptop.BatteryLimit == true, "limit restored after sleep");
                Check.Equal(2, laptop.BatteryWrites, "writes, only when something has to change");
            }
            laptop.BatteryLimit = false;
            using (var manager = Create(laptop, new FakePower(), settings))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => laptop.BatteryLimit == true, "limit restored at start");
            }
            Check.That(laptop.BatteryLimit == true, "closing Anemos leaves the limit");
        }

        public static void GraphicsChangeWaitsForARestart()
        {
            var laptop = new FakeLaptop();
            var settings = new Settings();
            var boot = new DateTime(2026, 12, 17, 16, 31, 11, DateTimeKind.Utc);
            Snapshot last = null;
            string notice = null;
            ModeManager Open(DateTime started, string readOnly = null)
            {
                last = null;
                var created = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, settings, s => { }, text => { }, readOnly, null, () => started);
                created.Updated += s => last = s;
                created.Notice += text => notice = text;
                created.Start(TimeSpan.Zero);
                return created;
            }

            using (var manager = Open(boot))
            {
                WaitFor(() => last?.Graphics == GraphicsMode.Optimus && last.GraphicsInUse == GraphicsMode.Optimus, "Optimus read");
                manager.SetGraphics((GraphicsMode)4);
                manager.SetGraphics(GraphicsMode.Optimus);
                manager.SetGraphics(GraphicsMode.Automatic);
                WaitFor(() => last.Graphics == GraphicsMode.Automatic, "Automatic asked for");
                Check.Equal(GraphicsMode.Optimus, last.GraphicsInUse, "mode in use until Windows restarts");
                Check.Equal(1, laptop.GraphicsWrites, "writes: neither an unknown mode nor the one already set");
            }
            using (Open(boot.AddSeconds(40)))       // Anemos opens again in the same start of Windows, and the clock was corrected
                WaitFor(() => last?.Graphics == GraphicsMode.Automatic && last.GraphicsInUse == GraphicsMode.Optimus, "still waiting for a restart");
            using (var manager = Open(boot.AddHours(1)))
            {
                WaitFor(() => last?.GraphicsInUse == GraphicsMode.Automatic, "in use after the restart");
                laptop.FailGraphics = true;
                manager.SetGraphics(GraphicsMode.Optimus);
                WaitFor(() => notice != null && notice.Contains("GPU mode"), "notice of a failed change");
                Check.Equal(GraphicsMode.Automatic, last.GraphicsInUse, "the mode in use stays known after a failed reading");
            }
            laptop.FailGraphics = false;
            using (var manager = Open(boot.AddHours(1), "read only"))
            {
                WaitFor(() => last?.Graphics == GraphicsMode.Automatic, "read in a read-only session");
                manager.SetGraphics(GraphicsMode.Optimus);
                Thread.Sleep(300);
            }
            Check.Equal(2, laptop.GraphicsWrites, "no write in a read-only session");
            Check.Equal(GraphicsMode.Automatic, Settings.FromJson(settings.ToJson()).GraphicsInUse, "mode in use, in the file");
        }

        public static void BatteryProblemsNeverStopTheFans()
        {
            var laptop = new FakeLaptop { Cpu = 80, FailBattery = true };
            Snapshot last = null;
            string notice = null;
            using (var manager = Create(laptop, new FakePower(), new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Notice += text => notice = text;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.BatteryLimit == true, "limit shown");
                manager.LimitBattery(false);
                WaitFor(() => notice != null && notice.Contains("battery"), "notice");
                Check.That(last.BatteryLimit == true, "the window shows what the laptop has");
                laptop.BatteryLimit = null;
                manager.CheckBattery();
                WaitFor(() => last.BatteryLimit == null, "laptop without the limit");
                Check.Equal(1, laptop.BatteryWrites, "battery writes");
                Check.Equal(FanMode.Custom, laptop.Mode, "fans");
            }
        }

        public static void LightsFollowTheMode()
        {
            var lights = new FakeLights();
            var laptop = new FakeLaptop();
            var settings = new Settings();
            using (var manager = Create(laptop, new FakePower(), settings, null, lights))
            {
                manager.Start(TimeSpan.Zero);
                Thread.Sleep(3500);
                Check.Equal(0, lights.Count, "messages before the user chooses Anemos");

                manager.SetLights(new LightSettings { Enabled = true });
                WaitFor(() => lights.Count == 1, "lights sent");
                Check.That(settings.Lights.Enabled, "the choice is saved");
                int Red() => lights.Last[0][6];
                Check.Equal(0x00, Red(), "cyan keyboard in Daily");
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => lights.Count == 2 && Red() == 0xFF, "pink keyboard in Maximum, after the laptop announces its mode", 8);
                Thread.Sleep(3500);
                Check.Equal(2, lights.Count, "messages while nothing changes");

                laptop.Delay = 1500;        // a slow laptop holds the fans, never the lights
                Thread.Sleep(3200);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                manager.SetLights(new LightSettings { Enabled = true, Brightness = 20 });
                WaitFor(() => lights.Last[0][3] == 20, "brightness");
                Check.That(watch.ElapsedMilliseconds < 200, $"the lights waited {watch.ElapsedMilliseconds} ms for the fans");
                laptop.Delay = 0;

                int writes = laptop.Modes.Count;
                manager.SetLights(new LightSettings { Enabled = false });
                WaitFor(() => lights.Count == 4 && lights.Last[0][2] == 0x07, "the laptop's own wave after choosing Factory");
                WaitFor(() => laptop.Modes.Count == writes + 1, "laptop mode written again, for the mode key");
                manager.SwitchMode(ModeId.Games);
                Thread.Sleep(4000);
                Check.Equal(4, lights.Count, "messages after choosing Factory");
            }
        }

        public static void AChangeOfModeSendsTheLightsOnceAfterTheBlink()
        {
            var lights = new FakeLights();
            var wanted = new LightSettings { Enabled = true, Effect = LightEffect.Neon, Brightness = 45, Speed = 5 };
            using (var manager = Create(new FakeLaptop(), new FakePower(), new Settings { Lights = wanted }, null, lights))
            {
                manager.Start(TimeSpan.Zero);
                WaitFor(() => lights.Count == 1, "lights at the start", 8);

                var watch = System.Diagnostics.Stopwatch.StartNew();
                manager.SwitchMode(ModeId.Games);
                WaitFor(() => lights.Count == 2, "the lights after the blink", 8);
                Check.That(watch.ElapsedMilliseconds >= 2900, $"the lights went {watch.ElapsedMilliseconds} ms after the change");
                Thread.Sleep(3500);
                Check.Equal(2, lights.Count, "nothing more after the blink");

                // Through the three modes with the mode key: the keyboard blinks each time, and the lights only go after the last one.
                foreach (var next in new[] { ModeId.Maximum, ModeId.Daily, ModeId.Games }) { manager.SwitchMode(next); Thread.Sleep(700); }
                WaitFor(() => lights.Count == 3, "the lights after three quick changes", 8);
                Thread.Sleep(3500);
                Check.Equal(3, lights.Count, "three quick changes send the lights once");
                Check.Equal("05 45", lights.Keyboard(0), "the keyboard only got the effect that the user chose");
            }
            Check.That(!Settings.FromJson("{\"lights\":{\"enabled\":true,\"showMode\":true}}").ToJson().Contains("showMode"), "an unknown option leaves the file");
        }

        public static void TheLightLogTellsWhyAndWhat()
        {
            var lights = new FakeLights();
            var lines = new List<string>();
            var wanted = new LightSettings { Enabled = true, Effect = LightEffect.Neon, Brightness = 45, Speed = 5 };
            int Lines() { lock (lines) return lines.Count; }
            string Line(int i) { lock (lines) return lines[i]; }
            var control = new Anemos.Control.LightControl(lights, () => wanted, false, text => { }, text => { lock (lines) lines.Add(text); });
            control.LaptopModeWritten(LaptopMode.Balanced);
            control.Follow(ModeId.Games);
            WaitFor(() => Lines() == 2, "the blink and the lights", 8);
            Check.Equal("The laptop's own mode was written: Balanced. The keyboard blinks.", Line(0), "what makes the keyboard blink");
            Check.That(Line(1).StartsWith("mode Games: A4-21-05-2D-05-"), "why, and the bytes: " + Line(1));
            Check.Equal(lights.Last.Length, Line(1).Split(new[] { "A4-" }, StringSplitOptions.None).Length - 1, "all the messages are in the line");

            var chosen = new LightSettings { Enabled = true, Effect = LightEffect.Static };
            control.Choose(wanted, chosen);
            WaitFor(() => Lines() == 3, "a choice");
            Check.That(Line(2).StartsWith("chosen by the user: A4-21-02-"), Line(2));
            control.Choose(chosen, new LightSettings { Enabled = false });
            WaitFor(() => Lines() == 4, "the lights of the laptop");
            Check.That(Line(3).StartsWith("back to the lights of the laptop: A4-"), Line(3));
            lights.Fail = true;
            control.Choose(chosen, chosen);
            WaitFor(() => Lines() == 5, "a problem");
            Check.Equal("chosen by the user: FAILED, light failure", Line(4), "a problem");
            control.Dispose();
            control.Follow(ModeId.Daily);       // closing: no error and nothing is sent

            var silent = new FakeLights();
            using (var readOnly = new Anemos.Control.LightControl(silent, () => wanted, true, text => { }, null))
            {
                readOnly.Choose(chosen, wanted);
                readOnly.Follow(ModeId.Games);
                Thread.Sleep(3300);
            }
            Check.Equal(0, silent.Count, "messages in a read-only session");
            Check.Equal(5, Lines(), "lines after closing");
        }

        public static void OpeningTheWindowReadsTheLimitsAndWritesNothing()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            Snapshot last = null;
            using (var manager = Create(laptop, power, new Settings()))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Power == PowerState.Applied, "Daily applied");
                manager.CheckLimits();
                Thread.Sleep(300);
                Check.Equal(0, power.Reads, "readings right after applying the limits");

                Thread.Sleep(5000);
                int writes = laptop.Modes.Count;
                manager.CheckLimits();
                WaitFor(() => power.Reads == 1, "a new reading");
                Thread.Sleep(200);
                Check.Equal(PowerState.Applied, last.Power, "state with the same values");

                // The check that comes ten seconds after the change of mode would write over the values of another program.
                WaitFor(() => power.Count == 2 && last.Power == PowerState.Applied, "the check after the change", 8);
                power.SetByOthers = PowerLimits.Parse("48=90 47=160 49=1 66=28 32006=95".Split(' '));
                laptop.SetByOthers = LaptopMode.Turbo;
                WaitFor(() => { manager.CheckLimits(); return last.Power == PowerState.Changed; }, "values of another program", 8);
                Check.Equal(90m, last.Active[PowerLimits.Sustained], "sustained power shown");
                Check.Equal(LaptopMode.Turbo, last.Laptop.Value, "laptop mode shown");
                Check.That(DateTime.Now - last.ReadAt < TimeSpan.FromSeconds(3), "time of the reading");
                Check.Equal(writes, laptop.Modes.Count, "laptop modes written");
                Check.Equal(2, power.Count, "limits written");

                manager.SwitchMode(ModeId.Daily);
                WaitFor(() => last.Power == PowerState.Applied && last.Laptop == LaptopMode.Quiet && last.Active[PowerLimits.Sustained] == 25, "the same mode selected again");
            }
        }

        public static void ClosingSavesTheLightsWithoutProblems()
        {
            var lines = new List<string>();
            int saved = 0;
            using (var manager = Create(new FakeLaptop(), new FakePower(), new Settings(), null, null, s => saved = s.Lights.Brightness, text => { lock (lines) lines.Add(text); }))
            {
                manager.Start(TimeSpan.Zero);
                Thread.Sleep(500);
                manager.SetLights(new LightSettings { Enabled = true, Brightness = 20 });
            }
            Check.Equal(20, saved, "brightness in the file");
            lock (lines) Check.That(!lines.Any(line => line.Contains("could not")), "problems while closing: " + string.Join(" / ", lines));
        }

        public static void LightProblemsNeverStopTheFans()
        {
            var laptop = new FakeLaptop { Cpu = 80 };
            var lights = new FakeLights { Fail = true };
            var notices = new List<string>();
            using (var manager = Create(laptop, new FakePower(), new Settings(), null, lights))
            {
                manager.Notice += text => { lock (notices) notices.Add(text); };
                manager.Start(TimeSpan.Zero);
                WaitFor(() => laptop.Mode == FanMode.Custom, "fans");
                manager.SetLights(new LightSettings { Enabled = true });
                WaitFor(() => { lock (notices) return notices.Any(text => text.Contains("lights")); }, "notice");
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => laptop.Boost >= 30 && lights.Count >= 2, "fans and lights of Maximum", 8);
                lock (notices) Check.Equal(1, notices.Count(text => text.Contains("lights")), "notices, only when the user changes the lights");
            }
        }

        public static void ReadOnlySessionNeverWrites()
        {
            var laptop = new FakeLaptop { Cpu = 90, ReadOnly = true, Mode = FanMode.Custom };
            var power = new FakePower();
            Snapshot last = null;
            var lights = new FakeLights();
            using (var manager = Create(laptop, power, new Settings { Lights = new LightSettings { Enabled = true } }, "Read only", lights))
            {
                manager.Updated += s => last = s;
                manager.Start(TimeSpan.Zero);
                WaitFor(() => last?.Active != null, "limits read");
                manager.SwitchMode(ModeId.Maximum);
                WaitFor(() => last.Mode == ModeId.Maximum, "mode shown");
                manager.LimitBattery(false);
                manager.SetLights(new LightSettings { Enabled = true });
                WaitFor(() => last.BatteryLimit == true, "battery limit read");
            }
            Check.Equal(0, laptop.Writes, "laptop writes");
            Check.Equal(0, lights.Count, "light writes");
            Check.Equal(0, power.Applied.Count, "XTU writes");
        }
    }

    public static class LookTests
    {
        public static void EveryTextColorCanBeRead()
        {
            foreach (ColorSet c in Both)
            {
                string name = c.Name;
                foreach (var text in new[] { c.Text, c.Muted, c.Daily, c.Games, c.Maximum, c.NoMode, c.Cpu, c.Gpu, c.Chassis, c.Warning, c.Cool, c.Normal, c.Warm, c.Hot })
                    foreach (var back in new[] { c.Back, c.Card, c.Raised })
                        Check.Between(Contrast(text, back), 4.5, 21, $"{name}: contrast of {text} on {back}");
                foreach (ModeId? mode in new ModeId?[] { ModeId.Daily, ModeId.Games, ModeId.Maximum, null })
                    Check.Between(Contrast(c.OnAccent, c.Mode(mode)), 4.5, 21, $"{name}: contrast of the letter in the {mode} icon");
                foreach (var line in new[] { c.CpuLine, c.GpuLine, c.ChassisLine, c.SsdLine, c.Outline })
                    Check.Between(Contrast(line, c.Card), 2.5, 21, $"{name}: contrast of the line {line}");
                // An icon may have a darker or a lighter line, but its metal as a whole has to stand out. So does the metal of each mode.
                foreach (var metal in new[] { c.Metal, Metal.Of(c.Daily, c.Dark), Metal.Of(c.Games, c.Dark), Metal.Of(c.Maximum, c.Dark) })
                    foreach (var back in new[] { c.Back, c.Card, c.Raised })
                    {
                        Check.Between(metal.Colors.Average(color => Contrast(color, back)), 3.5, 21, $"{name}: contrast of a metal on {back}");
                        Check.Between(metal.Colors.Min(color => Contrast(color, back)), 2, 21, $"{name}: contrast of the weakest part of a metal on {back}");
                    }
            }
        }

        internal static readonly ColorSet[] Both = { ColorSet.WindowsDark, ColorSet.WindowsLight };

        public static void ApplicationIconHasEverySize()
        {
            foreach (int size in new[] { 16, 24, 32, 48 })
                using (var stream = new System.IO.MemoryStream(AppIcon.ToFile()))
                using (var read = new System.Drawing.Icon(stream, size, size))
                    Check.Equal(size, read.Width, "icon size");
        }

        public static void TheIconsAreTheSameInLightAndDark()
        {
            var seen = new HashSet<string>();
            try
            {
                foreach (ColorSet colors in LookTests.Both)
                {
                    Look.Use(colors);
                    var pictures = new List<string> { Convert.ToBase64String(AppIcon.ToFile()) };
                    foreach (ModeId? mode in new ModeId?[] { ModeId.Daily, ModeId.Games, ModeId.Maximum, null })
                        using (var icon = Theme.TrayIcon(mode))
                        using (var stream = new System.IO.MemoryStream())
                        {
                            icon.Save(stream);
                            pictures.Add(Convert.ToBase64String(stream.ToArray()));
                        }
                    Check.Equal(5, pictures.Distinct().Count(), "each mode has its own icon in the tray");
                    seen.Add(string.Join(" ", pictures));
                }
            }
            finally { Look.Use(ColorSet.WindowsDark); }
            Check.Equal(1, seen.Count, "sets of icons");
        }

        public static void TheTrayTellsIfTheFnLockIsOn()
        {
            Check.Equal("Fn lock on|Fn lock off", TrayFnLock.Tip(true) + "|" + TrayFnLock.Tip(false), "its text");
            try
            {
                foreach (ColorSet colors in Both)
                {
                    Look.Use(colors);
                    foreach (int size in new[] { 16, 20, 24, 32 })
                        foreach (ModeId? mode in new ModeId?[] { ModeId.Daily, ModeId.Games, ModeId.Maximum, null })
                            using (var on = Theme.DrawFn(size, true, mode))
                            using (var off = Theme.DrawFn(size, false, mode))
                            {
                                // Between the edge and the letters there is only the background.
                                Check.Equal(Theme.Gdi(ColorSet.WindowsDark.Mode(mode)), on.GetPixel(size / 2, 1), $"on, {colors.Name} {size} {mode}");
                                Check.Equal(Theme.Gdi(Palette.Back), off.GetPixel(size / 2, 1), $"off, {colors.Name} {size} {mode}");
                            }
                    Check.That(Contrast(Palette.Muted, Palette.Back) >= 4.5, $"the letters can be read, {colors.Name}");
                }
            }
            finally { Look.Use(ColorSet.WindowsDark); }
        }

        // The contrast formula of WCAG 2.
        private static double Contrast(System.Windows.Media.Color a, System.Windows.Media.Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
            double Luminance(System.Windows.Media.Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
            double Linear(byte value) => value / 255.0 <= 0.04045 ? value / 255.0 / 12.92 : Math.Pow((value / 255.0 + 0.055) / 1.055, 2.4);
        }
    }
}
