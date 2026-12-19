using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// One CSV file per day with a line every ten seconds, to tune the modes with data of normal use. It works in its own timer and never
    /// touches the hardware: the temperatures and the speeds are the ones that the fans already use.
    /// </summary>
    public sealed class ActivityLog : IDisposable
    {
        public const int Seconds = 10, DaysKept = 30;
        private const int LinesPerWrite = 6;                // once a minute, so that the disk can rest
        private const int LinesKept = 3600 / Seconds;       // while the file cannot be written, for example because Excel has it open
        private const string Prefix = "activity-", Day = "yyyy-MM-dd";

        internal const string Header = "Time,Program,Idle (s),Mode,Laptop mode,CPU (°C),CPU highest (°C),GPU (°C),CPU fan (RPM),GPU fan (RPM),Extra speed (%),Fans," +
            "CPU load (%),CPU power (W),CPU limit (W),Held by temperature,Power source,Battery (%),Battery power (W),Screen (Hz),FPS,FPS of the slowest 1 %,System (°C),SSD (°C),GPU load (%),Memory used (GB)";

        private readonly string folder;
        private readonly Func<bool> enabled;
        private readonly Func<Surroundings> look;
        private readonly Func<int?, FrameRate> frames;
        private readonly Action<string> log;
        private readonly object readings = new object(), files = new object();
        private readonly List<KeyValuePair<DateTime, string>> waiting = new List<KeyValuePair<DateTime, string>>();

        private Timer timer;
        private Snapshot last;
        private List<Reading> seen = new List<Reading>();
        private bool held;
        private DateTime lastTick = DateTime.MinValue, cleaned = DateTime.MinValue;
        private string lastError;

        /// <param name="frames">Measures a process from now on (null: none) and returns its frame rate since the last time, or null.</param>
        public ActivityLog(string folder, Func<bool> enabled, Func<Surroundings> look, Func<int?, FrameRate> frames, Action<string> log)
        {
            this.frames = frames;
            this.folder = folder;
            this.enabled = enabled;
            this.look = look;
            this.log = log;
        }

        /// <summary>Of the game in use during the last ten seconds, or null.</summary>
        public FrameRate LastRate { get; private set; }

        public void Start() => timer = new Timer(state => Tick(DateTime.Now), null, TimeSpan.Zero, TimeSpan.FromSeconds(Seconds));

        /// <summary>Takes note of what the fans just read.</summary>
        public void Add(Snapshot snapshot)
        {
            lock (readings)
            {
                // The same reading comes again when only something else changed.
                if (snapshot.Reading.Cpu > 0 && !seen.Contains(snapshot.Reading)) seen.Add(snapshot.Reading);
                if (seen.Count > 100) seen.RemoveAt(0);
                held |= snapshot.LimitedByTemperature;
                last = snapshot;
            }
        }

        internal void Tick(DateTime now)
        {
            if (!Monitor.TryEnter(files)) return;       // the disk is slow: this moment is lost
            try
            {
                if (cleaned != now.Date) { cleaned = now.Date; DeleteOld(now); }
                if (!enabled())
                {
                    lastTick = DateTime.MinValue;
                    frames(null);
                    LastRate = null;
                    Write();
                    return;
                }
                Surroundings around = look();
                // After sleep, or at the start, the averages would not be of the last ten seconds.
                bool usual = now - lastTick < TimeSpan.FromSeconds(2 * Seconds) && now > lastTick;
                lastTick = now;
                bool gpuAwake;
                lock (readings) gpuAwake = last?.Reading.Gpu > 0;
                FrameRate rate = frames(gpuAwake ? around.Game : null);       // games use the NVIDIA GPU, and a film in full screen does not
                LastRate = rate;
                string line = Line(now, around, rate);
                if (!usual || line == null) return;
                waiting.Add(new KeyValuePair<DateTime, string>(now.Date, line));
                if (waiting.Count > LinesKept) waiting.RemoveAt(0);
                if (waiting.Count % LinesPerWrite == 0) Write();
            }
            catch (Exception error) { Report(error); }       // a timer that fails would end the program
            finally { Monitor.Exit(files); }
        }

        /// <summary>Null when nothing was read since the last line.</summary>
        private string Line(DateTime now, Surroundings around, FrameRate rate)
        {
            Snapshot s;
            List<Reading> read;
            bool limited;
            lock (readings)
            {
                s = last;
                read = seen;
                limited = held;
                last = null;
                seen = new List<Reading>();
                held = false;
            }
            if (s == null || s.Mode == null) return null;

            string Average(Func<Reading, int> value, bool zeroIsUnknown)
            {
                var values = read.Select(value).Where(v => v > 0 || !zeroIsUnknown).ToList();
                return values.Count == 0 ? "" : Number(values.Average());
            }
            var fields = new[]
            {
                now.ToString(Day + " HH:mm:ss", CultureInfo.InvariantCulture), Clean(around.Program), Number(around.IdleSeconds), s.Mode.ToString(), s.Laptop?.ToString(),
                Average(r => r.Cpu, true), read.Count == 0 ? "" : Number(read.Max(r => r.Cpu)), Average(r => r.Gpu, true),
                Average(r => r.CpuFan, false), Average(r => r.GpuFan, false), Number(s.Boost), s.Fans.ToString(),
                Number(around.Load), Number(around.CpuWatts, "0.0"), Number((double?)s.Active?[PowerLimits.Sustained]), limited ? "yes" : "no",
                around.OnBattery == null ? "" : around.OnBattery.Value ? "battery" : "charger", Number(around.BatteryPercent), Number(around.BatteryWatts, "0.0"), Number(around.ScreenHz),
                Number(rate?.Average, "0.0"), Number(rate?.Low, "0.0"),
                Average(r => r.Chassis, true), Number(around.Ssd), Number(around.GpuLoad), Number(around.MemoryGb, "0.0")
            };
            return string.Join(",", fields);
        }

        private static string Number(double? value, string format = "0") => value?.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>The name of a file can have commas, and Excel would run a text that starts like a formula.</summary>
        private static string Clean(string name) =>
            name == null ? "" : new string(name.Select(c => char.IsLetterOrDigit(c) || " ._-()".IndexOf(c) >= 0 ? c : '_').ToArray()).TrimStart('-', ' ');

        /// <summary>The lines stay in memory until their file accepts them.</summary>
        private void Write()
        {
            foreach (DateTime day in waiting.Select(line => line.Key).Distinct().ToList())
            {
                string path = FileFor(day);
                string text = string.Concat(waiting.Where(line => line.Key == day).Select(line => line.Value + Environment.NewLine));
                File.AppendAllText(path, (File.Exists(path) ? "" : Header + Environment.NewLine) + text, new UTF8Encoding(true));       // Excel needs the mark
                waiting.RemoveAll(line => line.Key == day);
                lastError = null;
            }
        }

        /// <summary>A file with other columns, from another version, stays as it is.</summary>
        private string FileFor(DateTime day)
        {
            string name = Prefix + day.ToString(Day, CultureInfo.InvariantCulture);
            for (int part = 1; ; part++)
            {
                string path = Path.Combine(folder, part == 1 ? name + ".csv" : $"{name}-{part}.csv");
                if (!File.Exists(path) || File.ReadLines(path).FirstOrDefault() == Header) return path;
            }
        }

        private void DeleteOld(DateTime now)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string path in Directory.GetFiles(folder, Prefix + "*.csv"))
            {
                string name = Path.GetFileName(path).Substring(Prefix.Length);
                if (name.Length >= Day.Length && DateTime.TryParseExact(name.Substring(0, Day.Length), Day, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day)
                    && now.Date - day > TimeSpan.FromDays(DaysKept)) File.Delete(path);
            }
        }

        private void Report(Exception error)
        {
            if (error.Message == lastError) return;
            lastError = error.Message;
            log($"Activity log: {error.Message}");
        }

        public void Dispose()
        {
            timer?.Dispose();
            lock (files)
            {
                try { Write(); }
                catch (Exception error) { Report(error); }
            }
        }
    }
}
