using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Anemos.Config;
using Microsoft.Win32;

namespace Anemos.UI
{
    /// <summary>
    /// The colors of one theme. Every text color has a contrast of at least 4.5 on the backgrounds where it is used, except Faint, which is only for
    /// the signature. The colors of the chart lines were checked for color blindness too (docs/DESIGN.md).
    /// </summary>
    public sealed class ColorSet
    {
        public string Name { get; private set; }
        /// <summary>Straight corners, and a line at the left of the cards.</summary>
        public bool Sharp { get; private set; }
        public bool Dark { get; private set; } = true;

        /// <summary>Night is the top of the window and the background of the tray numbers, and Dusk is the bottom of the window.</summary>
        public Color Night { get; private set; }
        public Color Dusk { get; private set; }
        public Color Card { get; private set; }
        public Color Raised { get; private set; }
        public Color CardEdge { get; private set; }
        public Color Line { get; private set; }
        public Color Outline { get; private set; }
        public Color Text { get; private set; }
        public Color Muted { get; private set; }
        public Color Faint { get; private set; }
        /// <summary>Text on a mode color.</summary>
        public Color OnAccent { get; private set; }
        public Color Daily { get; private set; }
        public Color Games { get; private set; }
        public Color Maximum { get; private set; }
        public Color NoMode { get; private set; }
        public Color Cpu { get; private set; }
        public Color Gpu { get; private set; }
        public Color Chassis { get; private set; }
        public Color Warning { get; private set; }
        public Color Cool { get; private set; }
        public Color Normal { get; private set; }
        public Color Warm { get; private set; }
        public Color Hot { get; private set; }
        public Color CpuLine { get; private set; }
        public Color GpuLine { get; private set; }
        public Color ChassisLine { get; private set; }
        public Color SsdLine { get; private set; }
        /// <summary>What the icons and the fans are made of.</summary>
        internal Metal Metal { get; private set; }
        /// <summary>The line at the top of the window, from left to right.</summary>
        public Color[] Strip { get; private set; }

        /// <summary>Corners of the cards, and of the buttons.</summary>
        public double Round => Sharp ? 0 : 8;
        public double RoundSmall => Sharp ? 0 : 6;

        public Color Mode(ModeId? mode)
        {
            switch (mode)
            {
                case ModeId.Daily: return Daily;
                case ModeId.Games: return Games;
                case ModeId.Maximum: return Maximum;
                default: return NoMode;
            }
        }

        private ResourceDictionary resources;

        /// <summary>
        /// Everything that the window takes from the theme, except the color of the mode in use. It is made once and nothing in it changes, so a new theme is
        /// one change for the window, not one for each color.
        /// </summary>
        public ResourceDictionary Resources
        {
            get
            {
                if (resources != null) return resources;
                var made = new ResourceDictionary();
                foreach (var pair in new[] { ("Text", Text), ("Muted", Muted), ("Faint", Faint), ("Cpu", Cpu), ("Gpu", Gpu), ("Chassis", Chassis), ("Warning", Warning), ("Night", Night), ("Dusk", Dusk), ("Card", Card),
                    ("CardEdge", CardEdge), ("Raised", Raised), ("Line", Line), ("Outline", Outline), ("OnAccent", OnAccent), ("CpuLine", CpuLine), ("GpuLine", GpuLine), ("ChassisLine", ChassisLine), ("DailyColor", Daily), ("GamesColor", Games), ("MaximumColor", Maximum) }) made[pair.Item1] = Metal.Solid(pair.Item2);
                made["Sky"] = Frozen(new LinearGradientBrush(Night, Dusk, 90));
                made["Sunset"] = Frozen(new LinearGradientBrush(new GradientStopCollection(Strip.Select((color, i) => new GradientStop(color, i / (Strip.Length - 1.0)))), 0));
                made["Round"] = new CornerRadius(Round);
                made["RoundSmall"] = new CornerRadius(RoundSmall);
                made["CardEdgeSize"] = Sharp ? new Thickness(2, 0, 0, 0) : new Thickness(Dark ? 0 : 1);
                made["Theme"] = this;
                return resources = made;
            }
        }

        private static Brush Frozen(Brush brush)
        {
            brush.Freeze();
            return brush;
        }

        private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

