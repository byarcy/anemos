using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;

namespace Anemos.UI
{
    /// <summary>The "Activity", "Look" and "About" tabs of the window.</summary>
    internal sealed class MonitorTabs
    {
        private readonly MainWindow window;
        private readonly Dictionary<ThemeChoice, RadioButton> themes = new Dictionary<ThemeChoice, RadioButton>();
        private readonly ChartLine[] temperatures =
        {
            new ChartLine { Name = "CPU", Value = point => point.Cpu, Color = () => Look.Colors.CpuLine },
            new ChartLine { Name = "GPU", Value = point => point.Gpu, Color = () => Look.Colors.GpuLine },
            new ChartLine { Name = "SSD", Value = point => point.Ssd, Color = () => Look.Colors.SsdLine },
            new ChartLine { Name = "System", Value = point => point.Chassis, Color = () => Look.Colors.ChassisLine }
        };
        private HistoryKeeper history;
        private List<KeyValuePair<string, string>> sheet;
        private Snapshot last;
        private bool watched, charts, loading;
        private ShortcutUse? asking;
        private string shortcutProblem;

        public MonitorTabs(MainWindow window)
        {
            this.window = window;
            window.TempChart.Lines.AddRange(temperatures);
            window.CpuChart.Lines.Add(new ChartLine { Name = "CPU", Value = point => point.CpuLoad, Color = () => Look.Colors.CpuLine });
            window.GpuChart.Lines.Add(new ChartLine { Name = "GPU", Value = point => point.GpuLoad, Color = () => Look.Colors.GpuLine });
            window.MemoryChart.Lines.Add(new ChartLine { Name = "Memory", Value = point => point.MemoryGb, Color = () => Look.Colors.SsdLine });
            double total = VitalsReader.Memory()?.Total ?? 32;
            window.MemoryChart.SmallUntil = total;
            window.MemoryTotal.Text = $"of {Math.Ceiling(total):0} GB";
            foreach (ThemeChoice choice in Enum.GetValues(typeof(ThemeChoice)))
            {
                var picture = new StackPanel();
                picture.Children.Add(new ThemePreview { Choice = choice, Width = 116, Height = 52 });
                picture.Children.Add(new TextBlock { Text = choice.ToString(), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), FontSize = 13 });
                var option = new RadioButton { Style = (Style)window.FindResource("BoxChoice"), GroupName = "Theme", Padding = new Thickness(4, 5, 4, 3), HorizontalContentAlignment = HorizontalAlignment.Center, Content = picture };
                AutomationProperties.SetName(option, choice.ToString());
                if (choice == ThemeChoice.Windows) option.ToolTip = "Follows the light or dark mode of the system";
                option.Click += (sender, e) => window.ChooseTheme(choice);
                themes[choice] = option;
                window.Themes.Children.Add(option);
            }
            MarkTheme();
        }

        public void MarkTheme()
        {
            foreach (var pair in themes) pair.Value.IsChecked = pair.Key == Look.Choice;
        }

