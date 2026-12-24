using System;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;

namespace Anemos.Hardware
{
    /// <summary>
    /// The brightness of the laptop's own screen, through the interface of Windows that its own slider uses. It goes in steps of 10 % between 0 and 100,
    /// and every change is read back.
    /// </summary>
    internal sealed class ScreenBrightness
    {
        private const int Step = 10;
        private readonly Action<string> log;
        private readonly Func<int?> read;
        private readonly Action<int> write;
        private readonly object gate = new object();
        private int pending;
        private bool working;

        public ScreenBrightness(Action<string> log, Func<int?> read = null, Action<int> write = null)
        {
            this.log = log;
            this.read = read ?? Read;
            this.write = write ?? Write;
        }

        /// <summary>The brightness that was read after a change. Raised on another thread.</summary>
        public event Action<int> Changed;

        /// <summary>Returns at once. Steps that come while it works are added up.</summary>
        public void Change(int steps)
        {
            lock (gate)
            {
                pending += steps;
                if (working) return;
                working = true;
            }
            Task.Run(() => Work());
        }

        private void Work()
        {
            while (true)
            {
                int steps;
                lock (gate)
                {
                    steps = pending;
                    pending = 0;
                    if (steps == 0) { working = false; return; }
                }
                try
                {
                    if (!(read() is int now)) { log("The brightness of the screen cannot be changed now."); continue; }
                    int wanted = Next(now, steps);
                    if (wanted != now) write(wanted);
                    int? after = read();
                    for (int i = 0; i < 10 && after != wanted; i++) { Thread.Sleep(50); after = read(); }       // the screen may take a moment
                    if (after != wanted) log($"The screen brightness is {after?.ToString() ?? "unknown"} and not {wanted} %.");
                    if (after != null) Changed?.Invoke(after.Value);
                }
                catch (Exception error) { log($"The brightness of the screen could not be changed: {error.Message}"); }
            }
        }

        internal static int Next(int now, int steps)
        {
            // From 85 the next one up is 90, and the next one down is 80.
            int from = steps > 0 ? now / Step : (now + Step - 1) / Step;
            return Math.Max(0, Math.Min(100, (from + steps) * Step));
        }

        private static ManagementObject Find(string name)
        {
            using (var search = new ManagementObjectSearcher(@"root\WMI", $"SELECT * FROM {name} WHERE Active = TRUE"))
                return search.Get().Cast<ManagementObject>().FirstOrDefault();
        }

        private static int? Read()
        {
            using (var screen = Find("WmiMonitorBrightness")) return screen == null ? (int?)null : (byte)screen["CurrentBrightness"];
        }

        private static void Write(int level)
        {
            using (var screen = Find("WmiMonitorBrightnessMethods"))
            using (var values = screen.GetMethodParameters("WmiSetBrightness"))
            {
                values["Timeout"] = 1u;
                values["Brightness"] = (byte)level;
                screen.InvokeMethod("WmiSetBrightness", values, null);
            }
        }
    }
}
