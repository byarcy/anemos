using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Anemos.Setup;

namespace Anemos.Tests
{
    /// <summary>
    /// Only one process changes the laptop, and other programs cannot pretend to be it. The tests have no administrator rights, so the user who runs them takes
    /// the place of the administrators.
    /// </summary>
    public static class RunLockTests
    {
        private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User;

        private static string NewPath(string name) => Path.Combine(Path.GetTempPath(), $"anemos-{name}-{Guid.NewGuid():N}");

        public static void OnlyOneHasTheLock()
        {
            string path = NewPath("lock");
            RunLock Take(int ms = 0) => RunLock.Take(path, Me, TimeSpan.FromMilliseconds(ms));
            Check.That(!RunLock.IsTaken(path), "nobody has it");
            using (var first = Take())
            {
                Check.That(first != null && RunLock.IsTaken(path), "the first one gets it");
                Check.That(Take() == null && Take(200) == null, "and the second one does not");
                var rules = File.GetAccessControl(path).GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                Check.That(rules.Count == 1 && rules[0].IdentityReference.Equals(Me), "nobody else can open the file");
            }
            Check.That(!RunLock.IsTaken(path) && !File.Exists(path), "nothing is left at the end");

            var last = Take();
            var end = Task.Run(() => { Thread.Sleep(300); last.Dispose(); });
            using (var next = Take(10000)) Check.That(next != null, "who waits gets it when the last one ends");
            end.Wait();

            File.WriteAllText(path, "");        // the laptop lost its power
            Check.That(!RunLock.IsTaken(path), "a file that nobody has open is no lock");
            using (var after = Take()) Check.That(after != null && RunLock.IsTaken(path), "and it can be taken");
            Check.That(!File.Exists(path), "it is gone too");
        }

        public static void AnEventOfAnotherProgramIsNotUsed()
        {
            string name = "Anemos.Test." + Guid.NewGuid().ToString("N");
            var logs = new List<string>();
            EventWaitHandle Listen(SecurityIdentifier owner) => NamedEvent.Listen(name, EventResetMode.AutoReset, owner, logs.Add);
            Check.That(!NamedEvent.Send(name), "nobody listens");
            using (var mine = Listen(Me))
            using (var same = Listen(Me))
            {
                Check.That(NamedEvent.Send(name) && mine.WaitOne(0), "one copy talks to another");
                same.Set();
                Check.That(mine.WaitOne(0) && logs.Count == 0, "both have the same event");
            }
            Check.That(!NamedEvent.Send(name), "nobody listens any more");

            using (var planted = new EventWaitHandle(false, EventResetMode.AutoReset, name))
            using (var safe = Listen(SafeFolder.Users))         // this event belongs to somebody else
            {
                planted.Set();
                Check.That(!safe.WaitOne(0) && logs.Count == 1, "its orders do not arrive");
            }
            using (new Mutex(false, name))
            using (var safe = Listen(Me))
                Check.That(!safe.WaitOne(0) && logs.Count == 2 && !NamedEvent.Send(name), "the name is not even an event");
        }

        public static void TheOpenCopyIsAskedBeforeTheLock()
        {
            using (var closing = new ManualResetEvent(false))
            {
                int asked = 0;
                bool Ask(bool taken, bool heard, Action meanwhile = null) => Program.OpenCopyShows(closing, () => taken, () => { asked++; meanwhile?.Invoke(); return heard; });
                Check.That(Ask(true, true) && asked == 1, "the open copy shows its window");
                Check.That(!Ask(false, true) && asked == 1, "nobody has the lock, so this copy opens");
                Check.That(!Ask(true, false) && asked == 2, "the guard or the hardware test has the lock");
                Check.That(!Ask(true, true, () => closing.Set()) && asked == 3, "the other copy closes in this moment, so this one opens after it");
                Check.That(!Ask(true, true) && asked == 3, "the other copy was already closing");
            }
        }

