using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Anemos.Config;
using Anemos.Control;

namespace Anemos.UI
{
    /// <summary>The list that the button "Profiles" of the Modes tab opens. Choosing a profile only fills in the tab: nothing changes until Save.</summary>
    internal sealed class ProfileMenu
    {
        private const int SameClick = 250;      // milliseconds

        private readonly MainWindow window;
        private readonly ModeManager manager;
        private readonly Func<ModeId> mode;
        private readonly Func<ModeSettings> read;
        private readonly Action<ModeSettings> fill;
        private int? closedAt;

        /// <param name="mode">The mode that the tab shows.</param>
        /// <param name="read">The values that the tab shows, saved or not.</param>
        /// <param name="fill">Shows other values in the tab.</param>
        public ProfileMenu(MainWindow window, ModeManager manager, Func<ModeId> mode, Func<ModeSettings> read, Action<ModeSettings> fill)
        {
            this.window = window;
            this.manager = manager;
            this.mode = mode;
            this.read = read;
            this.fill = fill;
            window.ProfileName.MaxLength = Profile.MaxName;
            window.ProfileName.TextChanged += (sender, e) => ShowName();
            window.ProfileName.KeyDown += (sender, e) => { if (e.Key == Key.Enter && window.ProfileSave.IsEnabled) Save(); };
            window.ProfileSave.Click += (sender, e) => Save();
            window.ProfilesButton.Click += (sender, e) => Open();
            window.ProfilePopup.Closed += (sender, e) => closedAt = Environment.TickCount;
            window.ProfilePopup.Child.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key != Key.Escape) return;
                Close();
                window.ProfilesButton.Focus();
                e.Handled = true;
            };
        }

        public void Close() => window.ProfilePopup.IsOpen = false;

        /// <summary>The values are no longer the ones that the note talks about.</summary>
        public void Forget() => window.ProfileNote.Text = "";

        private void Open()
        {
            // The click that closes the list, because it is outside, also reaches the button.
            if (closedAt != null && unchecked(Environment.TickCount - closedAt.Value) < SameClick) return;
            window.ProfileName.Text = "";
            Fill();
            window.ProfilePopup.IsOpen = true;
            window.ProfileName.Focus();
        }

        /// <summary>Writes the list again.</summary>
        internal void Fill()
        {
            var shown = read();
            var rows = window.ProfileList.Children;
            rows.Clear();
            foreach (var profile in manager.Profiles) rows.Add(Row(profile, profile.Values.SameAs(shown)));
            window.ProfileEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowName();
        }

        private UIElement Row(Profile profile, bool shown)
        {
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
            name.Inlines.Add(new Run(profile.Name) { FontWeight = FontWeights.SemiBold });
            if (shown) name.Inlines.Add(new Run("  shown now") { FontSize = 12 });
            var text = new StackPanel { Width = 318 };
            text.Children.Add(name);
            text.Children.Add(new TextBlock { Style = (Style)window.FindResource("Small"), Text = Summary(profile.Values) });

            var choose = new Button { Style = (Style)window.FindResource("FlatButton"), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0), Padding = new Thickness(10, 5, 10, 6), Content = text };
            AutomationProperties.SetName(choose, "Fill in " + profile.Name);
            choose.Click += (sender, e) => Choose(profile);

            var delete = new Button { Style = (Style)window.FindResource("FlatButton"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 5, 1, 5), ToolTip = "Delete this profile. The modes keep their values." };
            Glyph.SetIcon(delete, IconSet.Trash);
            AutomationProperties.SetName(delete, "Delete " + profile.Name);
            bool asked = false;
            delete.Click += (sender, e) =>
            {
                if (asked)
                {
                    manager.DeleteProfile(profile.Name);
                    Fill();
                    return;
                }
                asked = true;
                text.Width = 262;       // the row keeps its width
                delete.Padding = new Thickness(10, 5, 10, 5);
                delete.Content = "Delete?";
            };

            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);
            row.Children.Add(choose);
            return row;
        }

        private void Choose(Profile profile)
        {
            Close();
            fill(profile.Values);
            // Two lines: a long name is cut, but never what is left to do.
            window.ProfileNote.Text = $"\"{profile.Name}\"\n" + (profile.Values.SameAs(manager.GetSettings(mode())) ? $"{mode()} already has it." : $"Save to use it in {mode()}.");
        }

        private void Save()
        {
            if (!manager.SaveProfile(window.ProfileName.Text, read())) return;
            window.ProfileName.Text = "";
            Fill();
        }

        /// <summary>What the button would do with the name.</summary>
        private void ShowName()
        {
            string name = Profile.CleanName(window.ProfileName.Text);
            bool exists = false, full = manager.Profiles.Count >= Profile.MaxCount;
            foreach (var profile in manager.Profiles) exists |= profile.Is(name);
            window.ProfileSave.Content = exists ? "Replace" : "Save profile";
            window.ProfileSave.IsEnabled = name.Length > 0 && (exists || !full);
            window.ProfileFull.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        }

        internal static string Summary(ModeSettings m)
        {
            string fans = m.Fans == FanSetting.Auto ? "factory fans" : $"target {m.TargetTemp} °C, extra speed {m.BaseBoost} to {m.MaxBoost} %";
            string gpu = m.GpuClock == 0 ? "" : m.GpuClockAuto ? $", GPU automatic down to {m.GpuClock} MHz" : $", GPU up to {m.GpuClock} MHz";
            return $"{m.SustainedWatts} / {m.ShortWatts} W, limit {m.ThermalLimit} °C, {fans}, {m.Laptop}{gpu}";
        }
    }
}