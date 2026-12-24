using System;
using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.UI
{
    /// <summary>
    /// What a key did: an icon with two short lines, without a box, near the bottom of the screen. A thin edge in the background color of the window
    /// keeps it readable over anything. Clicks go through it and it never takes the focus.
    /// </summary>
    internal sealed class KeyNotice : Window
    {
        private static readonly TimeSpan Time = TimeSpan.FromSeconds(1.5);
        private const double Bottom = 60;
        private readonly Picture picture = new Picture();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = Time };
        private IntPtr handle;

        /// <summary>The height that another notice takes at the same place. This one goes above it.</summary>
        public Func<double> Below { get; set; } = () => 0;

        public KeyNotice()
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
            Title = "Anemos keys";
            Content = picture;
            timer.Tick += (sender, e) => { timer.Stop(); Hide(); };
            SizeChanged += (sender, e) => Place();
            SourceInitialized += (sender, e) => handle = OverlayWindow.LetClicksThrough(this);
        }

        /// <param name="mode">The mode in use, for the color.</param>
        public void Display(KeyNews news, ModeId? mode)
        {
            switch (news)
            {
                case KeyNews.CapsOn: Display(IconSet.CapsLock, "Caps Lock", "On", Palette.Mode(mode)); break;
                case KeyNews.CapsOff: Display(IconSet.CapsLock, "Caps Lock", "Off", Palette.Muted); break;
                case KeyNews.NumOn: Display(IconSet.NumLock, "Num Lock", "On", Palette.Mode(mode)); break;
                case KeyNews.NumOff: Display(IconSet.NumLock, "Num Lock", "Off", Palette.Muted); break;
                case KeyNews.WindowsKeyLocked: Display(IconSet.Locked, "Windows key", "Locked", Palette.Muted); break;
                case KeyNews.WindowsKeyUnlocked: Display(IconSet.Unlocked, "Windows key", "On", Palette.Mode(mode)); break;
                case KeyNews.TouchpadOn: Display(IconSet.Touchpad, "Touchpad", "On", Palette.Mode(mode)); break;
                case KeyNews.TouchpadOff: Display(IconSet.TouchpadOff, "Touchpad", "Off", Palette.Muted); break;
                case KeyNews.LightBrighter: Display(IconSet.LightBrighter, "Keyboard light", "Brighter", Palette.Mode(mode)); break;
                case KeyNews.LightDimmer: Display(IconSet.LightDimmer, "Keyboard light", "Dimmer", Palette.Mode(mode)); break;
                case KeyNews.FnLockOn: Display(IconSet.FnLock, "Fn lock", "On", Palette.Mode(mode)); break;
                case KeyNews.FnLockOff: Display(IconSet.FnLock, "Fn lock", "Off", Palette.Muted); break;
                case KeyNews.MicrophoneOn: Display(IconSet.Microphone, "Microphone", "On", Palette.Mode(mode)); break;
                case KeyNews.MicrophoneMuted: Display(IconSet.MicrophoneOff, "Microphone", "Muted", Palette.Muted); break;
            }
        }

        public void DisplayBrightness(int level, ModeId? mode) => Display(IconSet.Brightness, "Brightness", $"{level} %", Palette.Mode(mode));

        public void Display(ModeId mode, string name = "Mode") =>
            Display(mode == ModeId.Daily ? IconSet.Daily : mode == ModeId.Games ? IconSet.Games : IconSet.Maximum, name, mode.ToString(), Palette.Mode(mode));

        private void Display(string icon, string name, string state, Color color)
        {
            picture.Set(icon, name, state, color);
            timer.Stop();
            timer.Start();
            Show();
            Place();
            // A game that came to the front may cover it.
            if (handle != IntPtr.Zero) OverlayWindow.PutOnTop(handle);
        }

        public void Place()
        {
            Rect area = SystemParameters.WorkArea;
            double below = Below();
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Bottom - ActualHeight - Bottom - (below > 0 ? below + 8 : 0);
        }

        /// <summary>What can be read on it, for the tests.</summary>
        internal string Shown => picture.Shown;

        private sealed class Picture : FrameworkElement
        {
            private const double IconSize = 72, FontSize = 21, Gap = 6, Edge = 2, Side = 8;
            private static readonly Typeface Font = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            private string icon = "", name = "", state = "";
            private Color color;

            public string Shown => $"{name}: {state}";

            public void Set(string newIcon, string newName, string newState, Color newColor)
            {
                icon = newIcon; name = newName; state = newState; color = newColor;
                InvalidateMeasure();
                InvalidateVisual();
            }

            private static FormattedText Text(string text) =>
                new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, FontSize, Brushes.Black, 1.25);

            protected override Size MeasureOverride(Size available)
            {
                FormattedText first = Text(name), second = Text(state);
                return new Size(Math.Max(IconSize, Math.Max(first.Width, second.Width)) + 2 * Side, IconSize + Gap + first.Height + second.Height + 2 * Edge);
            }

            protected override void OnRender(DrawingContext drawing)
            {
                var edge = Metal.Solid(Palette.Back);
                var fill = Metal.Solid(color);
                var place = new Rect((ActualWidth - IconSize) / 2, Edge, IconSize, IconSize);
                ThemeIcon.DrawEdge(drawing, icon, place, edge, Edge);
                ThemeIcon.Draw(drawing, icon, place, Metal.Of(color, Look.Colors.Dark), null);
                double y = Edge + IconSize + Gap;
                y += Line(drawing, Text(name), y, Metal.Solid(Palette.Text), edge);
                Line(drawing, Text(state), y, fill, edge);
            }

            private double Line(DrawingContext drawing, FormattedText text, double y, Brush brush, Brush edge)
            {
                Geometry shape = text.BuildGeometry(new Point((ActualWidth - text.Width) / 2, y));
                drawing.DrawGeometry(null, new Pen(edge, 2 * Edge) { LineJoin = PenLineJoin.Round }, shape);
                drawing.DrawGeometry(brush, null, shape);
                return text.Height;
            }
        }
    }
}
