using System;
using System.Collections.Generic;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    public enum FanState
    {
        Starting,       // no reading yet
        Auto,           // the firmware controls the fans
        Holding,        // holding the target temperature
        Emergency,      // full boost: the CPU or the GPU is too hot
        CeilingLifted,  // faster than the noise ceiling, because the CPU was held at its limit
        TargetMissed,   // the noise ceiling is not enough
        NoSensor,       // the CPU temperature cannot be read: fans in Auto
        StuckSensor,    // the CPU temperature does not move: fast fans, because the laptop's own control follows the same sensor
        HandedOver,     // another program keeps taking the fans
        Failed          // too many errors: fans in Auto
    }

    public sealed class Reading
    {
        public int Cpu { get; set; }
        public int Gpu { get; set; }        // 0 = unknown
        public int CpuFan { get; set; }
        public int GpuFan { get; set; }
        /// <summary>The third sensor of the laptop. It is only shown: the fans do not follow it. 0 = unknown.</summary>
        public int Chassis { get; set; }
    }

    /// <summary>
    /// One pass every three seconds: reads the sensors, asks the controller for a boost and sends it.
    /// Gives the fans back to Auto whenever something is wrong. Not thread safe.
    /// </summary>
    public sealed class FanLoop
    {
        private const int BadReadsAllowed = 3, GoodReadsNeeded = 5;
        private const int RetakesAllowed = 5, ErrorsAllowed = 5;

        /// <summary>The least boost with a stuck sensor: the noise ceiling of Games.</summary>
        public const int StuckBoost = 60;

        private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan GpuHold = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(15);
        /// <summary>A longer time between two passes is a sleep.</summary>
        internal static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan WatchTime = TimeSpan.FromSeconds(30);

        private readonly ILaptop laptop;
        private readonly Action<string> log;
        private readonly Action<int> wait;
        private readonly Func<double?> readPower;
        private readonly FrozenSensor watch;
        private readonly List<DateTime> retakes = new List<DateTime>();
        private readonly List<DateTime> errors = new List<DateTime>();

        private FanController controller;
        private bool enabled, controlling, lostSensor, handedOver, failed;
        private int sent = -1, badReads, goodReads, lastGpu, limit = int.MaxValue, ceiling;
        private DateTime lastPass = DateTime.MinValue, lastCheck = DateTime.MinValue, lastGpuAt = DateTime.MinValue, chargerAt = DateTime.MinValue, chosenAt = DateTime.MinValue;
        private bool chosen;

        /// <param name="readPower">Average power of the CPU in W since the last call. Without it a stuck sensor is not noticed.</param>
        public FanLoop(ILaptop laptop, Action<string> log, Action<int> wait, Func<double?> readPower = null, FrozenSensor watch = null)
        {
            this.laptop = laptop;
            this.log = log;
            this.wait = wait;
            this.readPower = readPower ?? (() => null);
            this.watch = watch ?? new FrozenSensor();
        }

        public FanState State { get; private set; } = FanState.Starting;
        public Reading Last { get; private set; } = new Reading();
        public int Boost => controlling ? sent : 0;

        /// <summary>The laptop keeps answering the same CPU temperature, so it says nothing.</summary>
        public bool SensorStuck => watch.Stuck;

        /// <summary>True while the app has the fans in Custom mode.</summary>
        public bool Controlling => controlling;

        /// <summary>
        /// How many times something else took the fans, sleep not included. The laptop does it when its own mode changes,
        /// and then the CPU limits may have changed too.
        /// </summary>
        public int TimesTaken { get; private set; }

        /// <summary>The last time it was the laptop, because of the charger.</summary>
        public bool TakenByCharger { get; private set; }

        /// <summary>Follows a mode. Choosing a mode again is also how the user takes the fans back.</summary>
        public void Use(FanSetting fans, int target, int limit, int floor, int ceiling)
        {
            enabled = fans == FanSetting.Target && !laptop.ReadOnly;
            handedOver = failed = false;
            chosen = true;
            this.limit = limit;
            this.ceiling = ceiling;
            retakes.Clear();
            errors.Clear();
            if (controller == null) controller = new FanController(target, limit, floor, ceiling);
            else controller.Retarget(target, limit, floor, ceiling);
        }

        /// <summary>The laptop gives the fans back to Auto when the charger is plugged in or unplugged. That is not another program.</summary>
        public void ChargerChanged(DateTime now) => chargerAt = now;

        /// <param name="now">From <see cref="SteadyClock"/>, like every other time here.</param>
        public void Pass(DateTime now)
        {
            double seconds = lastPass == DateTime.MinValue ? FanController.StepSeconds : (now - lastPass).TotalSeconds;
            bool slept = lastPass != DateTime.MinValue && now - lastPass > SleepGap;
            lastPass = now;
            if (chosen) { chosenAt = now; chosen = false; }
            try
            {
                double? power = readPower();
                if (!ReadSensors(now)) return;
                WatchSensor(power, seconds, slept);
                // With a stuck sensor the laptop's own control is not safe either, so Anemos takes the fans also in a mode that leaves them to it.
                bool rescue = watch.Stuck && controller != null && !laptop.ReadOnly;
                if (!(enabled || rescue) || handedOver || failed)
                {
                    if (controlling) RestoreAuto();
                    State = failed ? FanState.Failed : handedOver ? FanState.HandedOver : FanState.Auto;
                    return;
                }
                // The laptop takes the fans a few seconds after a change of the charger, and PredatorSense when the mode key is pressed. They slow down
                // or stop, so look at every pass for a while.
                TimeSpan wait = now - chargerAt < WatchTime || now - chosenAt < WatchTime ? TimeSpan.Zero : CheckEvery;
                if (controlling && (slept || now - lastCheck >= wait) && !StillInControl(now, slept)) return;

                int boost = controller.Step(Last.Cpu, Last.Gpu, seconds);
                if (rescue) boost = Math.Max(boost, Math.Max(ceiling, StuckBoost));
                if (!controlling) TakeControl(boost, now);
                else if (boost != sent) laptop.SetBoost(boost, false);
                sent = boost;
                State = controller.Emergency ? FanState.Emergency : rescue ? FanState.StuckSensor : controller.CeilingLifted ? FanState.CeilingLifted : controller.TargetMissed ? FanState.TargetMissed : FanState.Holding;
            }
            catch (Exception error)
            {
                log($"Fan control error: {error.Message}");
                errors.Add(now);
                errors.RemoveAll(at => now - at > Window);
                if (errors.Count >= ErrorsAllowed && !failed)
                {
                    failed = true;
                    State = FanState.Failed;
                    log("Too many errors: the fans stay in Auto until a mode is selected again.");
                }
                if (controlling) RestoreAuto();
            }
        }

        private void WatchSensor(double? power, double seconds, bool slept)
        {
            bool before = watch.Stuck;
            if (slept && !before) watch.Forget();
            watch.Step(Last.Cpu, power, seconds, limit);
            if (watch.Stuck && !before) log($"The CPU temperature stays at {watch.Value} °C while the CPU power goes from {watch.Lowest:0.0} to {watch.Highest:0.0} W: its sensor looks stuck. Faster fans until it moves.");
            else if (before && !watch.Stuck) log($"The CPU temperature moves again: {Last.Cpu} °C.");
        }

        /// <summary>Returns false when there is no valid temperature to work with.</summary>
        private bool ReadSensors(DateTime now)
        {
            int cpu = 0, gpu = 0, chassis = 0, cpuFan = Last.CpuFan, gpuFan = Last.GpuFan;
            try
            {
                cpu = laptop.ReadSensor(Sensor.CpuTemp);
                gpu = laptop.ReadSensor(Sensor.GpuTemp);
                cpuFan = laptop.ReadSensor(Sensor.CpuFan);
                gpuFan = laptop.ReadSensor(Sensor.GpuFan);
            }
            catch (Exception error) when (badReads < BadReadsAllowed) { log($"Sensor error: {error.Message}"); }
            catch (Exception) { }

            // Apart from the others: without it, nothing changes for the fans.
            try { chassis = laptop.ReadSensor(Sensor.ChassisTemp); }
            catch (Exception) { }

            if (!Valid(cpu))
            {
                goodReads = 0;
                if (++badReads < BadReadsAllowed) return false;
                if (!lostSensor) log("The CPU temperature cannot be read: fans to Auto.");
                lostSensor = true;
                State = FanState.NoSensor;
                Last = new Reading { CpuFan = cpuFan, GpuFan = gpuFan };
                if (controlling) RestoreAuto();
                return false;
            }
            badReads = 0;
            goodReads++;

            // The GPU sensor returns 0 for a moment now and then.
            if (Valid(gpu)) { lastGpu = gpu; lastGpuAt = now; }
            else if (now - lastGpuAt > GpuHold) lastGpu = 0;
            Last = new Reading { Cpu = cpu, Gpu = lastGpu, CpuFan = cpuFan, GpuFan = gpuFan, Chassis = Valid(chassis) ? chassis : 0 };

            if (lostSensor && goodReads < GoodReadsNeeded) return false;
            if (lostSensor) log("The CPU temperature can be read again.");
            lostSensor = false;
            return true;
        }

        private static bool Valid(int temperature) => temperature >= 10 && temperature <= 115;

        private void TakeControl(int boost, DateTime now)
        {
            controlling = true;     // set first: if anything below fails, the fans must go back to Auto
            laptop.SetBoost(boost, true);
            FanMode mode = laptop.ReadFanMode();
            if (mode != FanMode.Custom) throw new InvalidOperationException($"The fans did not change to Custom (they are in {mode}).");
            lastCheck = now;
            log($"Fans under control, boost {boost} %.");
        }

        /// <summary>Another program, an Acer mode change or sleep may have taken the fans back.</summary>
        private bool StillInControl(DateTime now, bool slept)
        {
            lastCheck = now;
            FanMode mode = laptop.ReadFanMode();
            if (mode == FanMode.Custom) return true;

            controlling = false;
            if (slept) { log("The fans were reset during sleep: taking control again."); return true; }
            TimesTaken++;
            TakenByCharger = now - chargerAt < WatchTime;
            if (TakenByCharger)
            {
                log("The laptop reset the fans because of the charger: taking control again.");
                return true;
            }
            retakes.Add(now);
            retakes.RemoveAll(at => now - at > Window);
            log($"Something changed the fans to {mode} ({retakes.Count} of {RetakesAllowed}).");
            if (retakes.Count < RetakesAllowed) return true;

            handedOver = true;      // do not force Auto here: the other program is in charge now
            State = FanState.HandedOver;
            log("Another program controls the fans: Anemos stops until a mode is selected again.");
            return false;
        }

        /// <summary>Gives the fans back to the firmware and checks it. Returns false if it could not be confirmed.</summary>
        public bool RestoreAuto()
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    laptop.SetAuto();
                    wait(500);
                    if (laptop.ReadFanMode() == FanMode.Auto)
                    {
                        controlling = false;
                        sent = -1;
                        log("Fans in Auto.");
                        return true;
                    }
                }
                catch (Exception error) { log($"Fans to Auto, attempt {attempt}: {error.Message}"); }
                wait(1000);
            }
            log("ERROR: the fans could not be confirmed in Auto.");
            return false;
        }
    }
}
