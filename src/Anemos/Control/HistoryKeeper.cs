using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>One moment of the charts. Null means that there was no reading, as with a GPU that sleeps.</summary>
    public sealed class HistoryPoint
    {
        public DateTime Time { get; set; }
        public double? Cpu { get; set; }
        public double? Gpu { get; set; }
        public double? Chassis { get; set; }
        public double? Ssd { get; set; }
        public double? CpuLoad { get; set; }
        public double? CpuWatts { get; set; }
        public double? GpuLoad { get; set; }
        public double? MemoryGb { get; set; }
        /// <summary>The next ones are only for the power meter, see <see cref="PowerUse"/>. The files do not have them.</summary>
        public double? GpuWatts { get; set; }
        public double? BatteryWatts { get; set; }
        public int? BatteryPercent { get; set; }
        public bool? Plugged { get; set; }
    }

    /// <summary>
    /// Keeps the last day for the charts of the Activity tab. The temperatures of the laptop are the ones that the fans already use. It reads the rest
    /// every ten seconds, or every two while the charts are on the screen.
    /// </summary>
    public sealed class HistoryKeeper : IDisposable
    {
        public const int Seconds = 10, SecondsWatched = 2;
        private static readonly TimeSpan Kept = TimeSpan.FromHours(25), Fresh = TimeSpan.FromSeconds(30);

        private readonly Func<bool, Vitals> read;
        private readonly Action<string> log;
        private readonly object gate = new object();
        private readonly List<HistoryPoint> points = new List<HistoryPoint>();
        private Timer timer;
        private Reading last;
        private DateTime lastAt;
        private string lastError;
        private int busy;

        /// <param name="read">Gets whether the NVIDIA GPU is awake.</param>
        public HistoryKeeper(Func<bool, Vitals> read, Action<string> log)
        {
            this.read = read;
            this.log = log;
        }

        /// <summary>There is a new point. It comes from another thread.</summary>
        public event Action Added;

        public void Start() => timer = new Timer(state => Tick(DateTime.Now), null, TimeSpan.Zero, TimeSpan.FromSeconds(Seconds));

        /// <summary>The readings are on the screen now.</summary>
        public bool Watched { get; private set; }

        /// <summary>The readings are on the screen, or not any more.</summary>
        public void Watch(bool watched)
        {
            Watched = watched;
            timer?.Change(TimeSpan.FromSeconds(watched ? 0 : Seconds), TimeSpan.FromSeconds(watched ? SecondsWatched : Seconds));
        }

        public void Add(Snapshot snapshot)
        {
            lock (gate) { last = snapshot.Reading; lastAt = DateTime.UtcNow; }
        }

        public HistoryPoint Latest { get { lock (gate) return points.LastOrDefault(); } }

        public List<HistoryPoint> Since(DateTime start) { lock (gate) return points.Where(point => point.Time >= start).ToList(); }

        internal void Tick(DateTime now)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return;
            try
            {
                Reading reading;
                lock (gate) reading = DateTime.UtcNow - lastAt < Fresh ? last : null;
                Vitals vitals = read(reading?.Gpu > 0);
                lock (gate)
                {
                    points.RemoveAll(point => now - point.Time > Kept || point.Time > now);     // also when the clock went back
                    points.Add(new HistoryPoint
                    {
                        Time = now, Cpu = Known(reading?.Cpu), Gpu = Known(reading?.Gpu), Chassis = Known(reading?.Chassis), Ssd = vitals.Ssd,
                        CpuLoad = vitals.CpuLoad, CpuWatts = vitals.CpuWatts, GpuLoad = vitals.GpuLoad, MemoryGb = vitals.MemoryGb,
                        GpuWatts = vitals.GpuWatts, BatteryWatts = vitals.BatteryWatts, BatteryPercent = vitals.BatteryPercent, Plugged = vitals.Plugged
                    });
                }
                Added?.Invoke();
            }
            catch (Exception error)         // a timer that fails would end the program
            {
                if (error.Message != lastError) log($"Charts: {lastError = error.Message}");
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        private static double? Known(int? value) => value > 0 ? value : null;

        /// <summary>Fills the charts with what the activity log saved before this start, also by earlier versions with fewer columns.</summary>
        public void Load(string folder, DateTime now)
        {
            if (!Directory.Exists(folder)) return;
            var found = new List<HistoryPoint>();
            foreach (DateTime day in new[] { now.Date.AddDays(-1), now.Date })
                foreach (string path in Directory.GetFiles(folder, $"activity-{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}*.csv"))
                    try { found.AddRange(Parse(ReadShared(path))); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { log($"Charts: {error.Message}"); }
            lock (gate)
            {
                DateTime until = points.Count > 0 ? points[0].Time : now;
                points.InsertRange(0, found.Where(point => point.Time < until && now - point.Time <= Kept).OrderBy(point => point.Time));
            }
        }

        private static IEnumerable<string> ReadShared(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file))
                for (string line; (line = reader.ReadLine()) != null;) yield return line;
        }

        /// <summary>The columns are found by their name. A line that cannot be read is left out.</summary>
        internal static IEnumerable<HistoryPoint> Parse(IEnumerable<string> lines)
        {
            string[] names = null;
            foreach (string line in lines)
            {
                string[] fields = line.Split(',');
                if (names == null) { names = fields; continue; }
                double? Get(string name)
                {
                    int at = Array.IndexOf(names, name);
                    return at >= 0 && at < fields.Length && double.TryParse(fields[at], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : (double?)null;
                }
                if (!DateTime.TryParseExact(fields[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time)) continue;
                double? load = Get("CPU load (%)");
                yield return new HistoryPoint
                {
                    Time = time, Cpu = Get("CPU (°C)"), Gpu = Get("GPU (°C)"), Chassis = Get("System (°C)"), Ssd = Get("SSD (°C)"),
                    CpuLoad = load > 100 ? 100 : load, CpuWatts = Get("CPU power (W)"), GpuLoad = Get("GPU load (%)"), MemoryGb = Get("Memory used (GB)")
                };
            }
        }

        public void Dispose() => timer?.Dispose();
    }
}
