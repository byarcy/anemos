using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>The readings, the charts, light and dark, the overlay shortcut and the color palette.</summary>
    public static class MonitorTests
    {
        public static void ReadsActivityFilesOldAndNew()
        {
            var old = HistoryKeeper.Parse(new[]
            {
                "Time,Program,CPU (°C),GPU (°C),CPU load (%),CPU power (W)", "2026-12-17 10:00:10,a.exe,60,,130,17.3", "not a time,a.exe,60,44,12,17.3", "2026-12-17 10:00:20,a.exe"
            }).ToList();
            Check.Equal(2, old.Count, "lines that can be read");
            Check.That(old[0].Cpu == 60 && old[0].Gpu == null && old[0].CpuLoad == 100 && old[0].CpuWatts == 17.3 && old[0].Chassis == null && old[0].Ssd == null, "an old file");
            Check.That(old[1].Cpu == null, "a line that was cut");
            string[] names = ActivityLog.Header.Split(',');
            var line = names.Select(name => name == "System (°C)" ? "47" : name == "SSD (°C)" ? "48" : name == "GPU load (%)" ? "97" : name == "Memory used (GB)" ? "13.5" : "").ToArray();
            line[0] = "2026-12-18 09:00:00";
            var now = HistoryKeeper.Parse(new[] { ActivityLog.Header, string.Join(",", line) }).Single();
            Check.That(now.Chassis == 47 && now.Ssd == 48 && now.GpuLoad == 97 && now.MemoryGb == 13.5, "the new columns");
            Check.Equal(0, HistoryKeeper.Parse(new string[0]).Count(), "an empty file");
        }

        public static void TheHistoryKeepsOneDayAndNeverWakesTheGpu()
        {
            string folder = Path.Combine(Path.GetTempPath(), "anemos-history-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var now = new DateTime(2026, 12, 18, 10, 0, 0);
            var awake = new List<bool>();
            try
            {
                File.WriteAllLines(Path.Combine(folder, "activity-2026-12-17.csv"), new[] { "Time,CPU (°C)", "2026-12-17 08:00:00,50", "2026-12-17 12:00:00,51" });
                File.WriteAllLines(Path.Combine(folder, "activity-2026-12-18.csv"), new[] { "Time,CPU (°C)", "2026-12-18 09:00:00,52", "2026-12-18 11:00:00,99" });
                using (var history = new HistoryKeeper(gpu => { awake.Add(gpu); return new Vitals { MemoryGb = 12, Ssd = 48 }; }, text => { }))
                {
                    history.Tick(now);
                    history.Load(folder, now);
                    history.Add(new Snapshot { Reading = new Reading { Cpu = 70, Gpu = 0, Chassis = 47 } });
                    history.Tick(now.AddSeconds(10));
                    history.Add(new Snapshot { Reading = new Reading { Cpu = 70, Gpu = 55, Chassis = 47 } });
                    history.Tick(now.AddSeconds(20));
                    Check.Equal("51,52,-,70,70", string.Join(",", history.Since(DateTime.MinValue).Select(point => point.Cpu?.ToString() ?? "-")), "from the files and from now");
                    Check.That(history.Latest.Gpu == 55 && history.Latest.Chassis == 47 && history.Latest.Ssd == 48 && history.Latest.MemoryGb == 12, "the last point");
                    history.Tick(now.AddHours(26));
                    Check.Equal(1, history.Since(DateTime.MinValue).Count, "points after a day");
                }
                Check.Equal("False,False,True", string.Join(",", awake.Take(3)), "whether the GPU may be read");
            }
            finally { Directory.Delete(folder, true); }
        }

        public static void ReadsTheAnswersOfWindows()
        {
            var answer = new byte[40];
            answer[12] = 1;
            answer[26] = 48;
            Check.Equal<double?>(48, VitalsReader.ParseTemperature(answer, 40), "temperature of the SSD");
            Check.Equal<double?>(null, VitalsReader.ParseTemperature(answer, 20), "an answer that was cut");
            answer[27] = 0x80;
            Check.Equal<double?>(null, VitalsReader.ParseTemperature(answer, 40), "the value for unknown");
            answer[12] = 0;
            answer[27] = 0;
            Check.Equal<double?>(null, VitalsReader.ParseTemperature(answer, 40), "a disk without sensors");
            var memory = VitalsReader.Memory().Value;
            Check.That(memory.Used > 0.5 && memory.Used < memory.Total, "memory");

            string engine = GpuLoad.Engine("pid_12_luid_0x00000000_0x00014694_phys_0_eng_0_engtype_3D");
            Check.Equal(engine, GpuLoad.Engine("pid_9999_luid_0x00000000_0x00014694_phys_0_eng_0_engtype_3D"), "the same engine in two programs");
            KeyValuePair<string, double> Use(string name, double value) => new KeyValuePair<string, double>(name, value);
            Check.Equal(70.0, GpuLoad.Busiest(new[] { Use("3D", 30), Use("3D", 40), Use("Copy", 60) }), "the busiest engine");
            Check.Equal(100.0, GpuLoad.Busiest(new[] { Use("3D", 80), Use("3D", 40) }), "never over 100");
            Check.Equal(0.0, GpuLoad.Busiest(new KeyValuePair<string, double>[0]), "without programs");
        }

        public static void DescribesTheLaptop()
        {
            const double gb = 1024.0 * 1024 * 1024;
            Check.Equal("Intel Core Ultra 9 275HX, 24 cores", LaptopInfo.Processor("Intel(R) Core(TM) Ultra 9 275HX", 24), "processor");
            Check.Equal("32 GB, 2 x 16 GB at 6400 MT/s", LaptopInfo.DescribeMemory(new[] { 16 * gb, 16 * gb }, 6400), "memory");
            Check.Equal("48 GB, 16 GB + 32 GB", LaptopInfo.DescribeMemory(new[] { 16 * gb, 32 * gb }, 0), "different modules");
            Check.Equal("1 TB", LaptopInfo.DescribeDisk(1024209543168), "disk");
            Check.Equal("512 GB", LaptopInfo.DescribeDisk(512110190592), "small disk");
            Check.Equal("621.47", LaptopInfo.DriverName("NVIDIA GeForce RTX 5070 Ti Laptop GPU", "32.0.16.2147"), "NVIDIA driver");
            Check.Equal("32.0.101.8132", LaptopInfo.DriverName("Intel(R) Graphics", "32.0.101.8132"), "Intel driver");
        }

        public static void AcceptsOnlyShortcutsThatDoNotDisturb()
        {
            const ModifierKeys ctrl = ModifierKeys.Control, shift = ModifierKeys.Shift, alt = ModifierKeys.Alt;
            foreach (var good in new[] { (ctrl | shift, Key.F9), (ctrl, Key.F8), (alt, Key.F9), (ctrl | alt, Key.T), (ctrl | shift, Key.D5), (ModifierKeys.None, Key.Pause) })
            {
                var shortcut = Shortcut.Create(good.Item1, good.Item2);
                Check.That(shortcut != null, $"{good} is refused");
                var copy = Shortcut.Parse(shortcut.ToString());
                Check.That(copy != null && copy.Key == shortcut.Key && copy.Modifiers == shortcut.Modifiers, $"{shortcut} changes in the file");
            }
            foreach (var bad in new[] { (ctrl, Key.C), (shift, Key.F9), (ModifierKeys.None, Key.F9), (alt, Key.F4), (ctrl | ModifierKeys.Windows, Key.F9), (ctrl | shift, Key.Space), (ctrl, Key.Pause), (ModifierKeys.None, Key.Scroll) })
                Check.That(Shortcut.Create(bad.Item1, bad.Item2) == null, $"{bad} is accepted");
            foreach (string wrong in new[] { null, "", "F9", "Ctrl+", "Ctrl+C", "Ctrl+Shift+5000", "Hyper+F9", "Ctrl+Shift+F9+F9", "ctrl+shift+f9", "Pause", "Fn+C", "Ctrl+Fn+B" })
                Check.That(Shortcut.Parse(wrong) == null, $"\"{wrong}\" is accepted");
            Check.Equal("Ctrl+Shift+F9", Shortcut.Default.ToString(), "the usual one");
            Check.Equal("Fn B", string.Join(" ", Shortcut.DefaultFnLock.Parts), "the keys of the Fn lock");
        }

        public static void SettingsKeepTheLook()
        {
            var usual = Settings.FromJson("{\"overlay\":true,\"windowWidth\":700,\"windowHeight\":900}");
            Check.That(usual.Overlay == OverlayView.Full && usual.OverlayShortcut.ToString() == "Ctrl+Shift+F9", "an older file");
            foreach (OverlayView view in Enum.GetValues(typeof(OverlayView)))
                Check.Equal(view, Settings.FromJson(new Settings { Overlay = view }.ToJson()).Overlay, "overlay");
            var keys = new Settings { OverlayShortcut = Shortcut.Create(ModifierKeys.Alt, Key.F7) };
            Check.Equal("Alt+F7", Settings.FromJson(keys.ToJson()).OverlayShortcut.ToString(), "shortcut");
            string Position(string json) => Settings.FromJson(json).PositionShortcut.ToString();
            Check.Equal("Ctrl+Shift+F10", Position("{}"), "the position in an older file");
            Check.Equal("Ctrl+Shift+F9", Position("{\"overlayShortcut\":\"Ctrl+Shift+F10\"}"), "an older file that already uses those keys");
            Check.Equal("Ctrl+Shift+F10", Position("{\"overlayShortcut\":\"Alt+F7\",\"positionShortcut\":\"Alt+F7\"}"), "the same keys twice");
            var three = Settings.FromJson("{\"overlayShortcut\":\"Fn+B\",\"positionShortcut\":\"Ctrl+Shift+F9\"}");
            Check.Equal("Ctrl+Shift+F10", three.FnLockShortcut.ToString(), "the Fn lock takes keys that are free");
            var fn = new Settings { FnLock = true, FnLockShortcut = Shortcut.Create(ModifierKeys.Alt, Key.F5) };
            Check.Equal("True Alt+F5", $"{Settings.FromJson(fn.ToJson()).FnLock} {Settings.FromJson(fn.ToJson()).FnLockShortcut}", "the Fn lock");
            Check.Equal("False Fn+B", $"{Settings.FromJson("{}").FnLock} {Settings.FromJson("{}").FnLockShortcut}", "the Fn lock in an older file");
            Check.Equal("True False", $"{Settings.FromJson("{}").TrayFnLock} {Settings.FromJson(new Settings { TrayFnLock = false }.ToJson()).TrayFnLock}", "the Fn lock in the tray: shown in an older file, and hidden when chosen");
            Check.Equal("Fn+B", Settings.FromJson(new Settings().ToJson()).FnLockShortcut.ToString(), "its usual keys");
            Check.Equal("Alt+F6", Position(new Settings { PositionShortcut = Shortcut.Create(ModifierKeys.Alt, Key.F6) }.ToJson()), "the shortcut of the position");
            // Versions before v0.17 saved a theme. The rest of such a file must be read, and the theme goes away when it is saved again.
            var themed = Settings.FromJson("{\"trayMeters\":false,\"overlay\":true,\"overlayShortcut\":\"Alt+F7\",\"theme\":\"Cyberpunk\",\"rememberMode\":true,\"lastMode\":\"Games\",\"keyNotices\":false}");
            Check.That(!themed.TrayMeters && themed.Overlay == OverlayView.Full && themed.OverlayShortcut.ToString() == "Alt+F7" && themed.RememberMode && themed.LastMode == ModeId.Games && !themed.KeyNotices, "a file with a theme");
            Check.That(!themed.ToJson().Contains("heme"), "the theme is not saved again");
        }

        public static void TemperatureLevels()
        {
            Check.Equal("Unknown,Cool,Cool,Normal,Normal,Warm,Warm,Hot", string.Join(",", new[] { 0, 1, 59, 60, 74, 75, 89, 90 }.Select(value => HeatLevel.Of(HeatSource.Cpu, value))), "CPU");
            Check.Equal("Cool,Normal,Warm,Hot", string.Join(",", new[] { 54, 55, 70, 80 }.Select(value => HeatLevel.Of(HeatSource.Gpu, value))), "GPU");
            Check.Equal("Cool,Normal,Warm,Hot", string.Join(",", new[] { 44, 45, 55, 65 }.Select(value => HeatLevel.Of(HeatSource.Chassis, value))), "system");
            foreach (ModeId mode in Settings.AllModes)
                Check.That(HeatLevel.Of(HeatSource.Cpu, ModeSettings.Default(mode).TargetTemp) < Heat.Hot, $"{mode} is not hot at its target");
            Check.Equal("CPU 64 °C|GPU inactive", TrayMeter.Tip("CPU", 64, "not available") + "|" + TrayMeter.Tip("GPU", 0, "inactive"), "the tray says only the number");
            Check.Equal("under 60|60 to 74|75 to 89|90 or more", string.Join("|", new[] { Heat.Cool, Heat.Normal, Heat.Warm, Heat.Hot }.Select(heat => HeatLevel.Describe(HeatSource.Cpu, heat))), "table");
        }

        public static void EveryIconExists()
        {
            var icons = typeof(IconSet).GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(string)).Select(field => (string)field.GetRawConstantValue())
                .Concat(Enum.GetNames(typeof(LightEffect))).ToList();
            Check.That(icons.Count > 30, "icons found");
            foreach (string icon in icons)
            {
                var drawing = IconSet.Find(icon);
                Check.That(drawing != null, $"no icon for {(int)icon[0]:X4} {icon}");
                var area = drawing.Body.Bounds;
                Check.That(drawing.Body.GetArea() > 25, $"{(int)icon[0]:X4} {icon} is not solid: {drawing.Body.GetArea():0} of 576");
                if (drawing.Detail != null)
                {
                    area.Union(drawing.Detail.Bounds);
                    double shared = Geometry.Combine(drawing.Body, drawing.Detail, GeometryCombineMode.Intersect, null).GetArea();
                    Check.That(shared < 0.1, $"{(int)icon[0]:X4} {icon}: the detail has no groove, {shared:0.0} is shared");
                }
                Check.That(area.Left >= 0 && area.Top >= 0 && area.Right <= 24 && area.Bottom <= 24, $"{(int)icon[0]:X4} {icon} leaves its square: {area}");
                Check.That(drawing.Body.IsFrozen && drawing == IconSet.Find(icon), "one drawing for everybody");
            }
            Check.That(IconSet.Find("nothing") == null && IconSet.Find(null) == null, "an icon that does not exist");
            // Nothing in the window may ask for an icon that does not exist.
            WithWindow((window, manager) =>
            {
                foreach (TabItem tab in ((TabControl)window.FindName("Pages")).Items)
                {
                    ((TabControl)window.FindName("Pages")).SelectedItem = tab;
                    window.UpdateLayout();
                    foreach (var icon in WindowTests.Inside<ThemeIcon>(window).Where(icon => !string.IsNullOrEmpty(icon.Text)))
                        Check.That(IconSet.Find(icon.Text) != null, $"no icon {(int)icon.Text[0]:X4}, used in {tab.Header}");
                }
            });
        }

        public static void ColorsOfThePalette()
        {
            var random = new Random(5);
            for (int i = 0; i < 5000; i++)
            {
                int color = random.Next(0x1000000);
                Check.Equal(color, Hsv.From(color, 0).ToRgb(), "color after a round trip");
            }
            Check.Equal(0xFF0000, new Hsv { H = 0, S = 1, V = 1 }.ToRgb(), "red");
            Check.Equal(200.0, Hsv.From(0x808080, 200).H, "a gray keeps the hue of before");
        }

        public static void ChartsBreakWhereNothingWasRead()
        {
            var start = new DateTime(2026, 12, 18, 10, 0, 0);
            HistoryPoint At(int seconds, double? gpu) => new HistoryPoint { Time = start.AddSeconds(seconds), Gpu = gpu };
            var points = new[] { At(0, 50), At(10, 52), At(20, null), At(30, 54), At(40, 56), At(200, 60) };
            var runs = LineChart.Runs(points, point => point.Gpu, start, start.AddMinutes(5), 200);
            Check.Equal("2,2,1", string.Join(",", runs.Select(run => run.Count)), "parts of the line");
            var joined = LineChart.Runs(points, point => point.Gpu, start, start.AddMinutes(5), 5);
            Check.Equal(53.0, joined[0][0].Value, "average of one minute");
            Check.Equal(0, LineChart.Runs(new HistoryPoint[0], point => point.Gpu, start, start.AddMinutes(5), 200).Count, "without points");
            Check.Equal((30.0, 90.0), LineChart.Axis(new[] { 40.0, 80 }), "axis");
            Check.Equal((15.0, 105.0), LineChart.Axis(new[] { 22.0, 96 }), "axis of extreme values");
        }

        internal static void WithWindow(Action<MainWindow, ModeManager> test, Settings settings = null, FakeLights lights = null)
        {
            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), lights ?? new FakeLights(), () => 50, settings ?? new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                window.Show();
                try { test(window, manager); }
                finally
                {
                    window.Quitting = true;
                    window.Close();
                }
            }
        }

        public static void TheWindowTellsAStuckTemperature()
        {
            WithWindow((window, manager) =>
            {
                window.Update(new Snapshot { Mode = ModeId.Daily, Settings = new ModeSettings(), Reading = new Reading { Cpu = 25 }, SensorStuck = true, Fans = FanState.StuckSensor, Boost = 60 });
                string Text(string name) => ((TextBlock)window.FindName(name)).Text;
                Check.That(Text("WarningText").Contains("looks stuck") && Text("WarningText").Contains("shut down"), $"warning: {Text("WarningText")}");
                Check.Equal("-", Text("CpuTemp"), "the number that says nothing is not shown");
                Check.Equal("Fans: faster, because the temperature is stuck", (string)((ContentControl)window.FindName("FanStateText")).Content, "fans");
            });
        }

        private static void Click(FrameworkElement button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        public static void LightAndDarkChangeWithoutRestarting()
        {
            Check.That(LookTests.Both.Contains(Look.OfWindows()), "the colors that Windows says");
            try
            {
                WithWindow((window, manager) =>
                {
                    var overlay = new OverlayWindow();
                    overlay.Update(new Snapshot { ShownCpu = 95 });
                    Color Of(Brush brush) => ((SolidColorBrush)brush).Color;
                    foreach (var colors in new[] { ColorSet.WindowsLight, ColorSet.WindowsDark })
                    {
                        Look.Use(colors);
                        Screenshot.Wait(0.3);
                        Check.Equal(colors.Text, Of(window.Foreground), $"{colors.Name}: text of the window");
                        Check.Equal(colors.Back, Of(window.Background), $"{colors.Name}: background of the window");
                        Check.Equal(colors.Back, Of(((Border)overlay.Content).Background), $"{colors.Name}: background of the overlay");
                    }
                    overlay.Close();
                });
            }
            finally { Look.Use(ColorSet.WindowsDark); }
        }

        /// <summary>A text that gets less height than it needs loses the lower part of letters such as "g".</summary>
        public static void NoTextIsCut()
        {
            var cut = new List<string>();
            WithWindow((window, manager) =>
            {
                window.Overlay = new OverlayWindow();
                var pages = (TabControl)window.FindName("Pages");
                foreach (TabItem tab in pages.Items)
                {
                    pages.SelectedItem = tab;
                    Screenshot.Wait(0.3);
                    foreach (var text in WindowTests.Inside<TextBlock>(window).Where(one => one.IsVisible && !string.IsNullOrEmpty(one.Text)))
                        for (var part = (FrameworkElement)text; part != null && !(part is ScrollContentPresenter); part = VisualTreeHelper.GetParent(part) as FrameworkElement)
                        {
                            Rect? clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(part)?.Bounds;
                            if (clip == null) continue;
                            Rect needs = text.TransformToAncestor(window).TransformBounds(new Rect(text.RenderSize)), given = part.TransformToAncestor(window).TransformBounds(clip.Value);
                            if (given.Bottom < needs.Bottom - 0.1 || given.Top > needs.Top + 0.1 || part == text && clip.Value.Height < text.DesiredSize.Height - text.Margin.Top - text.Margin.Bottom - 0.1)
                                cut.Add($"{tab.Header}, \"{text.Text}\": {part.GetType().Name} {part.Name} gives {given.Top:0.00} to {given.Bottom:0.00}, and the text goes from {needs.Top:0.00} to {needs.Bottom:0.00}");
                        }
                }
            });
            Check.That(cut.Count == 0, $"{cut.Count} texts are cut:\n" + string.Join("\n", cut.Take(40)));
        }

        internal sealed class FakeLogonStart : Setup.ILogonStart
        {
            public bool? On { get; set; } = true;
            public bool Stuck, Broken;
            public void Set(bool on)
            {
                if (Broken) throw new InvalidOperationException("no access");
                if (!Stuck) On = on;
            }
        }

        public static void TheStartWithWindowsIsChosenInAbout()
        {
            WithWindow((window, manager) =>
            {
                manager.Start(TimeSpan.Zero);
                ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("AboutTab");
                Screenshot.Wait(0.3);
                var on = (RadioButton)window.FindName("StartupOn");
                var off = (RadioButton)window.FindName("StartupOff");
                string Note() => ((TextBlock)window.FindName("StartupNote")).Text;
                string Marked() => on.IsChecked == true ? "on" : off.IsChecked == true ? "off" : "none";
                Check.That(!on.IsEnabled && Marked() == "none", "a copy that is not installed cannot choose");

                var start = new FakeLogonStart();
                window.AtLogon = start;
                window.Tabs.ShowLogonStart();
                Check.Equal("on", Marked(), "as Windows has it");
                Press(window, off, "Off");
                Check.That(start.On == false && Marked() == "off", "turned off");
                Press(window, on, "On");
                Check.That(start.On == true && Marked() == "on", "turned on again");
                start.Stuck = true;
                Press(window, off, "Off");
                Check.That(Marked() == "on" && Note().StartsWith("It could not be changed"), "a change that Windows does not keep");
                start.Broken = true;
                Press(window, off, "Off");
                Check.That(Marked() == "on" && Note().Contains("no access"), "an error");

                // Changed in Task Manager while the window was closed.
                start.On = false;
                window.Hide();
                window.Show();
                Check.That(Marked() == "off" && !Note().StartsWith("It could not"), "read again when the window opens");
            });
        }

        /// <summary>With a registry key of the test, not the one of Windows.</summary>
        public static void TheStartupEntryUsesTheMarkOfTaskManager()
        {
            const string folder = @"SOFTWARE\AnemosTests\Startup\";
            var hive = Microsoft.Win32.Registry.CurrentUser;
            byte[] Mark() { using (var key = hive.OpenSubKey(folder + @"Explorer\StartupApproved\Run")) return key?.GetValue("Anemos") as byte[]; }
            hive.DeleteSubKeyTree(@"SOFTWARE\AnemosTests", false);
            try
            {
                var start = new Setup.LogonStart(hive, folder);
                Check.Equal(null, start.On, "without an entry");
                Check.Throws<InvalidOperationException>(() => start.Set(false), "changing an entry that is not there");
                start.Add(@"C:\Some folder\AnemosStart.exe");
                using (var key = hive.OpenSubKey(folder + "Run")) Check.Equal("\"C:\\Some folder\\AnemosStart.exe\"", (string)key.GetValue("Anemos"), "command");
                Check.Equal(true, start.On, "a new entry");
                start.Set(false);
                Check.Equal(false, start.On, "off");
                Check.That(Mark().Length == 12 && Mark()[0] == 3 && Math.Abs((DateTime.UtcNow - DateTime.FromFileTimeUtc(BitConverter.ToInt64(Mark(), 4))).TotalMinutes) < 5, "the mark has the time");
                start.Add(@"C:\Some folder\AnemosStart.exe");
                Check.Equal(false, start.On, "an update keeps it off");
                start.Set(true);
                Check.Equal("02-00-00-00-00-00-00-00-00-00-00-00", BitConverter.ToString(Mark()), "the mark of an app that is on");
                // Marks found on this laptop: 02 and 06 are on, 03 is off.
                Check.That(Setup.LogonStart.IsOn(new byte[] { 6, 0, 0, 0 }) && !Setup.LogonStart.IsOn(new byte[] { 3, 0, 0, 0 }) && !Setup.LogonStart.IsOn(new byte[] { 7, 0, 0, 0 }), "other marks");
                start.Remove();
                Check.That(start.On == null && Mark() == null, "nothing is left");
            }
            finally { hive.DeleteSubKeyTree(@"SOFTWARE\AnemosTests", false); }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int PrivateExtractIcons(string file, int index, int width, int height, IntPtr[] icons, int[] ids, int count, uint flags);

        public static void TheProgramsHaveTheNameAndIconOfAnemos()
        {
            string file = Path.Combine(Path.GetTempPath(), $"AnemosStart-{Guid.NewGuid():N}.exe");
            try
            {
                File.WriteAllBytes(file, Setup.Installer.Resource("AnemosStart.exe"));
                HasTheNameAndIcon(file);
                HasTheNameAndIcon(typeof(Program).Assembly.Location);
            }
            finally { File.Delete(file); }
        }

        private static void HasTheNameAndIcon(string file)
        {
            string name = Path.GetFileName(file);
            Check.Equal("Anemos", System.Diagnostics.FileVersionInfo.GetVersionInfo(file).FileDescription, "the name in Task Manager of " + name);
            var handles = new IntPtr[1];      // the size of the drawing: Windows changes it for the zoom of the screen if it is not asked for
            Check.Equal(1, PrivateExtractIcons(file, 0, 48, 48, handles, null, 1, 0), "icons in " + name);
            using (var icon = System.Drawing.Icon.FromHandle(handles[0]))
            using (var found = icon.ToBitmap())
            using (var wanted = AppIcon.Draw(found.Width))
            {
                int different = 0;
                for (int x = 0; x < found.Width; x++)
                    for (int y = 0; y < found.Height; y++)
                    {
                        var a = found.GetPixel(x, y);
                        var b = wanted.GetPixel(x, y);
                        if (Math.Abs(a.A - b.A) > 8 || b.A > 200 && Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24) different++;
                    }
                Check.That(different < found.Width * found.Height / 50, $"{different} pixels of the icon in {name} are different");
            }
        }

        public static void TheShortcutIsChangedWithTheKeyboard()
        {
            WithWindow((window, manager) =>
            {
                manager.Start(TimeSpan.Zero);
                window.Overlay = new OverlayWindow();
                ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LookTab");
                Screenshot.Wait(0.3);
                var asked = new List<string>();
                window.UseShortcut = (use, shortcut) => { asked.Add((use == ShortcutUse.Position ? "position " : "") + shortcut); return shortcut.Key != Key.F8; };
                string Keys() => string.Join("+", WindowTests.Inside<TextBlock>((DependencyObject)window.FindName("ShortcutKeys")).Select(text => text.Text));
                string Note() => ((TextBlock)window.FindName("ShortcutNote")).Text;
                var tabs = window.Tabs;
                Check.That(!tabs.TakeKey(Key.F7, ModifierKeys.Control), "keys do nothing before Change");
                tabs.AskShortcut(ShortcutUse.View);
                Check.That(tabs.TakeKey(Key.LeftCtrl, ModifierKeys.Control) && tabs.TakeKey(Key.C, ModifierKeys.Control) && Note().StartsWith("Use Fn+B, Ctrl"), "a usual command is refused");
                Check.That(tabs.TakeKey(Key.F8, ModifierKeys.Control) && Note().Contains("another program"), "keys of another program are refused");
                tabs.TakeKey(Key.F7, ModifierKeys.Control);
                Screenshot.Wait(0.5);
                Check.Equal("Ctrl+F7", manager.ShortcutFor(ShortcutUse.View).ToString(), "saved");
                Check.Equal("Ctrl+F7", Keys(), "shown");
                tabs.AskShortcut(ShortcutUse.View);
                Check.That(tabs.TakeKey(Key.Escape, ModifierKeys.None) && !tabs.TakeKey(Key.F9, ModifierKeys.Control), "Esc ends it");
                tabs.AskShortcut(ShortcutUse.View);
                tabs.AskShortcut(ShortcutUse.Position);
                Check.That(tabs.TakeKey(Key.F7, ModifierKeys.Control) && Note().Contains("another shortcut"), "the keys of the other shortcut are refused");
                tabs.TakeKey(Key.F6, ModifierKeys.Alt);
                Screenshot.Wait(0.5);
                Check.Equal("Alt+F6 Ctrl+F7", $"{manager.ShortcutFor(ShortcutUse.Position)} {manager.ShortcutFor(ShortcutUse.View)}", "only the position changed");
                Check.Equal("Ctrl+F8,Ctrl+F7,position Alt+F6", string.Join(",", asked), "asked to Windows");
            });
        }

        /// <summary>Presses a control as the mouse does: what is on top at its center, and at its corners, must be that control.</summary>
        internal static void Press(MainWindow window, ButtonBase button, string name)
        {
            window.UpdateLayout();
            Check.That(button.IsVisible && button.IsEnabled, name + " is not on the screen");
            foreach (var at in new[] { new Point(0.5, 0.5), new Point(0.1, 0.2), new Point(0.9, 0.2), new Point(0.1, 0.8), new Point(0.9, 0.8) })
            {
                var point = button.TranslatePoint(new Point(at.X * button.ActualWidth, at.Y * button.ActualHeight), window);
                var hit = window.InputHitTest(point) as DependencyObject;
                string found = hit?.GetType().Name ?? "nothing";
                while (hit != null && hit != button) hit = VisualTreeHelper.GetParent(hit);
                Check.That(hit == button, $"{name}: the mouse at {at} finds {found}");
            }
            typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(button, null);
            window.UpdateLayout();
        }

        public static void EveryLightControlTakesTheMouse()
        {
            string shots = Environment.GetEnvironmentVariable("ANEMOS_SHOTS");
            var problems = new List<string>();
            foreach (bool logo in new[] { false, true })
            {
                var settings = new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Neon, LogoEffect = logo ? LightEffect.Static : LightEffect.Off } };
                WithWindow((window, manager) =>
                {
                    manager.Start(TimeSpan.Zero);
                    ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LightsTab");
                    Screenshot.Wait(0.5);
                    var effects = ((Panel)window.FindName("LightEffects")).Children.OfType<RadioButton>().ToList();
                    void Try(Action action) { try { action(); } catch (Exception error) { problems.Add($"logo {logo}: {error.Message}"); } }
                    foreach (var from in effects)
                        foreach (var to in effects)
                            Try(() =>
                            {
                                Press(window, from, from.Content + "");
                                Press(window, to, $"{to.Content} after {from.Content}");
                                Check.Equal((string)to.Content, manager.GetLights().Effect.ToString(), $"saved after {from.Content}");
                                Check.Equal(1, effects.Count(one => one.IsChecked == true), "marked effects");
                            });
                    foreach (bool custom in new[] { false, true })
                    {
                        Press(window, effects[0], "Static");
                        Try(() => Press(window, (ButtonBase)window.FindName(custom ? "ColorCustom" : "ColorMode"), "color"));
                        foreach (var effect in effects)
                        {
                            Press(window, effect, effect.Content + "");
                            Screenshot.Wait(0.15);
                            foreach (var one in Inside<ButtonBase>((DependencyObject)window.FindName("LightsPage")).Where(one => one.IsVisible && !effects.Contains(one) && !(one is RepeatButton) && one.Name != "DefaultLights" && one.Name != "LightsFactory" && !one.Name.StartsWith("Color") && !one.Name.StartsWith("Logo")).ToList())
                                if (one.IsVisible) Try(() => Press(window, one, $"{effect.Content}, custom {custom}: {(one.Name == "" ? one.Content ?? one.ToolTip : one.Name)}"));
                            if (shots != null) Screenshot.Save(window, System.IO.Path.Combine(shots, $"probe-{logo}-{custom}-{effect.Content}.png"));
                        }
                    }
                }, settings);
            }
            Check.That(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Distinct().Take(40)));
        }

        public static void EachClickSendsWhatTheTabShows()
        {
            var problems = new List<string>();
            var codes = new Dictionary<LightEffect, byte>
            {
                [LightEffect.Static] = 0x02, [LightEffect.Breathing] = 0x04, [LightEffect.Neon] = 0x05, [LightEffect.Wave] = 0x07, [LightEffect.Zoom] = 0x09, [LightEffect.Meteor] = 0x0A, [LightEffect.Twinkle] = 0x0B,
                [LightEffect.Off] = 0x02
            };
            try
            {
                foreach (ColorSet look in LookTests.Both)
                {
                    Look.Use(look);
                    var chip = new FakeLights();
                    var settings = new Settings { Lights = new LightSettings { Enabled = true, Brightness = 45, ModeColor = false, LogoEffect = LightEffect.Off } };
                    WithWindow((window, manager) =>
                    {
                        manager.Start(TimeSpan.Zero);
                        ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LightsTab");
                        for (int count = -1; count != chip.Count;) { count = chip.Count; Screenshot.Wait(3.5); }      // the first mode sends its color and then the lights again
                        var effects = ((Panel)window.FindName("LightEffects")).Children.OfType<RadioButton>().ToList();
                        var zones = ((Panel)window.FindName("KeyboardParts")).Children.OfType<RadioButton>().ToList();
                        var whole = ((Panel)window.FindName("WholePart")).Children.OfType<RadioButton>().Single();
                        var swatches = ((Panel)window.FindName("Swatches")).Children.OfType<Button>().ToList();
                        void Try(string name, Action action) { try { action(); } catch (Exception error) { problems.Add($"{look.Name}, {name}: {error.Message}"); } }
                        byte[][] Keys() => chip.Last.Where(report => report[1] == LightReport.Keyboard).ToArray();
                        string Colors() => string.Join(" ", Keys().Select(report => $"{report[6]:X2}{report[7]:X2}{report[8]:X2}/{report[9]:X}"));
                        foreach (var from in effects)
                            foreach (var to in effects.Where(one => one != from))
                                Try($"{from.Content} to {to.Content}", () =>
                                {
                                    Press(window, from, from.Content + "");
                                    Screenshot.Wait(0.02);
                                    int before = chip.Count;
                                    Press(window, to, to.Content + "");
                                    Screenshot.Wait(0.04);
                                    var effect = (LightEffect)Enum.Parse(typeof(LightEffect), (string)to.Content);
                                    Check.Equal(before + 1, chip.Count, "messages sent by one click");
                                    Check.Equal(effect == LightEffect.Static ? 4 : 1, Keys().Length, "messages for the keyboard");
                                    Check.That(Keys().All(report => report[2] == codes[effect]), $"effect sent: {Keys()[0][2]:X2}");
                                    Check.That(Keys().All(report => report[3] == (effect == LightEffect.Off ? 0 : 45)), "brightness sent");
                                    Check.Equal(0xF, Keys().Aggregate(0, (sum, report) => sum | report[9]), "zones reached");
                                });
                        Press(window, effects[0], "Static");
                        foreach (var zone in zones)
                            foreach (int color in new[] { 0, 4, 11 })
                                Try($"{zone.Content}, color {color}", () =>
                                {
                                    Press(window, zone, zone.Content + "");
                                    Press(window, swatches[color], "color " + color);
                                    Screenshot.Wait(0.04);
                                    var shown = ((SolidColorBrush)zone.Background).Color;
                                    var sent = Keys().Single(report => (report[9] & 1 << zones.IndexOf(zone)) != 0);       // equal zones go in one message
                                    Check.Equal($"{shown.R:X2}{shown.G:X2}{shown.B:X2}", $"{sent[6]:X2}{sent[7]:X2}{sent[8]:X2}", "color sent and color drawn, " + Colors());
                                    Check.Equal($"#{shown.R:X2}{shown.G:X2}{shown.B:X2}", ((TextBox)window.FindName("ColorCode")).Text, "color code");
                                });
                        Try("whole keyboard", () =>
                        {
                            Press(window, whole, "whole keyboard");
                            Press(window, swatches[7], "blue");
                            Screenshot.Wait(0.04);
                            Check.Equal("0040FF/F", Colors(), "one color for the whole keyboard");
                        });
                    }, settings, chip);
                }
            }
            finally { Look.Use(ColorSet.WindowsDark); }
            Check.That(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(40)));
        }

        public static void AMovingEffectKeepsTheChosenPart()
        {
            var settings = new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Static, ModeColor = false } };
            WithWindow((window, manager) =>
            {
                manager.Start(TimeSpan.Zero);
                ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LightsTab");
                Screenshot.Wait(0.5);
                var effects = ((Panel)window.FindName("LightEffects")).Children.OfType<RadioButton>().ToList();
                var zones = ((Panel)window.FindName("KeyboardParts")).Children.OfType<RadioButton>().ToList();
                string Part() => ((TextBlock)window.FindName("PartName")).Text;
                void Effect(LightEffect effect) => Press(window, effects.Single(one => (string)one.Content == effect.ToString()), effect.ToString());
                Effect(LightEffect.Breathing);
                Effect(LightEffect.Static);
                Check.Equal("Whole keyboard", Part(), "after an effect that hides every color");
                Press(window, zones[2], "zone 3");
                Effect(LightEffect.Wave);
                Check.Equal("Lid logo", Part(), "the wave leaves only the logo");
                Effect(LightEffect.Static);
                Check.Equal("Keyboard zone 3", Part(), "back to the chosen zone");
                Press(window, ((Panel)window.FindName("Swatches")).Children.OfType<Button>().First(), "red");
                var colors = manager.GetLights().Colors;
                Check.That(colors[2] == 0xFF0000 && colors[0] != 0xFF0000 && colors[LightSettings.LogoColor] != 0xFF0000, "only that zone is painted");
                var logo = ((Panel)window.FindName("LogoEffects")).Children.OfType<RadioButton>().ToList();
                Check.Equal("Static Breathing Neon Off", string.Join(" ", logo.Select(one => one.Content)), "effects of the logo");
                foreach (var one in logo)
                {
                    Press(window, one, "logo " + one.Content);
                    Check.Equal((string)one.Content, manager.GetLights().LogoEffect.ToString(), "logo saved");
                    Check.Equal(LightEffect.Static, manager.GetLights().Effect, "the keyboard keeps its own effect");
                    Check.Equal("Keyboard zone 3", Part(), "part with the logo in " + one.Content);
                }
                Effect(LightEffect.Wave);
                Check.That(((UIElement)window.FindName("ColorCard")).Visibility == Visibility.Collapsed, "nothing takes a color");
                var times = (ItemsControl)window.FindName("RestTimeRow");
                Check.That(!times.IsVisible && !manager.GetLights().KeyboardRests, "the keyboard does not rest at first");
                Press(window, (ButtonBase)window.FindName("RestOn"), "rest on");
                Check.That(times.IsVisible && manager.GetLights().KeyboardRests, "the keyboard rests");
                var slider = Inside<Slider>(times).Single();
                string Text() => Inside<TextBlock>(times).Single().Text;
                Check.Equal("30 s", Text(), "usual time");
                slider.Value = slider.Minimum;
                Screenshot.Wait(0.1);
                Check.Equal("3 s", Text() + (manager.GetLights().RestAfter == 3 ? "" : ", not saved"), "shortest time");
                slider.Value = slider.Maximum;
                Screenshot.Wait(0.1);
                Check.Equal("15 min", Text() + (manager.GetLights().RestAfter == 900 ? "" : ", not saved"), "longest time");
                Check.That(Inside<Slider>(times).Single() == slider, "the slider was replaced while it moved");
                Check.Equal("3 s, 4 s, 5 s, 6 s, 7 s, 8 s, 9 s, 10 s, 12 s, 15 s, 20 s, 25 s, 30 s, 40 s, 50 s, 1 min, 1.5 min, 2 min, 3 min, 4 min, 5 min, 7 min, 10 min, 12 min, 15 min",
                    string.Join(", ", LightSettings.RestTimes.Select(LightEditor.TimeText)), "times");
                Press(window, (ButtonBase)window.FindName("RestOff"), "rest off");
                Check.That(!times.IsVisible && !manager.GetLights().KeyboardRests && manager.GetLights().RestAfter == 900, "the time stays for the next time");
            }, settings);
        }

        private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found) yield return found;
                foreach (var deeper in Inside<T>(child)) yield return deeper;
            }
        }

        public static void ThePaletteColorsTheChosenPart()
        {
            var settings = new Settings { Lights = new LightSettings { Enabled = true, Effect = LightEffect.Static, ModeColor = false } };
            WithWindow((window, manager) =>
            {
                manager.Start(TimeSpan.Zero);
                ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("LightsTab");
                Screenshot.Wait(0.5);
                var zones = ((Panel)window.FindName("KeyboardParts")).Children.OfType<RadioButton>().ToList();
                Check.Equal(4, zones.Count, "zones");
                var code = (TextBox)window.FindName("ColorCode");
                zones[2].IsChecked = true;
                Check.Equal("Keyboard zone 3", ((TextBlock)window.FindName("PartName")).Text, "part");
                var hues = (ColorField)window.FindName("Hues");
                var shades = (ColorField)window.FindName("Shades");
                hues.Pick(new Point(hues.ActualWidth / 3, 5));
                shades.Pick(new Point(shades.ActualWidth, 0));
                Check.Between(Convert.ToInt32(code.Text.Substring(3, 2), 16), 250, 255, "green in " + code.Text);
                string green = code.Text;
                Screenshot.Wait(0.6);
                zones[0].IsChecked = true;
                Check.That(code.Text != green, "another part has its own color");
                zones[2].IsChecked = true;
                Check.Equal(green, code.Text, "color of the part");
                shades.Pick(new Point(0, shades.ActualHeight));
                Check.Equal("#000000", code.Text, "the bottom is black");
            }, settings);
        }
    }
}
