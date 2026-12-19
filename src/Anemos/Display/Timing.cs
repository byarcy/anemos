using System;

namespace Anemos.Display
{
    /// <summary>
    /// One timing of the screen, kept as the 20 bytes of a DisplayID 2.0 "Type VII" descriptor. All numbers are stored minus one,
    /// low byte first: clock in kHz (0-2), options (3), horizontal active, blank, front porch, sync (4-11) and the same four
    /// vertical values (12-19).
    /// </summary>
    public sealed class Timing
    {
        public const int Size = 20;
        private const int Options = 3, VerticalBlank = 14, VerticalFront = 16;
        private const byte Preferred = 0x80;

        private readonly byte[] data = new byte[Size];

        public Timing(byte[] source, int offset) => Buffer.BlockCopy(source, offset, data, 0, Size);

        public int ClockKhz => (data[0] | data[1] << 8 | data[2] << 16) + 1;
        public int Width => Word(4) + 1;
        public int Height => Word(12) + 1;
        public int TotalWidth => Width + Word(6) + 1;
        public int TotalHeight => Height + Word(VerticalBlank) + 1;
        public double Hz => ClockKhz * 1000.0 / ((double)TotalWidth * TotalHeight);
        public bool IsPreferred => (data[Options] & Preferred) != 0;

        private int Word(int offset) => data[offset] | data[offset + 1] << 8;

        /// <summary>
        /// The same picture and the same clock at a slower rate: only the pause after each frame (the vertical front porch) grows.
        /// That is how the panel itself slows down with adaptive sync.
        /// </summary>
        public Timing AtRate(int hz)
        {
            if (hz <= 0 || hz >= Hz) throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz is not slower than {Hz:0.##} Hz.");
            double lines = ClockKhz * 1000.0 / ((double)TotalWidth * hz);
            int total = (int)Math.Round(lines);
            if (total > lines && ClockKhz * 1000.0 / ((double)TotalWidth * total) < hz - 0.001) total--;     // never below the asked rate
            int extra = total - TotalHeight, blank = Word(VerticalBlank) + extra, front = (Word(VerticalFront) & 0x7FFF) + extra;
            if (blank > 0xFFFF || front > 0x7FFF) throw new ArgumentOutOfRangeException(nameof(hz), $"{hz} Hz does not fit in a timing.");

            var slower = new Timing(data, 0);
            slower.data[Options] &= unchecked((byte)~Preferred);        // the factory timing stays the preferred one
            slower.Store(VerticalBlank, blank);
            slower.Store(VerticalFront, front | Word(VerticalFront) & 0x8000);      // the top bit is the sync polarity
            return slower;
        }

        private void Store(int offset, int value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
        }

        public void CopyTo(byte[] target, int offset) => Buffer.BlockCopy(data, 0, target, offset, Size);

        public override string ToString() => $"{Width}x{Height} at {Hz:0.###} Hz ({ClockKhz} kHz, {TotalWidth}x{TotalHeight})";
    }
}
