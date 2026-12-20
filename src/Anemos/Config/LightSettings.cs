using System;
using System.Linq;

namespace Anemos.Config
{
    public enum LightEffect { Static, Breathing, Neon, Wave, Zoom, Meteor, Twinkle, Off }

    /// <summary>What the user chose for the keyboard, the lid logo and the mode key. Colors are 0xRRGGBB.</summary>
    public sealed class LightSettings
    {
        /// <summary>Zones of the keyboard, from left to right. The color of the lid logo comes after them.</summary>
        public const int Zones = 4, LogoColor = Zones;
        public const int MaxBrightness = 100, MinSpeed = 1, MaxSpeed = 9, MaxLogoSpeed = 5;

        /// <summary>The logo is a single light, so it has no other effects.</summary>
        public static readonly LightEffect[] LogoEffects = { LightEffect.Static, LightEffect.Breathing, LightEffect.Neon, LightEffect.Off };
        /// <summary>Seconds without a key until the keyboard goes dark: the steps of the slider, from 3 seconds to 15 minutes.</summary>
        public static readonly int[] RestTimes = { 3, 4, 5, 6, 7, 8, 9, 10, 12, 15, 20, 25, 30, 40, 50, 60, 90, 120, 180, 240, 300, 420, 600, 720, 900 };

        /// <summary>False until the user chooses it: Anemos then leaves the lights as they are.</summary>
        public bool Enabled { get; set; }
        public LightEffect Effect { get; set; } = LightEffect.Static;
        public int Brightness { get; set; } = 50;
        public int Speed { get; set; } = 5;
        public bool RightToLeft { get; set; }
        /// <summary>Use the color of the current mode instead of Colors.</summary>
        public bool ModeColor { get; set; } = true;
        public int[] Colors { get; private set; } = { 0xFF0050, 0xFF00C0, 0x7000FF, 0x00C8FF, 0xFF0050 };
        public LightEffect LogoEffect { get; set; } = LightEffect.Static;
        public int LogoSpeed { get; set; } = 3;
        /// <summary>The keyboard goes dark when nobody types.</summary>
        public bool KeyboardRests { get; set; }
        /// <summary>One of <see cref="RestTimes"/>.</summary>
        public int RestAfter { get; set; } = 30;
        /// <summary>Show the color of the current mode on the mode key instead of the laptop's own.</summary>
        public bool ModeKey { get; set; } = true;

        /// <summary>The colors of the modes, more saturated than on the screen because LEDs look paler.</summary>
        public static int ColorOf(ModeId mode) => mode == ModeId.Daily ? 0x00C8FF : mode == ModeId.Games ? 0xFF5000 : 0xFF0050;

        /// <summary>A copy with every value inside its range.</summary>
        public LightSettings Clean()
        {
            var copy = (LightSettings)MemberwiseClone();
            var usual = new LightSettings();
            if (!Enum.IsDefined(typeof(LightEffect), Effect)) copy.Effect = usual.Effect;
            copy.Brightness = Ranges.Clamp(Brightness, 0, MaxBrightness);
            copy.Speed = Ranges.Clamp(Speed, MinSpeed, MaxSpeed);
            if (!LogoEffects.Contains(LogoEffect)) copy.LogoEffect = usual.LogoEffect;
            copy.LogoSpeed = Ranges.Clamp(LogoSpeed, MinSpeed, MaxLogoSpeed);
            copy.RestAfter = RestTimes.OrderBy(time => Math.Abs((long)time - RestAfter)).First();
            copy.Colors = usual.Colors.Select((color, i) => Colors != null && i < Colors.Length ? Colors[i] & 0xFFFFFF : color).ToArray();
            return copy;
        }

        /// <summary>Reads "#RRGGBB" values. A missing or wrong one keeps its usual color.</summary>
        public void ReadColors(string[] values)
        {
            for (int i = 0; values != null && i < values.Length && i < Colors.Length; i++)
                if (values[i]?.Length == 7 && values[i][0] == '#' && int.TryParse(values[i].Substring(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out int color))
                    Colors[i] = color;
        }
    }
}
