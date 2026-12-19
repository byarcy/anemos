using System;
using System.Linq;
using Anemos.Display;

namespace Anemos.Tests
{
    /// <summary>What the window gets to know and what the battery option decides. No rate is changed.</summary>
    public static class ScreenStateTests
    {
        private static int Next(this BatteryRate battery, bool onBattery, int chosen, bool dynamic, int[] offered, string gpu = "NVIDIA") =>
            battery.Next(onBattery, new ScreenState { Gpu = gpu, Chosen = chosen, Dynamic = dynamic, Offered = offered });

        private static string Join(System.Collections.Generic.IEnumerable<int> rates) => string.Join(" ", rates);

        public static void TheNvidiaStateTellsWhatCanBeAdded()
        {
            byte[] factory = EdidTests.Bytes(Recorded.NvidiaFactory);
            var fake = new NvidiaChangerTests.FakeNvidia { Dynamic = true, Desktop = 120 };
            ScreenState state = ScreenState.Read(fake, () => fake);
            Check.Equal("60 75 100 120 144 165", Join(state.Missing), "missing");
            Check.That(!state.CanRemove && state.Dynamic && state.Chosen == 120 && state.Gpu == "NVIDIA", "factory state");
            foreach (int hz in new[] { 60, 120 }) fake.Stored.Add(NvidiaTiming.Custom(factory, hz));
            state = ScreenState.Read(fake, () => fake);
            Check.Equal("75 100 144 165", Join(state.Missing), "missing with two rates");
            Check.Equal("60 100 120 240", Join(state.Offered), "offered");
            Check.That(state.CanRemove, "can be removed");
            Check.Equal(0, fake.Steps.Count, "changes");
        }

        public static void TheIntelStateNeedsARemovalFirst()
        {
            ScreenState Read(byte[][] stored) => ScreenState.Read(new ChangerTests.FakeScreen(stored), () => throw new InvalidOperationException("the NVIDIA driver must stay asleep"));
            ScreenState factory = Read(null), added = Read(new[] { new byte[128] });
            Check.Equal("60 75 100 120 144 165", Join(factory.Missing), "missing");
            Check.That(!factory.CanRemove, "nothing to remove");
            Check.Equal("", Join(added.Missing), "missing after adding");
            Check.That(added.CanRemove, "can be removed");
        }

        public static void TheBatteryOptionActsOnlyWhenThePowerChanges()
        {
            int[] all = { 60, 120, 144, 240 };
            var battery = new BatteryRate(true, 0, false);
            Check.Equal(0, battery.Next(false, 144, false, all), "plugged in");
            Check.Equal(60, battery.Next(true, 144, false, all), "unplugged");
            Check.Equal(0, battery.Next(true, 60, false, all), "still unplugged");
            Check.Equal(144, battery.Next(false, 60, false, all), "plugged in again");
            Check.Equal(0, battery.Next(false, 144, false, all), "nothing left to do");

            Check.Equal(60, battery.Next(true, 120, false, all), "unplugged at 120");
            Check.Equal(0, battery.Next(true, 240, false, all), "another rate was chosen on battery");
            Check.Equal(0, battery.Next(false, 240, false, all), "and it stays");

            Check.Equal(0, battery.Next(true, 60, false, all), "already at 60");
            Check.Equal(0, battery.Next(true, 120, false, all), "chosen by hand on battery, with 60 before");
            Check.Equal(0, battery.Next(false, 120, false, all), "stays too");
        }

        public static void TheBatteryOptionLeavesTheScreenAloneWhenItCannotAct()
        {
            Check.Equal(0, new BatteryRate(false, 0, false).Next(true, 240, false, new[] { 60, 240 }), "off");
            Check.Equal(0, new BatteryRate(true, 0, false).Next(true, 120, false, new[] { 120, 240 }), "60 Hz is not offered");
            Check.Equal(0, new BatteryRate(true, 165, false).Next(false, 60, false, new[] { 60, 240 }), "the earlier rate is gone");
            Check.Equal(0, new BatteryRate(true, 165, false).Next(true, 60, false, new[] { 60, 165, 240 }), "a new start on battery");
            Check.Equal(165, new BatteryRate(true, 165, false).Next(false, 60, false, new[] { 60, 165, 240 }), "plugged in while Anemos was closed");

            var kept = new BatteryRate(true, 144, true);        // kept from an earlier start, and the rate was changed since then
            Check.Equal(60, kept.Next(true, 120, false, new[] { 60, 120, 144, 240 }), "a new start on battery at another rate");
            Check.Equal(120, kept.Next(false, 60, false, new[] { 60, 120, 144, 240 }), "back to the last rate");
            Check.That(!kept.DynamicBefore, "without dynamic refresh rate");

            var battery = new BatteryRate(false, 0, false);
            battery.Next(true, 144, false, new[] { 60, 144 });
            battery.Enable(true);
            Check.Equal(60, battery.Next(true, 144, false, new[] { 60, 144 }), "turned on while on battery");
            battery.Enable(false);
            Check.Equal(144, battery.Next(true, 60, false, new[] { 60, 144 }), "turned off while on battery");
        }

