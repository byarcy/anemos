using System;
using System.Management;
using System.Threading.Tasks;

namespace Anemos.Hardware
{
    /// <summary>Hears the key that turns the touchpad on and off. The laptop does it and announces it with a WMI event; the setting of Windows does not change.</summary>
    internal sealed class TouchpadKey : IDisposable
    {
        private const byte HotkeyEvent = 0x01, Key = 0x82, OnBit = 0x02;
        private readonly Action<string> log;
        private readonly object gate = new object();
        private ManagementEventWatcher watcher;
        private bool wanted;

        public TouchpadKey(Action<string> log) => this.log = log;

        /// <summary>True when the touchpad is on now. Raised on another thread.</summary>
        public event Action<bool> Changed;

        /// <summary>Returns at once: WMI may need a while to begin.</summary>
        public void Watch(bool on)
        {
            lock (gate) wanted = on;
            Task.Run(() => Apply());
        }

        private void Apply()
        {
            lock (gate)
            {
                if (wanted == (watcher != null)) return;
                if (!wanted) { Stop(); return; }
                try
                {
                    watcher = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new EventQuery("SELECT * FROM APGeEvent"));
                    watcher.EventArrived += (sender, e) =>
                    {
                        try { using (e.NewEvent) if (Read(e.NewEvent["EventDetail"] as byte[]) is bool isOn) Changed?.Invoke(isOn); }
                        catch (Exception error) { log($"ERROR with the touchpad key: {error.Message}"); }
                    };
                    watcher.Start();
                }
                catch (Exception error)
                {
                    log($"The touchpad key is not available: {error.Message}");
                    Stop();
                }
            }
        }

        /// <summary>Whether the touchpad is on, or null when the event is about something else.</summary>
        internal static bool? Read(byte[] detail) =>
            detail == null || detail.Length < 3 || detail[0] != HotkeyEvent || detail[1] != Key ? (bool?)null : (detail[2] & OnBit) != 0;

        private void Stop()
        {
            try { watcher?.Stop(); watcher?.Dispose(); }
            catch (Exception error) { log($"The touchpad key could not be left: {error.Message}"); }
            watcher = null;
        }

        public void Dispose()
        {
            lock (gate) { wanted = false; Stop(); }
        }
    }
}
