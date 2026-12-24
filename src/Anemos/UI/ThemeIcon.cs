using System;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>An icon that changes with the theme. Its style gives it the resource IconSet, so that it is drawn again when the theme changes.</summary>
    public sealed class ThemeIcon : FrameworkElement
    {
        private static readonly Typeface Font = new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public static readonly DependencyProperty TextProperty = Register("Text", typeof(string), "");
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register("Size", typeof(double), typeof(ThemeIcon),
            new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TwoColorsProperty = Register("TwoColors", typeof(bool), false);
        public static readonly DependencyProperty IconSetProperty = Register("IconSet", typeof(object), null);
        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(ThemeIcon),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        private static DependencyProperty Register(string name, Type type, object value) =>
            DependencyProperty.Register(name, type, typeof(ThemeIcon), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>A character of the icon font, or a name of IconSet.</summary>
        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        /// <summary>The detail in the second color of the theme. Not on a colored button, where it could not be seen well.</summary>
        public bool TwoColors { get => (bool)GetValue(TwoColorsProperty); set => SetValue(TwoColorsProperty, value); }
        public object IconSet { get => GetValue(IconSetProperty); set => SetValue(IconSetProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

        protected override Size MeasureOverride(Size available) => new Size(Size, Size);

        protected override void OnRender(DrawingContext drawing)
        {
            if (!string.IsNullOrEmpty(Text)) Draw(drawing, Text, new Rect(0, 0, Size, Size), Foreground, TwoColors, Look.Colors);
        }

        /// <param name="edge">The color of an edge around the icon, to read it over anything, or null for none.</param>
        internal static void Draw(DrawingContext drawing, string text, Rect place, Brush brush, bool twoColors, ColorSet colors, Brush edge = null, double edgeWidth = 0)
        {
            IconDrawing icon = UI.IconSet.Find(text, colors.Style);
            if (icon == null)
            {
                var glyph = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, place.Width, brush, 1.25);
                var corner = new Point(place.X + (place.Width - glyph.Width) / 2, place.Y + (place.Height - glyph.Height) / 2);
                if (edge != null) drawing.DrawGeometry(null, new Pen(edge, 2 * edgeWidth) { LineJoin = PenLineJoin.Round }, glyph.BuildGeometry(corner));
                drawing.DrawText(glyph, corner);
                return;
            }
            bool sharp = colors.Style == DrawingStyle.Cyberpunk;
            Pen Line(Brush color, double wider = 0) => new Pen(color, (sharp ? 2 : 1.9) + wider)
            {
                StartLineCap = sharp ? PenLineCap.Flat : PenLineCap.Round, EndLineCap = sharp ? PenLineCap.Flat : PenLineCap.Round, LineJoin = sharp ? PenLineJoin.Miter : PenLineJoin.Round
            };
            drawing.PushTransform(new TranslateTransform(place.X, place.Y));
            drawing.PushTransform(new ScaleTransform(place.Width / 24, place.Height / 24));
            if (edge != null)
            {
                Pen around = Line(edge, 2 * edgeWidth * 24 / place.Width);
                drawing.DrawGeometry(null, around, icon.Main);
                if (icon.Detail != null) drawing.DrawGeometry(null, around, icon.Detail);
            }
            drawing.DrawGeometry(icon.Filled ? brush : null, icon.Filled ? null : Line(brush), icon.Main);
            if (icon.Detail != null) drawing.DrawGeometry(null, Line(twoColors && colors.IconDetail is Color detail ? new SolidColorBrush(detail) : brush), icon.Detail);
            drawing.Pop();
            drawing.Pop();
        }
    }
}
