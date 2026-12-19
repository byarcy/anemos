using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Anemos.Control;
using Anemos.Display;

namespace Anemos.UI
{
    /// <summary>The "Screen" tab of the window. Choosing a rate changes it at once. Adding and removing have their own buttons.</summary>
    internal sealed class ScreenEditor
    {
        private const string RemoveText = "Remove added rates", RemoveAgain = "Click again to remove";
        private readonly MainWindow window;
        private readonly ScreenManager screens;

        public ScreenEditor(MainWindow window, ScreenManager screens)
        {
            this.window = window;
            this.screens = screens;
            window.SlowOn.Click += (sender, e) => screens.SlowOnBattery(true);
            window.SlowOff.Click += (sender, e) => screens.SlowOnBattery(false);
            window.AddRates.Click += (sender, e) => screens.Add(Ticked());
            window.RemoveRates.Click += (sender, e) => Remove();
            window.RemoveRates.LostFocus += (sender, e) => window.RemoveRates.Content = RemoveText;
            Show(screens.View);
        }

        public void Show(ScreenView view)
        {
            ScreenState state = view.State;
            bool ready = state != null && !view.Busy, intel = state?.Gpu == "Intel";
            window.ScreenGpu.Text = state == null ? "" : $"{state.Gpu} GPU drives the screen";
            ShowRates(state);
            window.Rates.IsEnabled = window.SlowCard.IsEnabled = window.MissingRates.IsEnabled = ready;
            window.DynamicNote.Visibility = Visible(state?.Dynamic == true);

            window.SlowCard.Visibility = Visible(state?.SlowsDownSmoothly == true);
            window.SlowOn.IsChecked = view.SlowOnBattery;
            window.SlowOff.IsChecked = !view.SlowOnBattery;

            ShowMissing(state?.Missing ?? new int[0]);
            bool canAdd = state?.Missing.Count > 0;
            window.AddNote.Text = state == null ? "" : !canAdd ? (intel ? "To add other rates, remove these first." : "Every known rate is added.") :
                intel ? "The screen goes dark for some seconds while the graphics driver restarts. Then press Keep within 15 seconds. Without it, the rates are removed again." :
                "Each rate is on the screen for some seconds, and the screen flickers at each change. Then press Keep within 5 minutes. Without it, the new rates are removed again.";
            window.AddRates.Visibility = Visible(canAdd);
            window.RemoveRates.Visibility = Visible(state?.CanRemove == true);
            window.RemoveRates.IsEnabled = ready;
            if (!ready) window.RemoveRates.Content = RemoveText;
            ShowAddButton(ready);

            window.RestartNote.Visibility = Visible(view.RestartAdvised);
            window.ScreenMessage.Text = state == null && view.Message == "" ? "The laptop's screen is off." : view.Message;
        }

        // A new list loses the keyboard focus, so it is only made when the rates are others.
        private void ShowRates(ScreenState state)
        {
            int[] offered = state?.Offered.ToArray() ?? new int[0];
            if (!offered.SequenceEqual(window.Rates.Children.Cast<RadioButton>().Select(Rate)))
            {
                window.Rates.Children.Clear();
                foreach (int hz in offered)
                {
                    var option = new RadioButton { Style = (Style)window.FindResource("Option"), GroupName = "Rate", Content = $"{hz} Hz", Tag = hz, Margin = new Thickness(0, 0, 0, 8) };
                    option.Click += (sender, e) => screens.Choose(hz);
                    window.Rates.Children.Add(option);
                }
            }
            foreach (RadioButton option in window.Rates.Children) option.IsChecked = Rate(option) == state.Chosen;
        }

        private void ShowMissing(IReadOnlyList<int> missing)
        {
            if (missing.SequenceEqual(window.MissingRates.Children.Cast<CheckBox>().Select(Rate))) return;      // the ticks stay
            window.MissingRates.Children.Clear();
            foreach (int hz in missing)
            {
                var tick = new CheckBox { Style = (Style)window.FindResource("Tick"), Content = $"{hz} Hz", Tag = hz, IsChecked = RefreshRates.Standard.Contains(hz), Margin = new Thickness(0, 0, 0, 8) };
                tick.Click += (sender, e) => ShowAddButton(true);
                window.MissingRates.Children.Add(tick);
            }
        }

        private void ShowAddButton(bool ready) => window.AddRates.IsEnabled = ready && Ticked().Length > 0;

        private int[] Ticked() => window.MissingRates.Children.Cast<CheckBox>().Where(tick => tick.IsChecked == true).Select(Rate).ToArray();

        private void Remove()
        {
            bool sure = (string)window.RemoveRates.Content == RemoveAgain;
            window.RemoveRates.Content = sure ? RemoveText : RemoveAgain;
            if (sure) screens.Remove();
        }

        private static int Rate(FrameworkElement option) => (int)option.Tag;

        private static Visibility Visible(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    }
}
