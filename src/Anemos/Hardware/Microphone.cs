using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Anemos.Hardware
{
    /// <summary>
    /// Knows when the microphone in use is muted or not. Windows announces it, whoever does it: the key of the laptop or a program.
    /// It never records, and it only changes the mute when the user asks with <see cref="Toggle"/>.
    /// </summary>
    internal sealed class Microphone : IDisposable
    {
        private const int Capture = 1, Console = 0, AnyContext = 23;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int states, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
            void RegisterEndpointNotificationCallback(IDeviceEvents events);
            void UnregisterEndpointNotificationCallback(IDeviceEvents events);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        /// <summary>Only the order of the methods matters. Those that are not used have no parameters.</summary>
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVolume
        {
            void RegisterControlChangeNotify(IVolumeEvents events);
            void UnregisterControlChangeNotify(IVolumeEvents events);
            void GetChannelCount();
            void SetMasterVolumeLevel();
            void SetMasterVolumeLevelScalar();
            void GetMasterVolumeLevel();
            void GetMasterVolumeLevelScalar();
            void SetChannelVolumeLevel();
            void SetChannelVolumeLevelScalar();
            void GetChannelVolumeLevel();
            void GetChannelVolumeLevelScalar();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
        }

        [ComVisible(true), Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IVolumeEvents
        {
            [PreserveSig] int OnNotify(IntPtr data);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PropertyKey { public Guid Id; public int Number; }

        [ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IDeviceEvents
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string device, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string device);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string device);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string device);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string device, PropertyKey key);
        }

        /// <summary>What Windows calls. It must return at once and must not ask Windows for anything.</summary>
        [ComVisible(true)]
        public sealed class Events : IVolumeEvents, IDeviceEvents
        {
            private const int MutedAt = 16;     // after the id of who did it
            internal Action<bool> Muted;
            internal Action Another;

            public int OnNotify(IntPtr data) { if (data != IntPtr.Zero) Muted?.Invoke(Marshal.ReadInt32(data, MutedAt) != 0); return 0; }
            public int OnDefaultDeviceChanged(int flow, int role, string device) { if (flow == Capture && role == Console) Another?.Invoke(); return 0; }
            public int OnDeviceStateChanged(string device, int state) => 0;
            public int OnDeviceAdded(string device) => 0;
            public int OnDeviceRemoved(string device) => 0;
            public int OnPropertyValueChanged(string device, PropertyKey key) => 0;
        }

        private readonly Action<string> log;
        private readonly object gate = new object();
        private readonly Events events = new Events();
        private IDeviceEnumerator devices;
        private IVolume volume;
        private bool wanted;
        private bool? muted;

        public Microphone(Action<string> log)
        {
            this.log = log;
            events.Muted = now => Task.Run(() => Tell(now));
            events.Another = () => Task.Run(() => Apply(true));
        }

        /// <summary>True when the microphone is muted now. Raised on another thread.</summary>
        public event Action<bool> Changed;

        /// <summary>Returns at once.</summary>
        public void Watch(bool on)
        {
            lock (gate) wanted = on;
            Task.Run(() => Apply(false));
        }

        private void Tell(bool now)
        {
            lock (gate)
            {
                // Windows also announces the level. Another microphone is no news either.
                if (volume == null || muted == now) return;
                muted = now;
            }
            Changed?.Invoke(now);
        }

        /// <param name="again">Another microphone may be in use.</param>
        private void Apply(bool again)
        {
            lock (gate)
            {
                try
                {
                    if (!wanted || again) Leave();
                    if (!wanted)
                    {
                        devices?.UnregisterEndpointNotificationCallback(events);
                        devices = null;
                        return;
                    }
                    if (devices == null)
                    {
                        var found = (IDeviceEnumerator)new DeviceEnumerator();
                        found.RegisterEndpointNotificationCallback(events);
                        devices = found;
                    }
                    if (volume != null || devices.GetDefaultAudioEndpoint(Capture, Console, out IDevice device) != 0) return;       // no microphone now
                    Guid id = typeof(IVolume).GUID;
                    device.Activate(ref id, AnyContext, IntPtr.Zero, out object result);
                    var opened = (IVolume)result;
                    opened.GetMute(out bool now);
                    opened.RegisterControlChangeNotify(events);
                    muted = now;
                    volume = opened;
                }
                catch (Exception error) { log($"The state of the microphone is not known: {error.Message}"); }
            }
        }

        private void Leave()
        {
            IVolume old = volume;
            volume = null;
            muted = null;
            try { old?.UnregisterControlChangeNotify(events); }
            catch (Exception error) when (error is COMException || error is InvalidCastException) { }       // that microphone is not there any more
        }

        /// <summary>Mutes the microphone in use, or opens it again. Returns at once.</summary>
        public void Toggle() => Task.Run(() =>
        {
            try
            {
                if (((IDeviceEnumerator)new DeviceEnumerator()).GetDefaultAudioEndpoint(Capture, Console, out IDevice device) != 0) { log("There is no microphone."); return; }
                Guid id = typeof(IVolume).GUID;
                device.Activate(ref id, AnyContext, IntPtr.Zero, out object result);
                var one = (IVolume)result;
                one.GetMute(out bool now);
                one.SetMute(!now, IntPtr.Zero);
            }
            catch (Exception error) { log($"The microphone could not be muted: {error.Message}"); }
        });

        /// <summary>For the tests: null while it is not known.</summary>
        internal bool? Muted { get { lock (gate) return muted; } }

        public void Dispose()
        {
            lock (gate) wanted = false;
            // Not on the thread of the windows: these objects belong to the other ones.
            Task.Run(() => Apply(false)).Wait(1000);
        }
    }
}