        public static readonly ColorSet Synthwave = new ColorSet
        {
            Name = "Synthwave", Night = Rgb(0x150D26), Dusk = Rgb(0x1A1030), Card = Rgb(0x271A45), Raised = Rgb(0x35255C), CardEdge = Rgb(0x271A45),
            Line = Rgb(0x523C85), Outline = Rgb(0x7A5FC0), Text = Rgb(0xF3ECFF), Muted = Rgb(0xB5A6D6), Faint = Rgb(0x7C6BA3), OnAccent = Rgb(0x150D26),
            Daily = Rgb(0x2DE2E6), Games = Rgb(0xFF9A3C), Maximum = Rgb(0xFF5A9E), NoMode = Rgb(0xA99AD0), Cpu = Rgb(0xFF8AD8), Gpu = Rgb(0x4DE1FF), Chassis = Rgb(0xFFC15E),
            Warning = Rgb(0xFFD319), Cool = Rgb(0x4DD8FF), Normal = Rgb(0x5EE59A), Warm = Rgb(0xFFD319), Hot = Rgb(0xFF8A94),
            CpuLine = Rgb(0xE85FB4), GpuLine = Rgb(0x17A2C8), ChassisLine = Rgb(0xC98A00), SsdLine = Rgb(0x8F7BFF),
            Metal = new Metal(true, Rgb(0xFFFFFF), Rgb(0xD6C8F7), Rgb(0x9A83D6), Rgb(0x8F78CF), Rgb(0xF0A8D8), Rgb(0xFFE3F5)),
            Strip = new[] { Rgb(0xFFD319), Rgb(0xFF901F), Rgb(0xFF2975), Rgb(0xC81EFF) }
        };

        public static readonly ColorSet Cyberpunk = new ColorSet
        {
            Name = "Cyberpunk", Sharp = true, Night = Rgb(0x08080C), Dusk = Rgb(0x0B0B10), Card = Rgb(0x15151E), Raised = Rgb(0x24242F), CardEdge = Rgb(0x4B4716),
            Line = Rgb(0x4B4716), Outline = Rgb(0x9A9230), Text = Rgb(0xF5F5E8), Muted = Rgb(0xB9B79A), Faint = Rgb(0x77755F), OnAccent = Rgb(0x0B0B10),
            Daily = Rgb(0xFCEE0A), Games = Rgb(0x00E5FF), Maximum = Rgb(0xFF6478), NoMode = Rgb(0xA9A78C), Cpu = Rgb(0xFF7DAE), Gpu = Rgb(0x3FD0EA), Chassis = Rgb(0xE8B84A),
            Warning = Rgb(0xFCEE0A), Cool = Rgb(0x00E5FF), Normal = Rgb(0x4DF0A0), Warm = Rgb(0xFCEE0A), Hot = Rgb(0xFF7A8C),
            CpuLine = Rgb(0xFF4D8D), GpuLine = Rgb(0x12A5C4), ChassisLine = Rgb(0xC08F00), SsdLine = Rgb(0x8F7BFF),
            Metal = new Metal(true, Rgb(0xFFFBE0), Rgb(0xE8D97A), Rgb(0xA08F3A), Rgb(0x94832F), Rgb(0xDCC45A), Rgb(0xFFF2B8)),
            Strip = new[] { Rgb(0xFCEE0A), Rgb(0xFCEE0A) }
        };

        public static readonly ColorSet WindowsDark = new ColorSet
        {
            Name = "Dark", Night = Rgb(0x181818), Dusk = Rgb(0x1C1C1C), Card = Rgb(0x282828), Raised = Rgb(0x383838), CardEdge = Rgb(0x282828),
            Line = Rgb(0x4A4A4A), Outline = Rgb(0x8A8A8A), Text = Rgb(0xF4F4F4), Muted = Rgb(0xBDBDBD), Faint = Rgb(0x808080), OnAccent = Rgb(0x101010),
            Daily = Rgb(0x60CDFF), Games = Rgb(0xFFB066), Maximum = Rgb(0xFF8AB5), NoMode = Rgb(0xB8B8B8), Cpu = Rgb(0xFF8AD0), Gpu = Rgb(0x7CC7F5), Chassis = Rgb(0xF0BE5A),
            Warning = Rgb(0xFCE100), Cool = Rgb(0x60CDFF), Normal = Rgb(0x6CCB5F), Warm = Rgb(0xFCE100), Hot = Rgb(0xFF99A4),
            CpuLine = Rgb(0xE0589F), GpuLine = Rgb(0x17A2C8), ChassisLine = Rgb(0xC98A00), SsdLine = Rgb(0x8F7BFF),
            Metal = new Metal(true, Rgb(0xFFFFFF), Rgb(0xCDD3DA), Rgb(0x8E97A3), Rgb(0x858E9A), Rgb(0xB9C1CA), Rgb(0xECF0F4)), Strip = new[] { Rgb(0x60CDFF), Rgb(0x60CDFF) }
        };

