using System;
using System.Runtime.InteropServices;

namespace Anemos.Hardware
{
    /// <summary>The keys of the laptop that have no name in Windows, which gives all of them the number FF.</summary>
    public enum NamelessKey { Predator, WindowsKeyLocked, WindowsKeyUnlocked }

    /// <summary>How to tell these keys apart (docs/HARDWARE.md). Anemos and its starter share this file.</summary>
    internal static class NamelessKeys
    {
        public const uint Number = 0xFF, NoRepeat = 0x4000;
        /// <summary>How long to look for the release of the key, in milliseconds.</summary>
        public const int LongestPress = 1500;
        public static readonly int HeaderSize = 8 + 2 * IntPtr.Size;
        private const uint ReadInput = 0x10000003;

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr input, uint command, byte[] data, ref uint size, uint headerSize);

        /// <summary>What is in a message of raw input.</summary>
        public static byte[] Read(IntPtr input)
        {
            uint size = 0;
            GetRawInputData(input, ReadInput, null, ref size, (uint)HeaderSize);
            var data = new byte[size];
            return size > 0 && GetRawInputData(input, ReadInput, data, ref size, (uint)HeaderSize) == data.Length ? data : new byte[0];
        }

        /// <summary>Which key without a name was released, or null for everything else.</summary>
        public static NamelessKey? Find(byte[] input, int header)
        {
            const uint keyboard = 1;
            const int released = 1, extended = 2;
            if (input.Length < header + 8 || BitConverter.ToUInt32(input, 0) != keyboard || BitConverter.ToUInt16(input, header + 6) != Number) return null;
            if ((BitConverter.ToUInt16(input, header + 2) & (released | extended)) != (released | extended)) return null;
            switch (BitConverter.ToUInt16(input, header))
            {
                case 0x75: return NamelessKey.Predator;
                case 0x59: return NamelessKey.WindowsKeyLocked;
                case 0x62: return NamelessKey.WindowsKeyUnlocked;
                default: return null;
            }
        }
    }
}
