using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Anemos.UI
{
    /// <summary>Draws the tray menu with the colors of the app. The check mark uses the color in the Tag of its item.</summary>
    internal sealed class TrayMenu : ToolStripProfessionalRenderer
    {
        public TrayMenu() : base(new Colors()) => RoundedEdges = false;

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // Windows draws a disabled item in a gray that cannot be read on this background.
            if (!e.Item.Enabled) TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, Theme.Gdi(Palette.Muted), e.TextFormat);
            else
            {
                e.TextColor = Theme.Gdi(Palette.Text);
                base.OnRenderItemText(e);
            }
        }

        // The standard one uses the colors of Windows when visual styles are off.
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using (var over = new SolidBrush(Theme.Gdi(Palette.Raised)))
                e.Graphics.FillRectangle(over, 2, 0, e.Item.Width - 4, e.Item.Height);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(e.Item.Tag is Color color ? color : Theme.Gdi(Palette.Text), r.Width * 0.13f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                e.Graphics.DrawLines(pen, new[] { At(r, 0.20f, 0.52f), At(r, 0.42f, 0.74f), At(r, 0.80f, 0.28f) });
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Gdi(Palette.Text);
            base.OnRenderArrow(e);
        }

        private static PointF At(Rectangle r, float x, float y) => new PointF(r.X + r.Width * x, r.Y + r.Height * y);

        private sealed class Colors : ProfessionalColorTable
        {
            // Read each time, because Windows can change between light and dark.
            private static Color Back => Theme.Gdi(Palette.Card);
            private static Color Edge => Theme.Gdi(Palette.Line);

            public Colors() => UseSystemColors = false;

            public override Color ToolStripDropDownBackground => Back;
            public override Color ImageMarginGradientBegin => Back;
            public override Color ImageMarginGradientMiddle => Back;
            public override Color ImageMarginGradientEnd => Back;
            public override Color MenuBorder => Edge;
            public override Color SeparatorDark => Edge;
            public override Color SeparatorLight => Back;
        }
    }
}
