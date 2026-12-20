using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;
using Anemos.Hardware;

namespace Anemos.UI
{
    /// <summary>The "Lights" tab of the window. There is no Save button: each change is sent at once.</summary>
    internal sealed class LightEditor
    {
        private static readonly (string Name, int Color)[] Choices =
        {
            ("Red", 0xFF0000), ("Orange", 0xFF5000), ("Amber", 0xFFB000), ("Lime", 0x80FF00), ("Green", 0x00FF00), ("Turquoise", 0x00FF90),
            ("Cyan", 0x00C8FF), ("Blue", 0x0040FF), ("Violet", 0x7000FF), ("Magenta", 0xFF00C0), ("Pink", 0xFF0050), ("White", 0xFFFFFF)
        };

        private readonly MainWindow window;
        private readonly ModeManager manager;
        private readonly EditorRow brightness, speed, logoSpeed, restAfter;
        private readonly Dictionary<LightEffect, RadioButton> effects, logoEffects;
        private readonly List<RadioButton> parts = new List<RadioButton>();        // whole keyboard, four zones, logo
        private Hsv picked;
        private int chosen;             // the part that the user chose, also while the effect hides it
        private bool typing, arranging;
        private LightSettings value = new LightSettings();
        private bool loading = true;

        public LightEditor(MainWindow window, ModeManager manager)
        {
            this.window = window;
            this.manager = manager;
            brightness = new EditorRow { Label = "Brightness", Hint = "Brightness of all the lights.", Unit = "%", Maximum = LightSettings.MaxBrightness, Step = 5, Changed = row => Changed() };
            speed = new EditorRow { Label = "Speed", Hint = "From 1, the slowest, to 9.", Unit = "", Minimum = LightSettings.MinSpeed, Maximum = LightSettings.MaxSpeed, Changed = row => Changed() };
            logoSpeed = new EditorRow { Label = "Speed", Hint = "From 1, the slowest, to 5.", Unit = "", Minimum = LightSettings.MinSpeed, Maximum = LightSettings.MaxLogoSpeed, Changed = row => Changed() };

            // Each position is one of the times, because seconds and minutes do not fit in one even scale.
            restAfter = new EditorRow
            {
                Label = "Time until the keyboard turns off", Unit = "", Maximum = LightSettings.RestTimes.Length - 1, Changed = row => Changed(),
                Format = position => TimeText(LightSettings.RestTimes[position])
            };

            // Only here: a new list makes new sliders, and the hand loses the one that it is moving.
            window.BrightnessRow.ItemsSource = new[] { brightness };
            window.SpeedRow.ItemsSource = new[] { speed };
            window.LogoSpeedRow.ItemsSource = new[] { logoSpeed };
            window.RestTimeRow.ItemsSource = new[] { restAfter };

            effects = AddEffects(window.LightEffects, (LightEffect[])Enum.GetValues(typeof(LightEffect)), "");
            logoEffects = AddEffects(window.LogoEffects, LightSettings.LogoEffects, "Lid logo: ");
            foreach (string name in new[] { "Whole keyboard", "Keyboard zone 1", "Keyboard zone 2", "Keyboard zone 3", "Keyboard zone 4", "Lid logo" })
            {
                bool whole = parts.Count == 0, logo = parts.Count > LightSettings.Zones;
                var part = new RadioButton { Style = (Style)window.FindResource(whole ? "Option" : "LightZone"), GroupName = "LightPart", IsChecked = whole, Content = name.Replace("Keyboard zone", "Zone") };
                if (logo) part.Tag = "Logo";
                AutomationProperties.SetName(part, name);
                int number = parts.Count;
                part.Checked += (sender, e) =>
                {
                    if (!arranging) chosen = number;
                    window.PartName.Text = name;
                    ShowColor();
                };
                parts.Add(part);
                (whole ? window.WholePart : logo ? (Panel)window.LogoPart : window.KeyboardParts).Children.Add(part);
            }
            window.PartName.Text = AutomationProperties.GetName(parts[0]);
            foreach (var choice in Choices)
            {
                var swatch = new Button { Style = (Style)window.FindResource("Swatch"), Background = Solid(choice.Color), ToolTip = choice.Name };
                AutomationProperties.SetName(swatch, choice.Name);
                swatch.Click += (sender, e) => Paint(choice.Color);
                window.Swatches.Children.Add(swatch);
            }
            window.Shades.Changed += Pick;
            window.Hues.Changed += Pick;
            window.ColorCode.TextChanged += (sender, e) => Type();
            window.ColorCode.LostKeyboardFocus += (sender, e) => ShowColor();
        }

        private Dictionary<LightEffect, RadioButton> AddEffects(Panel panel, LightEffect[] choices, string part)
        {
            var options = new Dictionary<LightEffect, RadioButton>();
            foreach (LightEffect effect in choices)
            {
                var option = new RadioButton { Style = (Style)window.FindResource("BoxChoice"), GroupName = panel.Name, Content = effect.ToString(), FontSize = 13 };
                AutomationProperties.SetName(option, part + effect);
                Glyph.SetIcon(option, effect.ToString());
                if (effect != LightEffect.Static && effect != LightEffect.Off) option.ToolTip = "This effect uses its own colors.";
                option.Click += (sender, e) => Changed();
                options[effect] = option;
                panel.Children.Add(option);
            }
            return options;
        }

        internal static string TimeText(int seconds) => seconds < 60 ? $"{seconds} s" : $"{(seconds / 60.0).ToString("0.#", CultureInfo.InvariantCulture)} min";

        public void Load() => Show(manager.GetLights().Clean());

