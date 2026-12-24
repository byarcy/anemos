using System;
using System.Drawing;
using System.Windows.Forms;

namespace Anemos.UI
{
    /// <summary>
    /// A temperature shown as a number in the notification area. Its color says how warm the part is, and the line under it says which part it is. It only
    /// displays readings that the fan control already has: it never reads a sensor, so it cannot wake the GPU, and it redraws only when the number changes.
    /// </summary>
    internal sealed class TrayMeter : IDisposable
    {
        private readonly NotifyIcon icon;
        private readonly string name, withoutReading;
        private readonly HeatSource source;
        private int shown = -1;

        public TrayMeter(string name, string withoutReading, HeatSource source, ContextMenuStrip menu, Action open)
        {
            this.name = name;
            this.withoutReading = withoutReading;
            this.source = source;
            icon = new NotifyIcon { ContextMenuStrip = menu };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) open(); };
            Update(0);
        }

        public bool Visible { set => icon.Visible = value; }

        public void Update(int temperature)
        {
            if (temperature == shown) return;
            shown = temperature;
            Draw();
            icon.Text = Tip(name, temperature, withoutReading);
        }

        internal static string Tip(string name, int temperature, string withoutReading) => temperature > 0 ? $"{name} {temperature} °C" : $"{name} {withoutReading}";

        /// <summary>Again, for example with the light colors after the dark ones.</summary>
        public void Draw()
        {
            Icon old = icon.Icon;
            icon.Icon = Theme.MeterIcon(Label(shown), Theme.Gdi(HeatLevel.ColorOf(source, shown)), Line(source));
            old?.Dispose();
        }

        internal static Color Line(HeatSource source) => Theme.Gdi(source == HeatSource.Cpu ? Look.Colors.CpuLine : Look.Colors.GpuLine);

        /// <summary>0 means that there is no reading: the GPU sensor does that while the GPU sleeps.</summary>
        public static string Label(int temperature) => temperature > 0 ? temperature.ToString() : "--";

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
