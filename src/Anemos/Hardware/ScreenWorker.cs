using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Anemos.Display;
using Anemos.UI;

namespace Anemos.Hardware
{
    /// <summary>
    /// Reads and changes the refresh rates of the screen inside a short-lived process: "--screen-worker rate 120". It has no window, because a window
    /// loads the graphics driver and can crash when that driver restarts (docs/HARDWARE.md). The question "Keep these rates?" is a third process.
    /// </summary>
    internal static class ScreenWorker
    {
        public const string Switch = "--screen-worker", QuestionSwitch = "--screen-question";
        private const string KeepAnswer = "Keep";

        public static int Run(string[] arguments) => ChildProcess.Answer(log => Execute(arguments.FirstOrDefault(), arguments.Skip(1).Select(int.Parse).ToArray(), log));

        /// <summary>"--screen-question 15 75": 15 s to answer, and 75 Hz is missing.</summary>
        public static int Ask(string[] arguments) => ChildProcess.Answer(log =>
        {
            Look.Use(Config.Settings.Load(Config.Settings.DefaultPath, log).Theme);
            return KeepWindow.Ask(arguments.Skip(1).Select(int.Parse).ToArray(), TimeSpan.FromSeconds(int.Parse(arguments[0])), log) ? KeepAnswer : "";
        });

        private static string Execute(string command, int[] numbers, Action<string> log)
        {
            if (command == "read")
            {
                var reader = new WindowsScreen(true, log);
                return ScreenState.Read(reader, reader.NvidiaTimings)?.ToLine() ?? "";
            }
            using (var mutex = new Mutex(true, "Anemos.Screen", out bool first))
            {
                if (!first) throw new InvalidOperationException("The screen is already being changed.");
                var screen = new WindowsScreen(false, log);
                bool done = true;
                switch (command)
                {
                    case "rate": screen.SetRate(numbers.Single()); break;
                    case "slow": if (!screen.SlowDown(numbers.Single())) screen.SetRate(numbers.Single()); break;
                    case "fast": if (!screen.SpeedUp(numbers[0], numbers[1] == 1)) screen.SetRate(numbers[0]); break;
                    case "add": done = Change(screen, log, changer => changer.Add(numbers, Question(RateChanger.QuestionTime, log)), nvidia => nvidia.Add(numbers, Question(NvidiaChanger.QuestionTime, log))); break;
                    case "remove": done = Change(screen, log, changer => changer.Remove(true), nvidia => nvidia.Remove()); break;
                    default: throw new ArgumentException("Expected 'read', 'rate', 'slow', 'fast', 'add' or 'remove'.");
                }
                GC.KeepAlive(mutex);
                return done ? "1" : "0";
            }
        }

        private static bool Change(WindowsScreen screen, Action<string> log, Func<RateChanger, bool> intel, Func<NvidiaChanger, bool> nvidia)
        {
            if (screen.ActivePanel()?.Gpu == "NVIDIA") return nvidia(new NvidiaChanger(screen, screen.NvidiaTimings(), log));
            string backups = Path.Combine(Log.Folder, "screen-backup");
            return intel(new RateChanger(screen, new UndoTask("Anemos Screen Undo"), (panel, present) => log($"Backup: {Backup.Save(backups, panel, present)}"), log));
        }

        /// <summary>If the question fails in any way, the answer is no.</summary>
        private static Func<IReadOnlyList<int>, bool> Question(TimeSpan time, Action<string> log) => missing =>
        {
            string answer = ChildProcess.Run($"{QuestionSwitch} {time.TotalSeconds} {string.Join(" ", missing)}", (int)time.TotalMilliseconds + 5000, "The question", log, out string error);
            if (error != null) log(error);
            return answer == KeepAnswer;
        };
    }

    /// <summary>The screen as the rest of Anemos uses it. Every call blocks until it is done, and throws with a text for the user.</summary>
    public interface IScreenControl
    {
        /// <summary>Null when the laptop's screen is off. It changes nothing.</summary>
        ScreenState Read();

        void SetRate(int hz);

        /// <summary>Goes down to a rate without a dark moment if that is possible.</summary>
        void SlowDown(int hz);

        /// <summary>Returns from SlowDown, with "dynamic refresh rate" if it was on before.</summary>
        void SpeedUp(int hz, bool dynamic);

        /// <summary>Adds rates and asks whether to keep them.</summary>
        /// <returns>False when nobody answered Keep, so they are gone again.</returns>
        bool Add(IEnumerable<int> rates);

        /// <returns>False when there was nothing to remove.</returns>
        bool Remove();
    }

    internal sealed class ScreenClient : IScreenControl
    {
        // Adding on the NVIDIA GPU takes about 8 s for each rate, and its question waits for 5 minutes.
        private const int ReadMs = 30000, ChangeMs = 60000, RemoveMs = 180000, AddMs = 600000;
        private readonly bool readOnly;
        private readonly Action<string> log;

        public ScreenClient(bool readOnly, Action<string> log)
        {
            this.readOnly = readOnly;
            this.log = log;
        }

        public ScreenState Read() => ScreenState.Parse(Run("read", ReadMs));

        public void SetRate(int hz) => Change($"rate {hz}", ChangeMs);

        public void SlowDown(int hz) => Change($"slow {hz}", ChangeMs);

        public void SpeedUp(int hz, bool dynamic) => Change($"fast {hz} {(dynamic ? 1 : 0)}", ChangeMs);

        public bool Add(IEnumerable<int> rates) => Change("add " + string.Join(" ", RefreshRates.Check(rates)), AddMs);

        public bool Remove() => Change("remove", RemoveMs);

        private bool Change(string command, int timeoutMs)
        {
            if (readOnly) throw new InvalidOperationException("Read-only session: changes are blocked.");
            return Run(command, timeoutMs) == "1";
        }

        private string Run(string command, int timeoutMs) =>
            ChildProcess.Run($"{ScreenWorker.Switch} {command}", timeoutMs, "The screen", text => log("Screen: " + text), out string error) ?? throw new InvalidOperationException(error);
    }
}
