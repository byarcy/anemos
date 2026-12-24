using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Anemos.UI
{
    /// <summary>Short message over the other windows. It never takes the keyboard focus.</summary>
    internal sealed class NoticeWindow : Window
    {
        private readonly TextBlock text = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
        private readonly Border box;
        private readonly DispatcherTimer timer = new DispatcherTimer();

        public NoticeWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            box = new Border
            {
                BorderThickness = new Thickness(2), Padding = new Thickness(20, 12, 20, 12), Child = text
            };
            Content = box;
            timer.Tick += (sender, e) => { timer.Stop(); Hide(); };
            SizeChanged += (sender, e) => Place();
        }

        /// <summary>
        /// How long a message stays: time to see it, and to read it slowly. The short ones say what the user has just done.
        /// </summary>
        public static TimeSpan TimeFor(string message) => TimeSpan.FromSeconds(message.Length <= 30 ? 2 : Math.Max(8, 4 + message.Length / 10.0));

        /// <summary>Like <see cref="Display"/>, but it keeps a message that is still there, and gives time to read both.</summary>
        public void Add(string message, Color accent)
        {
            string before = timer.IsEnabled ? text.Text : "";
            if (before.Split('\n').Contains(message)) before = "";
            // Two at most: the box must not grow over the screen.
            before = before.Split('\n').Last();
            Display(before == "" ? message : before + "\n" + message, accent);
        }

        internal string Shown => timer.IsEnabled ? text.Text : "";

        public void Display(string message, Color accent, TimeSpan? time = null)
        {
            text.Text = message;
            text.Foreground = new SolidColorBrush(Palette.Text);
            box.Background = new SolidColorBrush(Palette.Card) { Opacity = 0.96 };
            box.CornerRadius = new CornerRadius(Look.Colors.Round);
            box.BorderBrush = new SolidColorBrush(accent);
            timer.Stop();
            timer.Interval = time ?? TimeFor(message);
            timer.Start();
            Show();
            Place();
        }

        private void Place()
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Bottom - ActualHeight - 60;
        }
    }
}
