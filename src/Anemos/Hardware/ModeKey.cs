using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Anemos.Hardware
{
    /// <summary>
    /// Hears the laptop's mode key and the two keys of the keyboard light, which come from a HID device of their own and are not keyboard keys (docs/HARDWARE.md).
    /// It only listens: it needs neither Acer's programs nor a keyboard hook, and it never receives what is typed.
    /// Create it on a thread that handles window messages; the event is raised there.
    /// </summary>
    internal sealed class ModeKey : NativeWindow, IDisposable
    {
        private const ushort Page = 0x0088, Usage = 0x01;
        private const int InputMessage = 0x00FF;
        private const uint Background = 0x100, Remove = 0x001, HidInput = 2;
        private const byte Mode = 0x85, Dimmer = 0x7D, Brighter = 0x7C;

        [StructLayout(LayoutKind.Sequential)]
        private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

        private readonly Action<string> log;

        public ModeKey(Action<string> log)
        {
            this.log = log;
            CreateHandle(new CreateParams());
            if (!Register(Background, Handle)) log($"The mode key is not available: {new Win32Exception(Marshal.GetLastWin32Error()).Message}.");
        }

        public event Action Pressed;

        /// <summary>The laptop has changed the keyboard light: true for brighter. It does not say how bright it is now.</summary>
        public event Action<bool> LightChanged;

        private static bool Register(uint flags, IntPtr window)
        {
            var device = new Device { Page = Page, Usage = Usage, Flags = flags, Window = window };
            return RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(Device)));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == InputMessage)
            {
                try
                {
                    byte[] input = NamelessKeys.Read(m.LParam);
                    int header = NamelessKeys.HeaderSize;
                    for (int presses = CountPresses(input, header); presses > 0; presses--) Pressed?.Invoke();
                    if (CountPresses(input, header, Dimmer) > 0) LightChanged?.Invoke(false);
                    if (CountPresses(input, header, Brighter) > 0) LightChanged?.Invoke(true);
                }
                catch (Exception error) { log($"ERROR with the mode key: {error.Message}"); }
            }
            base.WndProc(ref m);
        }

        /// <summary>The laptop sends 04 85 FF once for every press. Other values of the same device are other keys.</summary>
        public static int CountPresses(byte[] input, int header, byte key = Mode)
        {
            if (input.Length < header + 8 || BitConverter.ToUInt32(input, 0) != HidInput) return 0;
            long length = BitConverter.ToUInt32(input, header), reports = BitConverter.ToUInt32(input, header + 4);
            int presses = 0;
            for (long i = 0, at = header + 8; length >= 2 && i < reports && at + length <= input.Length; i++, at += length)
                if (input[at] == 0x04 && input[at + 1] == key) presses++;
            return presses;
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            Register(Remove, IntPtr.Zero);
            DestroyHandle();
        }
    }
}