        private void Show(LightSettings lights)
        {
            loading = true;
            value = lights;
            window.LightsAnemos.IsChecked = value.Enabled;
            window.LightsFactory.IsChecked = !value.Enabled;
            effects[value.Effect].IsChecked = true;
            logoEffects[value.LogoEffect].IsChecked = true;
            window.RestOff.IsChecked = !value.KeyboardRests;
            window.RestOn.IsChecked = value.KeyboardRests;
            restAfter.Value = Array.IndexOf(LightSettings.RestTimes, value.RestAfter);
            window.ColorMode.IsChecked = value.ModeColor;
            window.ColorCustom.IsChecked = !value.ModeColor;
            brightness.Value = value.Brightness;
            speed.Value = value.Speed;
            logoSpeed.Value = value.LogoSpeed;
            window.WaveRight.IsChecked = !value.RightToLeft;
            window.WaveLeft.IsChecked = value.RightToLeft;
            window.KeyMode.IsChecked = value.ModeKey;
            window.KeyFactory.IsChecked = !value.ModeKey;
            loading = false;
            Arrange();
        }

        /// <summary>The user moved something: takes the values of the window and sends them.</summary>
        public void Changed()
        {
            if (loading) return;
            value.Enabled = window.LightsAnemos.IsChecked == true;
            value.Effect = effects.First(pair => pair.Value.IsChecked == true).Key;
            value.LogoEffect = logoEffects.First(pair => pair.Value.IsChecked == true).Key;
            value.KeyboardRests = window.RestOn.IsChecked == true;
            value.RestAfter = LightSettings.RestTimes[restAfter.Int];
            value.ModeColor = window.ColorMode.IsChecked == true;
            value.Brightness = brightness.Int;
            value.Speed = speed.Int;
            value.LogoSpeed = logoSpeed.Int;
            value.RightToLeft = window.WaveLeft.IsChecked == true;
            value.ModeKey = window.KeyMode.IsChecked == true;
            Arrange();
            Send();
        }

        private int Part => parts.FindIndex(option => option.IsChecked == true);

        /// <summary>The palette keeps the hue of a gray, which has none, so that the mouse does not jump.</summary>
        private void Pick(Hsv color)
        {
            picked = color;
            Paint(color.ToRgb());
        }

        private void Type()
        {
            if (!window.ColorCode.IsKeyboardFocused && !typing) return;
            string text = window.ColorCode.Text.Trim().TrimStart('#');
            if (text.Length != 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int color)) return;
            typing = true;          // the text stays as it was typed
            Paint(color);
            typing = false;
        }

        /// <summary>The palette shows the color of the chosen part.</summary>
        private void ShowColor()
        {
            int color = value.Colors[Math.Max(0, Part - 1)];
            if (picked.ToRgb() != color) picked = Hsv.From(color, picked.H);
            window.Shades.Show(picked);
            window.Hues.Show(picked);
            window.NowColor.Background = Solid(color);
            if (!typing) window.ColorCode.Text = "#" + color.ToString("X6");
        }

        private void Paint(int color)
        {
            int part = Part;
            if (part == 0) for (int zone = 0; zone < LightSettings.Zones; zone++) value.Colors[zone] = color;
            else value.Colors[part - 1] = color;
            Arrange();
            Send();
        }

        private void Send() => manager.SetLights(value.Clean());

        /// <summary>Puts back the original custom colors.</summary>
        public void DefaultColors()
        {
            new LightSettings().Colors.CopyTo(value.Colors, 0);
            Arrange();
            Send();
        }

        /// <summary>Puts back every original value. Anemos keeps the control of the lights.</summary>
        public void Defaults()
        {
            Show(new LightSettings { Enabled = true });
            Send();
        }

        /// <summary>Shows only what the chosen effect can use.</summary>
        private void Arrange()
        {
            // The chip ignores the color that it gets with a moving effect (seen on this laptop).
            bool still = value.Effect == LightEffect.Static, moving = !still && value.Effect != LightEffect.Off;
            bool stillLogo = value.LogoEffect == LightEffect.Static, movingLogo = !stillLogo && value.LogoEffect != LightEffect.Off;
            window.LightOptions.IsEnabled = value.Enabled;
            window.EffectNote.Visibility = Show(moving);
            window.ColorCard.Visibility = Show(still || stillLogo);
            window.ColorTitle.Content = still ? "Color" : "Logo color";
            window.CustomColors.Visibility = Show(!value.ModeColor && (still || stillLogo));
            window.DirectionRow.Visibility = Show(value.Effect == LightEffect.Wave);
            window.SpeedRow.Visibility = Show(moving);
            window.RestRow.Visibility = Show(value.Effect != LightEffect.Off);
            window.RestTimeRow.Visibility = Show(value.KeyboardRests);
            window.LogoSpeedRow.Visibility = Show(movingLogo);
            window.DefaultColors.Visibility = window.CustomColors.Visibility;
            window.DefaultLights.IsEnabled = value.Enabled;

            parts[0].Visibility = Show(still);
            for (int zone = 0; zone < LightSettings.Zones; zone++)
            {
                parts[zone + 1].Background = Solid(value.Colors[zone]);
                parts[zone + 1].Visibility = Show(still);
            }
            var logo = parts[LightSettings.LogoColor + 1];
            logo.Background = Solid(value.Colors[LightSettings.LogoColor]);
            logo.Visibility = Show(stillLogo);
            arranging = true;       // a part that this effect cannot color comes back with the next one that can
            (parts[chosen].Visibility == Visibility.Visible ? parts[chosen] : still ? parts[0] : logo).IsChecked = true;
            arranging = false;
            window.KeyboardBox.Visibility = Show(still);
            window.LogoBox.Visibility = Show(still && stillLogo);       // alone, its name under the title is enough
            ShowColor();
        }

        private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        private static Color Rgb(int color) => Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);

        private static Brush Solid(int color) => new SolidColorBrush(Rgb(color));
    }
}
