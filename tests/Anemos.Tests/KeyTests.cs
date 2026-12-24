using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>The special keys of the laptop and their notices.</summary>
    public static class KeyTests
    {
        private static readonly int Header = 8 + 2 * IntPtr.Size;

        private static byte[] KeyInput(ushort scan, ushort flags, ushort key, uint type = 1) =>
            BitConverter.GetBytes(type).Concat(new byte[Header - 4]).Concat(BitConverter.GetBytes(scan)).Concat(BitConverter.GetBytes(flags)).Concat(new byte[2])
                .Concat(BitConverter.GetBytes(key)).Concat(new byte[8]).ToArray();

        public static void OnlyTheKeysWithoutANameAreTold()
        {
            Check.Equal(NamelessKey.Predator, NamelessKeys.Find(KeyInput(0x75, 3, 0xFF), Header), "the Predator key");
            Check.Equal(NamelessKey.WindowsKeyLocked, NamelessKeys.Find(KeyInput(0x59, 3, 0xFF), Header), "the Windows key locked");
            Check.Equal(NamelessKey.WindowsKeyUnlocked, NamelessKeys.Find(KeyInput(0x62, 3, 0xFF), Header), "the Windows key unlocked");
            Check.Equal(null, NamelessKeys.Find(KeyInput(0x75, 2, 0xFF), Header), "not released yet");
            Check.Equal(null, NamelessKeys.Find(KeyInput(0x75, 1, 0xFF), Header), "without the mark of these keys");
            Check.Equal(null, NamelessKeys.Find(KeyInput(0x1E, 1, 0x41), Header), "a letter");
            Check.Equal(null, NamelessKeys.Find(KeyInput(0x75, 3, 0x41), Header), "a key with a name");
            Check.Equal(null, NamelessKeys.Find(KeyInput(0x75, 3, 0xFF, 2), Header), "not a keyboard");
            Check.Equal(null, NamelessKeys.Find(new byte[0], Header), "nothing");
        }

        public static void TheLightKeysAreNotTheModeKey()
        {
            byte[] Input(params byte[] report) => BitConverter.GetBytes(2u).Concat(new byte[Header - 4]).Concat(BitConverter.GetBytes(3u)).Concat(BitConverter.GetBytes(1u)).Concat(report).ToArray();
            Check.Equal(1, ModeKey.CountPresses(Input(4, 0x7D, 0xFF), Header, 0x7D), "dimmer");
            Check.Equal(0, ModeKey.CountPresses(Input(4, 0x7D, 0xFF), Header), "dimmer is not the mode key");
            Check.Equal(0, ModeKey.CountPresses(Input(4, 0x85, 0xFF), Header, 0x7C), "the mode key is not brighter");
        }

        public static void TheTouchpadEventIsRead()
        {
            Check.Equal(true, TouchpadKey.Read(new byte[] { 1, 0x82, 2, 0, 0, 0, 0, 0 }), "on");
            Check.Equal(false, TouchpadKey.Read(new byte[] { 1, 0x82, 0, 0, 0, 0, 0, 0 }), "off");
            Check.Equal(null, TouchpadKey.Read(new byte[] { 1, 0x61, 2, 0, 0, 0, 0, 0 }), "another key");
            Check.Equal(null, TouchpadKey.Read(new byte[] { 7, 0x82, 2, 0, 0, 0, 0, 0 }), "another event");
            Check.Equal(null, TouchpadKey.Read(new byte[] { 1 }), "a cut event");
            Check.Equal(null, TouchpadKey.Read(null), "nothing");
        }

        public static void OnlyAChangeOfTheLockKeysIsNews()
        {
            int? lights = LockKeys.Num;
            var told = new List<string>();
            using (var keys = new LockKeys(text => throw new Exception(text), () => lights))
            {
                keys.Changed += (key, on) => told.Add((key == LockKeys.Caps ? "Caps " : "Num ") + on);
                keys.Look();
                keys.Look();
                Check.Equal("", string.Join(",", told), "how it was is no news");
                lights = LockKeys.Num | LockKeys.Caps;
                keys.Look();
                lights = null;
                keys.Look();
                lights = LockKeys.Caps;
                keys.Look();
                lights = LockKeys.Caps | 1;
                keys.Look();
                Check.Equal("Caps True,Num False", string.Join(",", told), "changes");
            }
        }

        public static void TheLockLightsOfThisKeyboardCanBeRead()
        {
            string problem = null;
            using (var keys = new LockKeys(text => problem = text)) keys.Look();
            Check.That(problem == null || problem.Contains("cannot be read"), problem);      // a computer without its own keyboard has none
        }

        public static void TheMicrophoneIsLeftAsItWas()
        {
            var problems = new List<string>();
            int told = 0;
            using (var microphone = new Microphone(text => { lock (problems) problems.Add(text); }))
            {
                microphone.Changed += muted => told++;
                microphone.Watch(true);
                Screenshot.Wait(1);
                Console.WriteLine($"        muted: {microphone.Muted?.ToString() ?? "no microphone"}");
                microphone.Watch(false);
                Screenshot.Wait(0.5);
                Check.Equal(null, microphone.Muted, "not watched any more");
            }
            Check.Equal("", string.Join("|", problems), "problems");
            Check.Equal(0, told, "nothing changed, so no news");
        }

        public static void TheChoicesAreKept()
        {
            var empty = Settings.FromJson("{}");
            Check.That(empty.PredatorKey == PredatorUse.Open && empty.KeyNotices, "both in an older file");
            foreach (bool notices in new[] { true, false })
                Check.Equal(notices, Settings.FromJson(new Settings { KeyNotices = notices }.ToJson()).KeyNotices, "the notices");
            foreach (PredatorUse use in Enum.GetValues(typeof(PredatorUse)))
                Check.Equal(use, Settings.FromJson(new Settings { PredatorKey = use }.ToJson()).PredatorKey, "the Predator key");
            foreach (string wrong in new[] { "\"1\"", "\"9\"", "\"overlay\"", "null" })
                Check.Equal(PredatorUse.Open, Settings.FromJson("{\"predatorKey\":" + wrong + "}").PredatorKey, $"a wrong key {wrong}");
        }

        public static void TheKeyNoticeNeverTakesTheMouseOrTheFocus()
        {
            var notice = new KeyNotice { Below = () => 100 };
            foreach (KeyNews news in Enum.GetValues(typeof(KeyNews)))
            {
                notice.Display(news, ModeId.Daily);
                Check.That(!notice.Shown.StartsWith(":") && !notice.Shown.EndsWith(": "), $"no text for {news}");
            }
            notice.Display(ModeId.Games);
            Check.Equal("Mode: Games", notice.Shown, "a mode");
            Screenshot.Wait(0.3);
            int style = OverlayWindow.StyleOf(notice);
            Check.That((style & OverlayWindow.Transparent) != 0 && (style & OverlayWindow.NoActivateStyle) != 0 && (style & OverlayWindow.ToolWindow) != 0, "clicks go through it, without the focus");
            Check.That(!notice.IsActive && notice.IsVisible, "visible, not active");
            Rect area = SystemParameters.WorkArea;
            Check.That(Math.Abs(notice.Top + notice.ActualHeight - (area.Bottom - 168)) < 1.5, "above the other notice");
            Screenshot.Wait(1.7);
            Check.That(!notice.IsVisible, "it goes away");
            notice.Close();
        }

        public static void LongMessagesStayLonger()
        {
            Check.Equal(2.0, NoticeWindow.TimeFor("Games mode").TotalSeconds, "a short one");
            Check.Equal(8.0, NoticeWindow.TimeFor(new string('a', 35)).TotalSeconds, "at least");
            Check.Equal(16.5, NoticeWindow.TimeFor(new string('a', 125)).TotalSeconds, "the longest");
            var notice = new NoticeWindow();
            notice.Add("The first problem of the laptop, with a long text.", Palette.Text);
            notice.Add("The second problem of the laptop, with a long text.", Palette.Text);
            Check.Equal(2, notice.Shown.Split('\n').Length, "both can be read");
            notice.Add("The second problem of the laptop, with a long text.", Palette.Text);
            Check.Equal(1, notice.Shown.Split('\n').Count(line => line.Contains("second")), "the same one only once");
            notice.Close();
        }

        public static void TheBrightnessGoesInWholeSteps()
        {
            string Steps(params (int Now, int Steps)[] cases) => string.Join(" ", cases.Select(one => ScreenBrightness.Next(one.Now, one.Steps)));
            Check.Equal("90 80 90 70 100 0 100 0", Steps((85, 1), (85, -1), (80, 1), (80, -1), (100, 1), (0, -1), (95, 3), (15, -5)), "the next step");

            int level = 45, writes = 0;
            var told = new List<int>();
            var problems = new List<string>();
            var screen = new ScreenBrightness(problems.Add, () => level, value => { System.Threading.Thread.Sleep(50); level = value; writes++; });
            screen.Changed += value => { lock (told) told.Add(value); };
            for (int i = 0; i < 5; i++) screen.Change(1);
            for (int i = 0; i < 100 && level != 90; i++) System.Threading.Thread.Sleep(20);
            System.Threading.Thread.Sleep(100);
            Check.Equal(90, level, "every step counts");
            Check.That(writes < 5 && problems.Count == 0, "fast steps go together");
            lock (told) Check.Equal(90, told.Last(), "what is shown");

            var stuck = new ScreenBrightness(problems.Add, () => 40, value => { });
            stuck.Change(1);
            for (int i = 0; i < 100 && problems.Count == 0; i++) System.Threading.Thread.Sleep(20);
            Check.That(problems.Count == 1 && problems[0].Contains("40 and not 50"), "a write that does nothing is noticed");
        }

        public static void TheFnLockTakesAndLeavesItsKeys()
        {
            Check.Equal(40, FnLock.InputSize, "the size that Windows expects");
            Check.That(!FnLock.Keys.Contains(9) && !FnLock.Keys.Contains(11) && !FnLock.Keys.Contains(12), "keys that stay as they are");
            using (var microphone = new Microphone(text => { }))
            using (var first = new FnLock(microphone, text => { }))
            using (var second = new FnLock(microphone, text => { }))
            {
                first.Set(true);
                if (!first.On) return;      // Anemos is open with its own lock
                second.Set(true);
                Check.That(!second.On, "one program at a time");
                first.Set(false);
                second.Set(true);
                Check.That(!first.On && second.On, "the keys are free again");
            }
        }

        public static void TheWindowTellsWhatWasChosen()
        {
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                string chosen = null;
                var window = new MainWindow(manager, FakeScreen.Manager()) { ChooseKeys = (predator, notices) => chosen = $"{predator} {notices}" };
                window.ShowKeys(PredatorUse.Open, true);
                var note = (TextBlock)window.FindName("PredatorNote");
                void Press(string name)
                {
                    var button = (RadioButton)window.FindName(name);
                    button.IsChecked = true;
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                Press("PredatorOverlay");
                Check.Equal("Overlay True", chosen, "the Predator key for the overlay");
                Check.Equal(Visibility.Collapsed, note.Visibility, "Anemos uses the key");
                Press("PredatorOff");
                Check.Equal("Nothing True", chosen, "the Predator key off");
                Check.Equal(Visibility.Visible, note.Visibility, "the note about the notices");
                Press("NoticesOff");
                Check.Equal("Nothing False", chosen, "without notices");
                Check.Equal(Visibility.Collapsed, note.Visibility, "the key is free");
                window.Quitting = true;
                window.Close();
            }
        }
    }
}
