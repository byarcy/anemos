using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Anemos.Config;
using Anemos.Control;
using Anemos.Display;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>The screen process, simulated. Its state is the line that the real one answers with.</summary>
    internal sealed class FakeScreen : IScreenControl
    {
        public readonly List<string> Steps = new List<string>();
        public volatile string State = "Intel|120|0|1|60,120,165,240|";
        public string FailAt;
        public bool Keep = true;
        public ManualResetEventSlim Hold;

        private void Step(string name)
        {
            lock (Steps) Steps.Add(name);
            if (FailAt == name) throw new InvalidOperationException("simulated failure: " + name);
            Hold?.Wait(5000);
        }

        private void Choose(int hz)
        {
            string[] parts = State.Split('|');
            parts[1] = hz.ToString();
            State = string.Join("|", parts);
        }

        public ScreenState Read() => ScreenState.Parse(State);
        public void SetRate(int hz) { Step("rate " + hz); Choose(hz); }
        public void SlowDown(int hz) { Step("slow " + hz); Choose(hz); }
        public void SpeedUp(int hz, bool dynamic) { Step($"fast {hz} {dynamic}"); Choose(hz); }
        public bool Add(IEnumerable<int> rates) { Step("add " + string.Join(" ", rates)); return Keep; }
        public bool Remove() { Step("remove"); return true; }

        public string Done { get { lock (Steps) return string.Join(" > ", Steps); } }

        public static ScreenManager Manager(FakeScreen screen = null, Func<bool> onBattery = null, ScreenSettings settings = null, Action<ScreenSettings> save = null) =>
            new ScreenManager(screen ?? new FakeScreen(), onBattery ?? (() => false), settings ?? new ScreenSettings(), save ?? (s => { }), text => { });

        public static ScreenView View(string state) => new ScreenView { State = ScreenState.Parse(state), Message = "" };
    }

    public static class ScreenManagerTests
    {
        private static void WaitFor(Func<bool> condition, string what)
        {
            for (int i = 0; i < 250; i++)
            {
                if (condition()) return;
                Thread.Sleep(20);
            }
            throw new Exception("did not happen: " + what);
        }

        private static void Settle(ScreenManager screens, string expected, FakeScreen screen)
        {
            WaitFor(() => screen.Done == expected && !screens.View.Busy, $"{expected}, but got {screen.Done}");
            Thread.Sleep(50);
        }

        public static void TheStateSurvivesTheWayBetweenTheProcesses()
        {
            foreach (string line in new[] { "Intel|120|0|1|60,120,165,240|", "NVIDIA|144|1|0|100,120,240|60,75,100,120,144,165", "unknown GPU|240|0|0|240|" })
                Check.Equal(line, ScreenState.Parse(line).ToLine(), "state");
            Check.That(ScreenState.Parse("") == null && ScreenState.Parse(null) == null, "a screen that is off");
            foreach (string broken in new[] { "Intel", "Intel|x|0|1|60|", "Intel|120|0|1|60,a|" })
                Check.Throws(() => ScreenState.Parse(broken), $"'{broken}'");
        }

        public static void AReadOnlySessionNeverStartsAChange()
        {
            var client = new ScreenClient(true, text => { });
            foreach (Action change in new Action[] { () => client.SetRate(120), () => client.SlowDown(60), () => client.SpeedUp(120, false), () => client.Add(new[] { 60 }), () => client.Remove() })
                Check.Throws<InvalidOperationException>(change, "a change in a read-only session");
            foreach (int hz in new[] { 48, 61, 241 })
                Check.Throws<ArgumentOutOfRangeException>(() => client.Add(new[] { 60, hz }), $"{hz} Hz");
        }

        public static void StartingOnlyReads()
        {
            foreach (bool battery in new[] { false, true })
            {
                var screen = new FakeScreen { State = "NVIDIA|144|0|1|60,120,144,240|75" };
                int saves = 0;
                var screens = FakeScreen.Manager(screen, () => battery, null, s => saves++);
                screens.Start();
                WaitFor(() => screens.View.State != null, "a reading");
                screens.Refresh();
                Thread.Sleep(100);
                Check.Equal("", screen.Done, "changes");
                Check.Equal(0, saves, "files written");
                Check.Equal("", screens.View.Message, "message");
            }
        }

        public static void ARateIsChosenOnceAndAnErrorIsTold()
        {
            var screen = new FakeScreen();
            var screens = FakeScreen.Manager(screen);
            string told = null;
            screens.Failed += text => told = text;
            screens.Start();
            WaitFor(() => screens.View.State != null, "a reading");
            screens.Choose(120);
            screens.Choose(165);
            Settle(screens, "rate 165", screen);
            Check.Equal(165, screens.View.State.Chosen, "chosen");
            screen.FailAt = "rate 60";
            screens.Choose(60);
            Settle(screens, "rate 165 > rate 60", screen);
            Check.That(told.Contains("rate 60") && screens.View.Message == told, "the error is told");
            Check.Equal(165, screens.View.State.Chosen, "chosen after an error");
        }

        public static void ClicksWaitForTheirTurn()
        {
            var screen = new FakeScreen { Hold = new ManualResetEventSlim() };
            var screens = FakeScreen.Manager(screen);
            screens.Start();
            WaitFor(() => screens.View.State != null, "a reading");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            screens.Choose(165);
            screens.Choose(60);
            Check.That(clock.ElapsedMilliseconds < 200, "the window had to wait");
            WaitFor(() => screen.Done == "rate 165", "the first one");
            Check.That(screens.View.Busy, "busy");
            screen.Hold.Set();
            Settle(screens, "rate 165 > rate 60", screen);
            Check.Equal(60, screens.View.State.Chosen, "the last one wins");
        }

        public static void TheBatteryOptionRemembersTheWayBackBeforeItChanges()
        {
            bool battery = false;
            var screen = new FakeScreen { State = "NVIDIA|144|1|1|60,120,144,240|75" };
            var saved = new List<string>();
            var screens = FakeScreen.Manager(screen, () => battery, null, s => saved.Add($"{s.SlowOnBattery} {s.RateBefore} {s.DynamicBefore} after '{screen.Done}'"));
            screens.Start();
            screens.SlowOnBattery(true);
            WaitFor(() => saved.Count == 1, "the option saved");
            battery = true;
            screens.PowerChanged();
            screens.PowerChanged();
            Settle(screens, "slow 60", screen);
            battery = false;
            screens.PowerChanged();
            Settle(screens, "slow 60 > fast 144 True", screen);
            Check.Equal("True 0 False after ''; True 144 True after ''; True 0 True after 'slow 60'", string.Join("; ", saved), "saved");
            Check.That(screens.View.Message.StartsWith("144 Hz"), screens.View.Message);
        }

        public static void TheBatteryOptionTellsWhyARateStays()
        {
            bool battery = false;
            var screen = new FakeScreen { State = "NVIDIA|240|0|1|60,120,240|" };
            var screens = FakeScreen.Manager(screen, () => battery, new ScreenSettings { SlowOnBattery = true });
            screens.Start();
            WaitFor(() => screens.View.State != null, "a reading");
            Check.That(!screens.PowerChanged(), "the same power source");
            battery = true;
            Check.That(screens.PowerChanged(), "another power source");
            WaitFor(() => screens.View.Message.StartsWith("240 Hz stays"), screens.View.Message);
            battery = false;
            Check.That(screens.PowerChanged(), "plugged in again");
            Thread.Sleep(200);
            Check.Equal("", screen.Done, "changes");
        }

        public static void TheBatteryOptionDoesNotTouchTheIntelGpu()
        {
            bool battery = false;
            var screen = new FakeScreen();
            var screens = FakeScreen.Manager(screen, () => battery, new ScreenSettings { SlowOnBattery = true, RateBefore = 144 });
            screens.Start();
            foreach (bool now in new[] { true, false, true })
            {
                battery = now;
                screens.PowerChanged();
            }
            Thread.Sleep(200);
            Check.Equal("", screen.Done, "changes");
            Check.That(screens.View.SlowOnBattery, "the option stays");
        }

        public static void TheSettingsOfTheScreenAreSafe()
        {
            var settings = new Settings();
            Check.That(!settings.ToJson().Contains("screen"), "nothing is written until something has to be remembered");
            settings.Screen = new ScreenSettings { SlowOnBattery = true, RateBefore = 144, DynamicBefore = true };
            Check.That(Settings.FromJson(settings.ToJson()).Screen.SameAs(settings.Screen), "saved and read again");
            foreach (int hz in new[] { 48, 60, 61, 1000, -1 })
            {
                var read = Settings.FromJson("{\"screen\":{\"slowOnBattery\":true,\"rateBefore\":" + hz + ",\"dynamicBefore\":true}}").Screen;
                Check.That(read.SlowOnBattery && read.RateBefore == 0 && !read.DynamicBefore, $"{hz} Hz in the file");
            }
            Check.That(Settings.FromJson("{}").Screen.SameAs(new ScreenSettings()), "an older file");
        }

        public static void ARestartOfWindowsIsAdvisedOnlyWhenTheIntelDriverRestarted()
        {
            foreach (string gpu in new[] { "Intel", "NVIDIA" })
                foreach (bool add in new[] { true, false })
                {
                    var screen = new FakeScreen { State = gpu + "|240|0|1|120,240|60", Keep = false };
                    var screens = FakeScreen.Manager(screen);
                    screens.Start();
                    WaitFor(() => screens.View.State != null, "a reading");
                    screens.Choose(120);
                    Settle(screens, "rate 120", screen);
                    Check.That(!screens.View.RestartAdvised, "choosing a rate does not restart the driver");
                    if (add) screens.Add(new[] { 60 }); else screens.Remove();
                    Settle(screens, "rate 120 > " + (add ? "add 60" : "remove"), screen);
                    Check.Equal(gpu == "Intel", screens.View.RestartAdvised, $"{gpu}, {(add ? "adding without Keep" : "removing")}");
                }
        }

        private static void Click(ButtonBase button)
        {
            if (button is ToggleButton toggle) toggle.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        public static void TheWindowPassesTheRightRates()
        {
            var screen = new FakeScreen { State = "Intel|240|0|0|240|60,75,100,120,144,165" };
            var screens = FakeScreen.Manager(screen);
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, screens);
                T Find<T>(string name) => (T)window.FindName(name);
                string Texts(string panel) => string.Join(" ", Find<UniformGrid>(panel).Children.Cast<ContentControl>().Select(c => ((string)c.Content).Replace(" Hz", "")));
                string Ticked() => string.Join(" ", Find<UniformGrid>("MissingRates").Children.Cast<CheckBox>().Where(c => c.IsChecked == true).Select(c => c.Tag));
                void Update(string done)
                {
                    if (done != null) Settle(screens, done, screen);
                    window.Update(screens.View);
                }
                var add = Find<Button>("AddRates");
                var remove = Find<Button>("RemoveRates");
                Check.That(!add.IsEnabled, "nothing can be added before the first reading");

                screens.Start();
                WaitFor(() => screens.View.State != null, "a reading");
                Update(null);
                Check.Equal("240", Texts("Rates"), "rates");
                Check.Equal("60 75 100 120 144 165", Texts("MissingRates"), "rates to add");
                Check.Equal("60 120 165", Ticked(), "ticked at first");
                Check.That(add.IsEnabled && remove.Visibility == Visibility.Collapsed && Find<Border>("SlowCard").Visibility == Visibility.Collapsed, "factory state on Intel");

                var first = (CheckBox)Find<UniformGrid>("MissingRates").Children[1];
                Click(first);
                screens.Refresh();
                Thread.Sleep(100);
                Update(null);
                Check.Equal("60 75 120 165", Ticked(), "a reading keeps the ticks");
                Click(add);
                screen.State = "Intel|240|0|1|60,75,120,165,240|";
                Settle(screens, "add 60 75 120 165", screen);
                screens.Refresh();
                Thread.Sleep(100);
                Update(null);
                Check.That(add.Visibility == Visibility.Collapsed && remove.Visibility == Visibility.Visible, "added on Intel");
                Check.That(Find<TextBlock>("RestartNote").Visibility == Visibility.Visible, "the advice to restart Windows");
                Check.That(Find<TextBlock>("ScreenMessage").Text.EndsWith("added."), Find<TextBlock>("ScreenMessage").Text);

                Click((RadioButton)Find<UniformGrid>("Rates").Children[0]);
                Update("add 60 75 120 165 > rate 60");
                Check.That(((RadioButton)Find<UniformGrid>("Rates").Children[0]).IsChecked == true, "60 Hz is marked");

                Click(remove);
                Thread.Sleep(50);
                Check.Equal("add 60 75 120 165 > rate 60", screen.Done, "one click does not remove");
                Click(remove);
                Update("add 60 75 120 165 > rate 60 > remove");
                window.Quitting = true;
                window.Close();
            }
        }
    }
}
