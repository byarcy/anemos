using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Input;
using Shortcut = Anemos.Config.Shortcut;

namespace Anemos.Hardware
{
    /// <summary>Hears one shortcut in every program, through Windows and without a keyboard hook. Create it on a thread that handles window messages.</summary>
    internal sealed class Hotkey : NativeWindow, IDisposable
    {
        private const int HotkeyMessage = 0x0312, Id = 1;
        private const uint NoRepeat = 0x4000;
        private Shortcut current;

        public Hotkey() => CreateHandle(new CreateParams());

        public event Action Pressed;

        /// <summary>Returns false when another program has those keys. The ones before stay then.</summary>
        public bool Use(Shortcut shortcut)
        {
            UnregisterHotKey(Handle, Id);
            if (Register(shortcut)) { current = shortcut; return true; }
            if (current != null) Register(current);
            return false;
        }

        // The values of ModifierKeys are the ones of Windows.
        private bool Register(Shortcut shortcut) => RegisterHotKey(Handle, Id, (uint)shortcut.Modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(shortcut.Key));

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == HotkeyMessage && m.WParam == (IntPtr)Id) Pressed?.Invoke();
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            UnregisterHotKey(Handle, Id);
            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
