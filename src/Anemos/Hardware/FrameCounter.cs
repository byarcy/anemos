using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Anemos.Hardware
{
    /// <summary>The frames per second of a few seconds of a game.</summary>
    public sealed class FrameRate
    {
        public double Average { get; set; }
        /// <summary>Of the slowest 1 % of the frames.</summary>
        public double Low { get; set; }
    }

    /// <summary>Collects the frames that PresentMon reports, one line of CSV for each.</summary>
    internal sealed class FrameTimes
    {
        private const double EnoughMs = 3000;

        private readonly Dictionary<string, List<double>> chains = new Dictionary<string, List<double>>();
        private int columns, time = -1, chain = -1;

        public void Add(string line)
        {
            string[] fields = line.Split(',');
            lock (chains)
            {
                if (time < 0)
                {
                    columns = fields.Length;
                    chain = Array.IndexOf(fields, "SwapChainAddress");
                    time = Array.IndexOf(fields, "MsBetweenPresents");
                    return;
                }
                int shift = fields.Length - columns;        // the first column is the name of the program, which can have commas
                if (shift < 0 || chain < 0 || !double.TryParse(fields[time + shift], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || !(ms > 0)) return;
                string key = fields[chain + shift];
                if (!chains.TryGetValue(key, out var frames)) chains[key] = frames = new List<double>();
                frames.Add(ms);
            }
        }

        /// <summary>The frame rate since the last time, or null when there are too few frames to tell.</summary>
        public FrameRate Take()
        {
            List<double> frames;
            lock (chains)
            {
                frames = chains.Values.OrderByDescending(list => list.Count).FirstOrDefault();      // a game can also draw a small second image
                chains.Clear();
            }
            if (frames == null || frames.Sum() < EnoughMs) return null;
            double slowest = frames.OrderByDescending(ms => ms).Take(Math.Max(1, frames.Count / 100)).Average();
            return new FrameRate { Average = 1000 / frames.Average(), Low = 1000 / slowest };
        }
    }

    /// <summary>
    /// Measures the frame rate of one program with Intel's PresentMon, which listens to what Windows reports and does not touch the program.
    /// It runs only while there is something to measure. Measured cost: about 0.5 % of the frames (docs/HARDWARE.md).
    /// </summary>
    internal sealed class FrameCounter : IDisposable
    {
        public const string FileName = "PresentMon.exe";
        private const string Session = "AnemosFrames";
        private const int StopMs = 5000;

        private readonly string executable;
        private readonly Action<string> log;
        private readonly object gate = new object();

        private Process capture;
        private FrameTimes times;
        private int? watched;
        private volatile string complaint;
        private string lastMessage;
        private bool disposed;

        /// <param name="folder">Where PresentMon is. Only administrators may write there, because Anemos is elevated.</param>
        public FrameCounter(string folder, Action<string> log)
        {
            executable = Path.Combine(folder, FileName);
            this.log = log;
            EndLeftOver(folder);
        }

        /// <summary>
        /// Ends a capture that stayed alone because Anemos was ended by force: PresentMon goes on without it. It only
        /// looks at the file in this folder, because other programs use PresentMon too.
        /// </summary>
        public static void EndLeftOver(string folder)
        {
            string executable = Path.Combine(folder, FileName);
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FileName)))
                using (process)
                {
                    try
                    {
                        if (string.Equals(process.MainModule.FileName, executable, StringComparison.OrdinalIgnoreCase)) End(process, executable);
                    }
                    catch (Exception error) when (error is Win32Exception || error is InvalidOperationException) { }      // it ended meanwhile, or it is not ours
                }
        }

        /// <summary>Ending the trace session of Windows is what ends PresentMon. Without that, the session would go on alone.</summary>
        private static void End(Process capture, string executable)
        {
            using (var end = Process.Start(new ProcessStartInfo(executable, $"--terminate_existing_session --session_name {Session}") { UseShellExecute = false, CreateNoWindow = true }))
                end.WaitForExit(StopMs);
            if (!capture.WaitForExit(StopMs)) capture.Kill();
        }

        /// <summary>
        /// Returns the frame rate since the last call for the same process, or null. A new process is measured from now on, and null stops the
        /// measurement. A process that cannot be measured is not tried again.
        /// </summary>
        public FrameRate Measure(int? process)
        {
            lock (gate)
            {
                if (disposed) return null;
                try
                {
                    if (process != watched)
                    {
                        Stop();
                        watched = process;
                        if (process != null) Start(process.Value);
                        return null;
                    }
                    if (capture == null) return null;
                    if (!capture.HasExited) return times.Take();
                    if (capture.ExitCode != 0) Report($"PresentMon ended (code {capture.ExitCode}). {complaint}");
                    Stop();
                }
                catch (Exception error) when (error is Win32Exception || error is InvalidOperationException || error is IOException)
                {
                    Report(error.Message);
                    Forget();
                }
                return null;
            }
        }

        private void Start(int process)
        {
            if (!File.Exists(executable))
            {
                Report($"{FileName} is not next to Anemos.");
                return;
            }
            var collected = times = new FrameTimes();
            complaint = null;
            capture = new Process
            {
                // The same light capture whose cost was measured: no GPU, input or display tracking.
                StartInfo = new ProcessStartInfo(executable, $"--process_id {process} --output_stdout --no_console_stats --no_track_gpu --no_track_input --no_track_display " +
                    $"--terminate_on_proc_exit --session_name {Session} --stop_existing_session")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                }
            };
            capture.OutputDataReceived += (sender, e) => { if (e.Data != null) collected.Add(e.Data); };
            capture.ErrorDataReceived += (sender, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) complaint = e.Data.Trim(); };
            capture.Start();
            capture.BeginOutputReadLine();
            capture.BeginErrorReadLine();
        }

        private void Stop()
        {
            if (capture == null) return;
            try { if (!capture.HasExited) End(capture, executable); }
            finally { Forget(); }
        }

        private void Forget()
        {
            capture?.Dispose();
            capture = null;
            times = null;
        }

        private void Report(string message)
        {
            if (message == lastMessage) return;
            lastMessage = message;
            log($"Frame rates are not measured: {message}");
        }

        public void Dispose()
        {
            Measure(null);
            lock (gate) disposed = true;
        }
    }
}
