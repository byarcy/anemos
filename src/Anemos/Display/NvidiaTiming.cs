using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Anemos.Display
{
    /// <summary>
    /// Calculates a custom timing for NVIDIA's public NVAPI. It starts from the factory timing as the driver itself describes it (NV_TIMING,
    /// 96 bytes) and only makes the vertical front porch longer, like variable refresh does.
    /// </summary>
    public static class NvidiaTiming
    {
        internal const int FactoryLines = 1776, TimingSize = 96, CustomSize = 144, TimingOffset = 44;
        private const int Width = 0, TotalWidth = 8, Height = 12, VerticalFront = 16, TotalHeight = 20, Interlaced = 24, Clock = 28;       // NV_TIMING
        private const int Flag = 32, Logical = 36, Physical = 40, Status = 52, Name = 56, NameSize = 40;
        private const double FactoryClock = 1125280000;
        private const uint CustomStatus = 8 << 8;       // NVT_TYPE_CUST
        private const uint Argb8 = 21;                  // NV_FORMAT_A8R8G8B8

        /// <summary>Rates that the driver makes by itself, with variable refresh over the factory timing.</summary>
        private static readonly int[] Own = { 100, 120 };

        public static bool IsOwn(int hz) => Own.Contains(hz);

        /// <summary>
        /// The timings to try for a rate, the best one first. Asked for a fixed 120 Hz, the driver uses its own variable one instead. So the second
        /// timing is the same signal with another rate in its description, and the third one is really 1 Hz slower.
        /// </summary>
        public static IReadOnlyList<byte[]> Variants(byte[] factory, int hz)
        {
            RefreshRates.Check(new[] { hz });
            byte[] exact = Custom(factory, hz);
            return IsOwn(hz) ? new[] { exact, Custom(factory, hz, hz - 1), Custom(factory, hz - 1, hz - 1) } : new[] { exact };
        }

        /// <summary>An NV_CUSTOM_DISPLAY with the asked rate. Refuses a factory timing that is not the expected one.</summary>
        public static byte[] Custom(byte[] factory, int hz)
        {
            RefreshRates.Check(new[] { hz });
            return Custom(factory, hz, hz);
        }

        private static byte[] Custom(byte[] factory, int hz, int described)
        {
            if (hz == RefreshRates.Factory) throw new ArgumentOutOfRangeException(nameof(hz), "The factory rate needs no custom timing.");
            if (factory == null || factory.Length != TimingSize) throw new ArgumentException("Not an NV_TIMING.", nameof(factory));
            int width = Word(factory, Width), height = Word(factory, Height), totalWidth = Word(factory, TotalWidth), totalHeight = Word(factory, TotalHeight);
            double clock = BitConverter.ToUInt32(factory, Clock) * 10000.0;
            if (width != 2560 || height != 1600 || totalWidth != 2640 || totalHeight != FactoryLines || Word(factory, Interlaced) != 0 ||
                Math.Abs(clock / (totalWidth * totalHeight) - RefreshRates.Factory) > 0.1)
                throw new NotSupportedException($"NVIDIA's factory timing is not the expected one: {width}x{height}, total {totalWidth}x{totalHeight}, {clock / 1000:0} kHz.");

            int lines = LinesAt(clock, totalWidth, hz), extra = lines - totalHeight;
            var custom = new byte[CustomSize];
            Put(custom, 0, (uint)CustomSize | 1u << 16);
            Put(custom, 4, (uint)width);
            Put(custom, 8, (uint)height);
            Put(custom, 12, 32u);
            Put(custom, 16, Argb8);
            foreach (int one in new[] { 28, 32, 36, 40 }) BitConverter.GetBytes(1f).CopyTo(custom, one);       // the whole picture, without scaling

            Buffer.BlockCopy(factory, 0, custom, TimingOffset, TimingSize);
            PutWord(custom, TimingOffset + VerticalFront, Word(factory, VerticalFront) + extra);
            PutWord(custom, TimingOffset + TotalHeight, lines);
            Put(custom, TimingOffset + Flag, 0);
            PutWord(custom, TimingOffset + Logical, described);
            Put(custom, TimingOffset + Physical, (uint)Math.Round(clock * 1000 / ((double)totalWidth * lines)));
            Put(custom, TimingOffset + Status, CustomStatus);
            Array.Clear(custom, TimingOffset + Name, NameSize);
            Encoding.ASCII.GetBytes($"Anemos {hz} Hz").CopyTo(custom, TimingOffset + Name);
            return custom;
        }

        /// <summary>Rounded down, so the rate is never below the asked one.</summary>
        private static int LinesAt(double clock, int totalWidth, int hz) => (int)(clock / ((double)totalWidth * hz) + 0.01);

        /// <summary>Total lines of an NV_CUSTOM_DISPLAY.</summary>
        internal static int Lines(byte[] custom) => Word(custom, TimingOffset + TotalHeight);

        /// <summary>
        /// The rate that was asked for a timing that the driver keeps, or 0 when it is not one of these timings. It looks at the numbers and not at the name,
        /// because the driver may change the name.
        /// </summary>
        internal static int Rate(byte[] saved)
        {
            if (saved == null || saved.Length != CustomSize || BitConverter.ToUInt32(saved, 4) != 2560 || BitConverter.ToUInt32(saved, 8) != 1600) return 0;
            int totalWidth = Word(saved, TimingOffset + TotalWidth);
            double clock = BitConverter.ToUInt32(saved, TimingOffset + Clock) * 10000.0;
            if (totalWidth != 2640 || Math.Abs(clock - FactoryClock) > 100000) return 0;
            return RefreshRates.Standard.Concat(RefreshRates.Optional).FirstOrDefault(hz =>
                Lines(saved) == LinesAt(FactoryClock, totalWidth, hz) || IsOwn(hz) && Lines(saved) == LinesAt(FactoryClock, totalWidth, hz - 1));
        }

        /// <summary>The signal of a timing that the driver keeps. Refuses every timing that is not one of these.</summary>
        internal static Signal Describe(byte[] saved)
        {
            if (Rate(saved) == 0) throw new ArgumentException("Not a timing of Anemos.", nameof(saved));
            int totalWidth = Word(saved, TimingOffset + TotalWidth), lines = Lines(saved);
            double clock = BitConverter.ToUInt32(saved, TimingOffset + Clock) * 10000.0;
            return new Signal
            {
                Width = Word(saved, TimingOffset + Width), Height = Word(saved, TimingOffset + Height), TotalWidth = totalWidth, TotalHeight = lines,
                ClockHz = clock, Hz = clock / ((double)totalWidth * lines)
            };
        }

        private static int Word(byte[] data, int at) => BitConverter.ToUInt16(data, at);

        private static void PutWord(byte[] data, int at, int value) => BitConverter.GetBytes(checked((ushort)value)).CopyTo(data, at);

        private static void Put(byte[] data, int at, uint value) => BitConverter.GetBytes(value).CopyTo(data, at);
    }
}
