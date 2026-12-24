using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>
    /// A small strip with the temperatures above the other windows, also above a game in a borderless window. Clicks go through it and it never
    /// takes the focus. It shows the readings of the fan control, so it reads no sensor and never wakes the GPU.
    /// </summary>
    internal sealed class OverlayWindow : Window
    {
        private readonly TextBlock mode = Part(true), cpuName = Part(true, "CPU"), cpu = Part(true), gpuName = Part(true, "GPU"), gpu = Part(true),
            chassisName = Part(true, "SYS"), chassis = Part(true), fans = Part(false), framesName = Part(true, "FPS"), frames = Part(true);
        private readonly Border box = new Border { Padding = new Thickness(10, 3, 4, 5) };
        private IntPtr handle;
        private Snapshot last;
        private const double Edge = 12;

        /// <summary>Another view or another corner: the tray menu and the window follow it.</summary>
        public event Action Changed;

        /// <summary>Keeps the choice. Left empty while the saved choice is first applied.</summary>
        public Action<OverlayView, OverlayCorner> Save { get; set; }

        /// <summary>The frames per second of the game in use, or null.</summary>
        public Func<double?> ReadFrames { get; set; } = () => null;

        public OverlayView View { get; private set; }

        public OverlayCorner Corner { get; private set; } = OverlayCorner.TopRight;

        public OverlayWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Anemos temperatures";
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var part in new[] { mode, cpuName, cpu, gpuName, gpu, chassisName, chassis, fans, framesName, frames }) row.Children.Add(part);
            foreach (var value in new[] { mode, cpu, gpu, chassis, fans, frames }) value.Margin = new Thickness(0, 0, 12, 0);
            box.Child = row;
            Content = box;
            Paint();
            Place();
            SizeChanged += (sender, e) => Place();
            Look.Changed += Paint;
            Closed += (sender, e) => Look.Changed -= Paint;
            SourceInitialized += (sender, e) =>
            {
                handle = LetClicksThrough(this);
            };
        }

        /// <summary>For a window that only shows something. Call it when the window has its handle, and it returns that handle.</summary>
        internal static IntPtr LetClicksThrough(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | ClickThrough);
            return handle;
        }

        /// <summary>Above the others again, without taking the focus.</summary>
        internal static void PutOnTop(IntPtr handle) => SetWindowPos(handle, Topmost_, 0, 0, 0, 0, NoMove | NoSize | NoActivate);

        internal static int StyleOf(Window window) => GetWindowLong(new WindowInteropHelper(window).Handle, ExStyle);

        /// <summary>Shows that view in that corner, keeps the choice and tells the tray menu and the window.</summary>
        public void Choose(OverlayView view, OverlayCorner corner)
        {
            bool changed = view != View || corner != Corner;
            View = view;
            Corner = corner;
            if (last != null) Update(last);
            Place();
            if (view == OverlayView.Off) Hide(); else Show();
            if (!changed) return;
            Save?.Invoke(view, corner);
            Changed?.Invoke();
        }

        /// <summary>What the shortcut does: full, compact, off, and full again.</summary>
        public void Next() => Choose(View == OverlayView.Full ? OverlayView.Compact : View == OverlayView.Compact ? OverlayView.Off : OverlayView.Full, Corner);

        /// <summary>What the other shortcut does: the next corner, clockwise. While the overlay is off nobody would see it, so nothing changes.</summary>
        public void NextCorner()
        {
            if (View == OverlayView.Off) return;
            Choose(View, Corner == OverlayCorner.TopLeft ? OverlayCorner.TopRight : Corner == OverlayCorner.TopRight ? OverlayCorner.BottomRight
                : Corner == OverlayCorner.BottomRight ? OverlayCorner.BottomLeft : OverlayCorner.TopLeft);
        }

        /// <summary>In the chosen corner of the work area. The width changes with the numbers, so a right corner keeps the right edge.</summary>
        private void Place()
        {
            Rect area = SystemParameters.WorkArea;
            bool right = Corner == OverlayCorner.TopRight || Corner == OverlayCorner.BottomRight;
            bool bottom = Corner == OverlayCorner.BottomLeft || Corner == OverlayCorner.BottomRight;
            Left = right ? area.Right - ActualWidth - Edge : area.Left + Edge;
            Top = bottom ? area.Bottom - ActualHeight - Edge : area.Top + Edge;
        }

        private static TextBlock Part(bool bold, string text = "") => new TextBlock
        {
            Text = text, FontSize = 15, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
        };

        private void Paint()
        {
            box.Background = new SolidColorBrush(Palette.Night) { Opacity = Look.Colors.Dark ? 0.82 : 0.9 };
            box.CornerRadius = new CornerRadius(Look.Colors.RoundSmall);
            foreach (var name in new[] { cpuName, gpuName, chassisName, framesName, fans }) name.Foreground = new SolidColorBrush(Palette.Muted);
            frames.Foreground = new SolidColorBrush(Palette.Text);
            if (last != null) Update(last);
        }

        public void Update(Snapshot s)
        {
            last = s;
            bool full = View != OverlayView.Compact;
            mode.Text = s.Mode?.ToString() ?? "Anemos";
            mode.Foreground = new SolidColorBrush(Palette.Mode(s.Mode));
            Show(cpu, HeatSource.Cpu, s.ShownCpu, "-");
            // Acer's sensor gives 0 while the GPU sleeps.
            Show(gpu, HeatSource.Gpu, s.ShownGpu, "off");
            Show(chassis, HeatSource.Chassis, s.Reading?.Chassis ?? 0, "-");
            int rpm = s.Reading == null ? 0 : Math.Max(s.Reading.CpuFan, s.Reading.GpuFan);
            fans.Text = $"{rpm} RPM";
            double? rate = full ? ReadFrames() : null;
            frames.Text = rate?.ToString("0") ?? "";
            mode.Visibility = Visible(full);
            chassisName.Visibility = chassis.Visibility = Visible(full && s.Reading?.Chassis > 0);
            fans.Visibility = Visible(full && rpm > 0);
            framesName.Visibility = frames.Visibility = Visible(rate != null);
            // A game that comes to the front may cover it: put it on top again, without taking the focus.
            if (handle != IntPtr.Zero && IsVisible) PutOnTop(handle);
        }

        private static void Show(TextBlock text, HeatSource source, int value, string unknown)
        {
            text.Text = value > 0 ? $"{value}°" : unknown;
            text.Foreground = new SolidColorBrush(HeatLevel.ColorOf(source, value));
        }

        private static Visibility Visible(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>What can be read on it, for the tests.</summary>
        internal string Shown
        {
            get
            {
                string text = "";
                foreach (TextBlock part in ((StackPanel)box.Child).Children) if (part.Visibility == Visibility.Visible) text += (text == "" ? "" : " ") + part.Text;
                return text;
            }
        }

        /// <summary>The extended style of the window, for the tests: it must let clicks through and never take the focus.</summary>
        internal int ExtendedStyle => handle == IntPtr.Zero ? 0 : GetWindowLong(handle, ExStyle);

        internal const int Transparent = 0x20, ToolWindow = 0x80, NoActivateStyle = 0x08000000, Layered = 0x80000;
        private const int ExStyle = -20, ClickThrough = Transparent | ToolWindow | NoActivateStyle | Layered;
        private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;
        private static readonly IntPtr Topmost_ = new IntPtr(-1);

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    }
}