        /// <summary>The files are still in use when the command starts, as those of Anemos when it is removed.</summary>
        public static void TheRemovalWaitsForTheFiles()
        {
            string folder = Directory.CreateDirectory(NewPath("remove with a space")).FullName, one = Path.Combine(folder, "one.exe"), two = Path.Combine(folder, "two.dll");
            File.WriteAllText(one, "");
            File.WriteAllText(two, "");
            using (var held = new FileStream(one, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var command = Installer.RemoveLater(folder, one, two, Path.Combine(folder, "missing.txt")))
            {
                Thread.Sleep(3500);
                Check.That(File.Exists(one) && !File.Exists(two) && !command.HasExited, "it tries again while a file is in use");
                held.Dispose();
                Check.That(command.WaitForExit(20000) && !Directory.Exists(folder), "everything is gone");
            }
        }

        public static void TheRemovalKeepsOtherFiles()
        {
            string folder = Directory.CreateDirectory(NewPath("keep")).FullName, ours = Path.Combine(folder, "ours.exe"), other = Path.Combine(folder, "other.txt");
            File.WriteAllText(ours, "");
            File.WriteAllText(other, "of the user");
            try
            {
                using (var command = Installer.RemoveLater(folder, ours))
                {
                    for (int i = 0; i < 100 && File.Exists(ours); i++) Thread.Sleep(100);
                    Thread.Sleep(1500);
                    Check.That(!File.Exists(ours) && File.ReadAllText(other) == "of the user", "only the files of Anemos go");
                    if (!command.HasExited) command.Kill();
                }
            }
            finally { Directory.Delete(folder, true); }
        }

        public static void ACopyThatRunsIsFoundByItsPlace()
        {
            string folder = Directory.CreateDirectory(NewPath("copy")).FullName, name = "anemos-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe", copy = Path.Combine(folder, name);
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), copy);
            try
            {
                Check.That(!Installer.Runs(copy), "not started");
                using (var process = Process.Start(new ProcessStartInfo(copy, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                {
                    try
                    {
                        for (int i = 0; i < 50 && !Installer.Runs(copy); i++) Thread.Sleep(100);
                        Check.That(Installer.Runs(copy.ToUpperInvariant()), "it runs");
                        Check.That(!Installer.Runs(Path.Combine(Path.GetTempPath(), name)), "one with the same name in another folder does not count");
                    }
                    finally { process.Kill(); process.WaitForExit(); }
                }
                Check.That(!Installer.Runs(copy), "it ended");
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>The guard helps when a hardware test fails or is killed.</summary>
        public static void AHardwareTestLeavesAMarkUntilItPasses()
        {
            string path = NewPath("mark");
            var mark = new RunMark(path);
            var watched = new List<bool>();
            RunMark.State during = default;
            bool Test(bool passes) => HardwareTest.Marked(mark, watched.Add, () => { during = mark.Read().State; return passes; });
            string Watched() { string all = string.Join(" ", watched); watched.Clear(); return all; }
            try
            {
                Check.That(Test(true) && mark.Read() == null && Watched() == "True False", "it passes: nothing is left");
                Check.Equal(RunMark.State.Closing, during, "killed here, the guard sets the safe values and says nothing");
                Check.That(!Test(false) && mark.Read().State == RunMark.State.Closing && Watched() == "True", "it fails: the guard has work");
                mark.Delete();
                Check.Throws<InvalidOperationException>(() => HardwareTest.Marked(mark, watched.Add, () => throw new InvalidOperationException("too hot")), "it stops");
                Check.That(mark.Read().State == RunMark.State.Closing && Watched() == "True", "it stops: the guard has work");

                mark.Write(new RunMark.Left { State = RunMark.State.MadeSafe, Boot = 1790000000, SignIn = "7" });
                Check.That(Test(true) && mark.Read().State == RunMark.State.MadeSafe && mark.Read().Boot == 1790000000 && mark.Read().SignIn == "7", "the mark of an earlier failure comes back");
                Check.That(during == RunMark.State.Running && !Test(false) && mark.Read().Unexpected, "and its question is not lost");
            }
            finally { File.Delete(path); }
        }
    }
}
