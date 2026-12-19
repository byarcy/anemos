using System;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// What Anemos leaves when it ends: the laptop's own fans, Acer's Balanced, no GPU clock limit and <see cref="PowerLimits.Safe"/>. Anemos does it by itself
    /// when it closes. This class does it when Anemos could not.
    /// </summary>
    internal static class SafeSettings
    {
        /// <summary>Every step is tried, also when one of them fails. True when all of them were confirmed.</summary>
        /// <param name="gpuLimited">An earlier run set a GPU clock limit. Without one the GPU is left alone, because asking would wake it.</param>
        public static bool Set(ILaptop laptop, IPowerControl power, IGpuClock gpu, bool gpuLimited, Action gpuFree, Action<string> log, Action<int> wait)
        {
            bool Try(string what, Func<string> step)
            {
                string problem;
                try { problem = step(); }
                catch (Exception error) { problem = error.Message; }
                if (problem != null) log($"{what}: {problem}");
                return problem == null;
            }

            // The fans first: a slow laptop needs time for the rest.
            bool done = new FanLoop(laptop, log, wait).RestoreAuto();
            done &= Try("Laptop mode", () => { laptop.SetLaptopMode(LaptopMode.Balanced); return null; });
            var blink = new BlinkPause();
            blink.Start();
            if (gpuLimited)
                done &= Try("GPU clock limit", () =>
                {
                    var result = gpu.Reset();
                    if (!result.Ok) return result.Error;
                    gpuFree();
                    return null;
                });
            done &= Try("CPU limits", () =>
            {
                var result = power.Apply(null, () =>
                {
                    int left = (int)Math.Ceiling(blink.Left.TotalMilliseconds);
                    if (left > 0) wait(left);
                    return PowerLimits.Safe;
                }, () => { });
                if (result.Ok) log($"Safe CPU limits: {result.Active.Describe()}.");
                return result.Ok ? null : result.Error;
            });
            return done;
        }
    }
}
