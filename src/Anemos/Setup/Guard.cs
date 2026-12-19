using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Setup
{
    /// <summary>
    /// A small file that says how the last run of Anemos ended. It exists while Anemos controls the laptop, and goes away when Anemos ends and leaves the
    /// safe settings behind.
    /// </summary>
    internal sealed class RunMark
    {
        public enum State
        {
            /// <summary>Anemos controls the laptop. Without Anemos: it failed, it was killed, or the laptop lost its power.</summary>
            Running,
            /// <summary>The user quit Anemos, and it is setting the safe values.</summary>
            Closing,
            /// <summary>Windows ended the session. A restart removes the CPU limits. On a sign-out the safe ones were sent, without time to read them back.</summary>
            SessionEnd,
            /// <summary>It ended and nobody asked for it, and the guard has already set the safe values.</summary>
            MadeSafe
        }

        public sealed class Left
        {
            public State State;
            /// <summary>When Windows started, in seconds. See <see cref="WindowsSession"/>.</summary>
            public long Boot;
            /// <summary>The sign-in to Windows. See <see cref="WindowsSession.SignIn"/>.</summary>
            public string SignIn = "";
            /// <summary>How often the guard could not set all the safe values.</summary>
            public int Tries;

            /// <summary>Nobody asked Anemos to end.</summary>
            public bool Unexpected => State == State.Running || State == State.MadeSafe;
        }

        private readonly string path;

        public RunMark(string path) => this.path = path;

        public static string DefaultPath => Path.Combine(Log.Folder, "running");

        /// <summary>Null when Anemos ended properly, or when there is nothing that can be read.</summary>
        public Left Read()
        {
            try
            {
                if (!File.Exists(path)) return null;
                string[] lines = File.ReadAllLines(path);
                if (lines.Length != 4 || Array.IndexOf(Enum.GetNames(typeof(State)), lines[0]) < 0) return null;
                if (!long.TryParse(lines[1], NumberStyles.None, CultureInfo.InvariantCulture, out long boot) || !int.TryParse(lines[3], NumberStyles.None, CultureInfo.InvariantCulture, out int tries)) return null;
                return new Left { State = (State)Enum.Parse(typeof(State), lines[0]), Boot = boot, SignIn = lines[2], Tries = tries };
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
        }

        /// <summary>For this start of Windows and this sign-in.</summary>
        public void Write(State state) => Write(new Left { State = state, Boot = WindowsSession.Boot, SignIn = WindowsSession.SignIn() });

        public void Write(Left left)
        {
            try { File.WriteAllLines(path, new[] { left.State.ToString(), left.Boot.ToString(CultureInfo.InvariantCulture), left.SignIn, left.Tries.ToString(CultureInfo.InvariantCulture) }); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Write($"The mark of the guard could not be written: {error.Message}"); }
        }

        public void Delete()
        {
            try { File.Delete(path); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Write($"The mark of the guard could not be deleted: {error.Message}"); }
        }
    }

    /// <summary>Tells one start of Windows, and one sign-in, from another.</summary>
    internal static class WindowsSession
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SessionInfo
        {
            public int State, SessionId, BytesIn, BytesOut, FramesIn, FramesOut, PackedIn, PackedOut;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Station;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)] public string Domain;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)] public string User;
            public long Connected, Disconnected, LastInput, SignedIn, Now;
        }

        private const int WTSSessionInfo = 24, WTSSessionInfoEx = 25, CurrentSession = -1, LockedFlag = 0, ShuttingDownMetric = 0x2000;

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
        private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr buffer);

        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

        /// <summary>When Windows started, in seconds since 1970.</summary>
        public static long Boot => new DateTimeOffset(GraphicsControl.BootTime()).ToUnixTimeSeconds();

        /// <summary>Two minutes of margin: the clock of Windows may be corrected after it starts.</summary>
        public static bool SameBoot(long one, long other) => Math.Abs(one - other) < 120;

        /// <summary>The session is ending now.</summary>
        public static bool ShuttingDown => GetSystemMetrics(ShuttingDownMetric) != 0;

        /// <summary>The screen is locked. False also when Windows does not say.</summary>
        public static bool Locked => Ask(WTSSessionInfoEx, 20, buffer => Marshal.ReadInt32(buffer, 16) == LockedFlag);

        /// <summary>
        /// The time of the sign-in. It stays the same when the screen is locked and unlocked, and when Windows cancels a restart. Empty when Windows does
        /// not say it.
        /// </summary>
        public static string SignIn() => Ask(WTSSessionInfo, Marshal.SizeOf(typeof(SessionInfo)), buffer =>
        {
            long time = ((SessionInfo)Marshal.PtrToStructure(buffer, typeof(SessionInfo))).SignedIn;
            return time <= 0 ? "" : time.ToString(CultureInfo.InvariantCulture);
        }) ?? "";

        private static T Ask<T>(int what, int needed, Func<IntPtr, T> read)
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, CurrentSession, what, out IntPtr buffer, out int bytes)) return default(T);
            try { return bytes < needed ? default(T) : read(buffer); }
            finally { WTSFreeMemory(buffer); }
        }
    }

    /// <summary>
    /// Sets the safe values when Anemos ended and could not do it: it failed, it was killed, or Windows canceled a restart. A task of Windows runs it for a
    /// moment every five minutes and when the screen is unlocked, and only while Anemos is open: Anemos turns the task on and off. It never opens Anemos.
    /// </summary>
    internal static class Guard
    {
        public const string Switch = "--guard";
        public const int MaxTries = 3;

        /// <summary>Wait: look again later. Done: nothing is left to do, so the task is turned off.</summary>
        public enum Step { Wait, SetSafe, Done }

        /// <param name="left">What the last run left, or null.</param>
        /// <param name="boot">This start of Windows. An earlier one is gone, and its CPU limits with it.</param>
        /// <param name="away">The screen is locked or the session is ending: nobody would see the notice. The unlock runs the guard again.</param>
        public static Step Decide(RunMark.Left left, long boot, bool anemosRuns, bool away)
        {
            if (anemosRuns) return Step.Wait;
            if (left == null || left.State == RunMark.State.MadeSafe || left.Tries >= MaxTries || !WindowsSession.SameBoot(left.Boot, boot)) return Step.Done;
            return away ? Step.Wait : Step.SetSafe;
        }

        /// <summary>The mark after a try, or null when nothing is left to do or to ask.</summary>
        public static RunMark.Left After(RunMark.Left left, bool safe)
        {
            if (safe && !left.Unexpected) return null;
            return new RunMark.Left { State = safe ? RunMark.State.MadeSafe : left.State, Boot = left.Boot, SignIn = left.SignIn, Tries = safe ? 0 : left.Tries + 1 };
        }

        /// <summary>What the user has to know, or null. Who quit Anemos, or signed in again, knows that it is closed.</summary>
        public static string News(RunMark.Left left, bool safe, string signIn)
        {
            if (!safe) return left.Tries + 1 < MaxTries ? null : "Anemos is closed, but some values of its last mode are still there. Restart Windows to remove them.";
            if (left.State == RunMark.State.Running) return "Anemos closed by itself. The laptop has safe values now.";
            return left.State == RunMark.State.SessionEnd && signIn.Length > 0 && left.SignIn == signIn ? "Windows did not restart, but Anemos is closed. The laptop has safe values now." : null;
        }

        public static int Run(string mutexName, string closingName)
        {
            try
            {
                var mark = new RunMark(RunMark.DefaultPath);
                Step Now(bool open) => Decide(mark.Read(), WindowsSession.Boot, open, WindowsSession.ShuttingDown || WindowsSession.Locked);
                var step = Now(IsOpen(mutexName));
                // Right after the unlock, Windows may still say that the screen is locked.
                for (int i = 0; i < 5 && step == Step.Wait && !IsOpen(mutexName); i++) { Thread.Sleep(1000); step = Now(IsOpen(mutexName)); }

                string news = null;
                if (step == Step.SetSafe)
                {
                    // It holds the same mutex as Anemos, so they never change the laptop at the same time: Anemos waits if the user opens it now.
                    using (var closing = new EventWaitHandle(false, EventResetMode.ManualReset, closingName))
                    {
                        closing.Set();
                        using (var mutex = new Mutex(true, mutexName, out bool first))
                        {
                            if (first) { news = SetSafe(mark, mark.Read()); step = Now(false); }
                            else step = Step.Wait;
                            closing.Reset();
                            if (first) mutex.ReleaseMutex();
                        }
                    }
                }
                if (step == Step.Done)
                {
                    Installer.Watch(false);
                    if (IsOpen(mutexName)) Installer.Watch(true);       // opened in this moment
                }
                if (news != null) Tell(news);
                return 0;
            }
            catch (Exception error)
            {
                Log.Write($"Guard: {error.Message}");
                return 1;
            }
        }

        private static bool IsOpen(string mutexName)
        {
            bool open = Mutex.TryOpenExisting(mutexName, out Mutex mutex);
            mutex?.Dispose();
            return open;
        }

        private static string SetSafe(RunMark mark, RunMark.Left left)
        {
            if (left == null) return null;
            Log.Write($"Guard: Anemos is closed and its last mode may still be in use ({left.State}). Setting the safe values.");
            bool safe;
            using (var laptop = new AcerWmi(false))
                safe = SafeSettings.Set(laptop, new XtuClient(false), new NvidiaSmi(false), File.Exists(GpuClockMarker), () => File.Delete(GpuClockMarker), Log.Write, Thread.Sleep);
            var after = After(left, safe);
            if (after == null) mark.Delete();
            else mark.Write(after);
            Log.Write(safe ? "Guard: the laptop has the safe values." : $"Guard: try {left.Tries + 1} of {MaxTries} was not complete.");
            return News(left, safe, WindowsSession.SignIn());
        }

        /// <summary>Written before Anemos sets a GPU clock limit and deleted when it removes it, for a run that is killed in between.</summary>
        public static string GpuClockMarker => Path.Combine(Log.Folder, "gpu-clock-limited");

        /// <summary>The same short notice as a change of mode. It takes no keyboard and no mouse, and goes away by itself.</summary>
        private static void Tell(string news)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Look.Use(Settings.Load(Settings.DefaultPath, Log.Write).Theme);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            timer.Tick += (sender, e) => app.Shutdown();
            app.Startup += (sender, e) => { new NoticeWindow().Display(news, Palette.Mode(null)); timer.Start(); };
            app.Run();
        }
    }
}
