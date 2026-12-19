namespace Anemos.Tests
{
    /// <summary>Bytes read from the laptop. They contain no serial number.</summary>
    internal static class Recorded
    {
        /// <summary>The factory EDID.</summary>
        public const string Factory =
            "00 FF FF FF FF FF FF 00 4C 83 AB 41 00 00 00 00 " +
            "00 21 01 04 B5 22 16 78 03 0C F1 AE 52 3C B9 23 " +
            "0C 50 54 00 00 00 01 01 01 01 01 01 01 01 01 01 " +
            "01 01 01 01 01 01 00 00 00 00 00 00 00 00 00 00 " +
            "00 00 00 00 00 00 00 00 00 00 00 FD 0C 30 F0 AB " +
            "AB 71 01 00 00 00 00 00 00 00 00 00 00 00 00 00 " +
            "00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 FE " +
            "00 41 54 4E 41 36 30 44 4C 30 33 2D 30 20 01 FE " +
            "70 20 79 02 00 20 00 0C BA 41 59 AB 41 00 00 00 " +
            "00 00 17 00 21 00 1D 74 0D 69 08 00 0A 40 06 00 " +
            "E1 FA 51 CB 13 B9 3D D2 0C 01 45 54 40 5E D0 60 " +
            "18 10 23 78 26 00 09 04 00 00 00 00 00 50 00 00 " +
            "22 00 14 9A 2B 11 85 FF 09 4F 00 07 00 1F 00 3F " +
            "06 AF 00 9D 00 07 00 81 00 0B E3 05 80 00 E6 06 " +
            "05 01 74 60 02 2B 00 06 27 00 3C EF 00 00 00 00 " +
            "00 00 00 00 00 00 00 00 00 00 00 00 00 00 F1 90";

        /// <summary>The factory timing as the NVIDIA driver 621.47 describes it (NV_TIMING).</summary>
        public const string NvidiaFactory =
            "00 0A 00 00 08 00 20 00 50 0A 01 00 40 06 00 00 A3 00 03 00 F0 06 01 00 00 00 00 00 90 B7 01 00 " +
            "00 00 10 00 F0 00 00 00 80 A9 03 00 0A 00 10 00 01 00 00 00 01 20 00 00 44 49 44 32 30 2D 54 79 " +
            "70 65 37 3A 23 20 31 3A 32 35 36 30 78 31 36 30 30 78 32 34 30 2E 30 30 30 48 7A 2F 50 00 00 00";

        /// <summary>Rate, total lines and vertical front porch of the added timings that worked on the Intel GPU.</summary>
        public static readonly int[][] Working =
        {
            new[] { 60, 7104, 5486 }, new[] { 75, 5683, 4065 }, new[] { 100, 4262, 2644 },
            new[] { 120, 3552, 1934 }, new[] { 144, 2960, 1342 }, new[] { 165, 2583, 965 }
        };
    }
}
