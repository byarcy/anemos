using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>"--screenshots folder": saves pictures of the window fed by a simulated laptop.</summary>
    internal static class Screenshot
    {
        /// <param name="part">"looks" or "states" for one half, so that both can run at the same time.</param>
        public static int Run(string folder, string part = null)
        {
            Directory.CreateDirectory(folder);
            bool looks = part != "states", states = part != "looks";
            foreach (var colors in LookTests.Both)
            {
                if (!looks) break;
                Look.Use(colors);
                string end = "-" + colors.Name.ToLowerInvariant() + ".png";
                SaveMeters(Path.Combine(folder, "meters" + end));
                SaveIcons(Path.Combine(folder, "icons" + end));
                SaveMenu(Path.Combine(folder, "menu" + end));
                SaveQuestion(Path.Combine(folder, "question" + end));
                SaveValuesQuestion(Path.Combine(folder, "question-values" + end));
                SaveWelcome(folder, end);
                SaveOverlay(Path.Combine(folder, "overlay" + end), OverlayView.Full);
                SaveOverlay(Path.Combine(folder, "compact" + end), OverlayView.Compact);
                SaveDrawings(Path.Combine(folder, "drawings" + end));
                SaveKeyNotices(Path.Combine(folder, "keys" + end));
            }
            Look.Use(ColorSet.WindowsDark);
            var laptop = new FakeLaptop { Cpu = 74, Gpu = 61 };
            var screen = new FakeScreen();
            var screens = FakeScreen.Manager(screen);
            using (var manager = new ModeManager(() => laptop, new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                var window = new MainWindow(manager, screens) { AtLogon = new MonitorTests.FakeLogonStart(), WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, ShowInTaskbar = false };
                manager.Updated += snapshot => window.Dispatcher.BeginInvoke(new Action(() => window.Update(snapshot)));
                window.History = Example();
                screens.Updated += view => window.Dispatcher.BeginInvoke(new Action(() => window.Update(view)));
                screens.Start();
                manager.Start(TimeSpan.Zero);
                window.Show();
                Wait(7);
                Save(window, Path.Combine(folder, "daily.png"));
                var pages = (TabControl)window.FindName("Pages");
                void Open(string tab) => pages.SelectedItem = window.FindName(tab);
                window.Overlay = new OverlayWindow();
                window.MetersShown = true;
                foreach (string tab in new[] { "Modes", "Battery", "Activity", "Look", "About" })
                {
                    Open(tab + "Tab");
                    Wait(1);
                    Save(window, Path.Combine(folder, $"tab-{tab}.png".ToLowerInvariant()));
                }

                if (looks) foreach (string range in new[] { "RangeHour", "RangeDay" })
                {
                    Open("ActivityTab");
                    Press(window, range);
                    if (range == "RangeHour") ((LineChart)window.FindName("TempChart")).Point(180);
                    Wait(0.5);
                    Save(window, Path.Combine(folder, range + ".png"));
                }
                if (looks) SaveProfiles(window, manager, Path.Combine(folder, "profiles-empty.png"));
                foreach (int i in new[] { 0, 1, 2 })
                {
                    var values = ModeSettings.Default(Settings.AllModes[i]);
                    values.GpuClock = i == 1 ? 1500 : 0;
                    if (i == 2) { values.GpuClock = 1200; values.GpuClockAuto = true; values.Laptop = LaptopMode.Performance; values.ShortWatts = 120; }
                    manager.SaveProfile(new[] { "Reading at night", "Evening games", "WWWWWWWWWWWWWWWWWWWWWWWW" }[i], values);
                }
                foreach (var colors in LookTests.Both)
                {
                    if (!looks) continue;
                    Look.Use(colors);
                    SaveProfiles(window, manager, Path.Combine(folder, $"profiles-{colors.Name}.png".ToLowerInvariant()));
                    manager.SetLights(new LightSettings { Enabled = true, Effect = LightEffect.Static, ModeColor = false });
                    foreach (string tab in new[] { "Home", "Modes", "Lights", "Screen", "Battery", "Activity", "Look", "About" })
                    {
                        Open(tab + "Tab");
                        Wait(0.6);
                        Save(window, Path.Combine(folder, $"{colors.Name}-{tab}.png".ToLowerInvariant()));
                    }
                }
                Look.Use(ColorSet.WindowsDark);
                manager.SetLights(new LightSettings());

                if (!states)
                {
                    window.Quitting = true;
                    window.Close();
                    return 0;
                }

                void SaveScreen(string name, string state)
                {
                    screen.State = state;
                    screens.Refresh();
                    Open("ScreenTab");
                    Wait(1);
                    Save(window, Path.Combine(folder, name + ".png"));
                }
                SaveScreen("screen-intel", "Intel|120|0|1|60,120,165,240|");
                screens.Remove();
                SaveScreen("screen-intel-factory", "Intel|240|0|0|240|60,75,100,120,144,165");
                SaveScreen("screen-nvidia", "NVIDIA|144|1|1|60,75,100,120,144,240|165");
                manager.SetGraphics(Anemos.Hardware.GraphicsMode.Automatic);
                SaveScreen("screen-graphics", "Intel|120|0|1|60,120,165,240|");
                manager.SetGraphics(Anemos.Hardware.GraphicsMode.NvidiaOnly);
                SaveScreen("screen-graphics-nvidia", "Intel|120|0|1|60,120,165,240|");

                Open("HomeTab");
                manager.SwitchMode(ModeId.Games);
                laptop.Cpu = 89;
                Wait(10);
                Save(window, Path.Combine(folder, "games.png"));
                Open("ModesTab");
                Wait(1);
                Save(window, Path.Combine(folder, "games-editor.png"));

                Open("LightsTab");
                Wait(1);
                Save(window, Path.Combine(folder, "lights-factory.png"));
                foreach (var effect in new[] { LightEffect.Static, LightEffect.Breathing, LightEffect.Wave })
                {
                    Open("HomeTab");
                    manager.SetLights(new LightSettings { Enabled = true, Effect = effect, ModeColor = effect == LightEffect.Wave, KeyboardRests = true, RestAfter = effect == LightEffect.Static ? 3 : 900 });
                    Wait(1);
                    Open("LightsTab");
                    Wait(1);
                    Save(window, Path.Combine(folder, $"lights-{effect}.png".ToLowerInvariant()));
                }

                var edited = manager.GetSettings(ModeId.Games);
                edited.ThermalLimit = 93;
                manager.SaveMode(ModeId.Games, edited);
                Open("ModesTab");
                laptop.Cpu = 76;
                Wait(3);
                Save(window, Path.Combine(folder, "confirm.png"));
                Open("HomeTab");
                SaveTip(window, ((FrameworkElement)window.FindName("MaximumButton")).ToolTip, Path.Combine(folder, "tip.png"));
                laptop.Gpu = 0;
                Wait(22);       // the last GPU reading is kept for 15 s
                Save(window, Path.Combine(folder, "gpu-inactive.png"));
                window.Quitting = true;
                window.Close();
            }
            return 0;
        }

        /// <summary>The tray numbers and the Fn lock at the usual icon sizes, on a dark and on a light taskbar, enlarged four times.</summary>
        private static void SaveMeters(string path)
        {
            using (var picture = new System.Drawing.Bitmap(1340, 300))
            using (var g = System.Drawing.Graphics.FromImage(picture))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.Clear(System.Drawing.Color.FromArgb(0x20, 0x20, 0x20));
                g.FillRectangle(System.Drawing.Brushes.WhiteSmoke, 0, 150, 1340, 150);
                for (int row = 0; row < 2; row++)
                {
                    int x = 10;
                    foreach (int size in new[] { 16, 20, 24 })
                        foreach (var meter in new[] { ("64", HeatSource.Cpu), ("57", HeatSource.Gpu), ("91", HeatSource.Cpu) })
                            using (var drawn = Theme.DrawMeter(size, meter.Item1, Theme.Gdi(HeatLevel.ColorOf(meter.Item2, int.Parse(meter.Item1))), TrayMeter.Line(meter.Item2)))
                            {
                                g.DrawImage(drawn, x, 10 + 150 * row, size * 4, size * 4);
                                x += size * 4 + 10;
                            }
                    using (var asleep = Theme.DrawMeter(24, "--", Theme.Gdi(Palette.NoMode), TrayMeter.Line(HeatSource.Gpu))) g.DrawImage(asleep, x, 10 + 150 * row, 96, 96);
                    x += 106;
                    foreach (int size in new[] { 16, 24 })
                        foreach (bool on in new[] { true, false })
                            using (var drawn = Theme.DrawFn(size, on, size == 16 ? ModeId.Daily : ModeId.Games))
                            {
                                g.DrawImage(drawn, x, 10 + 150 * row, size * 4, size * 4);
                                x += size * 4 + 10;
                            }
                }
                picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        /// <summary>The application icon and the mode icons, at their real size and enlarged, on a dark and on a light taskbar.</summary>
        private static void SaveIcons(string path)
        {
            using (var picture = new System.Drawing.Bitmap(900, 600))
            using (var g = System.Drawing.Graphics.FromImage(picture))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.Clear(System.Drawing.Color.FromArgb(0x20, 0x20, 0x20));
                g.FillRectangle(System.Drawing.Brushes.WhiteSmoke, 0, 300, 900, 300);
                for (int row = 0; row < 2; row++)
                {
                    int x = 10, top = 10 + 300 * row;
                    foreach (int size in new[] { 256, 64, 48, 32, 24, 16 })
                        using (var drawn = AppIcon.Draw(size))
                        {
                            g.DrawImage(drawn, x, top, size, size);
                            if (size == 32 || size == 16) g.DrawImage(drawn, size == 32 ? 280 : 420, top + 90, 128, 128);
                            x += size + 12;
                        }
                    x = 570;
                    foreach (ModeId? mode in new ModeId?[] { ModeId.Daily, ModeId.Games, ModeId.Maximum, null })
                        using (var icon = Theme.TrayIcon(mode))
                        using (var drawn = icon.ToBitmap())
                        {
                            g.DrawImage(drawn, x, top, drawn.Width, drawn.Height);
                            g.DrawImage(drawn, x, top + 90, 72, 72);
                            x += 80;
                        }
                }
                picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private static void SaveMenu(string path)
        {
            using (var menu = new System.Windows.Forms.ContextMenuStrip { Renderer = new TrayMenu() })
            {
                foreach (ModeId mode in Settings.AllModes)
                    menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(mode.ToString()) { Tag = Theme.Gdi(Palette.Mode(mode)), Checked = mode == ModeId.Games });
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                var rates = new System.Windows.Forms.ToolStripMenuItem();
                TrayIcon.FillRates(rates, FakeScreen.View("NVIDIA|144|0|1|60,75,100,120,144,165,240|"), hz => { }, on => { });
                menu.Items.Add(rates);
                menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("Show temperatures in the tray") { Checked = true });
                menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("Show Fn lock in the tray") { Checked = true });
                menu.Items.Add("Open Anemos").Select();
                menu.Items.Add("Quit");
                menu.PerformLayout();
                var inner = rates.DropDown;
                inner.PerformLayout();
                using (var picture = new System.Drawing.Bitmap(menu.Width + inner.Width, Math.Max(menu.Height, inner.Height)))
                {
                    menu.DrawToBitmap(picture, new System.Drawing.Rectangle(0, 0, menu.Width, menu.Height));
                    inner.DrawToBitmap(picture, new System.Drawing.Rectangle(menu.Width, 0, inner.Width, inner.Height));
                    picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
        }

        private static void Press(Window window, string name)
        {
            var button = (RadioButton)window.FindName(name);
            button.IsChecked = true;
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }

        /// <summary>A day of invented readings, with a game and a GPU that sleeps the rest of the time.</summary>
        internal static HistoryKeeper Example()
        {
            var history = new HistoryKeeper(awake => new Vitals(), text => { });
            DateTime now = DateTime.Now;
            string folder = Path.Combine(Path.GetTempPath(), "anemos-example-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            using (var file = new StreamWriter(Path.Combine(folder, $"activity-{now:yyyy-MM-dd}.csv")))
            {
                file.WriteLine("Time,CPU (°C),GPU (°C),System (°C),SSD (°C),CPU load (%),CPU power (W),GPU load (%),Memory used (GB)");
                for (var time = now.Date; time < now; time = time.AddSeconds(10))
                {
                    double left = (now - time).TotalSeconds, wave = Math.Sin(left / 37) + Math.Sin(left / 11) / 2;
                    bool game = left < 1500 && left > 60 || left > 9000 && left < 14000;
                    file.WriteLine(FormattableString.Invariant($"{time:yyyy-MM-dd HH:mm:ss},{(game ? 80 : 56) + 4 * wave:0},{(game ? (71 + 2 * wave).ToString("0") : "")},{(game ? 55 : 47) + wave:0},{(game ? 52 : 47)},{(game ? 45 : 12) + 8 * wave:0},{(game ? 34 : 14) + 3 * wave:0.0},{(game ? (90 + 6 * wave).ToString("0") : "")},{(game ? 19.4 : 13.1):0.0}"));
                }
            }
            history.Load(folder, now);
            Directory.Delete(folder, true);
            history.Latest.Plugged = true;
            history.Latest.BatteryPercent = 72;
            history.Latest.BatteryWatts = 38.4;
            return history;
        }

        /// <summary>Every drawn icon of the theme, large and at the size of the tabs.</summary>
        private static void SaveDrawings(string path)
        {
            var picture = new DrawingVisual();
            var names = new System.Collections.Generic.List<string>();
            foreach (var field in typeof(IconSet).GetFields()) if (field.IsLiteral) names.Add((string)field.GetRawConstantValue());
            names.AddRange(Enum.GetNames(typeof(LightEffect)));
            using (var context = picture.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Palette.Card), null, new Rect(0, 0, 800, 580));
                for (int i = 0; i < names.Count; i++)
                {
                    double x = 10 + i % 10 * 78, y = 10 + i / 10 * 80;
                    ThemeIcon.Draw(context, names[i], new Rect(x, y, 44, 44), Look.Colors.Metal, Look.Colors.Daily);
                    ThemeIcon.Draw(context, names[i], new Rect(x + 50, y + 24, 18, 18), Look.Colors.Metal, Look.Colors.Daily);
                }
            }
            var bitmap = new RenderTargetBitmap(1200, 870, 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        /// <summary>Some notices over a game, a light window and a dark one.</summary>
        private static void SaveKeyNotices(string path)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var news = new[] { KeyNews.CapsOn, KeyNews.NumOff, KeyNews.WindowsKeyLocked, KeyNews.WindowsKeyUnlocked, KeyNews.TouchpadOff, KeyNews.LightBrighter, KeyNews.LightDimmer, KeyNews.MicrophoneMuted, KeyNews.FnLockOn };
            var backs = new[] { Color.FromRgb(0x5A, 0x6B, 0x4A), Color.FromRgb(0xF4, 0xF4, 0xF4), Color.FromRgb(0x1A, 0x1A, 0x1A) };
            for (int i = 0; i <= news.Length; i++)
            {
                var notice = new KeyNotice();
                if (i < news.Length) notice.Display(news[i], ModeId.Daily); else notice.Display(ModeId.Games);
                Wait(0.1);
                var content = (UIElement)notice.Content;
                notice.Content = null;
                notice.Close();
                row.Children.Add(new Border { Background = new SolidColorBrush(backs[i % 3]), Padding = new Thickness(12), Child = content });
            }
            var window = new Window { Content = row, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000 };
            window.Show();
            Wait(0.3);
            Save(window, path);
            window.Close();
        }

        private static void SaveOverlay(string path, OverlayView view)
        {
            var overlay = new OverlayWindow { Background = new SolidColorBrush(Color.FromRgb(0x5A, 0x6B, 0x4A)), ReadFrames = () => 75 };
            overlay.Choose(view, OverlayCorner.TopRight);
            overlay.Update(new Snapshot { Mode = ModeId.Games, ShownCpu = 83, ShownGpu = 73, Reading = new Reading { CpuFan = 5330, GpuFan = 5080, Chassis = 56 } });
            Wait(0.4);
            Save(overlay, path);
            overlay.Close();
        }

        private static void SaveQuestion(string path)
        {
            var window = new KeepWindow(new[] { 75 }, TimeSpan.FromSeconds(15), text => { }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false, Topmost = false };
            window.Show();
            Wait(0.5);
            Save(window, path);
            window.Close();
        }

        /// <summary>The button of a question, by its text.</summary>
        internal static Button Button(DependencyObject parent, string text)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var found = child is Button button && (button.Content as string) == text ? button : Button(child, text);
                if (found != null) return found;
            }
            return null;
        }

        private static void SaveWelcome(string folder, string end)
        {
            void One(string name, Setup.Welcome.Offer offer)
            {
                var window = Setup.Welcome.Window(offer, choice => { });
                window.Left = -5000;
                window.Show();
                Wait(0.3);
                Save(window, Path.Combine(folder, "welcome-" + name + end));
                window.Close();
            }
            One("new", Setup.Welcome.For(null, true, null, "0.12"));
            One("update", Setup.Welcome.For(null, true, "0.11", "0.12"));
            One("same", Setup.Welcome.For(null, true, "0.12", "0.12"));
            One("xtu", Setup.Welcome.For(null, false, null, "0.12"));
            One("other", Setup.Welcome.For(Setup.Support.Problem("Predator PHN16S-71", "Intel(R) Core(TM) Ultra 7 255HX"), true, null, "0.12"));
        }

        private static void SaveValuesQuestion(string path)
        {
            var window = Program.AskAboutValues(tested => { });
            window.Left = -5000;
            Wait(0.5);
            Save(window, path);
            window.Close();
        }

        /// <summary>The list of profiles, opened with its button, and the tab after choosing the one with the longest name.</summary>
        private static void SaveProfiles(MainWindow window, ModeManager manager, string path)
        {
            ((TabControl)window.FindName("Pages")).SelectedItem = window.FindName("ModesTab");
            Press(window, "EditMaximum");
            Wait(0.5);
            var popup = (System.Windows.Controls.Primitives.Popup)window.FindName("ProfilePopup");
            popup.StaysOpen = true;         // no click closes it
            ((Button)window.FindName("ProfilesButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Wait(0.5);
            if (!popup.IsOpen) throw new Exception("The list of profiles did not open.");
            var rows = ((StackPanel)window.FindName("ProfileList")).Children;
            if (rows.Count > 1) ((Button)((DockPanel)rows[1]).Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Wait(0.2);
            var list = (FrameworkElement)popup.Child;
            var bitmap = new RenderTargetBitmap((int)(list.ActualWidth * 1.5), (int)(list.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(list);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
            if (rows.Count == 0) window.Profiles.Close();
            else
            {
                ((Button)((DockPanel)rows[rows.Count - 1]).Children[1]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Wait(0.3);
                Save(window, path.Replace("profiles-", "profile-chosen-"));
            }
            Wait(0.4);      // the click that closes the list does not open it again
        }

        /// <summary>One tooltip with the style of the window.</summary>
        private static void SaveTip(Window window, object text, string path)
        {
            var tip = new ToolTip { Content = text, Style = (Style)window.FindResource(typeof(ToolTip)), PlacementTarget = window, IsOpen = true };
            Wait(1);
            var bitmap = new RenderTargetBitmap((int)(tip.ActualWidth * 1.5), (int)(tip.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(tip);
            tip.IsOpen = false;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        public static void Wait(double seconds)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (sender, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        internal static void Save(Window window, string path)
        {
            const double scale = 1.5;
            var content = (FrameworkElement)window.Content;
            var picture = new DrawingVisual();
            using (var context = picture.RenderOpen())
            {
                var area = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
                context.DrawRectangle(window.Background, null, area);
                // Without its own area, the brush leaves out the empty edges and stretches the rest.
                context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
            }
            var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * scale), (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }
    }
}
