using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Anemos.Hardware
{
    /// <summary>The answer of one call to the GPU clock. A reading has the graphics clock and how busy the GPU was.</summary>
    public sealed class GpuClockResult
    {
        public bool Ok { get; private set; }
        public string Error { get; private set; }
        public int Clock { get; private set; }
        public int Load { get; private set; }
        /// <summary>It did not work, but the GPU may have done it anyway: the tool did not say.</summary>
        public bool Unknown { get; private set; }

        public static GpuClockResult Done() => new GpuClockResult { Ok = true };

        public static GpuClockResult Reading(int clock, int load) => new GpuClockResult { Ok = true, Clock = clock, Load = load };

        public static GpuClockResult Failed(string error, bool unknown = false) => new GpuClockResult { Error = error, Unknown = unknown };
    }

    /// <summary>The top graphics clock of the NVIDIA GPU. Every call may wake the GPU, so the caller decides when.</summary>
    public interface IGpuClock
    {
        /// <summary>Windows says that the GPU sleeps. Asking does not wake it. False also when Windows does not say.</summary>
        bool Asleep { get; }

        /// <summary>Locks the graphics clock between the GPU's own minimum and this value.</summary>
        GpuClockResult Lock(int maxMhz);

        GpuClockResult Reset();

        /// <summary>The graphics clock now, and how busy the GPU is.</summary>
        GpuClockResult Read();
    }

    /// <summary>What the GPU clock rule of docs/SAFETY.md allows. Checked again right before every lock.</summary>
    public static class GpuClockRule
    {
        public const int MinMhz = 900, MaxMhz = 2500;
        public const string Gpu = "NVIDIA GeForce RTX 5070 Ti Laptop GPU";

        public static void Check(int maxMhz)
        {
            if (maxMhz < MinMhz || maxMhz > MaxMhz) throw new ArgumentOutOfRangeException(nameof(maxMhz), $"A GPU clock limit of {maxMhz} MHz is outside {MinMhz} to {MaxMhz} MHz.");
        }
    }

    /// <summary>
    /// NVIDIA's own tool, which comes with the driver. Each call is a short child process: <c>-lgc</c> and <c>-rgc</c> are NVML's
    /// documented clock lock. Nothing else is written.
    /// </summary>
    public sealed class NvidiaSmi : IGpuClock
    {
        private const int TimeoutMs = 10000;
        private const string NoAnswer = "nvidia-smi did not answer in time.";
        private readonly string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        private readonly GpuPower power = new GpuPower();
        private readonly bool readOnly;
        private int minimum;        // the GPU's own lowest graphics clock, read once

        public NvidiaSmi(bool readOnly) => this.readOnly = readOnly;

        public bool Asleep => power.Asleep() == true;

        public GpuClockResult Lock(int maxMhz)
        {
            GpuClockRule.Check(maxMhz);
            if (readOnly) return GpuClockResult.Failed("Read-only session: hardware writes are blocked.");
            if (minimum == 0)
            {
                // Only the GPU that the rule names, and its own lowest clock as the bottom of the range.
                string name = Run("--query-gpu=name --format=csv,noheader", out string error)?.Trim();
                if (name == null) return GpuClockResult.Failed(error);
                if (name != GpuClockRule.Gpu) return GpuClockResult.Failed($"The graphics card is \"{name}\", not the {GpuClockRule.Gpu}.");
                string clocks = Run("--query-supported-clocks=gr --format=csv,noheader,nounits", out error);
                if (clocks == null) return GpuClockResult.Failed(error);
                int lowest = ParseLowest(clocks);
                if (lowest <= 0 || lowest >= GpuClockRule.MinMhz) return GpuClockResult.Failed("The lowest clock of the graphics card could not be read.");
                minimum = lowest;
            }
            string answer = Run($"-i 0 -lgc {minimum},{maxMhz}", out string failure);
            if (answer == null) return GpuClockResult.Failed(failure, failure == NoAnswer);
            return answer.Contains("GPU clocks set to") ? GpuClockResult.Done() : GpuClockResult.Failed(Shorten(answer), true);
        }

        public GpuClockResult Reset()
        {
            if (readOnly) return GpuClockResult.Failed("Read-only session: hardware writes are blocked.");
            string answer = Run("-i 0 -rgc", out string failure);
            if (answer == null) return GpuClockResult.Failed(failure);
            return Refused(answer) ? GpuClockResult.Failed(Shorten(answer)) : GpuClockResult.Done();
        }

        public GpuClockResult Read()
        {
            string answer = Run("-i 0 --query-gpu=clocks.gr,utilization.gpu --format=csv,noheader,nounits", out string failure);
            return answer == null ? GpuClockResult.Failed(failure) : ParseReading(answer);
        }

        /// <summary>The power that the GPU uses now, or null. Only a reading.</summary>
        public double? ReadWatts() => ParseWatts(Run("-i 0 --query-gpu=power.draw --format=csv,noheader,nounits", out _));

        /// <summary>"14.72", or "[N/A]" when the GPU does not say.</summary>
        internal static double? ParseWatts(string answer) =>
            double.TryParse(answer?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double watts) && watts > 0 && watts < 400 ? watts : (double?)null;

        /// <summary>"1485, 98": the clock in MHz and the load in percent. "0, 0" is a GPU that is awake but idle.</summary>
        internal static GpuClockResult ParseReading(string answer)
        {
            var parts = answer.Trim().Split(',');
            if (parts.Length == 2 && int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int clock)
                && int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int load) && load <= 100)
                return GpuClockResult.Reading(clock, load);
            return GpuClockResult.Failed($"The GPU clock could not be read: {Shorten(answer)}");
        }

        internal static int ParseLowest(string clocks)
        {
            var values = clocks.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => int.TryParse(line.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0).Where(v => v > 0).ToList();
            return values.Count == 0 ? 0 : values.Min();
        }

        internal static bool Refused(string answer) =>
            new[] { "not supported", "insufficient", "failed", "error", "unknown", "no devices" }.Any(word => answer.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

        private static string Shorten(string text)
        {
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length <= 160 ? text : text.Substring(0, 160) + "...";
        }

        /// <summary>The output, or null and the reason. A non-zero exit code is a failure.</summary>
        private string Run(string arguments, out string error)
        {
            error = null;
            if (!File.Exists(tool)) { error = "nvidia-smi is not installed: there is no NVIDIA driver."; return null; }
            var start = new ProcessStartInfo(tool, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = start })
            {
                var output = new StringBuilder();
                process.OutputDataReceived += (sender, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                process.ErrorDataReceived += (sender, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
                try { process.Start(); }
                catch (Exception failure) { error = $"nvidia-smi could not start: {failure.Message}"; return null; }
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(TimeoutMs))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    error = NoAnswer;
                    return null;
                }
                process.WaitForExit();      // also waits for the last output line
                string text;
                lock (output) text = output.ToString();
                if (process.ExitCode != 0) { error = $"nvidia-smi failed ({process.ExitCode}): {Shorten(text)}"; return null; }
                return text;
            }
        }
    }
}
