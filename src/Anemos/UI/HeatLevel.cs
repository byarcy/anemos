using System.Windows.Media;

namespace Anemos.UI
{
    public enum Heat { Unknown, Cool, Normal, Warm, Hot }

    public enum HeatSource { Cpu, Gpu, Chassis }

    /// <summary>The color code of the temperatures, the same in the window, the tray and the overlay. It only says how warm a part is: the fans do not use it.</summary>
    public static class HeatLevel
    {
        /// <summary>Where Normal, Warm and Hot begin. Hot is above the target of every mode, so a mode that works as it should is never Hot.</summary>
        public static int[] Limits(HeatSource source) =>
            source == HeatSource.Cpu ? new[] { 60, 75, 90 } : source == HeatSource.Gpu ? new[] { 55, 70, 80 } : new[] { 45, 55, 65 };

        public static Heat Of(HeatSource source, int temperature)
        {
            if (temperature <= 0) return Heat.Unknown;
            int[] limits = Limits(source);
            return temperature >= limits[2] ? Heat.Hot : temperature >= limits[1] ? Heat.Warm : temperature >= limits[0] ? Heat.Normal : Heat.Cool;
        }

        public static Color ColorOf(Heat heat)
        {
            ColorSet colors = Look.Colors;
            return heat == Heat.Hot ? colors.Hot : heat == Heat.Warm ? colors.Warm : heat == Heat.Normal ? colors.Normal : heat == Heat.Cool ? colors.Cool : colors.NoMode;
        }

        public static Color ColorOf(HeatSource source, int temperature) => ColorOf(Of(source, temperature));

        /// <summary>"60 to 74", for the table in the Look tab.</summary>
        public static string Describe(HeatSource source, Heat heat)
        {
            int[] limits = Limits(source);
            switch (heat)
            {
                case Heat.Cool: return $"under {limits[0]}";
                case Heat.Normal: return $"{limits[0]} to {limits[1] - 1}";
                case Heat.Warm: return $"{limits[1]} to {limits[2] - 1}";
                default: return $"{limits[2]} or more";
            }
        }
    }
}
