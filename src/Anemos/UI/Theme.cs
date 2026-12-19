using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using Anemos.Config;

namespace Anemos.UI
{
    /// <summary>Icons drawn in code, so the repository holds no binary files. Each theme has its own shapes and colors.</summary>
    internal static class Theme
    {
        /// <summary>The same color for the tray, which does not use WPF.</summary>
        public static Color Gdi(System.Windows.Media.Color c) => Color.FromArgb(c.R, c.G, c.B);

        /// <summary>Tray icon: the first letter of the mode, so it does not depend on color alone.</summary>
        public static Icon TrayIcon(ModeId? mode)
        {
            byte[] file = ToIco(size => Draw(size, g =>
            {
                using (var fill = new SolidBrush(Gdi(Palette.Mode(mode))))
                using (var shape = Tile(size))
                    g.FillPath(fill, shape);
                using (var font = new Font(LetterFont, size * 0.72f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var letter = new SolidBrush(Gdi(Palette.OnAccent)))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(mode == null ? "A" : mode.ToString().Substring(0, 1), font, letter, new RectangleF(0, size * 0.02f, size, size), format);
            }), 16, 20, 24, 32);
            using (var stream = new MemoryStream(file))
                return new Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        }

        /// <summary>A number for the tray, drawn once at the size that Windows uses, over a line that tells which part it is. It has its own background,
        /// so it can be read on a light or a dark taskbar.</summary>
        public static Icon MeterIcon(string text, Color color, Color line)
        {
            int needed = System.Windows.Forms.SystemInformation.SmallIconSize.Width;
            using (var stream = new MemoryStream(ToIco(size => DrawMeter(size, text, color, line), needed)))
                return new Icon(stream, needed, needed);
        }

        public static Bitmap DrawMeter(int size, string text, Color color, Color line) => Draw(size, g =>
        {
            using (var fill = new SolidBrush(Gdi(Palette.Night)))
            using (var shape = Tile(size))
                g.FillPath(fill, shape);
            int thick = Math.Max(2, (int)Math.Round(size * 0.1));
            using (var under = new SolidBrush(line))
                g.FillRectangle(under, (int)(size * 0.2), size - thick, size - 2 * (int)(size * 0.2), thick);
            using (var font = new Font(LetterFont, size * (text.Length > 2 ? 0.5f : 0.7f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(text, font, brush, new RectangleF(0, -size * 0.06f, size, size), format);
        });

        private static string LetterFont => Look.Colors.Style == DrawingStyle.Cyberpunk ? "Bahnschrift" : "Segoe UI";

        /// <summary>Application icon as an ICO file: an A whose bar is a line of wind.</summary>
        public static byte[] AppIcon() => ToIco(DrawAppIcon, 16, 20, 24, 32, 40, 48, 64, 256);

        public static Bitmap DrawAppIcon(int size) => Draw(size, g =>
        {
            bool small = size < 32;         // thicker lines and no gap around the wind
            ColorSet colors = Look.Colors;
            using (var shape = Tile(size))
            {
                if (colors.Style == DrawingStyle.Cyberpunk) DrawSharpIcon(g, size, small, shape);
                else if (colors.Style == DrawingStyle.Synthwave)
                    DrawRoundIcon(g, size, small, shape, new[] { Rgb(0x2B1055), colors.Night }, new[] { colors.Daily, Rgb(0x8A7CFF), Rgb(0xFF2975) }, Rgb(0x1D1038), colors.Text);
                else if (colors.Dark) DrawRoundIcon(g, size, small, shape, new[] { Rgb(0x0A6CC4), Rgb(0x064A8C) }, new[] { Rgb(0xFFFFFF), Rgb(0xFFFFFF) }, Rgb(0x07539A), Rgb(0x9ADBFF));
                else
                {
                    DrawRoundIcon(g, size, small, shape, new[] { Rgb(0xFFFFFF), Rgb(0xE9F2FB) }, new[] { Rgb(0x0A6CC4), Rgb(0x064A8C) }, Rgb(0xF2F7FC), Rgb(0x12A0D8));
                    g.ResetTransform();
                    using (var edge = new Pen(Color.FromArgb(0xB4, 0xC4, 0xD4), Math.Max(1, size * 0.02f)) { Alignment = PenAlignment.Inset }) g.DrawPath(edge, shape);
                }
            }
        });

        private static System.Windows.Media.Color Rgb(int value) => System.Windows.Media.Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

        private static void DrawRoundIcon(Graphics g, int size, bool small, GraphicsPath shape, System.Windows.Media.Color[] back, System.Windows.Media.Color[] letter, System.Windows.Media.Color gapColor, System.Windows.Media.Color windColor)
        {
            using (var fill = Vertical(0, size, back)) g.FillPath(fill, shape);
            g.ScaleTransform(size / 100f, size / 100f);
            using (var legs = Vertical(16, 84, letter))
            using (var pen = RoundPen(legs, small ? 13 : 11))
                g.DrawLines(pen, new[] { new PointF(21, 80), new PointF(45, 20), new PointF(69, 80) });
            using (var wind = new GraphicsPath())
            {
                float radius = small ? 10 : 9.5f;
                wind.AddLine(small ? 14 : 12, 60, 76, 60);
                wind.AddArc(76 - radius, 60 - 2 * radius, 2 * radius, 2 * radius, 90, small ? -200 : -235);
                using (var gap = new SolidBrush(Gdi(gapColor)))
                using (var pen = new Pen(gap, 15))
                    if (!small) g.DrawPath(pen, wind);
                using (var light = new SolidBrush(Gdi(windColor)))
                using (var pen = RoundPen(light, small ? 9 : 7))
                    g.DrawPath(pen, wind);
            }
        }

        /// <summary>Cyberpunk: black with cut corners, and the same A with straight lines.</summary>
        private static void DrawSharpIcon(Graphics g, int size, bool small, GraphicsPath shape)
        {
            ColorSet colors = Look.Colors;
            using (var edge = new SolidBrush(Gdi(colors.Daily))) g.FillPath(edge, shape);
            float thick = Math.Max(1, (float)Math.Round(size * 0.05f)), inside = 1 - 2 * thick / size;
            g.TranslateTransform(thick, thick);
            g.ScaleTransform(inside, inside);
            using (var fill = new SolidBrush(Gdi(colors.Night))) g.FillPath(fill, shape);
            g.ResetTransform();
            g.ScaleTransform(size / 100f, size / 100f);
            using (var pen = new Pen(Gdi(colors.Daily), small ? 13 : 10) { LineJoin = LineJoin.Miter, MiterLimit = 3 })
                g.DrawLines(pen, new[] { new PointF(24, 82), new PointF(46, 24), new PointF(68, 82) });
            var wind = new[] { new PointF(14, 62), new PointF(74, 62), new PointF(83, 53), new PointF(83, 42), new PointF(72, 42) };
            using (var gap = new Pen(Gdi(colors.Night), 15))
                if (!small) g.DrawLines(gap, wind);
            using (var pen = new Pen(Gdi(colors.Games), small ? 10 : 7) { LineJoin = LineJoin.Miter })
                g.DrawLines(pen, wind);
        }

        private static Pen RoundPen(Brush brush, float width) => new Pen(brush, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        private static LinearGradientBrush Vertical(float top, float bottom, params System.Windows.Media.Color[] colors)
        {
            var blend = new ColorBlend(colors.Length);
            for (int i = 0; i < colors.Length; i++)
            {
                blend.Colors[i] = Gdi(colors[i]);
                blend.Positions[i] = i / (float)(colors.Length - 1);
            }
            return new LinearGradientBrush(new PointF(0, top), new PointF(0, bottom), Color.Black, Color.Black) { InterpolationColors = blend, WrapMode = WrapMode.TileFlipXY };
        }

        /// <summary>The shape behind every icon: very round in Synthwave, a little in Windows, and with two cut corners in Cyberpunk.</summary>
        private static GraphicsPath Tile(int size)
        {
            var path = new GraphicsPath();
            if (Look.Colors.Style == DrawingStyle.Cyberpunk)
            {
                float cut = size * 0.22f;
                path.AddPolygon(new[] { new PointF(cut, 0), new PointF(size, 0), new PointF(size, size - cut), new PointF(size - cut, size), new PointF(0, size), new PointF(0, cut) });
                return path;
            }
            float d = size * (Look.Colors.Style == DrawingStyle.Synthwave ? 0.44f : 0.3f), end = size - d;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(end, 0, d, d, 270, 90);
            path.AddArc(end, end, d, d, 0, 90);
            path.AddArc(0, end, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Bitmap Draw(int size, Action<Graphics> paint)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                paint(g);
            }
            return bitmap;
        }

        /// <summary>ICO file with one PNG image per size.</summary>
        private static byte[] ToIco(Func<int, Bitmap> draw, params int[] sizes)
        {
            var images = new List<byte[]>();
            foreach (int size in sizes)
                using (var bitmap = draw(size))
                using (var png = new MemoryStream())
                {
                    bitmap.Save(png, ImageFormat.Png);
                    images.Add(png.ToArray());
                }
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    writer.Write((byte)(sizes[i] % 256));      // 0 means 256
                    writer.Write((byte)(sizes[i] % 256));
                    writer.Write((short)0);
                    writer.Write((short)1);
                    writer.Write((short)32);
                    writer.Write(images[i].Length);
                    writer.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] image in images) writer.Write(image);
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
