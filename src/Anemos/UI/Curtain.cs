using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Anemos.UI
{
    /// <summary>
    /// Keeps a window out of sight until it is drawn. Windows shows a hidden window that opens again as a white sheet, and it stays white while Anemos has other
    /// work to do before drawing. The window is open as always, also for the taskbar and the keyboard: only the desktop leaves it out ("cloak").
    /// </summary>
    internal sealed class Curtain
    {
        private const int Cloak = 13;
        /// <summary>WPF says that it is going to draw, not that it has drawn. When it says it for the third time, the first picture is on the window.</summary>
        private const int Pictures = 3;
        private static readonly TimeSpan Longest = TimeSpan.FromSeconds(1);

        private readonly Window window;
        private readonly DispatcherTimer limit = new DispatcherTimer { Interval = Longest };
        private int pictures;
        private bool closed;

        private Curtain(Window window)
        {
            this.window = window;
            limit.Tick += (sender, e) => Open();        // a window without a picture is better than none
            window.SourceInitialized += (sender, e) => Set(closed);
            window.IsVisibleChanged += (sender, e) => { if (window.IsVisible) Close(); else Open(); };
        }

        /// <summary>Call it before the window is shown for the first time.</summary>
        public static void Use(Window window) => new Curtain(window);

        private void Close()
        {
            Open();
            Set(closed = true);
            pictures = 0;
            CompositionTarget.Rendering += Drawing;
            limit.Start();
        }

        private void Drawing(object sender, EventArgs e)
        {
            if (++pictures >= Pictures) Open();
        }

        private void Open()
        {
            if (!closed) return;
            CompositionTarget.Rendering -= Drawing;
            limit.Stop();
            Set(closed = false);
        }

        /// <summary>If Windows refuses it, the window only opens as it did before.</summary>
        private void Set(bool on)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            int value = on ? 1 : 0;
            if (handle != IntPtr.Zero) DwmSetWindowAttribute(handle, Cloak, ref value, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
