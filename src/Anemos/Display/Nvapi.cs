using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Anemos.Display
{
    /// <summary>The few functions of NVIDIA's public NVAPI (MIT licence, github.com/NVIDIA/nvapi) that custom timings need.</summary>
    internal sealed class Nvapi : INvidiaTimings
    {
        private const uint InitializeId = 0x0150e828, ErrorId = 0x6c2d048c, DisplayIdId = 0xae457190, TimingId = 0x175167e9, TryId = 0x1f7db630, RevertId = 0xcbbd40f0,
            EnumerateId = 0xa2072d59, SaveId = 0x49882876, DeleteId = 0x552e5b9b;
        private const int EndOfList = -7;

        private readonly uint display;
        private readonly bool readOnly;

        /// <param name="gdiName">The screen, for example \\.\DISPLAY1. It must be driven by the NVIDIA GPU.</param>
        /// <param name="readOnly">When true, every change fails before it reaches the driver.</param>
        public Nvapi(string gdiName, bool readOnly)
        {
            this.readOnly = readOnly;
            Check(Get<Initialize>(InitializeId)(), "start");
            Check(Get<DisplayIdByName>(DisplayIdId)(gdiName, out display), "find the screen");
        }

        /// <summary>The factory timing: the one that the driver itself chooses for 2560x1600 at 240 Hz.</summary>
        public byte[] FactoryTiming()
        {
            var input = new byte[32];       // NV_TIMING_INPUT with the type "auto"
            BitConverter.GetBytes((uint)input.Length | 1u << 16).CopyTo(input, 0);
            BitConverter.GetBytes(2560u).CopyTo(input, 4);
            BitConverter.GetBytes(1600u).CopyTo(input, 8);
            BitConverter.GetBytes((float)RefreshRates.Factory).CopyTo(input, 12);
            BitConverter.GetBytes(1u).CopyTo(input, 20);
            var timing = new byte[NvidiaTiming.TimingSize];
            Check(Get<GetTiming>(TimingId)(display, input, timing), "read the factory timing");
            return timing;
        }

        public IReadOnlyList<byte[]> Saved()
        {
            var list = new List<byte[]>();
            for (uint i = 0; i < 256; i++)
            {
                var custom = new byte[NvidiaTiming.CustomSize];
                BitConverter.GetBytes((uint)custom.Length | 1u << 16).CopyTo(custom, 0);
                int status = Get<Enumerate>(EnumerateId)(display, i, custom);
                if (status == EndOfList) break;
                Check(status, "list its custom timings");
                list.Add(custom);
            }
            return list;
        }

        public void Try(byte[] custom)
        {
            Writable(custom);
            Check(Get<ChangeCustom>(TryId)(new[] { display }, 1, custom), "try the timing");
        }

        public void Save()
        {
            Writable();
            Check(Get<SaveTrial>(SaveId)(new[] { display }, 1, 1, 1), "save the timing");       // only for this output and this panel
        }

        public void Revert()
        {
            Writable();
            Check(Get<RevertTrial>(RevertId)(new[] { display }, 1), "return from the trial");
        }

        public void Delete(byte[] saved)
        {
            Writable(saved);
            Check(Get<ChangeCustom>(DeleteId)(new[] { display }, 1, saved), "delete the timing");
        }

        private void Writable(byte[] custom = null)
        {
            if (readOnly) throw new InvalidOperationException("Read only: changes are blocked in this session.");
            if (custom != null && custom.Length != NvidiaTiming.CustomSize) throw new ArgumentException("Not an NV_CUSTOM_DISPLAY.", nameof(custom));
        }

        private static void Check(int status, string what)
        {
            if (status == 0) return;
            var text = new byte[64];
            Get<ErrorText>(ErrorId)(status, text);
            throw new InvalidOperationException($"NVIDIA's driver could not {what}: {status} {Encoding.ASCII.GetString(text).TrimEnd('\0')}.");
        }

        private static T Get<T>(uint id) where T : class
        {
            IntPtr address = Query(id);
            if (address == IntPtr.Zero) throw new NotSupportedException($"This NVIDIA driver does not have the function 0x{id:x8}.");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr Query(uint id);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Initialize();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ErrorText(int status, byte[] text);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DisplayIdByName([MarshalAs(UnmanagedType.LPStr)] string name, out uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetTiming(uint id, byte[] input, byte[] timing);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ChangeCustom(uint[] ids, uint count, byte[] custom);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Enumerate(uint id, uint index, [In, Out] byte[] custom);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SaveTrial(uint[] ids, uint count, uint thisOutputOnly, uint thisMonitorOnly);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int RevertTrial(uint[] ids, uint count);
    }
}
