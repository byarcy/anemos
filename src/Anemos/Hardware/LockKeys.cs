using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Anemos.Hardware
{
    /// <summary>
    /// Knows when Caps Lock and Num Lock change, from the indicator lights of the laptop's own keyboard. It asks for them several times per second:
    /// Windows announces no change, and a list of the pressed keys would say much more than Anemos needs. Windows keeps these lights
    /// the same on every keyboard. It opens the keyboard without any right to read keys or to write.
    /// </summary>
    internal sealed class LockKeys : IDisposable
    {
        internal const int Num = 2, Caps = 4;
        private const int Every = 150;
        private const uint AskIndicators = 0x000B0040, NameOfDevice = 0x20000007, KeyboardType = 1, ShareAll = 3, OpenExisting = 3;
        private static readonly IntPtr Invalid = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        private struct Listed { public IntPtr Device; public uint Type; }

        [DllImport("user32.dll")]
        private static extern uint GetRawInputDeviceList([Out] Listed[] list, ref uint count, uint size);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode)]
        private static extern uint GetRawInputDeviceInfo(IntPtr device, uint what, StringBuilder text, ref uint size);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(IntPtr file, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int done, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr file);

        private readonly Func<int?> read;
        private readonly Action<string> log;
        private readonly object gate = new object();
        private readonly Timer timer;
        private IntPtr keyboard = Invalid;
        private int? last;
        private bool told, ended;

        /// <param name="read">The lights that are on, or null when they are not known. Only the tests give one.</param>
        public LockKeys(Action<string> log, Func<int?> read = null)
        {
            this.log = log;
            this.read = read ?? Ask;
            timer = new Timer(state => Look());
        }

        /// <summary>One of the two changed: <see cref="Caps"/> or <see cref="Num"/>, and whether it is on. Raised on another thread.</summary>
        public event Action<int, bool> Changed;

        public void Watch(bool on)
        {
            lock (gate)
            {
                if (ended) return;
                last = null;        // what changed meanwhile is no news
                timer.Change(on ? 0 : Timeout.Infinite, on ? Every : Timeout.Infinite);
            }
        }

        internal void Look()
        {
            if (!Monitor.TryEnter(gate)) return;
            try
            {
                if (ended) return;
                int? now = read();
                int changed = now == null || last == null ? 0 : now.Value ^ last.Value;
                if (now != null) last = now;
                foreach (int key in new[] { Caps, Num })
                    if ((changed & key) != 0) Changed?.Invoke(key, (now.Value & key) != 0);
            }
            catch (Exception error) { log($"ERROR with the lock keys: {error.Message}"); }
            finally { Monitor.Exit(gate); }
        }

        private int? Ask()
        {
            if (keyboard == Invalid) keyboard = Open();
            var lights = new byte[4];
            if (keyboard != Invalid && DeviceIoControl(keyboard, AskIndicators, new byte[4], 4, lights, 4, out int done, IntPtr.Zero) && done == 4)
            {
                told = false;
                return BitConverter.ToUInt16(lights, 2);
            }
            if (!told) log("The state of Caps Lock and Num Lock cannot be read now.");
            told = true;
            Close();
            return null;
        }

        /// <summary>The keyboard that is part of the laptop: it is there always, and the others may be unplugged or have no lights.</summary>
        private static IntPtr Open()
        {
            string name = Names().FirstOrDefault(n => n.IndexOf("ACPI#", StringComparison.OrdinalIgnoreCase) >= 0);
            return name == null ? Invalid : CreateFileW(name, 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        }

        private static List<string> Names()
        {
            uint count = 0, size = (uint)Marshal.SizeOf(typeof(Listed));
            GetRawInputDeviceList(null, ref count, size);
            var list = new Listed[count];
            var names = new List<string>();
            if (GetRawInputDeviceList(list, ref count, size) == uint.MaxValue) return names;
            foreach (Listed item in list.Where(i => i.Type == KeyboardType))
            {
                uint length = 512;
                var name = new StringBuilder((int)length);
                if (GetRawInputDeviceInfo(item.Device, NameOfDevice, name, ref length) != uint.MaxValue) names.Add(name.ToString());
            }
            return names;
        }

        private void Close()
        {
            if (keyboard != Invalid) CloseHandle(keyboard);
            keyboard = Invalid;
        }

        public void Dispose()
        {
            timer.Dispose();
            lock (gate) { ended = true; Close(); }
        }
    }
}
