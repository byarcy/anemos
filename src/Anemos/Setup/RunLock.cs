using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace Anemos.Setup
{
    /// <summary>
    /// Only one process changes the laptop at a time: Anemos, the guard or the hardware test. The lock is a file in the data folder that stays open while the
    /// process works, so only administrators can take it, and it counts for all the users of the laptop. Windows deletes the file at the end, also when the
    /// process is killed. The uninstaller does not take it: it waits until nobody has it.
    /// </summary>
    internal sealed class RunLock : IDisposable
    {
        private const int Pause = 50;
        /// <summary>Another process may look at the file in this moment.</summary>
        internal static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(200);

        private readonly FileStream file;

        private RunLock(FileStream file) => this.file = file;

        private static string DefaultPath => Path.Combine(Log.Folder, "in-use");

        /// <returns>Null when another process still has it after this time.</returns>
        public static RunLock Take(TimeSpan? longest = null) => Take(DefaultPath, SafeFolder.Administrators, longest ?? Moment);

        /// <summary>Another process has it.</summary>
        public static bool Taken => IsTaken(DefaultPath);

        /// <param name="owner">The administrators. Only the tests use another one.</param>
        internal static RunLock Take(string path, SecurityIdentifier owner, TimeSpan longest)
        {
            // Nobody else may even read it, because a program that has it open would also keep Anemos out.
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
            var watch = Stopwatch.StartNew();
            while (true)
            {
                // The file is still there when the laptop lost its power. Then it is open for nobody.
                try { return new RunLock(new FileStream(path, FileMode.OpenOrCreate, FileSystemRights.Read | FileSystemRights.Write, FileShare.None, 1, FileOptions.DeleteOnClose, security)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }     // Windows is deleting it
                if (watch.Elapsed >= longest) return null;
                Thread.Sleep(Pause);
            }
        }

        internal static bool IsTaken(string path)
        {
            if (!File.Exists(path)) return false;
            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return false; }
            catch (FileNotFoundException) { return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        public void Dispose() => file.Dispose();
    }

    /// <summary>
    /// The named events that one copy of Anemos uses to talk to another. Any program can make an event with the same name first and then give orders to Anemos,
    /// so Anemos only listens to those that belong to the administrators.
    /// </summary>
    internal static class NamedEvent
    {
        public static EventWaitHandle Listen(string name, EventResetMode mode) => Listen(name, mode, SafeFolder.Administrators, Log.Write);

        /// <param name="owner">The administrators. Only the tests use another one.</param>
        internal static EventWaitHandle Listen(string name, EventResetMode mode, SecurityIdentifier owner, Action<string> log)
        {
            var security = new EventWaitHandleSecurity();
            security.SetOwner(owner);
            security.AddAccessRule(new EventWaitHandleAccessRule(owner, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            EventWaitHandle signal = null;
            try
            {
                signal = new EventWaitHandle(false, mode, name, out bool made, security);
                if (made || owner.Equals(signal.GetAccessControl().GetOwner(typeof(SecurityIdentifier)))) return signal;
            }
            catch (UnauthorizedAccessException) { }
            catch (WaitHandleCannotBeOpenedException) { }       // the name belongs to something that is not an event
            signal?.Dispose();
            log($"Another program uses the name {name}, so Anemos does not listen to it.");
            return new EventWaitHandle(false, mode);
        }

        /// <summary>False when nobody listens.</summary>
        public static bool Send(string name)
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(name, EventWaitHandleRights.Modify, out EventWaitHandle signal)) return false;
                using (signal) return signal.Set();
            }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
