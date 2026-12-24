using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>
    /// The brushes of a metal: a face that reflects the sky above a dark horizon, an edge that takes the light from above, and a soft shadow. The light and
    /// the dark colors have their own, and any color can be one too, like anodized aluminium. They are frozen and made once.
    /// </summary>
    internal sealed class Metal
    {
        /// <summary>Where the colors of the face go, from the top to the bottom.</summary>
        private static readonly double[] Places = { 0, 0.40, 0.50, 0.58, 0.84, 1 };
        private static readonly ConcurrentDictionary<(Color, bool), Metal> tinted = new ConcurrentDictionary<(Color, bool), Metal>();     // DrawAhead uses them from its thread
        private static readonly ConcurrentDictionary<Color, Brush> enamels = new ConcurrentDictionary<Color, Brush>(), solids = new ConcurrentDictionary<Color, Brush>();

        public IReadOnlyList<Color> Colors { get; }
        /// <summary>For something 24 units high, as the icons.</summary>
        public Brush Face { get; }
        public Pen Edge { get; }
        public Brush Shadow { get; }

        public Metal(bool dark, params Color[] colors)
        {
            Colors = colors;
            Face = Vertical(colors.Select((color, i) => new GradientStop(color, Places[i])));
            Edge = new Pen(Vertical(new[] { new GradientStop(Color.FromArgb((byte)(dark ? 225 : 150), 255, 255, 255), 0), new GradientStop(Color.FromArgb(30, 255, 255, 255), 0.45), new GradientStop(Color.FromArgb(120, 0, 0, 0), 1) }), 0.7) { LineJoin = PenLineJoin.Round };
            Edge.Freeze();
            Shadow = Solid(Color.FromArgb((byte)(dark ? 130 : 60), 0, 0, 0));
        }

        private static Brush Vertical(IEnumerable<GradientStop> stops)
        {
            var brush = new LinearGradientBrush(new GradientStopCollection(stops), new Point(0, 0.5), new Point(0, 23.5)) { MappingMode = BrushMappingMode.Absolute };
            brush.Freeze();
            return brush;
        }

        /// <summary>A metal of that color. With the light colors it stays dark enough to be seen.</summary>
        public static Metal Of(Color color, bool dark)
        {
            if (tinted.TryGetValue((color, dark), out Metal made)) return made;
            return tinted[(color, dark)] = dark
                ? new Metal(true, Mix(color, White, 0.78), Mix(color, White, 0.12), Mix(color, Black, 0.24), Mix(color, Black, 0.30), color, Mix(color, White, 0.45))
                : new Metal(false, Mix(color, White, 0.38), color, Mix(color, Black, 0.32), Mix(color, Black, 0.36), color, Mix(color, White, 0.24));
        }

        /// <summary>The color of a detail, with a little light from above.</summary>
        public static Brush Enamel(Color color)
        {
            if (enamels.TryGetValue(color, out Brush made)) return made;
            return enamels[color] = Vertical(new[] { new GradientStop(Mix(color, White, 0.34), 0), new GradientStop(color, 0.5), new GradientStop(Mix(color, Black, 0.14), 1) });
        }

        /// <summary>One frozen brush for each color, shared by everything that draws.</summary>
        public static Brush Solid(Color color)
        {
            if (solids.TryGetValue(color, out Brush made)) return made;
            if (solids.Count > 500) solids.Clear();         // the palette of the lights can ask for any color
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return solids[color] = brush;
        }

        private static readonly Color White = System.Windows.Media.Colors.White, Black = System.Windows.Media.Colors.Black;

        public static Color Mix(Color from, Color to, double part) =>
            Color.FromRgb((byte)(from.R + (to.R - from.R) * part), (byte)(from.G + (to.G - from.G) * part), (byte)(from.B + (to.B - from.B) * part));
    }
}
