using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>An element that draws itself with the colors of the theme. It draws only when something changes, so it costs nothing while it waits.</summary>
    public abstract class ThemeDrawing : FrameworkElement
    {
        protected static Brush Solid(Color color, double opacity = 1) => new SolidColorBrush(color) { Opacity = opacity };

        protected static FormattedText Label(string text, double size, Color color, bool bold = false) => new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Solid(color), 1.25);

        protected static Point On(Point center, double radius, double degrees) =>
            new Point(center.X + radius * Math.Cos(degrees * Math.PI / 180), center.Y + radius * Math.Sin(degrees * Math.PI / 180));
    }

    /// <summary>The speed of one fan as a dial.</summary>
    public sealed class FanGauge : ThemeDrawing
    {
        /// <summary>The fastest speed seen on this laptop was 6830 RPM (docs/HARDWARE.md).</summary>
        internal const int FullSpeed = 6830;
        private const double Start = 135, Sweep = 270, Radius = 50, Thick = 9;
        private int? rpm = 0;
        private Color accent;

        public string Title { get; set; } = "";

        /// <param name="speed">In RPM, or null when nobody reads it.</param>
        public void Show(int? speed, Color color)
        {
            if (speed == rpm && color == accent) return;
            rpm = speed;
            accent = color;
            System.Windows.Automation.AutomationProperties.SetName(this, rpm == null ? $"{Title}: speed not read" : $"{Title}: {rpm} RPM");
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available) => new Size(140, 134);

        protected override void OnRender(DrawingContext drawing)
        {
            var center = new Point(RenderSize.Width / 2, 60);
            double part = Math.Max(0, Math.Min(1, (rpm ?? 0) / (double)FullSpeed));
            drawing.DrawGeometry(null, Line(Palette.Raised), Arc(center, Sweep));
            if (part > 0.005) drawing.DrawGeometry(null, Line(accent), Arc(center, Sweep * part));
            ThemeIcon.Draw(drawing, "fan", new Rect(center.X - 12, center.Y - 38, 24, 24), Solid(accent), false, Look.Colors);
            void Write(FormattedText text, double top) => drawing.DrawText(text, new Point(center.X - text.Width / 2, top));
            Write(Label(rpm?.ToString(CultureInfo.InvariantCulture) ?? "-", 24, Palette.Text, true), center.Y - 14);
            Write(Label("RPM", 12, Palette.Muted), center.Y + 14);
            if (rpm != null) Write(Label($"{part * 100:0} %", 12, Palette.Muted), center.Y + 34);
            Write(Label(Title, 14, Palette.Text, true), center.Y + 54);
        }

        private static Pen Line(Color color)
        {
            PenLineCap cap = Look.Colors.Style == DrawingStyle.Cyberpunk ? PenLineCap.Flat : PenLineCap.Round;
            return new Pen(Solid(color), Thick) { StartLineCap = cap, EndLineCap = cap };
        }

        private static Geometry Arc(Point center, double sweep)
        {
            var figure = new PathFigure { StartPoint = On(center, Radius, Start) };
            figure.Segments.Add(new ArcSegment(On(center, Radius, Start + sweep), new Size(Radius, Radius), 0, sweep > 180, SweepDirection.Clockwise, true));
            return new PathGeometry(new[] { figure });
        }
    }

    /// <summary>One line of a chart.</summary>
    internal sealed class ChartLine
    {
        public string Name { get; set; }
        public Func<HistoryPoint, double?> Value { get; set; }
        public Func<Color> Color { get; set; }
    }

    /// <summary>Lines over time. The tall one has axes, names and the values under the mouse, and the small one only has its line.</summary>
    public sealed class LineChart : ThemeDrawing
    {
        private const double LeftEdge = 28, RightEdge = 76, TopEdge = 8, BottomEdge = 20;
        private List<HistoryPoint> points = new List<HistoryPoint>();
        private DateTime start, end;
        private double? mouse;

        internal List<ChartLine> Lines { get; } = new List<ChartLine>();
        /// <summary>Without axes, from 0 to this value.</summary>
        public double SmallUntil { get; set; }

        public LineChart()
        {
            MouseMove += (sender, e) => Point(e.GetPosition(this).X);
            MouseLeave += (sender, e) => Point(null);
        }

        internal void Point(double? x)
        {
            if (SmallUntil > 0) return;
            mouse = x;
            InvalidateVisual();
        }

        internal void Show(List<HistoryPoint> now, DateTime from, DateTime to)
        {
            points = now;
            start = from;
            end = to;
            InvalidateVisual();
        }

        /// <summary>
        /// The averages of one line, as runs that are drawn joined. A run ends when there was no reading, as with a GPU that sleeps, and when Anemos was not running.
        /// </summary>
        internal static List<List<KeyValuePair<DateTime, double>>> Runs(IEnumerable<HistoryPoint> points, Func<HistoryPoint, double?> value, DateTime start, DateTime end, int parts)
        {
            double part = Math.Max(1, (end - start).TotalSeconds / parts), gap = Math.Max(45, 2.5 * part);
            var runs = new List<List<KeyValuePair<DateTime, double>>>();
            List<KeyValuePair<DateTime, double>> run = null;
            foreach (var group in points.Where(point => point.Time >= start && point.Time <= end).GroupBy(point => (long)((point.Time - start).TotalSeconds / part)))
            {
                var known = group.Where(point => value(point) != null).ToList();
                if (known.Count == 0) { run = null; continue; }
                var middle = new DateTime((long)known.Average(point => (double)(point.Time.Ticks - start.Ticks)) + start.Ticks);
                if (run == null || (middle - run[run.Count - 1].Key).TotalSeconds > gap) runs.Add(run = new List<KeyValuePair<DateTime, double>>());
                run.Add(new KeyValuePair<DateTime, double>(middle, known.Average(point => value(point).Value)));
            }
            return runs;
        }

        /// <summary>The limits of the axis in steps of 15 degrees, so that every value fits.</summary>
        internal static (double Low, double High) Axis(IEnumerable<double> values)
        {
            var all = values.DefaultIfEmpty(45).ToList();
            return (Math.Min(30, Math.Floor(all.Min() / 15) * 15), Math.Max(90, Math.Ceiling(all.Max() / 15) * 15));
        }

        protected override void OnRender(DrawingContext drawing)
        {
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));       // so that the mouse is seen everywhere
            if (end <= start || RenderSize.Width < 60) return;
            bool small = SmallUntil > 0;
            var area = small ? new Rect(0, 2, RenderSize.Width, RenderSize.Height - 3) : new Rect(LeftEdge, TopEdge, RenderSize.Width - LeftEdge - RightEdge, RenderSize.Height - TopEdge - BottomEdge);
            var drawn = Lines.Select(line => Runs(points, line.Value, start, end, (int)(area.Width / 2))).ToList();
            var axis = small ? (Low: 0, High: SmallUntil) : Axis(drawn.SelectMany(runs => runs).SelectMany(run => run).Select(pair => pair.Value));
            double X(DateTime time) => area.Left + area.Width * (time - start).TotalSeconds / (end - start).TotalSeconds;
            double Y(double value) => area.Bottom - area.Height * (Math.Max(axis.Low, Math.Min(axis.High, value)) - axis.Low) / (axis.High - axis.Low);
            if (!small) DrawAxes(drawing, area, axis, Y);

            for (int i = 0; i < Lines.Count; i++)
            {
                Color color = Lines[i].Color();
                foreach (var run in drawn[i])
                {
                    var line = run.Select(pair => new Point(X(pair.Key), Y(pair.Value))).ToList();
                    if (line.Count == 1) line.Add(new Point(line[0].X + 1, line[0].Y));
                    var pen = new Pen(Solid(color), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    if (small) drawing.DrawGeometry(Solid(color, 0.18), null, Shape(new[] { new Point(line[0].X, area.Bottom) }.Concat(line).Concat(new[] { new Point(line[line.Count - 1].X, area.Bottom) }), true));
                    drawing.DrawGeometry(null, pen, Shape(line, false));
                }
            }
            if (small) return;
            DrawNames(drawing, area, drawn, X, Y);
            if (mouse is double at && at >= area.Left && at <= area.Right && points.Count > 0) DrawTip(drawing, area, at);
        }

        private static Geometry Shape(IEnumerable<Point> line, bool closed)
        {
            var all = line.ToList();
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(all[0], closed, closed);
                draw.PolyLineTo(all.Skip(1).ToList(), !closed, true);
            }
            shape.Freeze();
            return shape;
        }

        private void DrawAxes(DrawingContext drawing, Rect area, (double Low, double High) axis, Func<double, double> y)
        {
            var pen = new Pen(Solid(Palette.Raised), 1);
            for (double value = axis.Low; value <= axis.High; value += 15)
            {
                drawing.DrawLine(pen, new Point(area.Left, y(value)), new Point(area.Right, y(value)));
                var text = Label($"{value:0}", 11, Palette.Muted);
                drawing.DrawText(text, new Point(area.Left - 8 - text.Width, y(value) - text.Height / 2));
            }
            string format = (end - start).TotalMinutes < 10 ? "HH:mm:ss" : "HH:mm";
            for (int i = 0; i <= 4; i++)
            {
                var text = Label(start.AddTicks((end - start).Ticks * i / 4).ToString(format, CultureInfo.InvariantCulture), 11, Palette.Muted);
                drawing.DrawText(text, new Point(Math.Max(0, area.Left + area.Width * i / 4 - text.Width / 2), area.Bottom + 5));
            }
        }

        /// <summary>The name and the last value next to the end of each line. Names that would touch move down.</summary>
        private void DrawNames(DrawingContext drawing, Rect area, List<List<List<KeyValuePair<DateTime, double>>>> drawn, Func<DateTime, double> x, Func<double, double> y)
        {
            var ends = new List<(string Text, double Line, Point Dot, Color Color)>();
            for (int i = 0; i < Lines.Count; i++)
            {
                if (drawn[i].Count == 0) continue;
                var last = drawn[i].Last().Last();
                var dot = new Point(x(last.Key), y(last.Value));
                drawing.DrawEllipse(Solid(Lines[i].Color()), new Pen(Solid(Palette.Card), 2), dot, 5, 5);
                // A line that ended before has no current value.
                if ((end - last.Key).TotalSeconds < Math.Max(45, 5 * (end - start).TotalSeconds / area.Width)) ends.Add(($"{Lines[i].Name} {last.Value:0}", dot.Y, dot, Lines[i].Color()));
            }
            double free = 0;
            foreach (var one in ends.OrderBy(one => one.Line))
            {
                var text = Label(one.Text, 12, Palette.Text);
                double top = Math.Max(free, one.Line - text.Height / 2);
                drawing.DrawText(text, new Point(area.Right + 9, top));
                free = top + text.Height - 1;
            }
        }

        private void DrawTip(DrawingContext drawing, Rect area, double at)
        {
            DateTime time = start.AddSeconds((end - start).TotalSeconds * (at - area.Left) / area.Width);
            HistoryPoint near = points.OrderBy(point => Math.Abs((point.Time - time).Ticks)).First();
            double x = area.Left + area.Width * (near.Time - start).TotalSeconds / (end - start).TotalSeconds;
            if (Math.Abs(x - at) > 12) return;          // nothing was read then
            drawing.DrawLine(new Pen(Solid(Palette.Muted), 1), new Point(x, area.Top), new Point(x, area.Bottom));
            var texts = new[] { Label(near.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 12, Palette.Text, true) }
                .Concat(Lines.Where(line => line.Value(near) != null).Select(line => Label($"{line.Name} {line.Value(near):0} °C", 12, Palette.Text))).ToList();
            double width = texts.Max(text => text.Width) + 16, height = texts.Sum(text => text.Height) + 10;
            double left = x + 10 + width > area.Right ? x - 10 - width : x + 10, top = area.Top + 4;
            drawing.DrawRoundedRectangle(Solid(Palette.Raised), new Pen(Solid(Palette.Line), 1), new Rect(left, top, width, height), Look.Colors.RoundSmall, Look.Colors.RoundSmall);
            top += 5;
            foreach (var text in texts)
            {
                drawing.DrawText(text, new Point(left + 8, top));
                top += text.Height;
            }
        }
    }

    /// <summary>A part with light: one zone of the keyboard as a block of keys, or the logo of the lid.</summary>
    public sealed class LightPart : ThemeDrawing
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(LightPart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

        protected override void OnRender(DrawingContext drawing)
        {
            const int columns = 4, rows = 5;
            const double gap = 2.5;
            if (Equals((TemplatedParent as FrameworkElement)?.Tag, "Logo"))
            {
                double scale = Math.Min(RenderSize.Width, RenderSize.Height) / 64, left = RenderSize.Width / 2, top = RenderSize.Height / 2;
                var shape = Geometry.Parse("M0,-22 L17,-6 L11,14 L0,23 L-11,14 L-17,-6 Z").Clone();
                shape.Transform = new MatrixTransform(scale, 0, 0, scale, left, top);
                drawing.DrawGeometry(Fill, null, shape);
                return;
            }
            double width = (RenderSize.Width - gap * (columns - 1)) / columns, height = (RenderSize.Height - gap * (rows - 1)) / rows;
            for (int row = 0; row < rows; row++)
                for (int column = 0; column < columns; column++)
                    drawing.DrawRoundedRectangle(Fill, null, new Rect(column * (width + gap), row * (height + gap), width, height), 2.5, 2.5);
        }
    }

    /// <summary>Hue from 0 to 360, saturation and value from 0 to 1.</summary>
    internal struct Hsv
    {
        public double H, S, V;

        public static Hsv From(int color, double hueOfGrays)
        {
            double r = (color >> 16 & 255) / 255.0, g = (color >> 8 & 255) / 255.0, b = (color & 255) / 255.0;
            double high = Math.Max(r, Math.Max(g, b)), range = high - Math.Min(r, Math.Min(g, b));
            double hue = range == 0 ? hueOfGrays : 60 * (high == r ? (g - b) / range : high == g ? (b - r) / range + 2 : (r - g) / range + 4);
            return new Hsv { H = (hue + 360) % 360, S = high == 0 ? 0 : range / high, V = high };
        }

        public int ToRgb()
        {
            double h = H, s = S, v = V;
            int Part(int n)
            {
                double k = (n + h / 60) % 6;
                return (int)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k)))));
            }
            return Part(5) << 16 | Part(3) << 8 | Part(1);
        }
    }

    /// <summary>One half of the color palette: the field with every shade of a hue, or the strip with the hues. The mouse and the arrow keys work on both.</summary>
    public sealed class ColorField : ThemeDrawing
    {
        private Hsv color;

        public bool Hues { get; set; }

        internal event Action<Hsv> Changed;

        public ColorField()
        {
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Cross;
            MouseLeftButtonDown += (sender, e) => { Focus(); CaptureMouse(); Pick(e.GetPosition(this)); };
            MouseMove += (sender, e) => { if (IsMouseCaptured) Pick(e.GetPosition(this)); };
            MouseLeftButtonUp += (sender, e) => ReleaseMouseCapture();
            KeyDown += OnKey;
            GotKeyboardFocus += (sender, e) => InvalidateVisual();
            LostKeyboardFocus += (sender, e) => InvalidateVisual();
        }

        internal void Show(Hsv now)
        {
            color = now;
            InvalidateVisual();
        }

        private static double Limit(double value) => Math.Max(0, Math.Min(1, value));

        internal void Pick(Point at)
        {
            Hsv now = color;
            if (Hues) now.H = Limit(at.X / RenderSize.Width) * 359.9;
            else { now.S = Limit(at.X / RenderSize.Width); now.V = 1 - Limit(at.Y / RenderSize.Height); }
            Use(now);
        }

        private void Use(Hsv now)
        {
            Show(now);
            Changed?.Invoke(now);
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            int x = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, y = e.Key == Key.Down ? -1 : e.Key == Key.Up ? 1 : 0;
            if (x == 0 && y == 0) return;
            e.Handled = true;
            Hsv now = color;
            if (Hues) now.H = (now.H + 5 * (x + y) + 360) % 360;
            else { now.S = Limit(now.S + 0.05 * x); now.V = Limit(now.V + 0.05 * y); }
            Use(now);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var area = new Rect(RenderSize);
            double round = Hues ? Look.Colors.Round > 0 ? area.Height / 2 : 0 : Look.Colors.RoundSmall;
            var edge = new Pen(Solid(IsKeyboardFocused ? Palette.Text : Palette.Line), IsKeyboardFocused ? 2 : 1);
            Point dot;
            if (Hues)
            {
                var stops = new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(Rgb(new Hsv { H = i * 60 % 360, S = 1, V = 1 }.ToRgb()), i / 6.0)));
                drawing.DrawRoundedRectangle(new LinearGradientBrush(stops, 0), edge, area, round, round);
                dot = new Point(Math.Max(7, Math.Min(area.Width - 7, area.Width * color.H / 360)), area.Height / 2);
            }
            else
            {
                drawing.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, Rgb(new Hsv { H = color.H, S = 1, V = 1 }.ToRgb()), 0), null, area, round, round);
                drawing.DrawRoundedRectangle(new LinearGradientBrush(Colors.Transparent, Colors.Black, 90), edge, area, round, round);
                dot = new Point(Math.Max(7, Math.Min(area.Width - 7, area.Width * color.S)), Math.Max(7, Math.Min(area.Height - 7, area.Height * (1 - color.V))));
            }
            drawing.DrawEllipse(null, new Pen(Brushes.Black, 4), dot, 6, 6);
            drawing.DrawEllipse(null, new Pen(Brushes.White, 2), dot, 6, 6);
        }

        private static Color Rgb(int color) => Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
    }

    /// <summary>A small picture of a theme, with its own colors and icon.</summary>
    public sealed class ThemePreview : ThemeDrawing
    {
        public ThemeChoice Choice { get; set; }

        protected override void OnRender(DrawingContext drawing)
        {
            if (Choice == ThemeChoice.Windows)
            {
                Half(drawing, ColorSet.WindowsLight, 0, RenderSize.Width / 2);
                Half(drawing, ColorSet.WindowsDark, RenderSize.Width / 2, RenderSize.Width / 2);
            }
            else Half(drawing, Look.For(Choice), 0, RenderSize.Width);
        }

        private void Half(DrawingContext drawing, ColorSet colors, double left, double width)
        {
            double height = RenderSize.Height;
            drawing.DrawRectangle(Solid(colors.Dusk), new Pen(Solid(colors.Line), 1), new Rect(left, 0, width, height));
            drawing.DrawRectangle(Solid(colors.Strip[colors.Strip.Length / 2]), null, new Rect(left, 0, width, 2));
            drawing.DrawRoundedRectangle(Solid(colors.Card), null, new Rect(left + 5, 8, width - 10, height - 14), colors.RoundSmall / 2, colors.RoundSmall / 2);
            ThemeIcon.Draw(drawing, IconSet.Home, new Rect(left + width / 2 - 9, 11, 18, 18), Solid(colors.Text), true, colors);
            drawing.DrawRectangle(Solid(colors.Daily), null, new Rect(left + 10, height - 15, (width - 20) * 0.6, 4));
        }
    }
}
