using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Anemos.Hardware;

namespace Anemos.Starter
{
    /// <summary>
    /// Ends the message loop when the Predator key is released. As in Anemos, Windows first says that a key without a name was pressed, and only then
    /// this looks into the messages of the keyboard, for a moment, to know which one.
    /// </summary>
    internal sealed class PredatorKey : NativeWindow, IDisposable
    {
        private const int HotkeyMessage = 0x0312, InputMessage = 0x00FF, Id = 1;
        private const uint Background = 0x100, Remove = 0x001;

        [StructLayout(LayoutKind.Sequential)]
        private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        private readonly Timer giveUp = new Timer { Interval = NamelessKeys.LongestPress };

        public PredatorKey()
        {
            CreateHandle(new CreateParams());
            giveUp.Tick += (sender, e) => Look(false);
            Hears = RegisterHotKey(Handle, Id, NamelessKeys.NoRepeat, NamelessKeys.Number);
        }

        /// <summary>False when another program has the key.</summary>
        public bool Hears { get; }

        private void Look(bool on)
        {
            giveUp.Stop();
            var keyboard = new Device { Page = 1, Usage = 6, Flags = on ? Background : Remove, Window = on ? Handle : IntPtr.Zero };
            RegisterRawInputDevices(new[] { keyboard }, 1, (uint)Marshal.SizeOf(typeof(Device)));
            if (on) giveUp.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == HotkeyMessage) Look(true);
            else if (m.Msg == InputMessage && NamelessKeys.Find(NamelessKeys.Read(m.LParam), NamelessKeys.HeaderSize) is NamelessKey key)
            {
                Look(false);
                if (key == NamelessKey.Predator) Application.ExitThread();
            }
            base.WndProc(ref m);
        }

        /// <summary>Windows takes the key back with the window, so that Anemos can have it.</summary>
        public void Dispose()
        {
            giveUp.Dispose();
            DestroyHandle();
        }
    }
}
