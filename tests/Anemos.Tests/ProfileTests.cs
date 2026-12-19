using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Anemos.Config;
using Anemos.Control;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>Named copies of the values of a mode.</summary>
    public static class ProfileTests
    {
        private static ModeSettings Values(int watts, int gpuClock = 0) => new ModeSettings
        {
            SustainedWatts = watts, ShortWatts = 60, WindowSeconds = 20, TargetTemp = 80, ThermalLimit = 90, BaseBoost = 10, MaxBoost = 55, Laptop = LaptopMode.Performance, GpuClock = gpuClock
        };

        private static string Names(IReadOnlyList<Profile> profiles) => string.Join("|", profiles.Select(p => p.Name));

        public static void TheFileKeepsThem()
        {
            var settings = new Settings();
            Check.That(!settings.ToJson().Contains("profiles") && settings.Profiles.Count == 0, "nothing is written without profiles");
            Check.That(settings.KeepProfile("Quiet game", Values(30, 1500)) && settings.KeepProfile("  Away \n  from  home ", Values(20)), "two profiles");
            Check.Equal("Away from home|Quiet game", Names(settings.Profiles), "clean names, in order");
            var back = Settings.FromJson(settings.ToJson());
            Check.Equal("Away from home|Quiet game", Names(back.Profiles), "names after a round trip");
            Check.That(back.Profiles[1].Values.SameAs(Values(30, 1500)), "values after a round trip");
            foreach (var mode in Settings.AllModes) Check.That(back.Get(mode).SameAs(ModeSettings.Default(mode)), $"{mode} does not change");

            Check.That(settings.KeepProfile("QUIET GAME", Values(40)), "the same name");
            Check.That(settings.Profiles.Count == 2 && settings.Profiles[1].Values.SustainedWatts == 40, "it takes the place of the old one");
            settings.Profiles[1].Values.SustainedWatts = 65;
            Check.Equal(40, settings.Profiles[1].Values.SustainedWatts, "nobody changes it by accident");
            settings.Set(ModeId.Daily, Values(20));
            settings.UseTestedModes();
            Check.Equal(2, settings.Profiles.Count, "the tested values of the modes leave the profiles");
            Check.That(settings.RemoveProfile("quiet game") && !settings.RemoveProfile("quiet game"), "deleted once");
            Check.Equal("Away from home", Names(settings.Profiles), "the other one stays");
        }

        public static void AWrongFileGivesSafeValues()
        {
            Check.Equal(0, Settings.FromJson("{}").Profiles.Count, "an older file");
            var read = Settings.FromJson("{\"profiles\":[null,{\"sustainedWatts\":20},{\"name\":\"  \"},{\"name\":\"Wild\",\"sustainedWatts\":500,\"shortWatts\":900,\"thermalLimit\":20,\"targetTemp\":200," +
                "\"maxBoost\":900,\"gpuClock\":9000,\"laptopMode\":\"77\",\"fans\":\"9\"},{\"name\":\"wild\",\"sustainedWatts\":20},{\"name\":\"Short\",\"sustainedWatts\":20}]}").Profiles;
            Check.Equal("Short|Wild", Names(read), "only the ones with their own name");
            Check.That(read[1].Values.SameAs(Ranges.Clamp(read[1].Values)), "inside the ranges");
            Check.That(read[1].Values.SustainedWatts == Ranges.MaxSustained && read[1].Values.Laptop == LaptopMode.Balanced && read[1].Values.Fans == FanSetting.Target, "wrong values");
            var expected = ModeSettings.Default(ModeId.Games);
            expected.SustainedWatts = 20;
            Check.That(read[0].Values.SameAs(expected), "what is missing comes from the Games of Anemos");

            var full = new Settings();
            for (int i = 0; i < Profile.MaxCount; i++) Check.That(full.KeepProfile("Profile " + i, Values(20)), "room");
            Check.That(!full.KeepProfile("One more", Values(20)) && full.KeepProfile("Profile 3", Values(30)), "no room for another, but one can be replaced");
            Check.That(!new Settings().KeepProfile(" \t ", Values(20)), "a name is needed");
            Check.Equal(Profile.MaxName, Profile.CleanName(new string('a', 90)).Length, "length of a name");
            Check.Equal(Profile.MaxName - 1, Profile.CleanName(new string('a', Profile.MaxName - 1) + "\U0001F3AE").Length, "no half character at the end");
        }

        public static void TheyNeverTouchTheLaptop()
        {
            var laptop = new FakeLaptop();
            var power = new FakePower();
            var log = new List<string>();
            string file = null;
            using (var manager = new ModeManager(() => laptop, power, new FakeLights(), () => 50, new Settings(), s => file = s.ToJson(), text => { lock (log) log.Add(text); }, null))
            {
                bool Logged(string text) { lock (log) return log.Any(line => line.Contains(text)); }
                void Until(Func<bool> done, string what) { for (int i = 0; i < 400 && !done(); i++) Thread.Sleep(25); Check.That(done(), what); }
                manager.Start(TimeSpan.Zero);
                Until(() => Logged("CPU limits verified"), "Daily");
                int writes = power.Count, modes = laptop.Modes.Count;
                Check.That(manager.SaveProfile("Quiet game", Values(30)), "saved");
                Check.Equal("Quiet game", Names(manager.Profiles), "there at once");
                Until(() => Logged("Profile \"Quiet game\" saved: 30 W"), "the log says it");
                Check.That(file.Contains("Quiet game"), "in the file");
                manager.DeleteProfile("Quiet game");
                Until(() => Logged("Profile \"Quiet game\" deleted"), "the log says that too");
                Check.That(!file.Contains("Quiet game") && manager.Profiles.Count == 0, "not in the file");
                Check.That(power.Count == writes && laptop.Modes.Count == modes, "nothing was written to the laptop");
                Check.That(manager.GetSettings(ModeId.Daily).SameAs(ModeSettings.Default(ModeId.Daily)), "Daily is the same");
            }
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, "Read only"))
                Check.That(!manager.SaveProfile("Quiet game", Values(30)) && manager.Profiles.Count == 0, "a read-only session keeps nothing");
        }

        private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        /// <summary>Without opening the list, which would show on the screen.</summary>
        public static void TheModesTabUsesThem()
        {
            var settings = new Settings();
            settings.KeepProfile("Quiet game", Values(30, 1500));
            MonitorTests.WithWindow((window, manager) =>
            {
                T Find<T>(string name) => (T)window.FindName(name);
                var rows = Find<StackPanel>("ProfileList").Children;
                var note = Find<TextBlock>("ProfileNote");
                var name = Find<TextBox>("ProfileName");
                var save = Find<Button>("ProfileSave");
                Button Part(int row, int part) => ((DockPanel)rows[row]).Children.OfType<Button>().ElementAt(part);      // 0 deletes, 1 chooses
                string Title(int row) => string.Concat(((TextBlock)((StackPanel)Part(row, 1).Content).Children[0]).Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text));
                manager.Start(TimeSpan.Zero);
                Find<TabControl>("Pages").SelectedItem = window.FindName("ModesTab");
                Screenshot.Wait(0.5);
                Find<RadioButton>("EditGames").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                window.Profiles.Fill();
                Check.That(rows.Count == 1 && Title(0) == "Quiet game" && !save.IsEnabled, $"the list: {Title(0)}");
                Click(Part(0, 1));
                Check.Equal("\"Quiet game\"\nSave to use it in Games.", note.Text, "note");
                note.Text = "\nSave to use it in Maximum.";
                note.Measure(new Size(double.PositiveInfinity, 100));
                Check.That(note.DesiredSize.Width <= note.ActualWidth + note.Margin.Left + 0.5, $"the longest mode fits in the note: {note.DesiredSize.Width} in {note.ActualWidth}");
                Check.That(Find<RadioButton>("LaptopPerformance").IsChecked == true && Find<RadioButton>("GpuFixed").IsChecked == true, "filled in");
                Check.That(manager.GetSettings(ModeId.Games).SameAs(ModeSettings.Default(ModeId.Games)), "Games does not change yet");
                window.Profiles.Fill();
                Check.Equal("Quiet game  shown now", Title(0), "the one in the tab");
                Click(Find<Button>("SaveButton"));
                Screenshot.Wait(0.5);
                Check.That(manager.GetSettings(ModeId.Games).SameAs(Values(30, 1500)) && note.Text == "", "now it does");
                Check.That(manager.GetSettings(ModeId.Daily).SameAs(ModeSettings.Default(ModeId.Daily)), "only Games");
                Click(Part(0, 1));
                Check.Equal("\"Quiet game\"\nGames already has it.", note.Text, "nothing to save");

                WindowTests.Inside<Slider>(Find<ItemsControl>("CpuRows")).ElementAt(1).Value = 45;
                Check.Equal("", note.Text, "note after moving a slider");
                name.Text = " ";
                Check.That(!save.IsEnabled, "a name is needed");
                name.Text = "quiet GAME";
                Check.That(save.IsEnabled && (string)save.Content == "Replace", "a name that exists");
                name.Text = "Away";
                Check.That(save.IsEnabled && (string)save.Content == "Save profile", "a new name");
                Click(save);
                Check.That(rows.Count == 2 && Title(0) == "Away  shown now" && Title(1) == "Quiet game" && name.Text == "", "the new one is in the list");
                Check.Equal(45, manager.Profiles[0].Values.SustainedWatts, "with the values of the tab, not saved in Games");
                Check.Equal(30, manager.GetSettings(ModeId.Games).SustainedWatts, "Games");

                Click(Part(1, 0));
                Check.That(rows.Count == 2 && (string)Part(1, 0).Content == "Delete?", "it asks first");
                Click(Part(1, 0));
                Check.Equal("Away", Names(manager.Profiles), "deleted");
                Check.That(manager.GetSettings(ModeId.Games).SameAs(Values(30, 1500)), "Games keeps its values");

                for (int i = 1; i < Profile.MaxCount; i++) manager.SaveProfile("Profile " + i, Values(20));
                window.Profiles.Fill();
                name.Text = "One more";
                Check.That(!save.IsEnabled && Find<TextBlock>("ProfileFull").Visibility == Visibility.Visible, "no room");
                name.Text = "Away";
                Check.That(save.IsEnabled, "but one can be replaced");
            }, settings);
        }
    }
}