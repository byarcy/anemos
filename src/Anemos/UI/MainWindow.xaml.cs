using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;
using Anemos.Setup;

namespace Anemos.UI
{
    public partial class MainWindow : Window
    {
        private readonly ModeManager manager;
        private readonly ModeEditor editor = new ModeEditor();
        private readonly DispatcherTimer countdown = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly LightEditor lights;
        private readonly ProfileMenu profiles;
        private readonly ScreenManager screens;
        private readonly ScreenEditor screen;
        private Snapshot last;
        private ModeId editing = ModeId.Daily;
        private ModeSettings loaded;        // what the editor had when it was filled or saved. Null: not filled yet
        private GraphicsMode? restartLater;     // the GPU mode whose restart the user left for later

        /// <summary>Restarts Windows without forcing programs to close, so that they can ask to save. Tests replace it.</summary>
        public Action RestartWindows { get; set; } = () =>
        {
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0")
                { UseShellExecute = false, CreateNoWindow = true })) { }
        };

        public MainWindow(ModeManager manager, ScreenManager screens)
        {
            this.manager = manager;
            this.screens = screens;
            UseColors();
            InitializeComponent();
            var icon = BitmapFrame.Create(new MemoryStream(AppIcon.ToFile()), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Icon = icon;
            Logo.Source = icon.Decoder.Frames.OrderByDescending(frame => frame.PixelWidth).First();
            tabs = new MonitorTabs(this);
            Paint();
            FitScreen();
            VersionText.Text = "Anemos v" + Program.Version;
            ActivityRow.ToolTip = ActivityHelp;
            FramesRow.ToolTip = FramesHelp;
            ActivityNote.Text = $"The files stay on this laptop for {ActivityLog.DaysKept} days.";
            FanRows.ItemsSource = editor.FanRows;
            CpuRows.ItemsSource = editor.CpuRows;
            GpuRows.ItemsSource = editor.GpuRows;
            lights = new LightEditor(this, manager);
            profiles = new ProfileMenu(this, manager, () => editing, editor.ToSettings, values => LoadEditor(editing, values));
            editor.Edited += profiles.Forget;
            screen = new ScreenEditor(this, screens);
            countdown.Tick += (sender, e) => ShowTimes();
            Look.Changed += Paint;
            Closed += (sender, e) => Look.Changed -= Paint;
            IsVisibleChanged += (sender, e) =>
            {
                if (!IsVisible) { loaded = null; profiles.Close(); Rest(); return; }
                Pages.SelectedItem = HomeTab;
                FitScreen();
                Rest();
                manager.CheckBattery();
                manager.CheckGraphics();
                manager.CheckLimits();
                tabs.ShowLogonStart();
                screens.Refresh();
                if (last != null) Show(last);
            };
            // Only what is drawn: nothing is read from the laptop because the window comes back from the taskbar.
            StateChanged += (sender, e) =>
            {
                Rest();
                if (OnScreen && last != null) Show(last);
            };
        }

        /// <summary>Set when the app really ends. Until then, closing the window only hides it.</summary>
        public bool Quitting { get; set; }

        /// <summary>Gives the title bar of Windows the color of the window. If it fails, the bar only keeps its usual color.</summary>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            PaintTitleBar();
            FitScreen();
        }

        private void PaintTitleBar()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            SetAttribute(DarkMode, Look.Colors.Dark ? 1 : 0);
            SetAttribute(CaptionColor, Palette.Night.R | Palette.Night.G << 8 | Palette.Night.B << 16);
            SetAttribute(TextColor, Palette.Muted.R | Palette.Muted.G << 8 | Palette.Muted.B << 16);
            void SetAttribute(int attribute, int value) => DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }

        /// <summary>The resources that the window takes its colors from. Every one is used as a dynamic resource, so a new value is drawn at once.</summary>
        private void UseColors()
        {
            ColorSet c = Look.Colors;
            void Set(string name, Color color) => Resources[name] = new SolidColorBrush(color);
            Set("Text", c.Text);
            Set("Muted", c.Muted);
            Set("Faint", c.Faint);
            Set("Cpu", c.Cpu);
            Set("Gpu", c.Gpu);
            Set("Chassis", c.Chassis);
            Set("Warning", c.Warning);
            Set("Dusk", c.Dusk);
            Set("Card", c.Card);
            Set("CardEdge", c.CardEdge);
            Set("Raised", c.Raised);
            Set("Line", c.Line);
            Set("Outline", c.Outline);
            Set("OnAccent", c.OnAccent);
            Set("Accent", c.Mode(last?.Mode));
            Set("EditAccent", c.Mode(last?.Mode));
            Resources["Sky"] = new LinearGradientBrush(c.Night, c.Dusk, 90);
            Resources["Sunset"] = new LinearGradientBrush(new GradientStopCollection(c.Strip.Select((color, i) => new GradientStop(color, i / (c.Strip.Length - 1.0)))), 0);
            Resources["Round"] = new CornerRadius(c.Round);
            Resources["RoundSmall"] = new CornerRadius(c.RoundSmall);
            Resources["CardEdgeSize"] = c.Style == DrawingStyle.Cyberpunk ? new Thickness(2, 0, 0, 0) : new Thickness(c.Dark ? 0 : 1);
            Resources["IconSet"] = c;
        }

        /// <summary>Draws everything with the theme in use.</summary>
        private void Paint()
        {
            UseColors();
            DailyButton.Tag = EditDaily.Tag = new SolidColorBrush(Look.Colors.Daily);
            GamesButton.Tag = EditGames.Tag = new SolidColorBrush(Look.Colors.Games);
            MaximumButton.Tag = EditMaximum.Tag = new SolidColorBrush(Look.Colors.Maximum);
            if (loaded != null) ModesPage.Resources["EditAccent"] = new SolidColorBrush(Palette.Mode(editing));
            PaintTitleBar();
            tabs.Paint();
            foreach (var drawing in new ThemeDrawing[] { CpuFanGauge, GpuFanGauge, Shades, Hues }) drawing.InvalidateVisual();
            if (last != null) Show(last);
        }

        private static readonly string ActivityHelp = $"Saves a line every {ActivityLog.Seconds} seconds with the temperatures, the fans, the power, the mode and the name of the program in use. " +
            "It shows how the laptop works every day, to tune the modes.\n" +
            $"It never saves window titles, web pages or what you type. The files stay on this laptop and are deleted after {ActivityLog.DaysKept} days.";

        private const string FramesHelp = "Adds the frames per second to the activity log, to see what each mode gives. It works while a game fills the screen and the NVIDIA graphics card is in use, " +
            "and it costs about 0.5 % of the frames.\nIntel's PresentMon counts them without touching the game. Turn this off if an online game does not accept it.";

        private const string DailyHelp = "Changes to Daily when the charger is unplugged, and back to the earlier mode when it is plugged in. A mode that you choose on battery stays.";

        private const string BatteryHelp = "80 % wears the battery less and suits a laptop that is almost always plugged in. 100 % lasts longer away from the charger.\n" +
            "The laptop keeps this setting without Anemos. A battery above 80 % is not drained.";

        private const string PowerHelp = "Read from the processor and the laptop when a mode is applied and when this window opens. Sustained is the power that the processor can use all the time, " +
            "and peak is what it can use in short bursts. The laptop mode decides how much power the graphics card can use.";

        private const int DarkMode = 20, CaptionColor = 35, TextColor = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // The size of the content in which the longest tab fits at 100 %.
        internal const double NormalWidth = 560, NormalHeight = 790;
        private const double SmallestZoom = 0.8, TitleBar = 40;

        /// <summary>The zoom and the size of the content for a work area. The window is never resized by hand: it is always as large as its longest tab. On a small
        /// screen it shrinks down to 80 %, and only under that the tabs need a scroll bar.</summary>
        internal static (double Zoom, Size Content) Fit(Size screen, double extra = 0)
        {
            double height = NormalHeight + extra;
            double zoom = Math.Max(SmallestZoom, Math.Min(1, Math.Min(screen.Width / NormalWidth, (screen.Height - TitleBar) / height)));
            return (zoom, new Size(NormalWidth * zoom, Math.Min(height * zoom, screen.Height - TitleBar)));
        }

        /// <summary>Gives the window its size. A warning at the top makes it a little taller when the tab would not fit under it.</summary>
        public void FitScreen()
        {
            Use(0);
            if (!IsLoaded || Bars.ActualHeight < 1) return;
            UpdateLayout();
            double missing = (Pages.Template.FindName("PageScroll", Pages) as ScrollViewer)?.ScrollableHeight ?? 0;
            if (missing > 0) Use(Math.Ceiling(missing));

            void Use(double extra)
            {
                var fit = Fit(new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height), extra);
                Zoom.ScaleX = Zoom.ScaleY = fit.Zoom;
                Root.Width = fit.Content.Width;
                Root.Height = fit.Content.Height;
            }
        }

        private void Bars_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsLoaded) Dispatcher.BeginInvoke(new Action(FitScreen), DispatcherPriority.Loaded);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!Quitting)
            {
                e.Cancel = true;
                Hide();
            }
            base.OnClosing(e);
        }

        public void Update(Snapshot snapshot)
        {
            last = snapshot;
            if (OnScreen) Show(snapshot);
        }

        /// <summary>For WPF a minimized window is visible too, and drawing it was most of the processor time of Anemos (docs/HARDWARE.md).</summary>
        private bool OnScreen => IsVisible && WindowState != WindowState.Minimized;

        /// <summary>The clock of the window and the charts only work while somebody can see them.</summary>
        private void Rest()
        {
            if (OnScreen) countdown.Start(); else countdown.Stop();
            tabs.Watch(OnScreen && Pages.SelectedItem == ActivityTab);
        }

        public void Update(ScreenView view) => screen.Show(view);

        private void Show(Snapshot s)
        {
            Resources["Accent"] = Resources["EditAccent"] = new SolidColorBrush(Palette.Mode(s.Mode));
            bool usable = s.ReadOnlyReason == null && !s.Stopped;
            DailyButton.IsEnabled = GamesButton.IsEnabled = MaximumButton.IsEnabled = GraphicsOptions.IsEnabled = !s.Stopped;
            DailyButton.Opacity = GamesButton.Opacity = MaximumButton.Opacity = s.Stopped ? 0.4 : 1;
            DailyButton.IsChecked = s.Mode == ModeId.Daily;
            GamesButton.IsChecked = s.Mode == ModeId.Games;
            MaximumButton.IsChecked = s.Mode == ModeId.Maximum;

            ShowHeat(CpuTemp, CpuHeat, HeatSource.Cpu, s.ShownCpu);
            ShowHeat(GpuTemp, GpuHeat, HeatSource.Gpu, s.ShownGpu);
            ShowHeat(ChassisTemp, ChassisHeat, HeatSource.Chassis, s.Reading.Chassis);
            tabs.Show(s);
            bool holding = s.Settings?.Fans == FanSetting.Target;
            CpuNote.Text = s.Settings == null ? "" : holding ? $"Target {s.Settings.TargetTemp} · Limit {s.EffectiveLimit} °C" : $"Limit {s.EffectiveLimit} °C";
            // Acer's sensor returns 0 while the GPU sleeps.
            GpuNote.Text = s.Reading.Cpu > 0 && s.ShownGpu == 0 ? "Asleep, to save power" : holding ? $"Target {Math.Min(s.Settings.TargetTemp, FanController.GpuTargetCap)} °C" : "";

            FanStateText.Content = DescribeFans(s);
            BoostText.Text = $"Extra speed {s.Boost} %";
            CpuFanGauge.Show(s.Trouble == null ? s.Reading.CpuFan : (int?)null, Palette.Mode(s.Mode));
            GpuFanGauge.Show(s.Trouble == null ? s.Reading.GpuFan : (int?)null, Palette.Mode(s.Mode));

            PowerTitle.Content = DescribePower(s);
            PowerText.Text = (s.Active == null ? "Not read yet" : DescribeLimits(s.Active)) + DescribeLaptop(s);
            PowerCard.ToolTip = PowerHelp + (s.ReadAt == null ? "" : $"\nLast read at {s.ReadAt:HH:mm:ss}.");
            ShowModeTips();

            BatteryOptions.Visibility = s.BatteryLimit == null ? Visibility.Collapsed : Visibility.Visible;
            BatteryNote.Text = s.BatteryLimit == null ? "The laptop does not say where its battery stops charging." : BatteryHelp;
            BatteryOptions.IsEnabled = usable;
            Battery80.IsChecked = s.BatteryLimit == true;
            Battery100.IsChecked = s.BatteryLimit == false;
            ActivityOptions.IsEnabled = usable;
            ActivityOn.IsChecked = s.ActivityLogged;
            ActivityOff.IsChecked = !s.ActivityLogged;
            FrameOptions.IsEnabled = usable && s.ActivityLogged;
            FramesOn.IsChecked = s.FramesLogged;
            FramesOff.IsChecked = !s.FramesLogged;
            DailyOptions.IsEnabled = usable;
            DailyOn.IsChecked = s.DailyOnBattery;
            DailyOff.IsChecked = !s.DailyOnBattery;
            StartModeChoices.IsEnabled = usable;
            StartLast.IsChecked = s.RememberMode;
            StartDaily.IsChecked = !s.RememberMode;
            DailyNote.Text = DailyHelp + (s.ModeBefore == null ? "" : $"\nNow on battery: {s.ModeBefore} returns with the charger.");

            ShowGraphics(s);

            string warning = Warning(s);
            WarningText.Text = warning ?? "";
            WarningBar.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
            SaveButton.IsEnabled = ProfilesButton.IsEnabled = LightsPage.IsEnabled = ScreenPage.IsEnabled = usable;
            ShowTimes();
        }

        private void ShowGraphics(Snapshot s)
        {
            bool known = s.Graphics != null;
            GraphicsOptions.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
            GraphicsOptimus.IsChecked = s.Graphics == GraphicsMode.Optimus;
            GraphicsAutomatic.IsChecked = s.Graphics == GraphicsMode.Automatic;
            GraphicsNvidia.IsChecked = s.Graphics == GraphicsMode.NvidiaOnly;
            GraphicsInUseText.Text = s.GraphicsInUse is GraphicsMode used ? "In use: " + Graphics.Name(used) : "";
            bool waiting = known && s.GraphicsInUse != null && s.Graphics != s.GraphicsInUse;
            if (!waiting || restartLater != s.Graphics) restartLater = null;
            GraphicsRestartPanel.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
            GraphicsRestartButtons.Visibility = waiting && restartLater == null ? Visibility.Visible : Visibility.Collapsed;
            GraphicsNote.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
            GraphicsRestart.Text = !waiting ? "" : restartLater != null
                ? $"{Graphics.Name(s.Graphics.Value)} comes with the next restart of Windows. Until then, {Graphics.Name(s.GraphicsInUse.Value)} stays in use."
                : $"{Graphics.Name(s.Graphics.Value)} comes when Windows restarts. Save your work first, or restart later.";
            GraphicsNote.Text = !known ? "The laptop does not say which GPU mode it uses."
                : s.GraphicsInUse == GraphicsMode.NvidiaOnly ? "The NVIDIA card stays awake all the time, which adds power and heat. Optimus uses the least."
                : "Optimus uses the least power and heat. A change takes effect when Windows restarts.";
        }

        private void ShowTimes()
        {
            if (last == null) return;
            ConfirmBar.Visibility = last.ConfirmBefore == null ? Visibility.Collapsed : Visibility.Visible;
            if (last.ConfirmBefore != null)
                ConfirmText.Text = $"Keep the new CPU temperature limit of {last.EffectiveLimit} °C? Otherwise it returns to {last.PreviousLimit} °C in {SecondsTo(last.ConfirmBefore.Value)} s.";
            if (last.Mode == null && last.StartsAt != null)
                FanStateText.Content = $"{last.StartsWith} mode starts in {SecondsTo(last.StartsAt.Value)} s";
        }

        private static int SecondsTo(DateTime when) => Math.Max(0, (int)Math.Ceiling((when - SteadyClock.Now).TotalSeconds));

        /// <summary>The level has a word too, so it does not depend on the color alone.</summary>
        private static void ShowHeat(TextBlock number, TextBlock level, HeatSource source, int value)
        {
            Heat heat = HeatLevel.Of(source, value);
            number.Text = value > 0 ? value + " °C" : "-";
            level.Text = heat == Heat.Unknown ? source == HeatSource.Gpu ? "Inactive" : "Not read" : "● " + heat;
            level.Foreground = new SolidColorBrush(HeatLevel.ColorOf(heat));
        }

        private static string DescribeLaptop(Snapshot s)
        {
            var parts = new[] { s.GpuClock > 0 ? $"GPU clock up to {s.GpuClock} MHz" : "", s.Laptop == null ? "" : $"Laptop mode: {s.Laptop}" }.Where(part => part != "").ToList();
            return parts.Count == 0 ? "" : "\n" + string.Join(" · ", parts);
        }

        /// <summary>The most important problem, or null.</summary>
        private static string Warning(Snapshot s)
        {
            if (s.ReadOnlyReason != null) return s.ReadOnlyReason + (s.Trouble == null ? "" : " " + s.Trouble);
            if (s.Trouble != null) return s.Trouble;
            if (s.Fans == FanState.NoSensor) return "The CPU temperature cannot be read, so the laptop controls the fans.";
            if (s.SensorStuck) return "The CPU temperature does not move, so its sensor looks stuck. Save your work and shut down the laptop completely.";
            if (s.Fans == FanState.HandedOver) return "Another program keeps changing the fans. Select a mode to take control again.";
            if (s.Fans == FanState.Failed) return "Fan control failed several times, so the laptop controls the fans. Select a mode to try again.";
            if (s.Power == PowerState.Failed) return "The CPU power limits could not be applied. " + s.PowerError;
            if (s.Power == PowerState.Changed) return "Something else changed the CPU power limits. Select the mode again to apply its own.";
            if (s.Laptop != null && s.Settings != null && s.Laptop != s.Settings.Laptop) return $"Something else changed the laptop mode to {s.Laptop}. Select the mode again to apply its own.";
            if (s.LimitedByTemperature) return "The CPU has reached its temperature limit and is slowing down.";
            if (s.Fans == FanState.CeilingLifted) return "The maximum fan speed of this mode was not enough, so the fans run faster to keep the CPU below its limit.";
            if (s.Fans == FanState.TargetMissed) return "The temperature stays above the target with the maximum fan speed of this mode.";
            return null;
        }

        private static string DescribeFans(Snapshot s)
        {
            if (s.Trouble != null) return "Fans: not controlled by Anemos";
            switch (s.Fans)
            {
                case FanState.Holding: return s.Boost == 0 ? "Fans: normal speed" : s.Settings == null ? "Fans: extra cooling" : s.Boost <= s.Settings.BaseBoost ? "Fans: minimum speed of this mode" : $"Fans: extra cooling, target {s.Settings.TargetTemp} °C";
                case FanState.Emergency: return "Fans: full speed to protect the laptop";
                case FanState.StuckSensor: return "Fans: faster, because the temperature is stuck";
                case FanState.CeilingLifted: return "Fans: above the maximum of this mode";
                case FanState.TargetMissed: return "Fans: maximum speed of this mode";
                case FanState.HandedOver: return "Fans: controlled by another program";
                case FanState.Starting: return "Fans: starting";
                default: return "Fans: factory control";
            }
        }

        private static string DescribePower(Snapshot s)
        {
            if (s.ReadOnlyReason != null) return "CPU power limits (read only)";
            switch (s.Power)
            {
                case PowerState.Applying: return "CPU power limits: applying...";
                case PowerState.Applied: return "CPU power limits: active";
                case PowerState.Failed: return "CPU power limits: not applied";
                case PowerState.Changed: return "CPU power limits: not those of this mode";
                default: return "CPU power limits";
            }
        }

        private static string DescribeLimits(PowerLimits limits) =>
            $"{limits[PowerLimits.Sustained]:0.#} W sustained · {limits[PowerLimits.Short]:0.#} W peak for {limits[PowerLimits.Window]:0} s · {limits[PowerLimits.ThermalLimit]:0} °C limit";

        private void ShowModeTips()
        {
            DailyButton.ToolTip = Tip(ModeId.Daily, "Quiet and cool, for everyday work.");
            GamesButton.ToolTip = Tip(ModeId.Games, "Balanced performance and cooling for games.");
            MaximumButton.ToolTip = Tip(ModeId.Maximum, "Highest performance. The fans can reach full speed.");
        }

        private string Tip(ModeId mode, string purpose)
        {
            var value = manager.GetSettings(mode);
            string cooling = value.Fans == FanSetting.Target ? $"{value.TargetTemp} °C target" + (value.BaseBoost > 0 ? $", fans at least +{value.BaseBoost} %" : "") : "factory fan control";
            return $"{purpose}\n{value.SustainedWatts} W sustained, {value.ShortWatts} W peak, {cooling}, laptop in {value.Laptop}.\nThe laptop's mode key changes to the next mode.";
        }

        private void Mode_Click(object sender, RoutedEventArgs e) =>
            manager.SwitchMode(sender == DailyButton ? ModeId.Daily : sender == GamesButton ? ModeId.Games : ModeId.Maximum);

        private void Battery_Click(object sender, RoutedEventArgs e) => manager.LimitBattery(sender == Battery80);

        private OverlayWindow overlay;

        /// <summary>The strip over games. Without it, as in most tests, its card stays hidden.</summary>
        internal OverlayWindow Overlay
        {
            get => overlay;
            set
            {
                overlay = value;
                if (value != null) value.Changed += ShowOverlay;
                ShowOverlay();
            }
        }

        private void ShowOverlay()
        {
            OverlayCard.Visibility = overlay == null ? Visibility.Collapsed : Visibility.Visible;
            if (overlay == null) return;
            foreach (RadioButton view in OverlayViews.Children) view.IsChecked = (string)view.Tag == overlay.View.ToString();
            foreach (RadioButton corner in OverlayCorners.Children) corner.IsChecked = (string)corner.Tag == overlay.Corner.ToString();
        }

        private void Overlay_Click(object sender, RoutedEventArgs e) =>
            overlay?.Choose((OverlayView)Enum.Parse(typeof(OverlayView), (string)((FrameworkElement)sender).Tag), overlay.Corner);

        private void OverlayCorner_Click(object sender, RoutedEventArgs e) =>
            overlay?.Choose(overlay.View, (OverlayCorner)Enum.Parse(typeof(OverlayCorner), (string)((FrameworkElement)sender).Tag));

        private readonly MonitorTabs tabs;

        internal MonitorTabs Tabs => tabs;

        /// <summary>The readings for the charts. Without it, as in most tests, they stay empty.</summary>
        internal HistoryKeeper History { set => tabs.Use(value); }

        internal void ChooseTheme(ThemeChoice theme)
        {
            Look.Use(theme);
            tabs.MarkTheme();
            manager.SetTheme(theme);
        }

        /// <summary>Asks Windows for a shortcut. It returns false when another program has it.</summary>
        internal Func<Shortcut, bool> UseShortcut { get; set; } = shortcut => true;

        internal Shortcut OverlayShortcut => manager.OverlayShortcut;

        internal void SaveShortcut(Shortcut shortcut) => manager.SetOverlayShortcut(shortcut);

        /// <summary>The numbers in the tray. They can be changed from its menu too.</summary>
        internal Action<bool> ShowMeters { get; set; } = show => { };

        internal bool MetersShown
        {
            set { MetersOn.IsChecked = value; MetersOff.IsChecked = !value; }
        }

        private void Meters_Click(object sender, RoutedEventArgs e) => ShowMeters(sender == MetersOn);

        private void Range_Click(object sender, RoutedEventArgs e) => tabs.Draw();

        private void ChangeShortcut_Click(object sender, RoutedEventArgs e) => tabs.AskShortcut();

        private void ChangeShortcut_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => tabs.StopAsking();

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (tabs.TakeKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
            base.OnPreviewKeyDown(e);
        }

        /// <summary>The start with Windows. Without it, as in most tests, its card cannot be used.</summary>
        internal ILogonStart AtLogon { get; set; }

        private void Startup_Click(object sender, RoutedEventArgs e) => tabs.SetLogonStart(sender == StartupOn);

        private void StartMode_Click(object sender, RoutedEventArgs e) => manager.UseLastMode(sender == StartLast);

        private void CopyInfo_Click(object sender, RoutedEventArgs e) => tabs.CopyInfo();

        private void Graphics_Click(object sender, RoutedEventArgs e) =>
            manager.SetGraphics(sender == GraphicsNvidia ? GraphicsMode.NvidiaOnly : sender == GraphicsAutomatic ? GraphicsMode.Automatic : GraphicsMode.Optimus);

        private void RestartLater_Click(object sender, RoutedEventArgs e)
        {
            restartLater = last?.Graphics;
            if (last != null) ShowGraphics(last);
        }

        private void RestartNow_Click(object sender, RoutedEventArgs e)
        {
            Log.Write($"Windows restarts at the user's request, for the GPU mode {(last?.Graphics is GraphicsMode next ? Graphics.Name(next) : "?")}.");
            try { RestartWindows(); }
            catch (Exception error)
            {
                Log.Write($"Windows could not be restarted: {error.Message}");
                GraphicsRestart.Text = "Windows could not be restarted. Restart it from the Start menu.";
            }
        }

        private void DailyOnBattery_Click(object sender, RoutedEventArgs e) => manager.UseDailyOnBattery(sender == DailyOn);

        private void Activity_Click(object sender, RoutedEventArgs e) => manager.LogActivity(sender == ActivityOn);

        private void Frames_Click(object sender, RoutedEventArgs e) => manager.LogFrames(sender == FramesOn);

        // Only the folder: this process is elevated, and a spreadsheet opened from here would be too.
        private void ActivityFolder_Click(object sender, RoutedEventArgs e)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"\"{Log.ActivityFolder}\"")?.Dispose(); }
            catch (Exception error) { Log.Write($"The activity folder could not be opened: {error.Message}"); }
        }

        private void Confirm_Click(object sender, RoutedEventArgs e) => manager.ConfirmLimit();

        private void Revert_Click(object sender, RoutedEventArgs e) => manager.RevertLimit();

        private void Pages_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != Pages) return;
            profiles.Close();
            (Pages.Template.FindName("PageScroll", Pages) as ScrollViewer)?.ScrollToTop();
            // Values that were moved and not saved stay while the window is open.
            if (Pages.SelectedItem == ModesTab && (loaded == null || editor.ToSettings().SameAs(loaded))) LoadEditor(last?.Mode ?? ModeId.Daily);
            if (Pages.SelectedItem == LightsTab) lights.Load();
            tabs.Watch(OnScreen && Pages.SelectedItem == ActivityTab);
            if (IsVisible && Pages.SelectedItem == AboutTab) { tabs.ShowLogonStart(); tabs.LoadInfo(); }
            if (IsLoaded) Dispatcher.BeginInvoke(new Action(FitScreen), DispatcherPriority.Loaded);
        }

        private void Lights_Click(object sender, RoutedEventArgs e) => lights.Changed();

        private void DefaultColors_Click(object sender, RoutedEventArgs e) => lights.DefaultColors();

        private void DefaultLights_Click(object sender, RoutedEventArgs e) => lights.Defaults();

        private void EditMode_Click(object sender, RoutedEventArgs e) =>
            LoadEditor(sender == EditDaily ? ModeId.Daily : sender == EditGames ? ModeId.Games : ModeId.Maximum);

        private void LoadEditor(ModeId mode) => LoadEditor(mode, manager.GetSettings(mode));

        private void LoadEditor(ModeId mode, ModeSettings values)
        {
            editing = mode;
            loaded = manager.GetSettings(mode);
            profiles.Forget();
            ModesPage.Resources["EditAccent"] = new SolidColorBrush(Palette.Mode(mode));
            EditDaily.IsChecked = mode == ModeId.Daily;
            EditGames.IsChecked = mode == ModeId.Games;
            EditMaximum.IsChecked = mode == ModeId.Maximum;
            editor.Load(values);
            FansTarget.IsChecked = editor.Fans == FanSetting.Target;
            FansAuto.IsChecked = editor.Fans == FanSetting.Auto;
            LaptopEcoNote.Visibility = editor.Laptop == LaptopMode.Eco ? Visibility.Visible : Visibility.Collapsed;
            LaptopQuiet.IsChecked = editor.Laptop == LaptopMode.Quiet;
            LaptopBalanced.IsChecked = editor.Laptop == LaptopMode.Balanced;
            LaptopPerformance.IsChecked = editor.Laptop == LaptopMode.Performance;
            LaptopTurbo.IsChecked = editor.Laptop == LaptopMode.Turbo;
            GpuNone.IsChecked = editor.GpuChoice == GpuClockChoice.None;
            GpuFixed.IsChecked = editor.GpuChoice == GpuClockChoice.Fixed;
            GpuAuto.IsChecked = editor.GpuChoice == GpuClockChoice.Automatic;
        }

        internal ProfileMenu Profiles => profiles;

        private void GpuClock_Click(object sender, RoutedEventArgs e)
        {
            editor.GpuChoice = sender == GpuAuto ? GpuClockChoice.Automatic : sender == GpuFixed ? GpuClockChoice.Fixed : GpuClockChoice.None;
            profiles.Forget();
        }

        private void Laptop_Click(object sender, RoutedEventArgs e)
        {
            editor.Laptop = sender == LaptopQuiet ? LaptopMode.Quiet : sender == LaptopBalanced ? LaptopMode.Balanced :
                sender == LaptopPerformance ? LaptopMode.Performance : LaptopMode.Turbo;
            profiles.Forget();
        }

        private void Fans_Click(object sender, RoutedEventArgs e)
        {
            editor.Fans = sender == FansAuto ? FanSetting.Auto : FanSetting.Target;
            profiles.Forget();
        }

        // Only fills the sliders. Nothing changes until Save.
        private void Defaults_Click(object sender, RoutedEventArgs e) => LoadEditor(editing, ModeSettings.Default(editing));

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            loaded = editor.ToSettings();
            profiles.Forget();
            manager.SaveMode(editing, loaded.Clone());
        }
    }
}