        /// <summary>Measured: from the other rates, the NVIDIA driver changes the signal and the screen goes dark.</summary>
        public static void TheBatteryOptionOnlyActsWhereTheScreenDoesNotGoDark()
        {
            int[] all = { 60, 75, 100, 120, 144, 165, 240 };
            foreach (int hz in all)
            {
                bool smooth = hz == 120 || hz == 144 || hz == 165;
                var battery = new BatteryRate(true, 0, false);
                Check.Equal(0, battery.Next(false, hz, false, all), $"plugged in at {hz} Hz");
                Check.Equal(smooth ? 60 : 0, battery.Next(true, hz, false, all), $"unplugged at {hz} Hz");
                Check.Equal(smooth ? hz : 0, battery.Before, $"the way back to {hz} Hz");
                Check.Equal(smooth ? hz : 0, battery.Next(false, smooth ? 60 : hz, false, all), $"plugged in again at {hz} Hz");
            }
        }

        public static void TheBatteryOptionDoesNothingOnTheIntelGpu()
        {
            int[] all = { 60, 120, 165, 240 };
            foreach (string gpu in new[] { "Intel", "unknown GPU" })
            {
                var battery = new BatteryRate(true, 165, true);     // the NVIDIA GPU was slowed down before the change of graphics mode
                foreach (int chosen in new[] { 120, 60 })
                    foreach (bool unplugged in new[] { true, false, true })
                        Check.Equal(0, battery.Next(unplugged, chosen, false, all, gpu), $"{gpu} at {chosen} Hz");
                Check.That(battery.Enabled && battery.Before == 165 && battery.DynamicBefore, "the option and the way back stay");
                Check.Equal(165, battery.Next(false, 60, false, all), "back on the NVIDIA GPU");
            }
        }

        public static void DynamicRefreshRateComesBackAfterTheBattery()
        {
            int[] all = { 60, 120, 165 };
            var battery = new BatteryRate(true, 0, false);
            Check.Equal(60, battery.Next(true, 120, true, all), "unplugged");
            Check.Equal(120, battery.Next(false, 60, false, all), "plugged in");
            Check.That(battery.DynamicBefore, "dynamic comes back");
            Check.Equal(60, battery.Next(true, 165, false, all), "unplugged without it");
            Check.Equal(165, battery.Next(false, 60, false, all), "plugged in without it");
            Check.That(!battery.DynamicBefore, "dynamic stays off");
        }

        /// <summary>The numbers that Windows uses: the path has the rate of the desktop, and the target mode the one of the signal.</summary>
        public static void TheDesktopSlowsDownAndTheSignalStays()
        {
            byte[] Mode(uint clock, uint top, uint bottom, uint lines)
            {
                var mode = new byte[64];
                Numbers(clock, 0, clock, 2640, top, bottom, 2560, 1600, 2640, lines).CopyTo(mode, 16);
                return mode;
            }
            string Rate(byte[] mode, int hz, bool dynamic) => string.Join("/", DisplayConfig.DesktopRate(hz, dynamic, mode, 0));

            byte[] nvidia = Mode(1125280000, 144001, 1000, 2960);
            Check.Equal("60/1", Rate(nvidia, 60, false), "slow");
            Check.Equal("144001/1000", Rate(nvidia, 0, false), "back");
            Check.Equal("144001/2000", Rate(nvidia, 0, true), "back to dynamic");

            var path = new byte[72];
            Numbers(0x19).CopyTo(path, 68);
            DisplayConfig.WriteDesktop(new uint[] { 60, 1 }, false, path, 0);
            Check.Equal("60 1 9", $"{BitConverter.ToUInt32(path, 48)} {BitConverter.ToUInt32(path, 52)} {BitConverter.ToUInt32(path, 68):X}", "path without dynamic");
            DisplayConfig.WriteDesktop(new uint[] { 144001, 2000 }, true, path, 0);
            Check.Equal("144001 2000 19", $"{BitConverter.ToUInt32(path, 48)} {BitConverter.ToUInt32(path, 52)} {BitConverter.ToUInt32(path, 68):X}", "path with dynamic");
            Check.Equal(0, path.Take(48).Concat(path.Skip(56).Take(12)).Count(value => value != 0), "other bytes of the path");
        }

        private static byte[] Numbers(params uint[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();
    }
}
