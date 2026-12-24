using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>Metal: the usual one, with a detail in the accent color. Tinted: a metal of the foreground color. Flat: only that color, for a colored button.</summary>
    public enum IconFinish { Metal, Tinted, Flat }

    /// <summary>An icon with the colors in use. Its style gives it the resource Colors, so that it is drawn again when Windows changes between light and dark.</summary>
    public sealed class ThemeIcon : FrameworkElement
    {
        public static readonly DependencyProperty TextProperty = Register("Text", typeof(string), "");
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(double), typeof(ThemeIcon),
            new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FinishProperty = Register("Finish", typeof(IconFinish), IconFinish.Metal);
        public static readonly DependencyProperty AccentProperty = Register("Accent", typeof(Brush), null);
        public static readonly DependencyProperty ColorsProperty = Register("Colors", typeof(object), null);
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(ThemeIcon),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        private static DependencyProperty Register(string name, Type type, object value) =>
            DependencyProperty.Register(name, type, typeof(ThemeIcon), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>A key of IconSet.</summary>
        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public IconFinish Finish { get => (IconFinish)GetValue(FinishProperty); set => SetValue(FinishProperty, value); }
        /// <summary>The color of the detail.</summary>
        public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
        /// <summary>The ColorSet in use.</summary>
        public object Colors { get => GetValue(ColorsProperty); set => SetValue(ColorsProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        protected override Size MeasureOverride(Size available) => new Size(Size, Size);

        protected override void OnRender(DrawingContext drawing)
        {
            if (string.IsNullOrEmpty(Text)) return;
            var place = new Rect(0, 0, Size, Size);
            ColorSet colors = Colors as ColorSet ?? Look.Colors;
            if (Finish == IconFinish.Flat) DrawFlat(drawing, Text, place, Foreground);
            else if (Finish == IconFinish.Tinted) Draw(drawing, Text, place, Metal.Of(ColorOf(Foreground, colors.Text), colors.Dark), null);
            else Draw(drawing, Text, place, colors.Metal, ColorOf(Accent, colors.NoMode));
        }

        private static Color ColorOf(Brush brush, Color other) => (brush as SolidColorBrush)?.Color ?? other;

        /// <param name="accent">The color of the detail, or null for the same metal.</param>
        internal static void Draw(DrawingContext drawing, string text, Rect place, Metal metal, Color? accent)
        {
            IconDrawing icon = IconSet.Find(text);
            if (icon == null) return;
            Push(drawing, place);
            drawing.PushTransform(Below);
            drawing.DrawGeometry(metal.Shadow, null, icon.Body);
            drawing.Pop();
            drawing.DrawGeometry(metal.Face, metal.Edge, icon.Body);
            if (icon.Detail != null) drawing.DrawGeometry(accent is Color color ? Metal.Enamel(color) : metal.Face, accent == null ? metal.Edge : null, icon.Detail);
            drawing.Pop();
            drawing.Pop();
        }

        internal static void DrawFlat(DrawingContext drawing, string text, Rect place, Brush brush)
        {
            IconDrawing icon = IconSet.Find(text);
            if (icon == null) return;
            Push(drawing, place);
            drawing.DrawGeometry(brush, null, icon.Body);
            if (icon.Detail != null) drawing.DrawGeometry(brush, null, icon.Detail);
            drawing.Pop();
            drawing.Pop();
        }

        /// <summary>An edge around the icon, to see it over anything.</summary>
        internal static void DrawEdge(DrawingContext drawing, string text, Rect place, Brush brush, double width)
        {
            IconDrawing icon = IconSet.Find(text);
            if (icon == null) return;
            Push(drawing, place);
            var pen = new Pen(brush, 2 * width * 24 / place.Width) { LineJoin = PenLineJoin.Round };
            drawing.DrawGeometry(brush, pen, icon.Body);
            if (icon.Detail != null) drawing.DrawGeometry(brush, pen, icon.Detail);
            drawing.Pop();
            drawing.Pop();
        }

        private static readonly Transform Below = Frozen(new TranslateTransform(0, 0.9));

        private static Transform Frozen(Transform transform)
        {
            transform.Freeze();
            return transform;
        }

        private static void Push(DrawingContext drawing, Rect place)
        {
            drawing.PushTransform(new TranslateTransform(place.X, place.Y));
            drawing.PushTransform(new ScaleTransform(place.Width / 24, place.Height / 24));
        }
    }
}
