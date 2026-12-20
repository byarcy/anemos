using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace Anemos.UI
{
    /// <summary>
    /// The icon of the application: an A whose bar is a line of wind. It is the same in every theme. It is drawn in code, so the repository holds no
    /// binary files: the AppIcon project uses this file too, and writes the icon that goes inside the executables.
    /// </summary>
    public static class AppIcon
    {
        /// <summary>As an ICO file.</summary>
        public static byte[] ToFile() => ToIco(Draw, 16, 20, 24, 32, 40, 48, 64, 256);

        public static Bitmap Draw(int size) => Paint(size, g =>
        {
            bool small = size < 32;         // thicker lines and no gap around the wind
            using (var shape = Tile(size))
            using (var fill = new LinearGradientBrush(new PointF(0, 0), new PointF(0, size), Rgb(0x0A6CC4), Rgb(0x064A8C)) { WrapMode = WrapMode.TileFlipXY })
                g.FillPath(fill, shape);
            g.ScaleTransform(size / 100f, size / 100f);
            using (var pen = RoundPen(Color.White, small ? 13 : 11))
                g.DrawLines(pen, new[] { new PointF(21, 80), new PointF(45, 20), new PointF(69, 80) });
            using (var wind = new GraphicsPath())
            {
                float radius = small ? 10 : 9.5f;
                wind.AddLine(small ? 14 : 12, 60, 76, 60);
                wind.AddArc(76 - radius, 60 - 2 * radius, 2 * radius, 2 * radius, 90, small ? -200 : -235);
                using (var gap = new Pen(Rgb(0x07539A), 15))
                    if (!small) g.DrawPath(gap, wind);
                using (var pen = RoundPen(Rgb(0x9ADBFF), small ? 9 : 7))
                    g.DrawPath(pen, wind);
            }
        });

        private static Color Rgb(int value) => Color.FromArgb(value >> 16, value >> 8 & 0xFF, value & 0xFF);

        private static Pen RoundPen(Color color, float width) => new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        /// <summary>The shape behind every icon, also those of the tray.</summary>
        internal static GraphicsPath Tile(int size)
        {
            var path = new GraphicsPath();
            float d = size * 0.3f, end = size - d;
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(end, 0, d, d, 270, 90);
            path.AddArc(end, end, d, d, 0, 90);
            path.AddArc(0, end, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static Bitmap Paint(int size, Action<Graphics> paint)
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
        internal static byte[] ToIco(Func<int, Bitmap> draw, params int[] sizes)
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
