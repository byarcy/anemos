using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Anemos.Config;

namespace Anemos.Hardware
{
    /// <summary>
    /// The lights without Anemos: what Acer's program has saved or, if it is not installed, the rainbow wave that the keyboard shows when
    /// the laptop starts. The chip cannot say which light it had before.
    /// </summary>
    internal static class FactoryLights
    {
        private static readonly Dictionary<string, LightEffect> Effects = new Dictionary<string, LightEffect>(StringComparer.OrdinalIgnoreCase)
        {
            { "STATIC", LightEffect.Static }, { "BREATHING", LightEffect.Breathing }, { "NEON", LightEffect.Neon }, { "WAVE", LightEffect.Wave },
            { "ZOOM", LightEffect.Zoom }, { "METEOR", LightEffect.Meteor }, { "TWINKLING", LightEffect.Twinkle }
        };

        private static string SavedByAcer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"OEM\AcerLightingService\LightingProfile\LightingProfile.ini");

        public static List<byte[]> Read()
        {
            string[] lines;
            try { lines = File.ReadAllLines(SavedByAcer); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { lines = new string[0]; }
            return Parse(lines);
        }

        public static List<byte[]> Parse(IEnumerable<string> lines)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);      // "section|key"
            string section = "";
            foreach (string line in lines)
            {
                string text = line.Trim();
                int equals = text.IndexOf('=');
                if (text.StartsWith("[") && text.EndsWith("]")) section = text.Substring(1, text.Length - 2);
                else if (equals > 0) values[section + "|" + text.Substring(0, equals)] = text.Substring(equals + 1);
            }

            string Text(string where, string key) => values.TryGetValue(where + "|" + key, out string found) ? found : "";
            int Number(string where, string key, int min, int max, int usual) => int.TryParse(Text(where, key), out int found) ? Ranges.Clamp(found, min, max) : usual;
            byte[] Saved(string device, Func<LightEffect, int, int, bool, int, byte[]> build)
            {
                // ActiveMode counts from 0 and the names from Mode1.
                string name = Text(device, "Mode" + (Number(device, "ActiveMode", 0, 100, 0) + 1)), where = device + "_" + name;
                if (!Effects.TryGetValue(name, out LightEffect effect)) return null;
                // 0xBBGGRR, sometimes with a flag in front.
                string hex = Text(where, "color").Replace("0X", "").Replace("0x", "");
                int.TryParse(hex, NumberStyles.AllowHexSpecifier, null, out int color);
                color = (color & 0xFF) << 16 | color & 0xFF00 | color >> 16 & 0xFF;
                return build(effect, Number(where, "brightness", 0, LightSettings.MaxBrightness, 50), Number(where, "speed", 0, LightSettings.MaxSpeed, 5), Text(where, "direction") == "2", color);
            }

            var reports = new List<byte[]>
            {
                Saved("AcerHIDKeyboard Device", (effect, brightness, speed, left, color) => LightReport.KeyboardReport(effect, brightness, speed, left, color))
                    ?? LightReport.KeyboardReport(LightEffect.Wave, 50, 5, false, 0)
            };
            var logo = Saved("AcerHIDCoverLogoLED Device", (effect, brightness, speed, left, color) =>
                Array.IndexOf(LightSettings.LogoEffects, effect) >= 0 ? LightReport.OneLight(LightReport.Logo, effect, brightness, Math.Min(speed, LightSettings.MaxLogoSpeed), color) : null);
            if (logo != null) reports.Add(logo);
            return reports;
        }
    }
}
