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
    /// Create it on a thread that handles window messages. Everything else can be called from any thread.
    /// </summary>
    internal sealed class KeyboardUse : NativeWindow, IKeyboardUse, IDisposable
    {
        private const ushort Page = 0x01, Usage = 0x06;
        internal const int InputMessage = 0x00FF, ListenMessage = 0x8001;
        private const uint Background = 0x100, Remove = 0x001;
        private const int NameOfObject = 2;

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

        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private readonly Action<string> log;
        private readonly IntPtr window;
        private long lastKey;
        private volatile bool wanted, listening;

        public KeyboardUse(Action<string> log)
        {
            this.log = log;
            CreateHandle(new CreateParams());
            window = Handle;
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
            if (m.Msg == InputMessage) Used(TimeSpan.Zero);
            else if (m.Msg == ListenMessage) Change();
            base.WndProc(ref m);
        }

        private void Change()
        {
            bool on = wanted;
            if (on == listening) return;
            Used(TimeSpan.Zero);
            bool done = on ? Register(Background, window) : Register(Remove, IntPtr.Zero);
            if (on && !done) log($"The use of the keyboard is not known, so it does not go dark by itself: {new Win32Exception(Marshal.GetLastWin32Error()).Message}.");
            listening = on && done;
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
            if (listening) Register(Remove, IntPtr.Zero);
            listening = false;
            DestroyHandle();
        }
    }
}
