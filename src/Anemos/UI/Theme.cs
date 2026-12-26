using System;
using System.Drawing;
using System.IO;
using Anemos.Config;

namespace Anemos.UI
{
    /// <summary>The icons of the tray. Like the icon of the application, their shape is always the same.</summary>
    internal static class Theme
    {
        private const string LetterFont = "Segoe UI";

        /// <summary>The same color for the tray, which does not use WPF.</summary>
        public static Color Gdi(System.Windows.Media.Color c) => Color.FromArgb(c.R, c.G, c.B);

        /// <summary>Tray icon: the first letter of the mode, so it does not depend on color alone. The colors are the same in light and dark.</summary>
        public static Icon TrayIcon(ModeId? mode)
        {
            byte[] file = AppIcon.ToIco(size => AppIcon.Paint(size, g =>
            {
                using (var fill = new SolidBrush(Gdi(ColorSet.WindowsDark.Mode(mode))))
                using (var shape = AppIcon.Tile(size))
                    g.FillPath(fill, shape);
                using (var font = new Font(LetterFont, size * 0.72f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var letter = new SolidBrush(Gdi(ColorSet.WindowsDark.OnAccent)))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(mode == null ? "A" : mode.ToString().Substring(0, 1), font, letter, new RectangleF(0, size * 0.02f, size, size), format);
            }), 16, 20, 24, 32);
            using (var stream = new MemoryStream(file))
                return new Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        }

        /// <summary>A number for the tray, drawn once at the size that Windows uses, over a line that tells which part it is. It has its own background,
        /// so it can be read on a light or a dark taskbar.</summary>
        public static Icon MeterIcon(string text, Color color, Color line) => Small(size => DrawMeter(size, text, color, line));

        private static Icon Small(Func<int, Bitmap> draw)
        {
            int needed = System.Windows.Forms.SystemInformation.SmallIconSize.Width;
            using (var stream = new MemoryStream(AppIcon.ToIco(draw, needed)))
                return new Icon(stream, needed, needed);
        }

        public static Bitmap DrawMeter(int size, string text, Color color, Color line) => AppIcon.Paint(size, g =>
        {
            using (var fill = new SolidBrush(Gdi(Palette.Back)))
            using (var shape = AppIcon.Tile(size))
                g.FillPath(fill, shape);
            int thick = Math.Max(2, (int)Math.Round(size * 0.1));
            using (var under = new SolidBrush(line))
                g.FillRectangle(under, (int)(size * 0.2), size - thick, size - 2 * (int)(size * 0.2), thick);
            using (var font = new Font(LetterFont, size * (text.Length > 2 ? 0.5f : 0.7f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, brush, new RectangleF(0, -size * 0.06f, size, size), format);
        });

        /// <summary>The Fn lock in the tray. On, it has the color of the mode, as in its notice on the screen. That color can be told from a light and from
        /// a dark taskbar, whatever Windows says for apps. Off, it has gray letters on the background of the numbers.</summary>
        public static Icon FnIcon(bool on, ModeId? mode) => Small(size => DrawFn(size, on, mode));

        public static Bitmap DrawFn(int size, bool on, ModeId? mode) => AppIcon.Paint(size, g =>
        {
            using (var fill = new SolidBrush(Gdi(on ? ColorSet.WindowsDark.Mode(mode) : Palette.Back)))
            using (var shape = AppIcon.Tile(size))
                g.FillPath(fill, shape);
            using (var font = new Font(LetterFont, size * 0.7f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(Gdi(on ? ColorSet.WindowsDark.OnAccent : Palette.Muted)))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("Fn", font, brush, new RectangleF(0, 0, size, size), format);
        });
    }
}
