using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Anemos.Hardware
{
    /// <summary>How long nobody has typed.</summary>
    public interface IKeyboardUse
    {
        /// <summary>Since the last key, or zero while it does not listen.</summary>
        TimeSpan Unused { get; }
        void Listen(bool on);
    }

    /// <summary>
    /// Knows when a key was pressed, and never which one: Windows sends a message for each key, and Anemos does not ask for what is in it.
    /// The mouse, the touchpad and game controllers do not count. It listens only while the keyboard has to go dark by itself.
    /// The one exception are the keys without a name. Windows says that one of them was pressed, but not which one. Only then Anemos looks into the
    /// messages, until that key is released or for <see cref="NamelessKeys.LongestPress"/>, and it takes nothing from those of other keys.
    /// Create it on a thread that handles window messages. Everything else can be called from any thread.
    /// </summary>
    internal sealed class KeyboardUse : NativeWindow, IKeyboardUse, IDisposable
    {
        private const ushort Page = 0x01, Usage = 0x06;
        internal const int InputMessage = 0x00FF, ListenMessage = 0x8001;
        private const uint Background = 0x100, Remove = 0x001;
        private const int NameOfObject = 2;
        internal const int HotkeyMessage = 0x0312;
        private const int HotkeyId = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

        [DllImport("user32.dll", EntryPoint = "PostMessageW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr first, IntPtr second);

        [DllImport("user32.dll")]
        private static extern IntPtr OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseDesktop(IntPtr desktop);

        [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetUserObjectInformation(IntPtr item, int index, StringBuilder text, int size, out int needed);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private readonly Action<string> log;
        private readonly IntPtr window;
        private long lastKey;
        private readonly System.Windows.Forms.Timer giveUp = new System.Windows.Forms.Timer { Interval = NamelessKeys.LongestPress };
        private volatile bool wanted, listening;
        private bool registered, looking, hears;

        public KeyboardUse(Action<string> log)
        {
            this.log = log;
            CreateHandle(new CreateParams());
            window = Handle;
            giveUp.Tick += (sender, e) => Look(false);
        }

        /// <summary>One of the keys without a name was released. Raised on the thread of the window.</summary>
        public event Action<NamelessKey> NamelessPressed;

        /// <summary>
        /// Hears the keys without a name, or leaves them to other programs. Windows gives them all to one program, because they have the same number.
        /// Call it on the thread of the window.
        /// </summary>
        public void HearNameless(bool on)
        {
            if (on == hears) return;
            if (!on)
            {
                UnregisterHotKey(window, HotkeyId);
                hears = false;
                Look(false);
                return;
            }
            hears = RegisterHotKey(window, HotkeyId, NamelessKeys.NoRepeat, NamelessKeys.Number);
            if (!hears) log($"The Predator key and the lock of the Windows key are not available: {new Win32Exception(Marshal.GetLastWin32Error()).Message}.");
        }

        private void Look(bool on)
        {
            giveUp.Stop();
            looking = on;
            if (on) giveUp.Start();
            Change();
        }

        public TimeSpan Unused
        {
            get
            {
                if (!listening) return TimeSpan.Zero;
                // The lock screen and the questions of Windows keep the keys for themselves. There any use counts, also the mouse,
                // so that a password is never typed in the dark.
                if (!OnTheDesktop()) Used(SurroundingsReader.Unused);
                return Clock.Elapsed - TimeSpan.FromTicks(Interlocked.Read(ref lastKey));
            }
        }

        public void Listen(bool on)
        {
            if (wanted == on) return;
            wanted = on;
            PostMessage(window, ListenMessage, IntPtr.Zero, IntPtr.Zero);       // Windows wants this from the thread of the window
        }

        private void Used(TimeSpan ago)
        {
            long at = (Clock.Elapsed - ago).Ticks;
            if (at > Interlocked.Read(ref lastKey)) Interlocked.Exchange(ref lastKey, at);
        }

        private static bool Register(uint flags, IntPtr window)
        {
            var device = new Device { Page = Page, Usage = Usage, Flags = flags, Window = window };
            return RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(Device)));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == InputMessage)
            {
                Used(TimeSpan.Zero);
                if (looking && NamelessKeys.Find(NamelessKeys.Read(m.LParam), NamelessKeys.HeaderSize) is NamelessKey key)
                {
                    Look(false);
                    try { NamelessPressed?.Invoke(key); }
                    catch (Exception error) { log($"ERROR with a key of the laptop: {error.Message}"); }
                }
            }
            else if (m.Msg == HotkeyMessage && m.WParam == (IntPtr)HotkeyId) Look(true);
            else if (m.Msg == ListenMessage) Change();
            base.WndProc(ref m);
        }

        private void Change()
        {
            bool on = wanted || looking;
            if (on != registered)
            {
                bool done = on ? Register(Background, window) : Register(Remove, IntPtr.Zero);
                if (on && !done) log($"The keys are not heard, so the keyboard does not go dark by itself: {new Win32Exception(Marshal.GetLastWin32Error()).Message}.");
                registered = on && done;
            }
            bool listens = wanted && registered;
            if (listens == listening) return;
            Used(TimeSpan.Zero);
            listening = listens;
        }

        /// <summary>False on the lock screen and while Windows asks for permission.</summary>
        internal static bool OnTheDesktop()
        {
            IntPtr desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero) return false;
            try
            {
                var name = new StringBuilder(64);
                return GetUserObjectInformation(desktop, NameOfObject, name, name.Capacity * 2, out _) && name.ToString() == "Default";
            }
            finally { CloseDesktop(desktop); }
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            giveUp.Dispose();
            if (hears) UnregisterHotKey(window, HotkeyId);
            if (registered) Register(Remove, IntPtr.Zero);
            registered = listening = looking = hears = false;
            DestroyHandle();
        }
    }
}
