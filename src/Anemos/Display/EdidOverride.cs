using System.Collections.Generic;
using System.Linq;

namespace Anemos.Display
{
    /// <summary>
    /// Calculates the EDID that adds refresh rates: the two factory blocks, where only the block counts and the checksums change, and
    /// extra DisplayID 2.0 blocks with the new timings. The factory timing stays first and preferred.
    /// </summary>
    public static class EdidOverride
    {
        private const int Payload = 121;                                    // most bytes of data that fit in one block
        private const int TimingsPerBlock = (Payload - 3) / Timing.Size;    // 5

        public static byte[][] Build(PanelEdid panel, IEnumerable<int> rates)
        {
            Timing[] timings = RefreshRates.Check(rates).Select(panel.Native.AtRate).ToArray();
            int extra = (timings.Length + TimingsPerBlock - 1) / TimingsPerBlock;

            byte[] first = panel.Block(0), second = panel.Block(1);
            first[126] = (byte)(1 + extra);
            CloseBlock(first);
            second[4] = (byte)extra;
            CloseSection(second);

            var blocks = new List<byte[]> { first, second };
            for (int i = 0; i < extra; i++) blocks.Add(TimingBlock(timings.Skip(i * TimingsPerBlock).Take(TimingsPerBlock).ToArray()));
            return blocks.ToArray();
        }

        private static byte[] TimingBlock(Timing[] timings)
        {
            var block = new byte[PanelEdid.BlockSize];
            int size = timings.Length * Timing.Size;
            block[0] = PanelEdid.DisplayIdTag;
            block[1] = PanelEdid.DisplayIdVersion;
            block[2] = (byte)(3 + size);
            // Bytes 3 and 4 stay 0: "same use as the first section" and no count, as the standard asks in an extra section.
            block[5] = PanelEdid.TimingTag;
            block[7] = (byte)size;
            for (int i = 0; i < timings.Length; i++) timings[i].CopyTo(block, 8 + i * Timing.Size);
            CloseSection(block);
            return block;
        }

        private static void CloseSection(byte[] block)
        {
            int length = PanelEdid.SectionHeader + block[2], at = PanelEdid.SectionStart + length;
            block[at] = unchecked((byte)-PanelEdid.Sum(block, PanelEdid.SectionStart, length));
            CloseBlock(block);
        }

        private static void CloseBlock(byte[] block) =>
            block[PanelEdid.BlockSize - 1] = unchecked((byte)-PanelEdid.Sum(block, 0, PanelEdid.BlockSize - 1));
    }
}
