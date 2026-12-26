using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Intel.Overclocking.SDK.Tuning;

namespace Anemos.Hardware
{
    /// <summary>
    /// Talks to Intel XTU inside a short-lived process: "--xtu-worker" with "read", "describe" (for the probe) or "apply". "apply" takes the limits that the
    /// processor has, if they are known, and asks for the new ones right before it writes. "restart" is for a service that hangs (<see cref="XtuRestart"/>).
    /// Calls can hang for 55 s and leave a channel that never works again, and only a new process fixes that.
    /// The steps and their traps are in docs/HARDWARE.md.
    /// </summary>
    internal static class XtuWorker
    {
        public const string Switch = "--xtu-worker";

        private static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Intel\Intel(R) Extreme Tuning Utility");

        public static readonly string ClientFolder = Path.Combine(Folder, "Client"), ServiceProgram = Path.Combine(Folder, @"Service\XtuService.exe");

        private static readonly string LogFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Intel\Intel Extreme Tuning Utility\Logs");

        public static bool Installed => File.Exists(Path.Combine(ClientFolder, "ProfilesApi.dll"));

        public static string Version => Installed ? System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(ClientFolder, "ProfilesApi.dll")).FileVersion : null;

        public static int Run(string[] arguments) => ChildProcess.Answer((log, ask, written) =>
        {
            if (!Installed) throw new FileNotFoundException("Intel XTU is not installed.");
            string command = arguments.FirstOrDefault();
            if (command == "restart") return XtuRestart.CloseAndStart();
            var known = command == "apply" && arguments.Length > 1 ? PowerLimits.Parse(arguments.Skip(1)) : null;
            if (known != null && !known.Complete) throw new ArgumentException("Incomplete power limits.");
            if (command != "read" && command != "describe" && command != "apply") throw new ArgumentException("Expected 'read', 'describe', 'apply' or 'restart'.");

            // Intel's libraries look for their files in the current folder and in their own.
            Environment.CurrentDirectory = ClientFolder;
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                string path = Path.Combine(ClientFolder, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            };
            return Execute(command, known, log, ask, written);
        });

