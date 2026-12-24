using System;
using System.Runtime.InteropServices;

namespace Anemos.Hardware
{
    /// <summary>What Windows knows about the battery.</summary>
    internal sealed class BatteryReading
    {
        public bool Plugged { get; private set; }
        public int? Percent { get; private set; }
        /// <summary>Negative while it gives power, positive while it charges, and null when the battery does not know.</summary>
        public double? Watts { get; private set; }

        /// <summary>Null when Windows does not answer.</summary>
        public static BatteryReading Read()
        {
            if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out State battery, Marshal.SizeOf(typeof(State))) != 0) return null;
            return new BatteryReading
            {
                Plugged = battery.Plugged,
                Percent = battery.Present && battery.Capacity > 0 ? (int)Math.Round(100.0 * battery.Remaining / battery.Capacity) : (int?)null,
                Watts = battery.Present && battery.Rate != int.MinValue ? battery.Rate / 1000.0 : (double?)null
            };
        }

        private const int SystemBatteryState = 5;

        [StructLayout(LayoutKind.Sequential)]
        private struct State
        {
            [MarshalAs(UnmanagedType.I1)] public bool Plugged;
            [MarshalAs(UnmanagedType.I1)] public bool Present;
            [MarshalAs(UnmanagedType.I1)] public bool Charging;
            [MarshalAs(UnmanagedType.I1)] public bool Discharging;
            public byte Spare1, Spare2, Spare3, Tag;
            public uint Capacity, Remaining;
            public int Rate;
            public uint EstimatedTime, Alert1, Alert2;
        }

        [DllImport("powrprof.dll")]
        private static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out State output, int outputSize);
    }
}
