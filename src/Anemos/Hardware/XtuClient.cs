using System;
using System.Linq;

namespace Anemos.Hardware
{
    public sealed class XtuResult
    {
        public bool Ok { get; set; }
        public int Changes { get; set; }
        public PowerLimits Active { get; set; }
        public string Error { get; set; }

        public static XtuResult Failed(string error) => new XtuResult { Error = error };
    }

    /// <summary>The values were sent, and a reading did not find them.</summary>
    internal sealed class UnconfirmedException : Exception
    {
        public UnconfirmedException(string message) : base(message) { }
    }

    /// <summary>What XTU's service writes in its log, in order: "Proposal changes 4 control(s)", a start mark, the controls one by one, and an end mark.</summary>
    internal static class ServiceLog
    {
        /// <param name="text">What was added to the log since the change was sent.</param>
        public static bool WriteEnded(string text)
        {
            int changes = text.IndexOf("Proposal changes ", StringComparison.Ordinal);
            return changes >= 0 && text.IndexOf("SPECIAL-Write Op End Indicator", changes, StringComparison.Ordinal) >= 0;
        }
    }

    /// <summary>The steps of a change of the CPU limits, without Intel's types. Each write comes right after a question: the answer gives the values and also the moment.</summary>
    internal static class PowerSteps
    {
        public const int Attempts = 2;

        /// <param name="known">The limits that the processor had the last time they were read, or null. With them the first reading, which takes two seconds, is left out.</param>
        /// <param name="write">Writes these controls. What it returns reads them back, and throws when they are not right.</param>
        /// <param name="written">After each answer: the write is done, or there was nothing to write. The long reading comes later.</param>
        public static string Run(PowerLimits known, Func<PowerLimits> read, Func<PowerLimits> ask, Func<PowerLimits, uint[], Func<string>> write, Action written, Action<string> log, Action<int> pause)
        {
            for (int attempt = 1; ;)
            {
                bool notRead = known != null;
                var active = known ?? read();
                known = null;
                var wanted = ask();
                uint[] pending = wanted.DifferentFrom(active).ToArray();
                try
                {
                    Func<string> check = null;
                    try { if (pending.Length > 0) check = write(wanted, pending); }
                    finally { written(); }
                    if (check != null) return check();
                    if (!notRead) return "0 " + active;
                }
                catch (Exception error) when (notRead) { log($"The CPU limits were not written at once, so they are read first: {error.Message}"); }
                catch (UnconfirmedException) when (attempt++ < Attempts) { pause(3000); }
            }
        }
    }
    /// <summary>Reads or applies the CPU limits. Blocks until the worker process ends, up to 150 s.</summary>
    public interface IPowerControl
    {
        XtuResult Read();

        /// <param name="known">The limits that the processor had the last time they were read, or null to read them first. The reading after the write proves the result in both cases.</param>
        /// <param name="wanted">Asked right before each write, so it gives the newest values and can wait for a good moment.</param>
        /// <param name="written">After each answer, when the write is done or there was nothing to write.</param>
        XtuResult Apply(PowerLimits known, Func<PowerLimits> wanted, Action written);
    }

    public static class PowerControl
    {
        /// <summary>Reads first and writes what is different, without waiting for anything.</summary>
        public static XtuResult Apply(this IPowerControl power, PowerLimits wanted) => power.Apply(null, () => wanted, () => { });
    }

    internal sealed class XtuClient : IPowerControl
    {
        // One call can take 55 s to time out, and a slow change needs several.
        private const int TimeoutMs = 150000;

        private readonly bool readOnly;
        private readonly Action<string> log;

        public XtuClient(bool readOnly, Action<string> log = null)
        {
            this.readOnly = readOnly;
            this.log = log;
        }

        public XtuResult Read() => Run("read");

        public XtuResult Apply(PowerLimits known, Func<PowerLimits> wanted, Action written)
        {
            if (readOnly) return XtuResult.Failed("Read-only session: hardware writes are blocked.");
            return Run(("apply " + known).TrimEnd(), () =>
            {
                var now = wanted();
                now.Validate();
                return now.ToString();
            }, written);
        }

        /// <summary>Read-only text report for the probe.</summary>
        public static string Describe()
        {
            string line = RunWorker("describe", null, null, null, out string error);
            return line == null ? "ERROR: " + error : line.Replace(" | ", Environment.NewLine);
        }

        private XtuResult Run(string command, Func<string> reply = null, Action written = null)
        {
            string line = RunWorker(command, reply, written, log, out string error);
            if (line == null) return XtuResult.Failed(error);
            string[] parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var active = PowerLimits.Parse(parts.Skip(1));
            return active.Complete
                ? new XtuResult { Ok = true, Changes = int.Parse(parts[0]), Active = active }
                : XtuResult.Failed("XTU returned incomplete values.");
        }

        /// <summary>Runs the worker and returns its answer, or null and the reason.</summary>
        private static string RunWorker(string command, Func<string> reply, Action written, Action<string> log, out string error)
        {
            error = "Intel XTU is not installed.";
            return XtuWorker.Installed ? ChildProcess.Run($"{XtuWorker.Switch} {command}", TimeoutMs, "XTU", log, out error, reply, written) : null;
        }
    }
}
