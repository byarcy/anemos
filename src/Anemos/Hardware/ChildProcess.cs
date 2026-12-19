using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Anemos.Hardware
{
    /// <summary>
    /// Runs a part of Anemos in a short-lived process of the same executable, and gets one line back. Both sides are here.
    /// </summary>
    internal static class ChildProcess
    {
        private const string OkPrefix = "ANEMOS-OK ", ErrorPrefix = "ANEMOS-ERROR ", LogPrefix = "ANEMOS-LOG ", Question = "ANEMOS-ASK", Written = "ANEMOS-WRITTEN";

        /// <summary>The side of the child: does the work and prints its answer. It returns the exit code of the process.</summary>
        /// <param name="work">Receives a log that goes to the process that started this one.</param>
        public static int Answer(Func<Action<string>, string> work) => Answer((log, ask, written) => work(log));

        /// <param name="work">Also receives a way to ask the process that started this one for one line. It throws when that process has ended or has nothing to say.
        /// After an answer it says when the hardware was written, so that the other process can go on.</param>
        public static int Answer(Func<Action<string>, Func<string>, Action, string> work)
        {
            // Keep this channel for our own answer, whatever other libraries print.
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(TextWriter.Null);
            void Say(string prefix, string text)
            {
                try { output.WriteLine(prefix + text.Replace('\r', ' ').Replace('\n', ' ')); }
                catch (IOException) { }     // the work has to end properly also when Anemos is gone
            }
            StreamReader input = null;
            string Ask()
            {
                Say(Question, "");
                input = input ?? new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
                return input.ReadLine() ?? throw new InvalidOperationException("Anemos ended before it said what to do.");
            }
            try
            {
                Say(OkPrefix, work(text => Say(LogPrefix, text), Ask, () => Say(Written, "")));
                return 0;
            }
            catch (Exception error)
            {
                while (error.InnerException != null) error = error.InnerException;
                Say(ErrorPrefix, error.Message);
                return 1;
            }
        }

        /// <summary>Runs a child and returns its answer, or null and the reason.</summary>
        /// <param name="reply">What to say each time the child asks, or null when it never does. It runs on another thread and can wait.</param>
        /// <param name="written">The child wrote what it was told, or had nothing to write. It goes on with its checks.</param>
        public static string Run(string arguments, int timeoutMs, string what, Action<string> log, out string error, Func<string> reply = null, Action written = null)
        {
            string line = null, refused = null;
            var start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, RedirectStandardInput = reply != null
            };
            using (var process = new Process { StartInfo = start })
            {
                void Reply()
                {
                    string text = null;
                    try { text = reply(); }
                    catch (Exception problem) { refused = problem.Message; }
                    try
                    {
                        // Without an answer the child finds its input closed and ends without doing anything.
                        if (text == null) process.StandardInput.Close(); else process.StandardInput.WriteLine(text);
                    }
                    catch (Exception) { }       // the child is gone, and the code below says so
                }
                process.OutputDataReceived += (sender, e) =>
                {
                    if (e.Data == null) return;
                    if (e.Data == Question && reply != null) Task.Run(new Action(Reply));
                    else if (e.Data == Written) written?.Invoke();
                    else if (e.Data.StartsWith(LogPrefix, StringComparison.Ordinal)) log?.Invoke(e.Data.Substring(LogPrefix.Length));
                    else if (e.Data.StartsWith(OkPrefix, StringComparison.Ordinal) || e.Data.StartsWith(ErrorPrefix, StringComparison.Ordinal)) line = e.Data;
                };
                process.Start();
                process.BeginOutputReadLine();
                if (!process.WaitForExit(timeoutMs))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    error = $"{what} did not answer in time.";
                    return null;
                }
                process.WaitForExit();   // also waits for the last output line
            }
            error = null;
            if (line == null) error = $"{what} ended without an answer.";
            else if (line.StartsWith(OkPrefix, StringComparison.Ordinal)) return line.Substring(OkPrefix.Length);
            else error = refused ?? line.Substring(ErrorPrefix.Length);
            return null;
        }
    }
}