        // Not inlined: Intel's types must not be needed before AssemblyResolve is in place.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string Execute(string command, PowerLimits known, Action<string> log, Func<string> ask, Action written)
        {
            // ProfilesApi starts the XTU service and prepares the client libraries.
            var api = new ProfilesApi.XtuProfiles();
            if (!api.Initialize()) throw new InvalidOperationException("XTU could not be initialized.");
            try
            {
                var library = TuningLibrary.Instance;
#pragma warning disable CS0618   // marked obsolete by Intel, but it is the call verified on this laptop
                if (!library.InitializeCheck()) throw new InvalidOperationException("XTU's tuning library could not be initialized.");
#pragma warning restore CS0618
                // GetControl is only reachable through the interface, after the list has been loaded once.
                ITuningLibrary tuning = library;
                tuning.GetAvailableControls();
                if (command == "describe") return Describe(tuning);
                if (command == "read") return "0 " + ReadActive(tuning);

                PowerLimits Ask()
                {
                    var wanted = PowerLimits.Parse(ask().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
                    wanted.Validate();
                    return wanted;
                }
                return PowerSteps.Run(known, () => ReadActive(tuning), Ask, (wanted, pending) => Write(tuning, wanted, pending, written), written, log, Thread.Sleep);
            }
            finally
            {
                try { api.Uninitilize(); } catch (Exception) { }
            }
        }

        private static Func<string> Write(ITuningLibrary tuning, PowerLimits wanted, uint[] pending, Action written)
        {
            string serviceLog = NewestLog();
            int linesBefore = serviceLog == null ? 0 : ReadLines(serviceLog).Count;

            // The same two steps as XTU's window: propose the values, then apply them.
            try
            {
                var proposals = pending.Select(id => new ClientTuningProposal { Id = id, Value = wanted[id] }).ToList();
                var proposed = tuning.ProposeChange(proposals, out _, out bool needsRestart, false, false);
                if (!(bool)proposed) throw new InvalidOperationException($"XTU rejected the values ({proposed.GeneralCode}).");
                if (needsRestart) throw new InvalidOperationException("XTU asks for a restart to apply these values, so they were not applied.");
                var applied = TellWhenWritten(serviceLog, written, () => tuning.ApplyChanges(false));
                if (!(bool)applied) throw new InvalidOperationException($"XTU did not apply the values ({applied.GeneralCode}).");
            }
            catch (Exception)
            {
                try { tuning.DiscardChanges(); } catch (Exception) { }
                throw;
            }

            return () => Check(tuning, wanted, serviceLog, linesBefore);
        }

        /// <summary>ApplyChanges writes in 0.2 s, but it comes back two seconds later, because it reads everything again. XTU's service log tells when the write itself ended.</summary>
        private static T TellWhenWritten<T>(string serviceLog, Action written, Func<T> apply)
        {
            long start = 0;
            if (serviceLog != null) using (var log = Open(serviceLog)) start = log.Length;
            using (var back = new ManualResetEventSlim())
            {
                var watching = serviceLog == null ? Task.CompletedTask : Task.Run(() =>
                {
                    while (!back.Wait(20))
                    {
                        if (!ServiceLog.WriteEnded(ReadFrom(serviceLog, start))) continue;
                        written();
                        return;
                    }
                });
                try { return apply(); }
                finally
                {
                    back.Set();
                    try { watching.Wait(1000); } catch (AggregateException) { }     // the log could not be read: the end of ApplyChanges tells it too
                }
            }
        }

        /// <summary>The log of the last start of XTU's service, or null.</summary>
        public static string NewestLog() => Directory.GetFiles(LogFolder, "XtuCore.*.log").OrderBy(Path.GetFileName, StringComparer.Ordinal).LastOrDefault();

        /// <summary>Empty when there is no log.</summary>
        public static string ReadLog(string path) => path == null ? "" : ReadFrom(path, 0);

        private static string ReadFrom(string path, long start)
        {
            using (var log = Open(path))
            {
                log.Seek(start, SeekOrigin.Begin);
                return new StreamReader(log).ReadToEnd();
            }
        }

        private static FileStream Open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        /// <summary>"Success" is not proof: check XTU's service log and read the values back.</summary>
        private static string Check(ITuningLibrary tuning, PowerLimits wanted, string serviceLog, int linesBefore)
        {
            int changes = serviceLog == null ? 0 : CountChanges(serviceLog, linesBefore);
            var active = ReadActive(tuning);
            uint[] wrong = wanted.DifferentFrom(active).ToArray();
            if (changes == 0 || wrong.Length > 0)
                throw new UnconfirmedException($"Not confirmed. Changes in XTU's log: {changes}. Wrong controls: {string.Join(", ", wrong)}. Active: {active.Describe()}.");
            return $"{changes} {active}";
        }

        /// <summary>Names, ranges and current values, for the probe report.</summary>
        private static string Describe(ITuningLibrary tuning)
        {
            tuning.RefreshActiveValuesFromHardwareAccess(false);
            return string.Join(" | ", PowerLimits.Ids.Select(id =>
            {
                var c = tuning.GetControl(id);
                if (c == null) return $"{id}: not available";
                var values = c.SupportedValues ?? new List<decimal>();
                string range = values.Count == 0 ? "no list" : values.Count <= 60 ? string.Join(",", values) : $"{values.Min()} to {values.Max()}, {values.Count} values";
                return $"{id} {c.Name}: active {c.ActiveValue} {c.Units}, default {c.DefaultValue}, restart {c.RequiresReboot}, read-only {c.ReadOnly}, accepts {range}";
            }));
        }

        private static PowerLimits ReadActive(ITuningLibrary tuning)
        {
            tuning.RefreshActiveValuesFromHardwareAccess(false);
            var result = new PowerLimits();
            foreach (uint id in PowerLimits.Ids)
            {
                var control = tuning.GetControl(id) ?? throw new InvalidOperationException($"XTU does not offer control {id}.");
                result[id] = control.ActiveValue;
            }
            return result;
        }

        private static int CountChanges(string path, int skip)
        {
            for (int i = 0; i < 10; i++)
            {
                var match = ReadLines(path).Skip(skip).Select(line => Regex.Match(line, @"Proposal changes (\d+) control")).LastOrDefault(m => m.Success);
                if (match != null) return int.Parse(match.Groups[1].Value);
                Thread.Sleep(500);
            }
            return 0;
        }

        // The service keeps the file open for writing.
        private static List<string> ReadLines(string path)
        {
            var lines = new List<string>();
            using (var stream = Open(path))
            using (var reader = new StreamReader(stream))
                for (string line = reader.ReadLine(); line != null; line = reader.ReadLine()) lines.Add(line);
            return lines;
        }
    }
}
