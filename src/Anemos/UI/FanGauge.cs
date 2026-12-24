using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>The speed of one fan as an arc around a picture of the fan.</summary>
    public sealed class FanGauge : ThemeDrawing
    {
        internal const int FullSpeed = Noise.FullSpeed;
        private const double Start = 135, Sweep = 270, Radius = 73, Thick = 7, FanRadius = 65, Middle = 79;
        private int? rpm = 0;
        private Color accent;

        public string Title { get; set; } = "";

        /// <param name="speed">In RPM, or null when nobody reads it.</param>
        public void Show(int? speed, Color color)
        {
            if (speed == rpm && color == accent) return;
            rpm = speed;
            accent = color;
            AutomationProperties.SetName(this, rpm == null ? $"{Title}: speed not read" : $"{Title}: {rpm} RPM");
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available) => new Size(170, 188);

        /// <summary>The size of the picture on the screen where that visual is.</summary>
        internal static double PicturePixels(Visual visual) => 2 * FanRadius * VisualTreeHelper.GetDpi(visual).DpiScaleX;

        protected override void OnRender(DrawingContext drawing)
        {
            var center = new Point(RenderSize.Width / 2, Middle);
            double part = Math.Max(0, Math.Min(1, (rpm ?? 0) / (double)FullSpeed));
            drawing.DrawGeometry(null, Line(Palette.Raised, Thick), Arc(center, Radius, Start, Sweep));
            if (part > 0.005) drawing.DrawGeometry(null, Line(accent, Thick), Arc(center, Radius, Start, Sweep * part));
            var picture = new Rect(center.X - FanRadius, center.Y - FanRadius, 2 * FanRadius, 2 * FanRadius);
            if (rpm == null) drawing.PushOpacity(0.4);
            drawing.DrawImage(FanPicture.Of(Look.Colors, PicturePixels(this)), picture);
            if (rpm == null) drawing.Pop();
            void Write(FormattedText text, double top, double left) => drawing.DrawText(text, new Point(left, top));
            FormattedText number = Label(rpm?.ToString(CultureInfo.InvariantCulture) ?? "-", 23, Palette.Text, true), unit = Label("RPM", 12, Palette.Muted);
            double from = center.X - (number.Width + 5 + unit.Width) / 2;
            Write(number, 140, from);
            Write(unit, 140 + number.Baseline - unit.Baseline, from + number.Width + 5);
            FormattedText title = Label(rpm == null ? Title : $"{Title}, {part * 100:0} %", 12, Palette.Muted);
            Write(title, 170, center.X - title.Width / 2);
        }
    }

    /// <summary>
    /// A laptop fan drawn like a photograph: a round housing with screws, a dark opening and many thin metal blades around a turned hub. It is drawn once for each
    /// size, in light and dark, and kept as a picture. It never turns: moving it would take processor time for nothing.
    /// </summary>
    internal static class FanPicture
    {
        private const int Blades = 47;
        private const double Opening = 82;
        private const double Light = 235;       // the light comes from above, a little from the left
        private static readonly Dictionary<(ColorSet, int), ImageSource> made = new Dictionary<(ColorSet, int), ImageSource>();

        private static int Size(double pixels) => Math.Max(16, (int)Math.Round(pixels));

        public static bool IsMade(ColorSet colors, double pixels)
        {
            lock (made) return made.ContainsKey((colors, Size(pixels)));
        }

        /// <param name="pixels">The size on the screen.</param>
        public static ImageSource Of(ColorSet colors, double pixels)
        {
            lock (made)         // if DrawAhead is making it, the window waits for it
            {
                int size = Size(pixels);
                return made.TryGetValue((colors, size), out ImageSource picture) ? picture : made[(colors, size)] = Make(colors, size);
            }
        }

        private static ImageSource Make(ColorSet colors, int size)
        {
            var visual = new DrawingVisual();
            using (DrawingContext drawing = visual.RenderOpen())
            {
                drawing.PushTransform(new ScaleTransform(size / 200.0, size / 200.0));
                drawing.PushTransform(new TranslateTransform(100, 100));
                Draw(drawing, colors);
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static Point At(double radius, double degrees) => new Point(radius * Math.Cos(degrees * Math.PI / 180), radius * Math.Sin(degrees * Math.PI / 180));

        private static readonly Color White = Colors.White, Black = Colors.Black;

        /// <summary>On a square from -100 to 100.</summary>
        private static void Draw(DrawingContext drawing, ColorSet colors)
        {
            Color bright = colors.Dark ? colors.Metal.Colors[1] : Color.FromRgb(0xC3, 0xCA, 0xD2), middle = colors.Dark ? colors.Metal.Colors[3] : Color.FromRgb(0x7C, 0x87, 0x93);
            Color frame = Metal.Mix(middle, Black, 0.50), night = Metal.Mix(middle, Black, 0.90);
            var center = new Point();

            // The housing: a ring with a bevel and six screws.
            drawing.DrawEllipse(Slope(Metal.Mix(frame, White, 0.34), frame, Metal.Mix(frame, Black, 0.42)), new Pen(Slope(Metal.Mix(frame, White, 0.70), Metal.Mix(frame, White, 0.15), Metal.Mix(frame, Black, 0.70)), 2), center, 98, 98);
            for (int i = 0; i < 6; i++) Screw(drawing, At(90, 30 + 60 * i), bright, middle, 17 * i * i);

            // The opening: an edge that shines at the top, and a deep shadow inside.
            drawing.DrawEllipse(null, new Pen(Slope(Metal.Mix(bright, White, 0.45), middle, Metal.Mix(middle, Black, 0.55)), 3), center, Opening + 2, Opening + 2);
            drawing.DrawEllipse(Metal.Solid(night), new Pen(Slope(Metal.Mix(middle, Black, 0.75), Metal.Mix(middle, Black, 0.55), Metal.Mix(bright, Black, 0.10)), 2), center, Opening, Opening);

            for (int i = 0; i < Blades; i++) Blade(drawing, 360.0 * i / Blades, bright, middle);

            // The blades disappear in the shadow under the ring and around the hub.
            var shade = new RadialGradientBrush(new GradientStopCollection(new[] { Clear(0.62, 0), Clear(0.86, 0.10), Clear(1, 0.62) })) { MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = Opening, RadiusY = Opening };
            drawing.DrawEllipse(shade, null, center, Opening, Opening);
            var under = new RadialGradientBrush(new GradientStopCollection(new[] { Clear(0.68, 0.85), Clear(1, 0) })) { MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = 52, RadiusY = 52 };
            drawing.DrawEllipse(under, null, center, 52, 52);

            Hub(drawing, bright, middle);
        }

        private static GradientStop Clear(double place, double opacity) => new GradientStop(Color.FromArgb((byte)(255 * opacity), 0, 0, 0), place);

        private static Brush Slope(Color above, Color between, Color below) =>
            new LinearGradientBrush(new GradientStopCollection(new[] { new GradientStop(above, 0), new GradientStop(between, 0.5), new GradientStop(below, 1) }), new Point(0.2, 0), new Point(0.8, 1));

        /// <summary>How much light comes from there to the eye, from 0 to 1: two bright sides and two dark ones, as on turned metal.</summary>
        private static double Shine(double degrees) => Math.Pow(0.5 + 0.5 * Math.Cos(2 * (degrees - Light) * Math.PI / 180), 1.6);

        /// <summary>A thin blade that bends back, with its lit edge.</summary>
        private static void Blade(DrawingContext drawing, double angle, Color bright, Color middle)
        {
            const int steps = 7;
            const double inner = 34, outer = 80, bend = 34;
            Point Along(int i, double wide)
            {
                double part = i / (double)steps, radius = inner + (outer - inner) * part, turn = angle + bend * Math.Pow(part, 1.5);
                return At(radius, turn + wide * (1.2 + 1.1 * part) / radius * 180 / Math.PI);
            }
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(Along(0, -1), true, true);
                draw.PolyLineTo(Enumerable.Range(1, steps).Select(i => Along(i, -1)).Concat(Enumerable.Range(0, steps + 1).Select(i => Along(steps - i, 1))).ToList(), false, false);
            }
            double shine = Shine(angle + bend * 0.6), above = 0.5 - 0.5 * Math.Sin((angle + bend * 0.6) * Math.PI / 180);
            Color face = Metal.Mix(Metal.Mix(middle, Black, 0.52), bright, 0.12 + 0.62 * shine + 0.16 * above);
            drawing.DrawGeometry(Metal.Solid(face), null, shape);
            var edge = new StreamGeometry();
            using (var draw = edge.Open())
            {
                draw.BeginFigure(Along(0, -1), false, false);
                draw.PolyLineTo(Enumerable.Range(1, steps).Select(i => Along(i, -1)).ToList(), true, true);
            }
            drawing.DrawGeometry(null, new Pen(Metal.Solid(Metal.Mix(face, White, 0.30 + 0.35 * shine)), 0.9), edge);
        }

        /// <summary>A turned cap: thin slices with the light of their direction, fine circles and a small center.</summary>
        private static void Hub(DrawingContext drawing, Color bright, Color middle)
        {
            var center = new Point();
            drawing.DrawEllipse(Slope(Metal.Mix(bright, White, 0.55), middle, Metal.Mix(middle, Black, 0.60)), null, center, 38, 38);
            const int slices = 90;
            Color dark = Metal.Mix(middle, Black, 0.34), light = Metal.Mix(bright, White, 0.50);
            for (int i = 0; i < slices; i++)
            {
                double from = 360.0 * i / slices, to = from + 360.0 / slices + 0.8;
                var slice = new StreamGeometry();
                using (var draw = slice.Open())
                {
                    draw.BeginFigure(center, true, true);
                    draw.PolyLineTo(new[] { At(34.5, from), At(34.5, to) }, false, false);
                }
                drawing.DrawGeometry(Metal.Solid(Metal.Mix(dark, light, Shine(from))), null, slice);
            }
            var groove = new Pen(Metal.Solid(Color.FromArgb(34, 0, 0, 0)), 0.7);
            for (double radius = 15; radius < 34; radius += 3) drawing.DrawEllipse(null, groove, center, radius, radius);
            drawing.DrawEllipse(Slope(Metal.Mix(middle, Black, 0.45), middle, Metal.Mix(bright, White, 0.35)), null, center, 12, 12);
            drawing.DrawEllipse(Slope(Metal.Mix(bright, White, 0.60), middle, Metal.Mix(middle, Black, 0.40)), null, center, 9.5, 9.5);
        }

        private static void Screw(DrawingContext drawing, Point center, Color bright, Color middle, double turn)
        {
            drawing.DrawEllipse(Metal.Solid(Color.FromArgb(150, 0, 0, 0)), null, new Point(center.X + 0.4, center.Y + 0.8), 5.6, 5.6);
            drawing.DrawEllipse(Slope(Metal.Mix(bright, White, 0.55), middle, Metal.Mix(middle, Black, 0.45)), null, center, 4.8, 4.8);
            var slot = new Pen(Metal.Solid(Metal.Mix(middle, Black, 0.75)), 1.4);
            foreach (double angle in new[] { turn, turn + 90 })
            {
                Vector half = At(2.9, angle) - new Point();
                drawing.DrawLine(slot, center - half, center + half);
            }
        }
    }
}