        /// <summary>What has colors that the resources of the window do not give.</summary>
        public void Paint()
        {
            MarkTheme();
            foreach (var chart in new[] { window.TempChart, window.CpuChart, window.GpuChart, window.MemoryChart }) chart.InvalidateVisual();
            foreach (RadioButton option in window.Themes.Children) ((StackPanel)option.Content).Children[0].InvalidateVisual();
            window.TempLegend.Children.Clear();
            foreach (var line in temperatures)
            {
                window.TempLegend.Children.Add(new Border { Width = 14, Height = 3, Background = Metal.Solid(line.Color()), Margin = new Thickness(14, 2, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                window.TempLegend.Children.Add(Text(line.Name, Look.Colors.Muted, 12));
            }

            window.HeatTable.Children.Clear();
            var levels = new[] { Heat.Cool, Heat.Normal, Heat.Warm, Heat.Hot };
            var sources = new[] { (HeatSource.Cpu, "CPU"), (HeatSource.Gpu, "GPU"), (HeatSource.Chassis, "System") };
            window.HeatTable.Children.Add(new TextBlock());
            foreach (var source in sources) window.HeatTable.Children.Add(Text(source.Item2, Look.Colors.Muted, 13));
            foreach (Heat heat in levels)
            {
                window.HeatTable.Children.Add(Text("● " + heat, HeatLevel.ColorOf(heat), 13, true));
                foreach (var source in sources) window.HeatTable.Children.Add(Text(HeatLevel.Describe(source.Item1, heat), Look.Colors.Text, 13));
            }
            ShowShortcut();
            ShowInfo();
        }

        private static TextBlock Text(string text, Color color, double size, bool bold = false) => new TextBlock
        {
            Text = text, FontSize = size, Foreground = Metal.Solid(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap
        };

        public void Use(HistoryKeeper keeper)
        {
            history = keeper;
            history.Added += () => window.Dispatcher.BeginInvoke(new Action(() => { if (watched) ShowReadings(); }));
        }

        /// <summary>More readings only while somebody can see them.</summary>
        /// <param name="withCharts">The charts are on the screen too, not only the power.</param>
        public void Watch(bool now, bool withCharts)
        {
            if (now == watched && withCharts == charts) return;
            charts = withCharts;
            if (now != watched) history?.Watch(now);
            watched = now;
            if (now) ShowReadings();
        }

        private void ShowReadings()
        {
            if (charts) Draw(); else if (history != null) window.ShowPower(history.Latest);
        }

        public void Show(Snapshot snapshot) => last = snapshot;

        private const string StartupHelp = "When off, the laptop uses its own fans, power and lights until you open Anemos.";

        public void ShowLogonStart(string problem = null)
        {
            bool? on = window.AtLogon?.On;
            window.StartupOn.IsChecked = on == true;
            window.StartupOff.IsChecked = on == false;
            window.StartupChoices.IsEnabled = on != null;
            window.StartupNote.Text = problem ?? (on != null ? StartupHelp : "Only the installed copy of Anemos can start with Windows.");
        }

        /// <summary>The choice is shown as Windows has it afterwards, not as it was asked for.</summary>
        public void SetLogonStart(bool on)
        {
            string problem = null;
            try { window.AtLogon.Set(on); }
            catch (Exception error) { problem = error.Message; }
            if (problem == null && window.AtLogon.On != on) problem = "Windows kept the value of before.";
            Log.Write(problem == null ? $"Run at startup: {(on ? "on" : "off")}." : $"Run at startup could not be changed: {problem}");
            ShowLogonStart(problem == null ? null : "It could not be changed: " + problem);
        }

        /// <summary>Shows the chosen time, until now.</summary>
        public void Draw() => Draw(DateTime.Now);

        internal void Draw(DateTime now)
        {
            if (history == null) return;
            DateTime start = window.RangeMinutes.IsChecked == true ? now.AddMinutes(-5) : window.RangeHour.IsChecked == true ? now.AddHours(-1) : now.Date;
            if ((now - start).TotalMinutes < 5) start = now.AddMinutes(-5);         // just after midnight
            var points = history.Since(start);
            foreach (var chart in new[] { window.TempChart, window.CpuChart, window.GpuChart, window.MemoryChart }) chart.Show(points, start, now);
            HistoryPoint latest = history.Latest;
            window.CpuLoadNow.Text = latest?.CpuLoad is double cpu ? $"{cpu:0} %" : "-";
            window.CpuPowerNow.Text = latest?.CpuWatts is double watts ? $"{watts:0.0} W" : "";
            window.GpuLoadNow.Text = latest?.GpuLoad is double gpu ? $"{gpu:0} %" : latest?.Cpu != null && latest.Gpu == null ? "Asleep" : "-";
            window.GpuClockNow.Text = last?.GpuClock > 0 ? $"max {last.GpuClock} MHz" : "";
            window.MemoryNow.Text = latest?.MemoryGb is double memory ? $"{memory:0.0} GB" : "-";
        }

        public void AskShortcut(ShortcutUse use)
        {
            ShortcutUse? wanted = asking == use ? (ShortcutUse?)null : use;
            shortcutProblem = null;
            // The button that loses the focus stops asking, so this comes first.
            if (wanted != null) (use == ShortcutUse.View ? window.ChangeShortcut : use == ShortcutUse.Position ? window.ChangePosition : window.ChangeFn).Focus();
            asking = wanted;
            ShowShortcut();
        }

        public void StopAsking()
        {
            if (asking == null) return;
            asking = null;
            ShowShortcut();
        }

        /// <summary>Returns true when the key was for the new shortcut.</summary>
        public bool TakeKey(Key key, ModifierKeys modifiers)
        {
            if (!(asking is ShortcutUse use)) return false;
            if (key == Key.Escape) { StopAsking(); return true; }
            if (key == Key.Tab) return false;
            if (new[] { Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LeftShift, Key.RightShift, Key.LWin, Key.RWin }.Contains(key)) return true;        // the rest comes next
            Shortcut wanted = Shortcut.Create(modifiers, key);
            if (wanted == null) shortcutProblem = "Use Fn+B, Ctrl or Alt with an F key, or two of Ctrl, Alt and Shift with a letter or digit.";
            else if (Enum.GetValues(typeof(ShortcutUse)).Cast<ShortcutUse>().Any(other => other != use && window.ShortcutFor(other).ToString() == wanted.ToString()))
                shortcutProblem = $"{wanted} is another shortcut of Anemos. Press other keys, or Esc.";
            else if (!window.UseShortcut(use, wanted)) shortcutProblem = $"{wanted} belongs to another program. Press other keys, or Esc.";
            else
            {
                shortcutProblem = null;
                asking = null;
                window.SaveShortcut(use, wanted);
                ShowShortcut(use, wanted);
                return true;
            }
            ShowShortcut();
            return true;
        }

        /// <param name="saved">The keys that were chosen now, because the settings get them a moment later.</param>
        private void ShowShortcut(ShortcutUse changed = ShortcutUse.View, Shortcut saved = null)
        {
            void Row(ShortcutUse use, Panel keys, Button change)
            {
                keys.Children.Clear();
                foreach (string part in (saved != null && use == changed ? saved : window.ShortcutFor(use)).Parts)
                    keys.Children.Add(new Border { Style = (Style)window.FindResource("KeyName"), Child = new TextBlock { Text = part, FontSize = 12 } });
                change.Content = asking == use ? "Press the keys, or Esc" : "Change";
            }
            Row(ShortcutUse.View, window.ShortcutKeys, window.ChangeShortcut);
            Row(ShortcutUse.Position, window.PositionKeys, window.ChangePosition);
            Row(ShortcutUse.FnLock, window.FnKeys, window.ChangeFn);
            window.FnNote.Text = asking == ShortcutUse.FnLock && shortcutProblem != null ? shortcutProblem
                : "F1 to F8 and F10 do what is drawn on them, without Fn. F8 looks for wireless displays.";
            window.ShortcutNote.Text = asking != null && asking != ShortcutUse.FnLock && shortcutProblem != null ? shortcutProblem
                : "View changes between Full, Compact and Off. Games need a borderless window.";
        }

        /// <summary>Reads the sheet once, apart from the window.</summary>
        public void LoadInfo()
        {
            if (sheet != null || loading) return;
            loading = true;
            Task.Run(() => LaptopInfo.Read(Log.Write)).ContinueWith(read => window.Dispatcher.BeginInvoke(new Action(() =>
            {
                loading = false;
                if (read.Status == TaskStatus.RanToCompletion) sheet = read.Result;
                ShowInfo();
            })));
        }

        private void ShowInfo()
        {
            window.InfoRows.Children.Clear();
            window.CopyInfo.IsEnabled = sheet != null;
            foreach (var pair in sheet ?? new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("", "Reading...") })
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var name = Text(pair.Key, Look.Colors.Muted, 13);
                name.Width = 100;
                row.Children.Add(name);
                row.Children.Add(Text(pair.Value, Look.Colors.Text, 13));
                window.InfoRows.Children.Add(row);
            }
        }

        public void CopyInfo()
        {
            try
            {
                Clipboard.SetText($"Anemos: v{Program.Version}\r\n" + string.Join("\r\n", sheet.Select(pair => $"{pair.Key}: {pair.Value.Replace("\n", ", ")}")));
                window.CopyInfo.Content = "Copied";
            }
            catch (Exception error) { Log.Write($"The laptop information could not be copied: {error.Message}"); }      // another program has the clipboard
        }
    }
}
