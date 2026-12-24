using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace Anemos.Config
{
    public enum OverlayCorner { TopLeft, TopRight, BottomLeft, BottomRight }

    /// <summary>Full: the mode, every temperature, the fans and the frames. Compact: only the CPU and the GPU.</summary>
    public enum OverlayView { Off, Full, Compact }

    /// <summary>What the key with the Predator logo does. With <see cref="Nothing"/>, Anemos leaves it to other programs.</summary>
    public enum PredatorUse { Open, Overlay, Nothing }

    /// <summary>Windows follows the light or dark mode of Windows.</summary>
    public enum ThemeChoice { Windows, Light, Dark, Synthwave, Cyberpunk }

    /// <summary>The configuration file. Missing or invalid values fall back to the defaults.</summary>
    public sealed class Settings
    {
        public static readonly ModeId[] AllModes = { ModeId.Daily, ModeId.Games, ModeId.Maximum };

        public static string DefaultPath => Path.Combine(Log.Folder, "config.json");

        private readonly Dictionary<ModeId, ModeSettings> modes = new Dictionary<ModeId, ModeSettings>();
        private readonly Dictionary<ModeId, int> confirmedLimits = new Dictionary<ModeId, int>();
        private readonly List<Profile> profiles = new List<Profile>();

        /// <summary>The profiles of the user, by name. Always copies.</summary>
        public IReadOnlyList<Profile> Profiles => profiles.Select(p => new Profile(p.Name, p.Values)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>Keeps a new profile, or other values under a name that exists. False without a name or without room.</summary>
        public bool KeepProfile(string name, ModeSettings values)
        {
            var profile = new Profile(name, values);
            int old = profiles.FindIndex(p => p.Is(profile.Name));
            if (profile.Name == "" || old < 0 && profiles.Count >= Profile.MaxCount) return false;
            if (old < 0) profiles.Add(profile); else profiles[old] = profile;
            return true;
        }

        public bool RemoveProfile(string name) => profiles.RemoveAll(p => p.Is(name)) > 0;

        /// <summary>Show the CPU and GPU temperatures as numbers in the notification area.</summary>
        public bool TrayMeters { get; set; } = true;

        /// <summary>The temperatures in a small strip above the other windows, also above games.</summary>
        public OverlayView Overlay { get; set; }

        /// <summary>The keys that go to the next view of the overlay.</summary>
        public Shortcut OverlayShortcut { get; set; } = Shortcut.Default;
        public Shortcut PositionShortcut { get; set; } = Shortcut.DefaultPosition;
        public Shortcut FnLockShortcut { get; set; } = Shortcut.DefaultFnLock;

        /// <summary>The F keys do what is drawn on them without Fn, see <see cref="Hardware.FnLock"/>.</summary>
        public bool FnLock { get; set; }

        public PredatorUse PredatorKey { get; set; } = PredatorUse.Open;

        /// <summary>Caps Lock, the touchpad and the other special keys show a short notice.</summary>
        public bool KeyNotices { get; set; } = true;

        public ThemeChoice Theme { get; set; } = ThemeChoice.Synthwave;

        /// <summary>Where the overlay goes. Top right by default: games often show their frame rate top left.</summary>
        public OverlayCorner OverlayCorner { get; set; } = OverlayCorner.TopRight;

        /// <summary>The battery charge limit that the user chose, or null to leave the laptop as it is.</summary>
        public bool? BatteryLimit { get; set; }

        /// <summary>Change to Daily while the laptop runs on battery.</summary>
        public bool DailyOnBattery { get; set; } = true;

        /// <summary>Start in the last mode that the user chose. Without it, always in Daily.</summary>
        public bool RememberMode { get; set; }

        /// <summary>The last mode that the user chose, not the one that the charger brought. Null when not known.</summary>
        public ModeId? LastMode { get; set; }

        /// <summary>Save temperatures, fans and the program in use every ten seconds.</summary>
        public bool ActivityLog { get; set; } = true;

        /// <summary>Also save the frames per second of games, while the activity log is on.</summary>
        public bool FrameRates { get; set; } = true;

        /// <summary>
        /// The graphics mode that Windows started with, and when it started. A change only takes effect at the next start, and the laptop
        /// reports the mode asked for at once, so this is the only way to know the one in use. Null when not known.
        /// </summary>
        public Hardware.GraphicsMode? GraphicsInUse { get; private set; }
        public DateTime? GraphicsBoot { get; private set; }

        public void SetGraphicsInUse(Hardware.GraphicsMode mode, DateTime bootUtc)
        {
            bool valid = Enum.IsDefined(typeof(Hardware.GraphicsMode), mode) && bootUtc.Year >= 2020 && bootUtc.Year < 2100;
            GraphicsInUse = valid ? mode : (Hardware.GraphicsMode?)null;
            GraphicsBoot = valid ? new DateTime(bootUtc.Ticks - bootUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc) : (DateTime?)null;
        }

        private ScreenSettings screen = new ScreenSettings();

        /// <summary>Always a copy with safe values.</summary>
        public ScreenSettings Screen
        {
            get => screen.Clean();
            set => screen = value.Clean();
        }

        private LightSettings lights = new LightSettings();

        /// <summary>Always a copy with safe values, so that nobody changes it by accident.</summary>
        public LightSettings Lights
        {
            get => lights.Clean();
            set => lights = value.Clean();
        }

        /// <summary>The file could not be read, so these are the values that Anemos brings. Not saved.</summary>
        public bool Damaged { get; private set; }

        /// <summary>The three modes have the values that Anemos brings, which were tested on this laptop.</summary>
        public bool ModesAreTested => AllModes.All(mode => modes[mode].SameAs(ModeSettings.Default(mode)));

        /// <summary>Only the modes: the lights, the screen and the rest stay.</summary>
        public void UseTestedModes()
        {
            foreach (var mode in AllModes)
            {
                modes[mode] = ModeSettings.Default(mode);
                ConfirmLimit(mode);
            }
        }

        public Settings()
        {
            foreach (var mode in AllModes)
            {
                modes[mode] = ModeSettings.Default(mode);
                confirmedLimits[mode] = modes[mode].ThermalLimit;
            }
        }

        public ModeSettings Get(ModeId mode) => modes[mode].Clone();

        public void Set(ModeId mode, ModeSettings value) => modes[mode] = Ranges.Clamp(value);

        /// <summary>Last thermal limit that the user kept after trying it.</summary>
        public int ConfirmedLimit(ModeId mode) => confirmedLimits[mode];

        public bool NeedsConfirmation(ModeId mode) => modes[mode].ThermalLimit != confirmedLimits[mode];

        public void ConfirmLimit(ModeId mode) => confirmedLimits[mode] = modes[mode].ThermalLimit;

        /// <summary>Returns to the last confirmed limit. The target goes down if the margin needs it.</summary>
        public void RevertLimit(ModeId mode)
        {
            var value = modes[mode].Clone();
            value.ThermalLimit = confirmedLimits[mode];
            value.TargetTemp = Math.Min(value.TargetTemp, value.ThermalLimit - Ranges.MinMargin);
            modes[mode] = Ranges.Clamp(value);
        }

        public string ToJson()
        {
            var file = new FileData { Modes = new List<ModeData>(), TrayMeters = TrayMeters, Overlay = Overlay != OverlayView.Off, OverlayCompact = Overlay == OverlayView.Compact, OverlayShortcut = OverlayShortcut.ToString(), PositionShortcut = PositionShortcut.ToString(), FnLockShortcut = FnLockShortcut.ToString(), FnLock = FnLock, PredatorKey = PredatorKey.ToString(), KeyNotices = KeyNotices, Theme = Theme.ToString(), OverlayCorner = OverlayCorner.ToString(), BatteryLimit = BatteryLimit, DailyOnBattery = DailyOnBattery, RememberMode = RememberMode, LastMode = LastMode?.ToString(), ActivityLog = ActivityLog, FrameRates = FrameRates, Lights = LightData.From(lights), Screen = ScreenData.From(screen),
                GraphicsInUse = GraphicsInUse?.ToString(), GraphicsBoot = GraphicsBoot == null ? (long?)null : (long)(GraphicsBoot.Value - Epoch).TotalSeconds };
            foreach (var mode in AllModes)
            {
                var data = ModeData.From(mode.ToString(), modes[mode]);
                data.ConfirmedLimit = confirmedLimits[mode];
                file.Modes.Add(data);
            }
            if (profiles.Count > 0) file.Profiles = Profiles.Select(p => ModeData.From(p.Name, p.Values)).ToList();
            using (var stream = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, new UTF8Encoding(false), false, true))
                    new DataContractJsonSerializer(typeof(FileData)).WriteObject(writer, file);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        /// <summary>An older file may use for one shortcut the usual keys of a newer one. The same keys cannot do both.</summary>
        private static Shortcut Free(string text, Shortcut usual, params Shortcut[] taken) =>
            new[] { Shortcut.Parse(text), usual, Shortcut.Default, Shortcut.DefaultPosition, Shortcut.DefaultFnLock }.First(one => one != null && taken.All(other => other.ToString() != one.ToString()));

        public static Settings FromJson(string json)
        {
            var settings = new Settings();
            FileData file;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                file = (FileData)new DataContractJsonSerializer(typeof(FileData)).ReadObject(stream);
            settings.TrayMeters = file?.TrayMeters ?? true;
            settings.Overlay = file?.Overlay != true ? OverlayView.Off : file.OverlayCompact == true ? OverlayView.Compact : OverlayView.Full;
            settings.OverlayShortcut = Shortcut.Parse(file?.OverlayShortcut) ?? Shortcut.Default;
            settings.PositionShortcut = Free(file?.PositionShortcut, Shortcut.DefaultPosition, settings.OverlayShortcut);
            settings.FnLockShortcut = Free(file?.FnLockShortcut, Shortcut.DefaultFnLock, settings.OverlayShortcut, settings.PositionShortcut);
            settings.FnLock = file?.FnLock ?? false;
            // The names must be the ones that Anemos writes: numbers are read by TryParse too.
            if (Enum.TryParse(file?.PredatorKey, false, out PredatorUse use) && use.ToString() == file.PredatorKey && Enum.IsDefined(typeof(PredatorUse), use)) settings.PredatorKey = use;
            settings.KeyNotices = file?.KeyNotices ?? true;
            if (file?.Theme != null && Array.IndexOf(Enum.GetNames(typeof(ThemeChoice)), file.Theme) >= 0) settings.Theme = (ThemeChoice)Enum.Parse(typeof(ThemeChoice), file.Theme);
            if (file?.OverlayCorner != null && Array.IndexOf(Enum.GetNames(typeof(OverlayCorner)), file.OverlayCorner) >= 0)
                settings.OverlayCorner = (OverlayCorner)Enum.Parse(typeof(OverlayCorner), file.OverlayCorner);
            settings.BatteryLimit = file?.BatteryLimit;
            settings.DailyOnBattery = file?.DailyOnBattery ?? true;
            settings.RememberMode = file?.RememberMode ?? false;
            if (file?.LastMode != null && Array.IndexOf(Enum.GetNames(typeof(ModeId)), file.LastMode) >= 0) settings.LastMode = (ModeId)Enum.Parse(typeof(ModeId), file.LastMode);
            settings.ActivityLog = file?.ActivityLog ?? true;
            settings.FrameRates = file?.FrameRates ?? true;
            settings.Lights = file?.Lights?.ToSettings() ?? new LightSettings();
            if (file?.Screen != null) settings.Screen = file.Screen.ToSettings();
            // Enum.TryParse also accepts numbers, so the name must be one of the modes.
            if (file?.GraphicsInUse != null && file.GraphicsBoot > 0 && file.GraphicsBoot < 5000000000L && Enum.TryParse(file.GraphicsInUse, false, out Hardware.GraphicsMode graphics)
                && graphics.ToString() == file.GraphicsInUse)
                settings.SetGraphicsInUse(graphics, Epoch.AddSeconds(file.GraphicsBoot.Value));
            foreach (var data in file?.Profiles ?? new List<ModeData>())
            {
                if (data?.Name == null || settings.profiles.Any(p => p.Is(data.Name))) continue;
                var values = ModeSettings.Default(ModeId.Games);        // for what is missing
                data.Fill(values);
                settings.KeepProfile(data.Name, values);
            }
            if (file?.Modes == null) return settings;

            foreach (var data in file.Modes)
            {
                // Enum.TryParse also accepts numbers, so check that the mode really exists.
                if (data?.Name == null || !Enum.TryParse(data.Name, true, out ModeId mode) || !settings.modes.ContainsKey(mode)) continue;
                var value = settings.modes[mode];
                data.Fill(value);
                settings.Set(mode, value);
                // A limit that was never confirmed does not survive a restart of the app.
                settings.confirmedLimits[mode] = Ranges.Clamp(data.ConfirmedLimit ?? ModeSettings.Default(mode).ThermalLimit, Ranges.MinLimit, Ranges.MaxLimit);
                if (settings.NeedsConfirmation(mode)) settings.RevertLimit(mode);
            }
            return settings;
        }

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static Settings Load(string path, Action<string> log)
        {
            if (!File.Exists(path)) return new Settings();
            try { return FromJson(Read(path)); }
            catch (Exception error)
            {
                log($"The configuration file could not be read, using the defaults. {error.Message}");
                var settings = new Settings { Damaged = true, uncopied = true };
                try { settings.KeepCopy(path); }
                catch (Exception problem) when (problem is IOException || problem is UnauthorizedAccessException) { log($"It stays as it is until it can be copied: {problem.Message}"); }
                return settings;
            }
        }

        /// <summary>Another program, such as an antivirus or a backup, may have the file open for a moment.</summary>
        private static string Read(string path)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return File.ReadAllText(path); }
                catch (IOException) when (attempt < ReadAttempts) { Thread.Sleep(200); }
            }
        }

        private const int ReadAttempts = 5;
        private bool uncopied;      // the file on the disk could not be read, and there is no copy of it yet

        private void KeepCopy(string path)
        {
            if (!uncopied) return;
            if (File.Exists(path)) File.Copy(path, path + ".bad", true);
            uncopied = false;
        }

        /// <summary>It throws when the file cannot be replaced, also when that would lose one that could not be read.</summary>
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            KeepCopy(path);
            string temp = path + ".tmp";
            byte[] text = new UTF8Encoding(false).GetBytes(ToJson());
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(text, 0, text.Length);
                file.Flush(true);       // on the disk before it takes the place of the last one, because the laptop may lose its power
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        [DataContract]
        private sealed class FileData
        {
            [DataMember(Name = "modes", Order = 0)] public List<ModeData> Modes { get; set; }
            [DataMember(Name = "trayMeters", Order = 1)] public bool? TrayMeters { get; set; }
            [DataMember(Name = "batteryLimit", Order = 2, EmitDefaultValue = false)] public bool? BatteryLimit { get; set; }
            [DataMember(Name = "lights", Order = 3)] public LightData Lights { get; set; }
            [DataMember(Name = "dailyOnBattery", Order = 7)] public bool? DailyOnBattery { get; set; }
            [DataMember(Name = "activityLog", Order = 8)] public bool? ActivityLog { get; set; }
            [DataMember(Name = "frameRates", Order = 9)] public bool? FrameRates { get; set; }
            [DataMember(Name = "screen", Order = 6, EmitDefaultValue = false)] public ScreenData Screen { get; set; }
            [DataMember(Name = "graphicsInUse", Order = 10, EmitDefaultValue = false)] public string GraphicsInUse { get; set; }
            [DataMember(Name = "graphicsBoot", Order = 11, EmitDefaultValue = false)] public long? GraphicsBoot { get; set; }
            [DataMember(Name = "overlay", Order = 12)] public bool? Overlay { get; set; }
            [DataMember(Name = "overlayCorner", Order = 13, EmitDefaultValue = false)] public string OverlayCorner { get; set; }
            [DataMember(Name = "overlayCompact", Order = 14)] public bool? OverlayCompact { get; set; }
            [DataMember(Name = "overlayShortcut", Order = 15)] public string OverlayShortcut { get; set; }
            [DataMember(Name = "theme", Order = 16)] public string Theme { get; set; }
            [DataMember(Name = "rememberMode", Order = 17)] public bool? RememberMode { get; set; }
            [DataMember(Name = "lastMode", Order = 18, EmitDefaultValue = false)] public string LastMode { get; set; }
            [DataMember(Name = "fnLock", Order = 23)] public bool? FnLock { get; set; }
            [DataMember(Name = "fnLockKeys", Order = 24, EmitDefaultValue = false)] public string FnLockShortcut { get; set; }
            [DataMember(Name = "positionShortcut", Order = 22, EmitDefaultValue = false)] public string PositionShortcut { get; set; }
            [DataMember(Name = "predatorKey", Order = 21, EmitDefaultValue = false)] public string PredatorKey { get; set; }
            [DataMember(Name = "keyNotices", Order = 20)] public bool? KeyNotices { get; set; }
            [DataMember(Name = "profiles", Order = 19, EmitDefaultValue = false)] public List<ModeData> Profiles { get; set; }
        }

        [DataContract]
        private sealed class ScreenData
        {
            [DataMember(Name = "slowOnBattery", Order = 0)] public bool? SlowOnBattery { get; set; }
            [DataMember(Name = "rateBefore", Order = 1)] public int? RateBefore { get; set; }
            [DataMember(Name = "dynamicBefore", Order = 2)] public bool? DynamicBefore { get; set; }

            /// <summary>Null when there is nothing to remember, so that the file does not mention the screen.</summary>
            public static ScreenData From(ScreenSettings s) =>
                s.SameAs(new ScreenSettings()) ? null : new ScreenData { SlowOnBattery = s.SlowOnBattery, RateBefore = s.RateBefore, DynamicBefore = s.DynamicBefore };

            public ScreenSettings ToSettings() => new ScreenSettings { SlowOnBattery = SlowOnBattery ?? false, RateBefore = RateBefore ?? 0, DynamicBefore = DynamicBefore ?? false };
        }

        [DataContract]
        private sealed class LightData
        {
            [DataMember(Name = "enabled", Order = 0)] public bool? Enabled { get; set; }
            [DataMember(Name = "effect", Order = 1)] public string Effect { get; set; }
            [DataMember(Name = "brightness", Order = 2)] public int? Brightness { get; set; }
            [DataMember(Name = "speed", Order = 3)] public int? Speed { get; set; }
            [DataMember(Name = "rightToLeft", Order = 4)] public bool? RightToLeft { get; set; }
            [DataMember(Name = "modeColor", Order = 5)] public bool? ModeColor { get; set; }
            [DataMember(Name = "colors", Order = 6)] public string[] Colors { get; set; }
            /// <summary>Until v0.12 the logo was on or off, and it followed the keyboard. Only read.</summary>
            [DataMember(Name = "logo", Order = 7, EmitDefaultValue = false)] public bool? Logo { get; set; }
            [DataMember(Name = "modeKey", Order = 8)] public bool? ModeKey { get; set; }
            [DataMember(Name = "logoEffect", Order = 9)] public string LogoEffect { get; set; }
            [DataMember(Name = "logoSpeed", Order = 10)] public int? LogoSpeed { get; set; }
            /// <summary>Seconds. In v0.13 a 0 was never.</summary>
            [DataMember(Name = "keyboardRest", Order = 11)] public int? KeyboardRest { get; set; }
            [DataMember(Name = "keyboardRests", Order = 12)] public bool? KeyboardRests { get; set; }

            public static LightData From(LightSettings s) => new LightData
            {
                Enabled = s.Enabled, Effect = s.Effect.ToString(), Brightness = s.Brightness, Speed = s.Speed, RightToLeft = s.RightToLeft,
                ModeColor = s.ModeColor, Colors = Array.ConvertAll(s.Colors, color => "#" + color.ToString("X6")), ModeKey = s.ModeKey,
                LogoEffect = s.LogoEffect.ToString(), LogoSpeed = s.LogoSpeed, KeyboardRest = s.RestAfter, KeyboardRests = s.KeyboardRests
            };

            public LightSettings ToSettings()
            {
                var s = new LightSettings();
                s.Enabled = Enabled ?? s.Enabled;
                if (Effect != null && Enum.TryParse(Effect, true, out LightEffect effect)) s.Effect = effect;
                s.Brightness = Brightness ?? s.Brightness;
                s.Speed = Speed ?? s.Speed;
                s.RightToLeft = RightToLeft ?? s.RightToLeft;
                s.ModeColor = ModeColor ?? s.ModeColor;
                s.ReadColors(Colors);
                s.ModeKey = ModeKey ?? s.ModeKey;
                if (LogoEffect != null && Enum.TryParse(LogoEffect, true, out LightEffect logo)) s.LogoEffect = logo;
                else s.LogoEffect = Logo == false ? LightEffect.Off : s.Effect == LightEffect.Breathing || s.Effect == LightEffect.Neon ? s.Effect : LightEffect.Static;
                s.LogoSpeed = LogoSpeed ?? (s.Speed + 1) / 2;
                if (KeyboardRest > 0) s.RestAfter = KeyboardRest.Value;
                s.KeyboardRests = KeyboardRests ?? KeyboardRest > 0;
                return s;
            }
        }

        /// <summary>The values of a mode or of a profile.</summary>
        [DataContract]
        private sealed class ModeData
        {
            public static ModeData From(string name, ModeSettings m) => new ModeData
            {
                Name = name, SustainedWatts = m.SustainedWatts, ShortWatts = m.ShortWatts, WindowSeconds = m.WindowSeconds, TargetTemp = m.TargetTemp, ThermalLimit = m.ThermalLimit,
                BaseBoost = m.BaseBoost, MaxBoost = m.MaxBoost, Fans = m.Fans.ToString(), LaptopMode = m.Laptop.ToString(), GpuClock = m.GpuClock, GpuClockAuto = m.GpuClockAuto
            };

            /// <summary>What the file does not say stays as it is.</summary>
            public void Fill(ModeSettings value)
            {
                value.SustainedWatts = SustainedWatts ?? value.SustainedWatts;
                value.ShortWatts = ShortWatts ?? value.ShortWatts;
                value.WindowSeconds = WindowSeconds ?? value.WindowSeconds;
                value.TargetTemp = TargetTemp ?? value.TargetTemp;
                value.ThermalLimit = ThermalLimit ?? value.ThermalLimit;
                value.BaseBoost = BaseBoost ?? value.BaseBoost;
                value.MaxBoost = MaxBoost ?? value.MaxBoost;
                if (Fans != null && Enum.TryParse(Fans, true, out FanSetting fans)) value.Fans = fans;
                if (LaptopMode != null && Enum.TryParse(LaptopMode, true, out LaptopMode laptop)) value.Laptop = laptop;
                value.GpuClock = GpuClock ?? value.GpuClock;
                value.GpuClockAuto = GpuClockAuto ?? value.GpuClockAuto;
            }

            [DataMember(Name = "name", Order = 0)] public string Name { get; set; }
            [DataMember(Name = "sustainedWatts", Order = 1)] public int? SustainedWatts { get; set; }
            [DataMember(Name = "shortWatts", Order = 2)] public int? ShortWatts { get; set; }
            [DataMember(Name = "windowSeconds", Order = 3)] public int? WindowSeconds { get; set; }
            [DataMember(Name = "targetTemp", Order = 4)] public int? TargetTemp { get; set; }
            [DataMember(Name = "thermalLimit", Order = 5)] public int? ThermalLimit { get; set; }
            [DataMember(Name = "confirmedLimit", Order = 6, EmitDefaultValue = false)] public int? ConfirmedLimit { get; set; }
            [DataMember(Name = "baseBoost", Order = 7)] public int? BaseBoost { get; set; }
            [DataMember(Name = "maxBoost", Order = 8)] public int? MaxBoost { get; set; }
            [DataMember(Name = "fans", Order = 9)] public string Fans { get; set; }
            [DataMember(Name = "laptopMode", Order = 10)] public string LaptopMode { get; set; }
            [DataMember(Name = "gpuClock", Order = 11)] public int? GpuClock { get; set; }
            [DataMember(Name = "gpuClockAuto", Order = 12)] public bool? GpuClockAuto { get; set; }
        }
    }
}
