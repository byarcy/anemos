using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Anemos.Hardware
{
    /// <summary>
    /// The F keys do what is drawn on them without Fn. The keyboard of the laptop cannot do it, so Anemos asks Windows for these keys, without a keyboard
    /// hook, and does their work. Together with Ctrl, Alt or Shift they stay F keys, and with Fn they do the same as always.
    /// F9 (flight mode), F11 and F12 are left out: Windows has no public way for the first one and keeps F12 for itself, and F11 alone could only dim the keyboard.
    /// Create it on a thread that handles window messages.
    /// </summary>
    internal sealed class FnLock : NativeWindow, IDisposable
    {
        private const int HotkeyMessage = 0x0312;
        private const uint NoRepeat = 0x4000, F1 = 0x70;
        private const ushort VolumeMute = 0xAD, VolumeDown = 0xAE, VolumeUp = 0xAF, Windows = 0x5B, Control = 0x11, TouchpadToggle = 0x87;
        internal static readonly int[] Keys = { 1, 2, 3, 4, 5, 6, 7, 8, 10 };
        private static readonly int[] Repeated = { 2, 3, 5, 6 };

        private readonly Action<string> log;
        private readonly Microphone microphone;
        private readonly ScreenBrightness brightness;
        private readonly List<int> taken = new List<int>();

        public FnLock(Microphone microphone, Action<string> log)
        {
            this.microphone = microphone;
            this.log = log;
            brightness = new ScreenBrightness(log);
            brightness.Changed += level => BrightnessChanged?.Invoke(level);
            CreateHandle(new CreateParams());
        }

        /// <summary>The brightness of the screen, 0 to 100. Raised on another thread.</summary>
        public event Action<int> BrightnessChanged;

        /// <summary>The touchpad is on or off in Windows. Raised on another thread.</summary>
        public event Action<bool> TouchpadChanged;

        public bool On => taken.Count > 0;

        /// <summary>Call it on the thread of the window.</summary>
        public void Set(bool on)
        {
            if (on == On) return;
            if (!on)
            {
                foreach (int key in taken) UnregisterHotKey(Handle, key);
                taken.Clear();
                return;
            }
            taken.AddRange(Keys.Where(key => RegisterHotKey(Handle, key, Repeated.Contains(key) ? 0 : NoRepeat, F1 + (uint)key - 1)));
            if (taken.Count < Keys.Length) log($"Fn lock: another program uses {string.Join(", ", Keys.Except(taken).Select(key => "F" + key))}.");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == HotkeyMessage)
            {
                try { Do((int)m.WParam); }
                catch (Exception error) { log($"ERROR with F{(int)m.WParam}: {error.Message}"); }
            }
            base.WndProc(ref m);
        }

        private void Do(int key)
        {
            switch (key)
            {
                case 1: Send(VolumeMute); break;
                case 2: Send(VolumeDown); break;
                case 3: Send(VolumeUp); break;
                case 4: microphone.Toggle(); break;
                case 5: brightness.Change(-1); break;
                case 6: brightness.Change(1); break;
                case 7: Send(Windows, 'P'); break;
                case 8: Send(Windows, 'K'); break;
                case 10: Task.Run(() => ToggleTouchpad()); break;
            }
        }

        /// <summary>The shortcut of Windows for precision touchpads. It does not touch the switch of the laptop itself, which is Fn + F10.</summary>
        private void ToggleTouchpad()
        {
            bool? before = TouchpadOn();
            Send(Control, Windows, TouchpadToggle);
            for (int i = 0; i < 20; i++)
            {
                Thread.Sleep(50);
                if (!(TouchpadOn() is bool now) || now == before) continue;
                TouchpadChanged?.Invoke(now);
                return;
            }
            log("Windows did not change the touchpad.");
        }

        private static bool? TouchpadOn()
        {
            using (var status = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status"))
                return status?.GetValue("Enabled") is int value ? value != 0 : (bool?)null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input { public uint Type; public KeyInput Key; public long Rest; }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }

        /// <summary>Presses the keys in order and releases them in the opposite one.</summary>
        internal static void Send(params int[] keys)
        {
            const uint keyboard = 1, extended = 1, release = 2;
            Input One(int key, uint flags) => new Input { Type = keyboard, Key = new KeyInput { Key = (ushort)key, Flags = flags | (key >= VolumeMute && key <= VolumeUp || key == Windows ? extended : 0) } };
            var inputs = keys.Select(key => One(key, 0)).Concat(keys.Reverse().Select(key => One(key, release))).ToArray();
            if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input))) != inputs.Length) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        internal static int InputSize => Marshal.SizeOf(typeof(Input));

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            Set(false);
            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
