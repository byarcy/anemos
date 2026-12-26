using System;
using System.Drawing;
using System.Windows.Forms;
using Anemos.Config;

namespace Anemos.UI
{
    /// <summary>Shows in the notification area whether the Fn lock is on. It only says it: the shortcut and the window change it.</summary>
    internal sealed class TrayFnLock : IDisposable
    {
        private readonly NotifyIcon icon;
        private bool on;
        private ModeId? mode;

        public TrayFnLock(ContextMenuStrip menu, Action open)
        {
            icon = new NotifyIcon { ContextMenuStrip = menu, Text = Tip(on) };
            icon.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) open(); };
            Draw();
        }

        public bool Visible { set => icon.Visible = value; }

        public void Update(bool locked)
        {
            if (locked == on) return;
            on = locked;
            Draw();
            icon.Text = Tip(on);
        }

        public void Update(ModeId? now)
        {
            if (now == mode) return;
            mode = now;
            if (on) Draw();
        }

        internal static string Tip(bool on) => $"Fn lock {(on ? "on" : "off")}";

        /// <summary>Again, for example with the light colors after the dark ones.</summary>
        public void Draw()
        {
            Icon old = icon.Icon;
            icon.Icon = Theme.FnIcon(on, mode);
            old?.Dispose();
        }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
