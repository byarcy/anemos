using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Anemos.Config;
using Anemos.Control;

namespace Anemos.UI
{
    internal sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon icon;
        private readonly TrayMeter cpu, gpu;
        private readonly TrayFnLock fnLock;
        private readonly Dictionary<ModeId, ToolStripMenuItem> items = new Dictionary<ModeId, ToolStripMenuItem>();
        private readonly ToolStripMenuItem rates = new ToolStripMenuItem("Refresh rate") { Visible = false };
        private readonly ScreenManager screens;
        private readonly ContextMenuStrip menu = new ContextMenuStrip { Renderer = new TrayMenu() };
        private ModeId? shown;

        public TrayIcon(Action<ModeId> switchMode, Action open, Action quit, bool showMeters, Action<bool> saveShowMeters, bool showFnLock, Action<bool> saveShowFnLock,
            ScreenManager screens, OverlayWindow overlay = null)
        {
            this.screens = screens;
            foreach (ModeId mode in Settings.AllModes)
            {
                var item = new ToolStripMenuItem(mode.ToString(), null, (sender, e) => switchMode(mode)) { Tag = Theme.Gdi(Palette.Mode(mode)) };
                items[mode] = item;
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(rates);
            var meters = new ToolStripMenuItem("Show temperatures in the tray") { CheckOnClick = true, Checked = showMeters };
            menu.Items.Add(meters);
            var fnShown = new ToolStripMenuItem("Show Fn lock in the tray") { CheckOnClick = true, Checked = showFnLock };
            menu.Items.Add(fnShown);
            if (overlay != null)
            {
                menu.Items.Add(OverlayMenu(overlay));
            }
            menu.Items.Add("Open Anemos", null, (sender, e) => open());
            menu.Items.Add("Quit", null, (sender, e) => quit());

            icon = new NotifyIcon { Icon = Theme.TrayIcon(null), Text = "Anemos", ContextMenuStrip = menu, Visible = true };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) open(); };
            cpu = new TrayMeter("CPU", "not available", HeatSource.Cpu, menu, open) { Visible = showMeters };
            gpu = new TrayMeter("GPU", "inactive", HeatSource.Gpu, menu, open) { Visible = showMeters };
            // The last one: Windows remembers by their order which icons the user put on the taskbar.
            fnLock = new TrayFnLock(menu, open) { Visible = showFnLock };
            fnShown.CheckedChanged += (sender, e) =>
            {
                fnLock.Visible = fnShown.Checked;
                saveShowFnLock(fnShown.Checked);
            };
            meters.CheckedChanged += (sender, e) =>
            {
                cpu.Visible = gpu.Visible = meters.Checked;
                saveShowMeters(meters.Checked);
                MetersChanged?.Invoke(meters.Checked);
            };
            ShowMeters = show => meters.Checked = show;
            Look.Changed += Redraw;
        }

        /// <summary>The same choice as in the menu, for the window.</summary>
        public Action<bool> ShowMeters { get; }

        public event Action<bool> MetersChanged;

        public bool FnLocked { set => fnLock.Update(value); }

        /// <summary>The views of the overlay. The window and the shortcut change it too.</summary>
        internal static ToolStripMenuItem OverlayMenu(OverlayWindow overlay)
        {
            var menu = new ToolStripMenuItem("Temperature overlay");
            foreach (OverlayView view in new[] { OverlayView.Full, OverlayView.Compact, OverlayView.Off })
                menu.DropDownItems.Add(new ToolStripMenuItem(view.ToString(), null, (sender, e) => overlay.Choose(view, overlay.Corner)) { Tag = view });
            void Mark()
            {
                foreach (ToolStripMenuItem item in menu.DropDownItems) item.Checked = (OverlayView)item.Tag == overlay.View;
            }
            overlay.Changed += Mark;
            Mark();
            return menu;
        }

        /// <summary>Windows changed between light and dark.</summary>
        private void Redraw()
        {
            cpu.Draw();
            gpu.Draw();
            fnLock.Draw();
            foreach (var pair in items) pair.Value.Tag = Theme.Gdi(Palette.Mode(pair.Key));
            menu.Renderer = new TrayMenu();
        }

        private void SetIcon()
        {
            Icon old = icon.Icon;
            icon.Icon = Theme.TrayIcon(shown);
            old.Dispose();
        }

        public void Update(Snapshot s)
        {
            if (s.Mode != shown)
            {
                shown = s.Mode;
                SetIcon();
                foreach (var pair in items) pair.Value.Checked = pair.Key == s.Mode;
            }
            string text = $"Anemos · {(s.Stopped ? "stopped" : s.Mode == null ? "starting" : s.Mode.ToString())}\nCPU {(s.ShownCpu > 0 ? $"{s.ShownCpu} °C" : "unknown")} · {(s.ShownGpu > 0 ? $"GPU {s.ShownGpu} °C" : "GPU inactive")} · Fans +{s.Boost} %";
            icon.Text = text.Length > 63 ? text.Substring(0, 63) : text;      // Windows allows 63 characters
            cpu.Update(s.ShownCpu);
            gpu.Update(s.ShownGpu);
            fnLock.Update(s.Mode);
        }

        public void Update(ScreenView view)
        {
            rates.Visible = view.State != null;
            if (view.State != null) FillRates(rates, view, screens.Choose, screens.SlowOnBattery);
        }

        /// <summary>The rates that can be chosen now. Adding and removing is only in the window, which explains it.</summary>
        internal static void FillRates(ToolStripMenuItem rates, ScreenView view, Action<int> choose, Action<bool> slowOnBattery)
        {
            rates.Text = $"Refresh rate: {view.State.Chosen} Hz";
            rates.DropDownItems.Clear();
            foreach (int hz in view.State.Offered)
                rates.DropDownItems.Add(new ToolStripMenuItem($"{hz} Hz", null, (sender, e) => choose(hz)) { Checked = hz == view.State.Chosen, Enabled = !view.Busy });
            if (!view.State.SlowsDownSmoothly) return;
            rates.DropDownItems.Add(new ToolStripSeparator());
            rates.DropDownItems.Add(new ToolStripMenuItem("60 Hz on battery", null, (sender, e) => slowOnBattery(!view.SlowOnBattery)) { Checked = view.SlowOnBattery, Enabled = !view.Busy });
        }

        public void Dispose()
        {
            Look.Changed -= Redraw;
            cpu.Dispose();
            gpu.Dispose();
            fnLock.Dispose();
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
