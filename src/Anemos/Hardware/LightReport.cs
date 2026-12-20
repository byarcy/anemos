using System;
using System.Collections.Generic;
using System.Linq;
using Anemos.Config;

namespace Anemos.Hardware
{
    /// <summary>
    /// The 11-byte messages of the laptop's lighting chip (docs/HARDWARE.md): id, target, effect, brightness, speed, direction, R, G, B, zones, 0.
    /// Only the effects known to be safe on this model exist here; Check refuses everything else.
    /// </summary>
    public static class LightReport
    {
        public const byte Id = 0xA4, Keyboard = 0x21, Logo = 0x83, ModeKey = 0x65;
        public const int Length = 11;
        private const byte AllZones = 0x0F, OnlyZone = 0x01, Static = 0x02;

        // Left out on purpose: 01 and 03 turn the lights off, 06 flashes, 08 is unstable and 0C freezes them.
        private static readonly Dictionary<LightEffect, byte> Effects = new Dictionary<LightEffect, byte>
        {
            { LightEffect.Static, Static }, { LightEffect.Breathing, 0x04 }, { LightEffect.Neon, 0x05 }, { LightEffect.Wave, 0x07 },
            { LightEffect.Zoom, 0x09 }, { LightEffect.Meteor, 0x0A }, { LightEffect.Twinkle, 0x0B }
        };

        private static bool HasOneLight(byte target) => target == Logo || target == ModeKey;

        /// <summary>Effects that a single light can do too.</summary>
        private static bool IsSimple(LightEffect effect) => effect == LightEffect.Static || effect == LightEffect.Breathing || effect == LightEffect.Neon;

        /// <param name="keyboardRests">Nobody uses the laptop: the keyboard is dark and the other lights stay.</param>
        public static List<byte[]> Build(LightSettings lights, ModeId mode, bool keyboardRests = false)
        {
            lights = lights.Clean();
            int Color(int index) => lights.ModeColor ? LightSettings.ColorOf(mode) : lights.Colors[index];
            var reports = new List<byte[]>();

            if (lights.Effect == LightEffect.Off || keyboardRests) reports.Add(KeyboardReport(LightEffect.Static, 0, 0, false, 0));
            else if (lights.Effect != LightEffect.Static) reports.Add(KeyboardReport(lights.Effect, lights.Brightness, lights.Speed, lights.RightToLeft, Color(0)));
            else if (Enumerable.Range(0, LightSettings.Zones).All(zone => Color(zone) == Color(0))) reports.Add(KeyboardReport(LightEffect.Static, lights.Brightness, 0, false, Color(0)));
            else
                for (int zone = 0; zone < LightSettings.Zones; zone++)
                    reports.Add(KeyboardReport(LightEffect.Static, lights.Brightness, 0, false, Color(zone), (byte)(1 << zone)));

            reports.Add(lights.LogoEffect == LightEffect.Off ? OneLight(Logo, LightEffect.Static, 0, 0, 0)
                : OneLight(Logo, lights.LogoEffect, lights.Brightness, lights.LogoSpeed, Color(LightSettings.LogoColor)));
            if (lights.ModeKey) reports.Add(OneLight(ModeKey, LightEffect.Static, lights.Brightness, 0, LightSettings.ColorOf(mode)));
            return reports;
        }

        public static byte[] KeyboardReport(LightEffect effect, int brightness, int speed, bool rightToLeft, int color, byte zones = AllZones) =>
            Report(Keyboard, effect, brightness, speed, (byte)(effect == LightEffect.Wave && rightToLeft ? 2 : 1), color, zones);

        /// <summary>The logo and the mode key have speeds 1 to 5.</summary>
        public static byte[] OneLight(byte target, LightEffect effect, int brightness, int speed, int color) =>
            Report(target, effect, brightness, effect == LightEffect.Static ? 0 : speed, 1, color, OnlyZone);

        private static byte[] Report(byte target, LightEffect effect, int brightness, int speed, byte direction, int color, byte zones) => new byte[]
        {
            Id, target, Effects[effect], (byte)brightness, (byte)speed, direction, (byte)(color >> 16), (byte)(color >> 8), (byte)color, zones, 0
        };

        /// <summary>The last check before the chip. Throws if the message is not one of the known ones.</summary>
        public static void Check(byte[] report)
        {
            bool known = report != null && report.Length == Length && report[0] == Id && report[10] == 0
                && report[3] <= LightSettings.MaxBrightness && report[4] <= LightSettings.MaxSpeed && report[5] <= 2
                && (HasOneLight(report[1])
                    ? report[9] == OnlyZone && report[4] <= LightSettings.MaxLogoSpeed && Effects.Any(pair => pair.Value == report[2] && IsSimple(pair.Key))
                    : report[1] == Keyboard && report[9] >= 1 && report[9] <= AllZones && Effects.ContainsValue(report[2]));
            if (!known) throw new InvalidOperationException("Unknown lighting message: " + (report == null ? "none" : BitConverter.ToString(report)));
        }
    }
}
