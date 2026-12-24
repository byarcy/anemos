using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>A meter for the power of the whole laptop, with one part for each user of it.</summary>
    public sealed class PowerDial : ThemeDrawing
    {
        private const double Start = 180, Sweep = 180, Radius = 92, Thick = 15, Middle = 106;
        private static readonly int[] Scales = { 60, 120, 240 };
        private double cpu, gpu, rest;
        private string number = "-", prefix = "";
        private int scale = Scales[0];

        internal void Show(PowerUse use)
        {
            double newCpu = Math.Round(use?.Cpu ?? 0), newGpu = Math.Round(use?.Gpu ?? 0), newRest = Math.Round(use?.Rest ?? 0);
            string newNumber = use == null ? "-" : $"{use.Total:0} W", newPrefix = use == null || use.Measured ? "" : "about";
            if (newCpu == cpu && newGpu == gpu && newRest == rest && newNumber == number && newPrefix == prefix) return;
            cpu = newCpu; gpu = newGpu; rest = newRest; number = newNumber; prefix = newPrefix;
            scale = ScaleFor(cpu + gpu + rest, scale);
            AutomationProperties.SetName(this, use == null ? "Power use: not known" : $"Power use: {newPrefix} {newNumber}".Replace("  ", " "));
            InvalidateVisual();
        }

        /// <summary>The smallest scale that has room. It goes back down only with some margin, so that it does not jump.</summary>
        internal static int ScaleFor(double total, int now)
        {
            int needed = Scales.FirstOrDefault(one => total <= one * 0.95);
            if (needed == 0) needed = Scales[Scales.Length - 1];
            return needed < now && total > needed * 0.8 ? now : needed;
        }

        protected override Size MeasureOverride(Size available) => new Size(220, 124);

        protected override void OnRender(DrawingContext drawing)
        {
            var center = new Point(RenderSize.Width / 2, Middle);
            drawing.DrawGeometry(null, Line(Palette.Raised, Thick, true), Arc(center, Radius, Start, Sweep));
            double at = Start;
            foreach (var part in new[] { (cpu, Look.Colors.CpuLine), (gpu, Look.Colors.GpuLine), (rest, Look.Colors.ChassisLine) })
            {
                double sweep = Math.Min(Start + Sweep - at, Sweep * part.Item1 / scale);
                if (sweep < 0.5) continue;
                drawing.DrawGeometry(null, Line(part.Item2, Thick, true), Arc(center, Radius, at, Math.Max(0.4, sweep - 1)));
                at += sweep;
            }
            var tick = new Pen(Metal.Solid(Palette.Muted), 1);
            for (int i = 0; i <= 6; i++) drawing.DrawLine(tick, On(center, Radius - Thick / 2 - 3, Start + Sweep * i / 6), On(center, Radius - Thick / 2 - (i % 3 == 0 ? 9 : 6), Start + Sweep * i / 6));
            void Write(FormattedText text, double top, double middle) => drawing.DrawText(text, new Point(middle - text.Width / 2, top));
            if (prefix != "") Write(Label(prefix, 12, Palette.Muted), Middle - 53, center.X);
            Write(Label(number, 30, Palette.Text, true), Middle - 40, center.X);
            Write(Label("0", 11, Palette.Muted), Middle + 3, center.X - Radius);
            Write(Label($"{scale}", 11, Palette.Muted), Middle + 3, center.X + Radius);
        }
    }
}