        public static readonly ColorSet WindowsLight = new ColorSet
        {
            Name = "Light", Dark = false, Night = Rgb(0xEDEDED), Dusk = Rgb(0xF3F3F3), Card = Rgb(0xFFFFFF), Raised = Rgb(0xEAEAEA), CardEdge = Rgb(0xE2E2E2),
            Line = Rgb(0xD0D0D0), Outline = Rgb(0x757575), Text = Rgb(0x1B1B1B), Muted = Rgb(0x5A5A5A), Faint = Rgb(0x8A8A8A), OnAccent = Rgb(0xFFFFFF),
            Daily = Rgb(0x005FB8), Games = Rgb(0x9A4A00), Maximum = Rgb(0xB3246B), NoMode = Rgb(0x5F5F5F), Cpu = Rgb(0xB0307C), Gpu = Rgb(0x006597), Chassis = Rgb(0x8A5200),
            Warning = Rgb(0x7F5300), Cool = Rgb(0x00658F), Normal = Rgb(0x0E6F0E), Warm = Rgb(0x7F5300), Hot = Rgb(0xB8271A),
            CpuLine = Rgb(0xC2388A), GpuLine = Rgb(0x0B7FB8), ChassisLine = Rgb(0xB86E00), SsdLine = Rgb(0x6A4CE2),
            Metal = new Metal(false, Rgb(0x8B96A2), Rgb(0x66717E), Rgb(0x424B56), Rgb(0x3D4651), Rgb(0x5C6774), Rgb(0x7F8A97)), Strip = new[] { Rgb(0x005FB8), Rgb(0x005FB8) }
        };
    }

    /// <summary>The theme in use. Change it only from the thread of the windows.</summary>
    public static class Look
    {
        public static ThemeChoice Choice { get; private set; } = ThemeChoice.Synthwave;
        public static ColorSet Colors { get; private set; } = ColorSet.Synthwave;

        /// <summary>The colors changed, so everything must be drawn again.</summary>
        public static event Action Changed;

        public static void Use(ThemeChoice choice)
        {
            Choice = choice;
            Refresh();
        }

        /// <summary>Windows may have changed between light and dark.</summary>
        public static void Refresh()
        {
            ColorSet now = For(Choice);
            if (now == Colors) return;
            Colors = now;
            Changed?.Invoke();
        }

        public static ColorSet For(ThemeChoice choice)
        {
            switch (choice)
            {
                case ThemeChoice.Light: return ColorSet.WindowsLight;
                case ThemeChoice.Dark: return ColorSet.WindowsDark;
                case ThemeChoice.Cyberpunk: return ColorSet.Cyberpunk;
                case ThemeChoice.Windows: return WindowsIsLight() ? ColorSet.WindowsLight : ColorSet.WindowsDark;
                default: return ColorSet.Synthwave;
            }
        }

        private static bool WindowsIsLight()
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light != 0; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>The colors of the theme in use.</summary>
    public static class Palette
    {
        public static Color Night => Look.Colors.Night;
        public static Color Dusk => Look.Colors.Dusk;
        public static Color Card => Look.Colors.Card;
        public static Color Raised => Look.Colors.Raised;
        public static Color Line => Look.Colors.Line;
        public static Color Text => Look.Colors.Text;
        public static Color Muted => Look.Colors.Muted;
        public static Color OnAccent => Look.Colors.OnAccent;
        public static Color Daily => Look.Colors.Daily;
        public static Color NoMode => Look.Colors.NoMode;
        public static Color Cpu => Look.Colors.Cpu;
        public static Color Gpu => Look.Colors.Gpu;

        public static Color Mode(ModeId? mode) => Look.Colors.Mode(mode);
    }
}
