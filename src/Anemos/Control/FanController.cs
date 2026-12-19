using System;

namespace Anemos.Control
{
    /// <summary>
    /// Decides the fan boost that holds a target temperature. Pure calculation: no hardware, no clock.
    /// The rules are in docs/DESIGN.md, and the tests simulate them.
    /// </summary>
    public sealed class FanController
    {
        public const double StepSeconds = 3;
        public const int FullBoostTemp = 96;          // or 2 C above the limit of the mode, if that is higher
        public const int GpuTargetCap = 80;
        public const int GpuHotTemp = 88;             // the GPU slows down by itself to stay at 87 C

        private const double Filter = 0.1;            // per step: a time constant of about 30 s
        private const double Proportional = 3;        // % per C
        private const double Integral = 0.03;         // % per C and second
        private const double DeadBand = 1.5;          // C
        private const double UpSeconds = 6, DownSeconds = 15;
        private const double LowSeconds = 30;         // less air must be enough for this long before slowing down
        private const int CalmMargin = 6;             // C below the full boost temperature: the emergency can end
        private const double LimitSeconds = 60;       // at the thermal limit and at the noise ceiling before it is lifted
        private const int LiftedMargin = 5;           // C below the limit: the target while the ceiling is lifted
        private const int LiftedGpuTarget = 85;
        private const double MissedMargin = 3;        // C above the target
        private const double MissedSeconds = 300;

        private int target, limit, floor, ceiling;
        private bool started;
        private double error, previousError, output;
        private double sinceUp, sinceDown, lowFor, calmFor, atLimitFor, underCeilingFor, missedFor;
        private int veryHotReads;

        public FanController(int target, int limit, int floor, int ceiling) => Retarget(target, limit, floor, ceiling);

        /// <summary>Boost to send to the fans, 0-100 % in steps of 5.</summary>
        public int Boost { get; private set; }

        public bool Emergency { get; private set; }

        /// <summary>
        /// The CPU was held at its limit with the fans at the noise ceiling. Until the ceiling is enough again, the fans
        /// may pass it, but only as much as needed to keep the CPU a little below the limit.
        /// </summary>
        public bool CeilingLifted { get; private set; }

        /// <summary>The noise ceiling has not been enough for five minutes.</summary>
        public bool TargetMissed => missedFor >= MissedSeconds;

        private int Goal => CeilingLifted ? limit - LiftedMargin : target;
        private int GpuGoal => CeilingLifted ? LiftedGpuTarget : Math.Min(target, GpuTargetCap);
        private int Top => CeilingLifted ? 100 : ceiling;

        /// <summary>
        /// Changes the goal. The fans jump at once only when the base boost changes: up to the new one, or down by the
        /// difference, so the cooling that a long load needs is kept. With the same base they adapt slowly.
        /// </summary>
        public void Retarget(int newTarget, int newLimit, int newFloor, int newCeiling)
        {
            int before = Goal;
            CeilingLifted = false;
            target = newTarget;
            limit = newLimit;
            ceiling = newCeiling;
            ShiftError(before);
            atLimitFor = missedFor = 0;
            int drop = floor - newFloor;
            floor = newFloor;
            output = Limit(drop > 0 ? Math.Min(output, Math.Max(output - drop, Proportional * error)) : output);
            if (Emergency) return;
            Boost = drop > 0 ? Math.Min(Boost, Rounded(output)) : Math.Max(floor, Math.Min(Boost, ceiling));
            sinceUp = sinceDown = lowFor = 0;
        }

        /// <param name="cpu">CPU temperature, already validated.</param>
        /// <param name="gpu">GPU temperature, or 0 when unknown.</param>
        /// <param name="seconds">Time since the previous call.</param>
        public int Step(double cpu, double gpu, double seconds)
        {
            // After a pause (sleep, a slow call) one long step must not push the output to an extreme.
            double dt = Math.Max(0, Math.Min(seconds, 2 * StepSeconds));
            double raw = cpu - Goal;
            if (gpu > 0) raw = Math.Max(raw, gpu - GpuGoal);

            if (!started)
            {
                started = true;
                error = previousError = raw;
                output = Limit(Proportional * raw);
                sinceUp = UpSeconds;
                sinceDown = DownSeconds;
            }
            else
            {
                error += Filter * (raw - error);
                double steady = Math.Abs(error) < DeadBand ? 0 : error;
                output = Limit(output + Proportional * (error - previousError) + Integral * dt * steady);
                previousError = error;
                sinceUp += dt;
                sinceDown += dt;
            }

            UpdateEmergency(cpu, gpu, dt);
            UpdateCeiling(cpu, dt);
            UpdateBoost(dt);

            bool missed = Boost >= ceiling && error > MissedMargin;
            missedFor = missed ? missedFor + dt : 0;
            return Boost;
        }

        private double Limit(double value) => Math.Max(floor, Math.Min(Top, value));

        /// <summary>Keeps the filtered temperature when the goal changes.</summary>
        private void ShiftError(int previousGoal)
        {
            if (!started) return;
            error += previousGoal - Goal;
            previousError += previousGoal - Goal;
        }

        private static int Rounded(double value) => 5 * (int)Math.Round(value / 5, MidpointRounding.AwayFromZero);

        private void UpdateEmergency(double cpu, double gpu, double dt)
        {
            int full = Math.Max(FullBoostTemp, limit + 2);
            veryHotReads = cpu >= full || gpu >= GpuHotTemp ? veryHotReads + 1 : 0;
            calmFor = cpu < full - CalmMargin && gpu < GpuHotTemp - 2 ? calmFor + dt : 0;
            if (veryHotReads >= 2) Emergency = true;
            // It does not wait for the target, which can be out of reach: more air would only add noise.
            else if (Emergency && calmFor >= LowSeconds)
            {
                Emergency = false;
                Boost = Math.Min(Boost, Top);
            }
        }

        private void UpdateCeiling(double cpu, double dt)
        {
            atLimitFor = cpu >= limit - 1 && Boost >= ceiling ? atLimitFor + dt : 0;
            underCeilingFor = output <= ceiling ? underCeilingFor + dt : 0;
            int before = Goal;
            if (!CeilingLifted && ceiling < 100 && atLimitFor >= LimitSeconds) CeilingLifted = true;
            else if (CeilingLifted && underCeilingFor >= LowSeconds) CeilingLifted = false;
            else return;
            underCeilingFor = 0;
            ShiftError(before);
            output = Limit(output);
            if (!Emergency) Boost = Math.Min(Boost, Top);
        }

        private void UpdateBoost(double dt)
        {
            // Without this wait, every burst of light use would move the fans up and down.
            bool low = output <= Boost - 6 || (output <= floor + 0.5 && Boost > floor);
            lowFor = low && !Emergency ? lowFor + dt : 0;
            if (Emergency) { Boost = 100; return; }

            int wanted = Rounded(output);
            if (output >= Boost + 4 && sinceUp >= UpSeconds)
            {
                Boost = Math.Min(wanted, Boost + 10);
                sinceUp = 0;
            }
            else if (lowFor >= LowSeconds && sinceDown >= DownSeconds)
            {
                Boost = Math.Max(wanted, Boost - 5);
                sinceDown = 0;
            }
        }
    }
}
