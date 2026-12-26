using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;
using Anemos.Setup;

namespace Anemos.Hardware
{
    /// <summary>
    /// The service of Intel XTU can hang while it starts with Windows: it waits for an answer of Intel's platform framework that never comes. It does not get
    /// ready by itself, and it does not stop when Windows asks. Closing its process and starting it again is what helps.
    /// Anemos does it once per start of Windows, and only when the log of the service says that it never got ready. Such a service has not written anything
    /// to the processor, so nothing is left half done.
    /// </summary>
    internal sealed class XtuRestart
    {
        public const string Hangs = "Intel XTU does not answer, also after Anemos started it again. Restart Windows.";
        private const string Service = "XtuService";
        private const int StopTime = 10000, StartTime = 30000;

        private readonly string marker;
        private readonly Action<string> log;
        private readonly Func<string> readLog, restart;
        private readonly Func<long> boot;

        /// <param name="marker">The file that remembers in which start of Windows it was done.</param>
        /// <param name="readLog">Only for the tests, like the next ones: the log of the service.</param>
        /// <param name="restart">Starts the service again. Null when it is done, or the problem.</param>
        /// <param name="boot">When Windows started. See <see cref="WindowsSession"/>.</param>
        public XtuRestart(string marker, Action<string> log, Func<string> readLog = null, Func<string> restart = null, Func<long> boot = null)
        {
            this.marker = marker;
            this.log = log;
            this.readLog = readLog ?? (() => XtuWorker.ReadLog(XtuWorker.NewestLog()));
            this.restart = restart ?? XtuClient.RestartService;
            this.boot = boot ?? (() => WindowsSession.Boot);
        }

        /// <summary>After a change that failed: the same answer, or another one when the service hangs.</summary>
        public XtuResult After(XtuResult failed)
        {
            try
            {
                if (!ServiceLog.NeverReady(readLog())) return failed;
                long now = boot();
                if (File.Exists(marker) && long.TryParse(File.ReadAllText(marker), NumberStyles.None, CultureInfo.InvariantCulture, out long before) && WindowsSession.SameBoot(before, now))
                    return XtuResult.Failed(Hangs);
                // Before the restart: without this mark it could happen again and again.
                File.WriteAllText(marker, now.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                log($"It is not known whether Intel XTU hangs: {error.Message}");
                return failed;
            }
            log("Intel XTU never got ready since it started, so Anemos starts its service again.");
            string problem = restart();
            if (problem == null) return new XtuResult { Error = failed.Error, Restarted = true };
            log($"The service of Intel XTU could not be started again: {problem}");
            return failed;
        }

        /// <summary>The side of the child process. It looks at everything again, right before it closes the service.</summary>
        public static string CloseAndStart()
        {
            int id = Convert.ToInt32(Ask(service => service["ProcessId"]), CultureInfo.InvariantCulture);
            if (id == 0) throw new InvalidOperationException("The service is not running.");
            Process.EnterDebugMode();       // the service belongs to Windows, not to the user. It only counts for this short process
            using (var process = Process.GetProcessById(id))
            {
                string file = XtuWorker.NewestLog();
                string reason = WhyNot(process.MainModule.FileName, process.StartTime, file == null ? DateTime.MinValue : File.GetCreationTime(file), XtuWorker.ReadLog(file));
                if (reason != null) throw new InvalidOperationException(reason);
                process.Kill();
                if (!process.WaitForExit(StopTime)) throw new InvalidOperationException("Its process did not end.");
            }
            WaitFor("Stopped", StopTime);
            int answer = Convert.ToInt32(Ask(service => service.InvokeMethod("StartService", null)), CultureInfo.InvariantCulture);
            if (answer != 0 && answer != 10) throw new InvalidOperationException($"Windows did not start it ({answer}).");      // 10: another program already did
            WaitFor("Running", StartTime);
            return "";
        }

        /// <summary>Why this process must not be closed, or null when it is the service of XTU and hangs.</summary>
        internal static string WhyNot(string program, DateTime started, DateTime logCreated, string text)
        {
            if (!string.Equals(program, XtuWorker.ServiceProgram, StringComparison.OrdinalIgnoreCase)) return $"{program} is not the service of XTU.";
            if (logCreated < started) return "The newest log is of an earlier start.";
            return ServiceLog.NeverReady(text) ? null : "The service got ready.";
        }

        private static void WaitFor(string state, int longest)
        {
            var time = Stopwatch.StartNew();
            string now;
            while ((now = (string)Ask(service => service["State"])) != state)
            {
                if (time.ElapsedMilliseconds > longest) throw new InvalidOperationException($"Its state is {now} and not {state}.");
                Thread.Sleep(200);
            }
        }

        private static object Ask(Func<ManagementObject, object> question)
        {
            using (var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Service WHERE Name = '{Service}'"))
            using (var found = searcher.Get())
            using (var service = found.Cast<ManagementObject>().FirstOrDefault() ?? throw new InvalidOperationException("Windows does not know the service."))
                return question(service);
        }
    }
}
