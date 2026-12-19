using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Anemos.Display
{
    /// <summary>The factory EDID of the one panel that this program supports. Anything else is refused.</summary>
    public sealed class PanelEdid
    {
        public const string HardwareId = "SDC41AB";
        internal const int BlockSize = 128, SectionStart = 1, SectionHeader = 4;
        internal const byte DisplayIdTag = 0x70, DisplayIdVersion = 0x20, TimingTag = 0x22;
        private const byte AdaptiveSyncTag = 0x2B;
        private const string PanelName = "ATNA60DL03";

        private readonly byte[] data;

        private PanelEdid(byte[] source) => data = (byte[])source.Clone();

        /// <summary>The single timing that the panel declares: 2560x1600 at 240 Hz.</summary>
        public Timing Native { get; private set; }

        /// <summary>Range that the panel declares for adaptive sync.</summary>
        public int MinHz { get; private set; }
        public int MaxHz { get; private set; }

        internal byte[] Block(int number)
        {
            var block = new byte[BlockSize];
            Buffer.BlockCopy(data, number * BlockSize, block, 0, BlockSize);
            return block;
        }

        public static PanelEdid Parse(byte[] edid)
        {
            if (edid == null) throw new NotSupportedException("The screen gave no EDID.");
            if (edid.Length < 2 * BlockSize) throw new NotSupportedException($"The EDID has {edid.Length} bytes instead of 256.");
            if (edid[8] != 0x4C || edid[9] != 0x83 || edid[10] != 0xAB || edid[11] != 0x41)
                throw new NotSupportedException($"This screen is not the {HardwareId} panel of the PHN16S-71.");
            if (edid.Length != 2 * BlockSize || edid[126] != 1)
                throw new NotSupportedException("The EDID in use is not the factory one. Remove the added rates and restart Windows first.");
            if (edid[0] != 0 || edid.Skip(1).Take(6).Any(b => b != 0xFF) || edid[7] != 0) throw new NotSupportedException("The EDID has no valid header.");
            for (int block = 0; block < 2; block++)
                if (Sum(edid, block * BlockSize, BlockSize) != 0) throw new NotSupportedException($"Block {block} of the EDID is damaged.");
            if (Encoding.ASCII.GetString(edid, 0, BlockSize).IndexOf(PanelName, StringComparison.Ordinal) < 0)
                throw new NotSupportedException($"This screen is not the {PanelName} panel.");

            var panel = new PanelEdid(edid);
            panel.ReadDisplayId();
            return panel;
        }

        private void ReadDisplayId()
        {
            byte[] block = Block(1);
            int length = block[2], end = SectionStart + SectionHeader + length;
            if (block[0] != DisplayIdTag || block[1] != DisplayIdVersion || block[4] != 0 || end > BlockSize - 2 || Sum(block, SectionStart, SectionHeader + length + 1) != 0)
                throw new NotSupportedException("The second block of the EDID is not the expected DisplayID section.");

            var timings = new List<Timing>();
            for (int at = SectionStart + SectionHeader; at + 3 <= end; at += 3 + block[at + 2])
            {
                int size = block[at + 2], body = at + 3;
                if (block[at] == 0 && size == 0) break;         // the rest is padding
                if (body + size > end) throw new NotSupportedException("The DisplayID section is cut short.");
                if (block[at] == TimingTag)
                    for (int i = 0; i + Timing.Size <= size; i += Timing.Size) timings.Add(new Timing(block, body + i));
                if (block[at] == AdaptiveSyncTag && size >= 6)
                {
                    MinHz = block[body + 2];
                    MaxHz = (block[body + 3] | (block[body + 4] & 3) << 8) + 1;
                }
            }
            Native = timings.Count == 1 ? timings[0] : throw new NotSupportedException($"The panel declares {timings.Count} timings instead of one.");
            if (Native.Width != 2560 || Native.Height != 1600 || Math.Abs(Native.Hz - RefreshRates.Factory) > 0.1 || !Native.IsPreferred)
                throw new NotSupportedException($"The panel's timing is not the expected one: {Native}.");
            if (MinHz != RefreshRates.Min || MaxHz != RefreshRates.Max)
                throw new NotSupportedException($"The panel declares adaptive sync from {MinHz} to {MaxHz} Hz instead of 60 to 240 Hz.");
        }

        internal static byte Sum(byte[] bytes, int offset, int count)
        {
            byte sum = 0;
            for (int i = offset; i < offset + count; i++) sum = unchecked((byte)(sum + bytes[i]));
            return sum;
        }
    }
}
