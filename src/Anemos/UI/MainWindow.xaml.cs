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
            Curtain.Use(this);
            Paint();
            FitScreen();
            VersionText.Text = "Anemos v" + Program.Version;
            ActivityRow.ToolTip = ActivityHelp;
            FramesRow.ToolTip = FramesHelp;
            ActivityNote.Text = $"Kept on this laptop for {ActivityLog.DaysKept} days.";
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
            DrawAhead.Start(Look.Colors, FanGauge.PicturePixels(this));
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

        private Color? accent, editAccent;

        /// <summary>
        /// Puts the colors of the theme in the window. They are one dictionary that every theme makes once, so the window is drawn again once, and not once for
        /// each color. Everything uses them as dynamic resources.
        /// </summary>
        private void UseColors()
        {
            var now = Resources.MergedDictionaries;
            if (now.Count == 0) now.Add(Look.Colors.Resources); else if (now[0] != Look.Colors.Resources) now[0] = Look.Colors.Resources;
            ShowAccent();
        }

        /// <summary>The color of the mode in use. A resource that is set reaches the whole window, so only a new color is set.</summary>
        private void ShowAccent()
        {
            Color color = Palette.Mode(last?.Mode);
            if (accent == color) return;
            accent = color;
            Resources["Accent"] = Resources["EditAccent"] = Metal.Solid(color);
        }

        /// <summary>In the Modes tab, the color of the mode that is edited there.</summary>
        private void ShowEditAccent()
        {
            Color color = Palette.Mode(editing);
            if (editAccent == color) return;
            editAccent = color;
            ModesPage.Resources["EditAccent"] = Metal.Solid(color);
        }

        private void Paint()
        {
            UseColors();
            if (loaded != null) ShowEditAccent();
            PaintTitleBar();
            tabs.Paint();
            foreach (var drawing in new ThemeDrawing[] { CpuFanGauge, GpuFanGauge, PowerNow, Shades, Hues }) drawing.InvalidateVisual();
            if (last != null) Show(last);
        }

        private const string ActivityHelp = "Temperatures, fans, power, mode and the name of the program in use. Never window titles, web pages or what you type.";

        private const string FramesHelp = "For games that fill the screen on the NVIDIA GPU. Costs about 0.5 % of the frames. Turn it off if an online game does not accept it.";

        private const string DailyHelp = "Changes to Daily without the charger, and back with it.";

        private const string BatteryHelp = "80 % wears the battery less. The laptop keeps this limit, also without Anemos.";

        private const int DarkMode = 20, CaptionColor = 35, TextColor = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // The size of the content in which the longest tab fits at 100 %.
        internal const double NormalWidth = 960, NormalHeight = 620;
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

        /// <summary>For WPF a minimized window is visible too, and drawing it was most of the processor time of Anemos (docs/DESIGN.md).</summary>
        private bool OnScreen => IsVisible && WindowState != WindowState.Minimized;

        /// <summary>The clock of the window and the charts only work while somebody can see them.</summary>
        private void Rest()
        {
            if (OnScreen) countdown.Start(); else countdown.Stop();
            WatchReadings();
        }

        /// <summary>The tabs with readings that are not in the snapshots: the charts, the power use and the battery.</summary>
        private void WatchReadings() => tabs.Watch(OnScreen && (Pages.SelectedItem == ActivityTab || Pages.SelectedItem == HomeTab || Pages.SelectedItem == BatteryTab), Pages.SelectedItem == ActivityTab);

        public void Update(ScreenView view) => screen.Show(view);

        private void Show(Snapshot s)
        {
            ShowAccent();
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
            GpuNote.Text = s.Reading.Cpu > 0 && s.ShownGpu == 0 ? "" : holding ? $"Target {Math.Min(s.Settings.TargetTemp, FanController.GpuTargetCap)} °C" : "";

            FanStateText.Content = DescribeFans(s);
            BoostText.Text = $"Extra speed {s.Boost} %";
            CpuFanGauge.Show(s.Trouble == null ? s.Reading.CpuFan : (int?)null, Palette.Mode(s.Mode));
            GpuFanGauge.Show(s.Trouble == null ? s.Reading.GpuFan : (int?)null, Palette.Mode(s.Mode));
            ShowNoise(s.Trouble == null ? Noise.Of(s.Reading.CpuFan, s.Reading.GpuFan) : null);

            PowerTitle.Content = DescribePower(s);
            ShowLimits(s);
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
            DailyNote.Text = DailyHelp + (s.ModeBefore == null ? "" : $"\n{s.ModeBefore} returns with the charger.");

            ShowGraphics(s);

            string warning = Warning(s);
            WarningText.Text = warning ?? "";
            WarningBar.Visibility = warning == null ? Visibility.Collapsed : Visibility.Visible;
            SaveButton.IsEnabled = ProfilesButton.IsEnabled = LightsPage.IsEnabled = ScreenPage.IsEnabled = usable;
            ShowTimes();
        }

        private void ShowNoise(int? noise)
        {
            NoiseRow.Visibility = noise == null ? Visibility.Hidden : Visibility.Visible;
            if (noise == null) return;
            NoiseNow.Text = "Noise " + Noise.Text(noise.Value);
            NoiseWord.Text = Noise.Describe(noise.Value);
        }

        /// <summary>The power of the whole laptop and the battery, from the same reading as the charts.</summary>
        internal void ShowPower(HistoryPoint point)
        {
            PowerUse use = PowerUse.Of(point);
            PowerNow.Show(use);
            CpuWattsNow.Text = use == null ? "-" : $"{use.Cpu:0} W";
            GpuWattsNow.Text = use == null ? "-" : point.Gpu == null ? "asleep" : use.GpuMeasured ? $"{use.Gpu:0} W" : $"about {use.Gpu:0} W";
            RestWattsNow.Text = use == null ? "-" : $"about {use.Rest:0} W";
            PowerNote.Text = use == null ? "Waiting for the first readings." : use.Measured ? "The battery measures the total." : "Estimated: nothing measures the total with the charger.";
            PowerSource.Text = point?.Plugged == null ? "" : point.Plugged == false ? "On battery" : "On the charger";

            BatteryPercentNow.Text = point?.BatteryPercent is int percent ? $"{percent} %" : "-";
            BatteryStateNow.Text = point?.Plugged == null ? "Waiting for the first readings." : point.Plugged == false
                ? "On battery" + (point.BatteryWatts < 0 ? $", giving {-point.BatteryWatts:0.0} W" : "")
                : "On the charger, " + (point.BatteryWatts > 0 ? $"charging with {point.BatteryWatts:0.0} W" : "not charging");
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
                ? $"{Graphics.Name(s.Graphics.Value)} comes with the next restart. Until then, {Graphics.Name(s.GraphicsInUse.Value)} stays in use."
                : $"{Graphics.Name(s.Graphics.Value)} comes when Windows restarts. Save your work first.";
            GraphicsNote.Text = !known ? "The laptop does not say which GPU mode it uses."
                : s.GraphicsInUse == GraphicsMode.NvidiaOnly ? "The NVIDIA GPU stays awake, which adds power and heat."
                : "Optimus uses the least power. A change needs a restart of Windows.";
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
            level.Foreground = Metal.Solid(HeatLevel.ColorOf(heat));
        }

        /// <summary>The limits as they were read from the laptop, not as the mode wants them.</summary>
        private void ShowLimits(Snapshot s)
        {
            string Read(uint control, string unit) => s.Active == null ? "-" : $"{s.Active[control]:0.#} {unit}";
            SustainedNow.Text = Read(PowerLimits.Sustained, "W");
            PeakNow.Text = Read(PowerLimits.Short, "W");
            PeakTitle.Text = s.Active == null ? "Peak" : $"Peak, {Read(PowerLimits.Window, "s")}";
            LimitNow.Text = Read(PowerLimits.ThermalLimit, "°C");
            LaptopNow.Text = s.Laptop?.ToString() ?? "-";
            GpuClockLimitNow.Text = $"{s.GpuClock} MHz";
            GpuClockFigure.Visibility = s.GpuClock > 0 ? Visibility.Visible : Visibility.Collapsed;
            PowerCard.ToolTip = s.ReadAt == null ? null : $"Read at {s.ReadAt:HH:mm:ss}";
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
                case FanState.Holding: return s.Boost == 0 ? "Fans: normal speed" : s.Settings == null ? "Fans: extra cooling" : s.Boost <= s.Settings.BaseBoost ? "Fans: minimum speed of this mode" : "Fans: extra cooling";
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

        private void ShowModeTips()
        {
            DailyButton.ToolTip = Tip(ModeId.Daily, "For everyday work");
            GamesButton.ToolTip = Tip(ModeId.Games, "For games");
            MaximumButton.ToolTip = Tip(ModeId.Maximum, "Highest performance, with the fans up to full speed");
        }

        private string Tip(ModeId mode, string purpose)
        {
            var value = manager.GetSettings(mode);
            string cooling = value.Fans == FanSetting.Target ? $"{value.TargetTemp} °C target" + (value.BaseBoost > 0 ? $", fans at least +{value.BaseBoost} %" : "") : "factory fan control";
            return $"{purpose}\n{value.SustainedWatts} W sustained, {value.ShortWatts} W peak, {cooling}, laptop in {value.Laptop}";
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
        internal Func<ShortcutUse, Shortcut, bool> UseShortcut { get; set; } = (use, shortcut) => true;

        internal Shortcut ShortcutFor(ShortcutUse use) => manager.ShortcutFor(use);

        internal void SaveShortcut(ShortcutUse use, Shortcut shortcut) => manager.SetShortcut(use, shortcut);

        /// <summary>The numbers in the tray. They can be changed from its menu too.</summary>
        internal Action<bool> ShowMeters { get; set; } = show => { };

        internal bool MetersShown
        {
            set { MetersOn.IsChecked = value; MetersOff.IsChecked = !value; }
        }

        /// <summary>What the special keys do: the Predator key, and whether the others show a notice.</summary>
        internal Action<PredatorUse, bool> ChooseKeys { get; set; } = (predator, notices) => { };

        internal void ShowKeys(PredatorUse predator, bool notices)
        {
            PredatorOpens.IsChecked = predator == PredatorUse.Open;
            PredatorOverlay.IsChecked = predator == PredatorUse.Overlay;
            PredatorOff.IsChecked = predator == PredatorUse.Nothing;
            NoticesOn.IsChecked = notices;
            NoticesOff.IsChecked = !notices;
            ShowPredatorNote();
        }

        /// <summary>Windows gives the Predator key and the lock of the Windows key to the same program, so one of them alone is not free.</summary>
        private void ShowPredatorNote()
        {
            bool needed = PredatorOff.IsChecked == true && NoticesOn.IsChecked == true;
            PredatorNote.Visibility = needed ? Visibility.Visible : Visibility.Collapsed;
            NoticesNote.Visibility = needed ? Visibility.Collapsed : Visibility.Visible;      // there is room for one line
        }

        private void Keys_Click(object sender, RoutedEventArgs e)
        {
            ShowPredatorNote();
            ChooseKeys(PredatorOff.IsChecked == true ? PredatorUse.Nothing : PredatorOverlay.IsChecked == true ? PredatorUse.Overlay : PredatorUse.Open, NoticesOn.IsChecked == true);
        }

        /// <summary>The F keys without Fn. A shortcut changes it too.</summary>
        internal Action<bool> LockFn { get; set; } = on => { };

        internal bool FnLocked
        {
            set { FnOn.IsChecked = value; FnOff.IsChecked = !value; FnChoices.IsEnabled = manager.CanLockFn; }
        }

        private void Fn_Click(object sender, RoutedEventArgs e) => LockFn(sender == FnOn);

        private void Meters_Click(object sender, RoutedEventArgs e) => ShowMeters(sender == MetersOn);

        private void Range_Click(object sender, RoutedEventArgs e) => tabs.Draw();

        private void ChangeShortcut_Click(object sender, RoutedEventArgs e) => tabs.AskShortcut(sender == ChangeFn ? ShortcutUse.FnLock : sender == ChangePosition ? ShortcutUse.Position : ShortcutUse.View);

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
            WatchReadings();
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
            ShowEditAccent();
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
