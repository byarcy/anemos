using System;
using System.Windows;
using System.Windows.Media;
using Anemos.Config;
using Microsoft.Win32;

namespace Anemos.UI
{
    /// <summary>
    /// The colors of the window, light or dark. Every text color has a contrast of at least 4.5 on the backgrounds where it is used, except Faint, which is only for
    /// the signature. The colors of the chart lines were checked for color blindness too (docs/DESIGN.md).
    /// </summary>
    public sealed class ColorSet
    {
        public string Name { get; private set; }
        public bool Dark { get; private set; } = true;

        /// <summary>The background of the window, its title bar, the overlay and the tray numbers.</summary>
        public Color Back { get; private set; }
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
        /// Every color of the window except the one of the mode in use. It is made once and nothing in it changes, so going from light to dark is one change
        /// for the window, not one for each color.
        /// </summary>
        public ResourceDictionary Resources
        {
            get
            {
                if (resources != null) return resources;
                var made = new ResourceDictionary();
                foreach (var pair in new[] { ("Text", Text), ("Muted", Muted), ("Faint", Faint), ("Cpu", Cpu), ("Gpu", Gpu), ("Chassis", Chassis), ("Warning", Warning), ("Back", Back), ("Card", Card),
                    ("CardEdge", CardEdge), ("Raised", Raised), ("Line", Line), ("Outline", Outline), ("OnAccent", OnAccent), ("CpuLine", CpuLine), ("GpuLine", GpuLine), ("ChassisLine", ChassisLine), ("DailyColor", Daily), ("GamesColor", Games), ("MaximumColor", Maximum) }) made[pair.Item1] = Metal.Solid(pair.Item2);
                made["CardEdgeSize"] = new Thickness(Dark ? 0 : 1);
                made["Colors"] = this;
                return resources = made;
            }
        }

        private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

        public static readonly ColorSet WindowsDark = new ColorSet
        {
            Name = "Dark", Back = Rgb(0x1C1C1C), Card = Rgb(0x282828), Raised = Rgb(0x383838), CardEdge = Rgb(0x282828),
            Line = Rgb(0x4A4A4A), Outline = Rgb(0x8A8A8A), Text = Rgb(0xF4F4F4), Muted = Rgb(0xBDBDBD), Faint = Rgb(0x808080), OnAccent = Rgb(0x101010),
            Daily = Rgb(0x60CDFF), Games = Rgb(0xFFB066), Maximum = Rgb(0xFF8AB5), NoMode = Rgb(0xB8B8B8), Cpu = Rgb(0xFF8AD0), Gpu = Rgb(0x7CC7F5), Chassis = Rgb(0xF0BE5A),
            Warning = Rgb(0xFCE100), Cool = Rgb(0x60CDFF), Normal = Rgb(0x6CCB5F), Warm = Rgb(0xFCE100), Hot = Rgb(0xFF99A4),
            CpuLine = Rgb(0xE0589F), GpuLine = Rgb(0x17A2C8), ChassisLine = Rgb(0xC98A00), SsdLine = Rgb(0x8F7BFF),
            Metal = new Metal(true, Rgb(0xFFFFFF), Rgb(0xCDD3DA), Rgb(0x8E97A3), Rgb(0x858E9A), Rgb(0xB9C1CA), Rgb(0xECF0F4))
        };

        public static readonly ColorSet WindowsLight = new ColorSet
        {
            Name = "Light", Dark = false, Back = Rgb(0xF3F3F3), Card = Rgb(0xFFFFFF), Raised = Rgb(0xEAEAEA), CardEdge = Rgb(0xE2E2E2),
            Line = Rgb(0xD0D0D0), Outline = Rgb(0x757575), Text = Rgb(0x1B1B1B), Muted = Rgb(0x5A5A5A), Faint = Rgb(0x8A8A8A), OnAccent = Rgb(0xFFFFFF),
            Daily = Rgb(0x005FB8), Games = Rgb(0x9A4A00), Maximum = Rgb(0xB3246B), NoMode = Rgb(0x5F5F5F), Cpu = Rgb(0xB0307C), Gpu = Rgb(0x006597), Chassis = Rgb(0x8A5200),
            Warning = Rgb(0x7F5300), Cool = Rgb(0x00658F), Normal = Rgb(0x0E6F0E), Warm = Rgb(0x7F5300), Hot = Rgb(0xB8271A),
            CpuLine = Rgb(0xC2388A), GpuLine = Rgb(0x0B7FB8), ChassisLine = Rgb(0xB86E00), SsdLine = Rgb(0x6A4CE2),
            Metal = new Metal(false, Rgb(0x8B96A2), Rgb(0x66717E), Rgb(0x424B56), Rgb(0x3D4651), Rgb(0x5C6774), Rgb(0x7F8A97))
        };
    }

    /// <summary>The light or the dark colors, as Windows says for apps. Change them only from the thread of the windows.</summary>
    public static class Look
    {
        public static ColorSet Colors { get; private set; } = OfWindows();

        /// <summary>The colors changed, so everything must be drawn again.</summary>
        public static event Action Changed;

        /// <summary>Windows may have changed between light and dark.</summary>
        public static void Refresh() => Use(OfWindows());

        internal static void Use(ColorSet colors)
        {
            if (colors == Colors) return;
            Colors = colors;
            Changed?.Invoke();
        }

        internal static ColorSet OfWindows()
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int light && light != 0 ? ColorSet.WindowsLight : ColorSet.WindowsDark; }
            catch (Exception) { return ColorSet.WindowsDark; }
        }
    }

    /// <summary>The colors in use, and the corners of the cards and of the buttons.</summary>
    public static class Palette
    {
        public static readonly CornerRadius Round = new CornerRadius(8), RoundSmall = new CornerRadius(6);

        public static Color Back => Look.Colors.Back;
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
