using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Anemos.Hardware
{
    /// <summary>
    /// Hears the laptop's mode key, which is a HID device of its own and not a keyboard key (docs/HARDWARE.md).
    /// It only listens: it needs neither Acer's programs nor a keyboard hook, and it never receives what is typed.
    /// Create it on a thread that handles window messages; the event is raised there.
    /// </summary>
    internal sealed class ModeKey : NativeWindow, IDisposable
    {
        private const ushort Page = 0x0088, Usage = 0x01;
        private const int InputMessage = 0x00FF;
        private const uint Background = 0x100, Remove = 0x001, ReadInput = 0x10000003, HidInput = 2;
        private static readonly int HeaderSize = 8 + 2 * IntPtr.Size;

        [StructLayout(LayoutKind.Sequential)]
        private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Window; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint headerSize);

        private readonly Action<string> log;

        public ModeKey(Action<string> log)
        {
            this.log = log;
            CreateHandle(new CreateParams());
            if (!Register(Background, Handle)) log($"The mode key is not available: {new Win32Exception(Marshal.GetLastWin32Error()).Message}.");
        }

        public event Action Pressed;

        private static bool Register(uint flags, IntPtr window)
        {
            var device = new Device { Page = Page, Usage = Usage, Flags = flags, Window = window };
            return RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(Device)));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == InputMessage)
            {
                try { for (int presses = CountPresses(Read(m.LParam), HeaderSize); presses > 0; presses--) Pressed?.Invoke(); }
                catch (Exception error) { log($"ERROR with the mode key: {error.Message}"); }
            }
            base.WndProc(ref m);
        }

        private static byte[] Read(IntPtr input)
        {
            uint size = 0;
            GetRawInputData(input, ReadInput, null, ref size, (uint)HeaderSize);
            var data = new byte[size];
            return size > 0 && GetRawInputData(input, ReadInput, data, ref size, (uint)HeaderSize) == data.Length ? data : new byte[0];
        }

        /// <summary>The laptop sends 04 85 FF once for every press. Other values of the same device are other keys.</summary>
        public static int CountPresses(byte[] input, int header)
        {
            if (input.Length < header + 8 || BitConverter.ToUInt32(input, 0) != HidInput) return 0;
            long length = BitConverter.ToUInt32(input, header), reports = BitConverter.ToUInt32(input, header + 4);
            int presses = 0;
            for (long i = 0, at = header + 8; length >= 2 && i < reports && at + length <= input.Length; i++, at += length)
                if (input[at] == 0x04 && input[at + 1] == 0x85) presses++;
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
