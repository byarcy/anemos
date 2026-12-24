using System;
using System.Collections.Generic;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>"Keep these refresh rates?", in a process of its own. Only a click on Keep means yes: closing it or waiting means no.</summary>
    internal sealed class KeepWindow : Window
    {
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        private readonly Action<string> log;
        private bool? keep;         // null: nobody answered
        private bool reported;

        internal KeepWindow(IReadOnlyList<int> missing, TimeSpan time, Action<string> log)
        {
            this.log = log;
            QuestionWindow.Dress(this);

            string news = missing.Count == 0 ? "Every rate can be chosen now." : $"Windows does not offer {string.Join(", ", missing)} Hz yet. It may after a restart.";
            var left = new TextBlock { Margin = new Thickness(0, 6, 0, 18), Foreground = new SolidColorBrush(Palette.Muted) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(Choice("Undo", false, Palette.Raised, Palette.Text));
            buttons.Children.Add(Choice("Keep", true, Palette.Daily, Palette.OnAccent));
            var content = new StackPanel { MinWidth = 420 };
            content.Children.Add(new TextBlock { Text = "Keep these refresh rates?", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
            content.Children.Add(new TextBlock { Text = news });
            content.Children.Add(left);
            content.Children.Add(buttons);
            Content = new Border { Padding = new Thickness(28, 22, 28, 22), Child = content };

            DateTime end = SteadyClock.Now + time;
            void Tick()
            {
                double seconds = (end - SteadyClock.Now).TotalSeconds;
                left.Text = $"Without an answer, they are removed in {TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(seconds))):m\\:ss}.";
                if (!reported && seconds < time.TotalSeconds - 1) Report();
                if (seconds <= 0) Close();
            }
            timer.Tick += (sender, e) => Tick();
            Loaded += (sender, e) => { Tick(); timer.Start(); Activate(); SystemSounds.Exclamation.Play(); };
            Closed += (sender, e) => timer.Stop();
        }

        public static bool Ask(IReadOnlyList<int> missing, TimeSpan time, Action<string> log)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;       // keeps the graphics driver out
            var window = new KeepWindow(missing, time, log);
            window.ShowDialog();
            log(window.keep == true ? "Keep was chosen." : window.keep == false ? "Undo was chosen." : "Nobody answered the question.");
            return window.keep == true;
        }

        private Button Choice(string text, bool meaning, Color back, Color front) => QuestionWindow.Choice(text, back, front, () =>
        {
            keep = meaning;
            Close();
        });

        /// <summary>Writes down whether the user can really see the question. If another window covers it, it comes to the front again.</summary>
        private void Report()
        {
            reported = true;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (!GetWindowRect(handle, out Box box)) return;
            bool seen = GetAncestor(WindowFromPoint(new Spot { X = (box.Left + box.Right) / 2, Y = (box.Top + box.Bottom) / 2 }), RootWindow) == handle;
            log($"The question is on the screen at {box.Left},{box.Top} to {box.Right},{box.Bottom}{(seen ? "" : ", but something covers it")}.");
            if (seen) return;
            Topmost = false;
            Topmost = true;
            Activate();
        }

        private const uint RootWindow = 2;

        [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Spot spot);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);
    }
}
