using System.Collections.Generic;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>An icon drawn with lines on a square of 24 by 24. The detail takes the second color of the theme.</summary>
    internal sealed class IconDrawing
    {
        public Geometry Main { get; }
        public Geometry Detail { get; }
        /// <summary>Drawn as a filled shape instead of lines.</summary>
        public bool Filled { get; }

        public IconDrawing(string main, string detail = "", bool filled = false)
        {
            Main = Geometry.Parse(main);
            Detail = detail == "" ? null : Geometry.Parse(detail);
            Filled = filled;
        }
    }

    /// <summary>
    /// The icons of each theme. Light and Dark use the icon font of Windows. Synthwave has round lines, and Cyberpunk has straight ones with cut corners.
    /// The key is the character of the icon font, or a name for the icons that the font does not have.
    /// </summary>
    internal static class IconSet
    {
        public const string Home = "\uE80F", Modes = "\uE9E9", Lights = "\uEA80", Screen = "\uE7F4", Battery = "\uEBAA", Activity = "\uE9D2", Look = "\uE771", About = "\uE946",
            Daily = "\uE8BE", Games = "\uE7FC", Maximum = "\uE945", Keyboard = "\uE765", Cpu = "\uEEA1", Gpu = "\uF211", Laptop = "\uE7F8", Gauge = "\uEC4A", Thermometer = "\uE9CA",
            Restore = "\uE777", Save = "\uE74E", Palette = "\uE790", Brightness = "\uE706", Refresh = "\uE72C", Plus = "\uE710", Trash = "\uE74D", Layers = "\uE81E",
            Folder = "\uE838", Warning = "\uE7BA", Copy = "\uE8C8", Help = "\uE9CE", Memory = "\uE950", Power = "\uE7E8", Document = "\uE8A5",
            Predator = "Predator", CapsLock = "CapsLock", NumLock = "NumLock", Locked = "Locked", Unlocked = "Unlocked", Touchpad = "Touchpad", TouchpadOff = "TouchpadOff",
            LightBrighter = "LightBrighter", LightDimmer = "LightDimmer", Microphone = "Microphone", MicrophoneOff = "MicrophoneOff", FnLock = "FnLock";

        private const string Pad = "M3,5 H21 V19 H3 Z M3,14.5 H21 M12,14.5 V19", Mic = "M9,6 A3,3 0 0 1 15,6 V11 A3,3 0 0 1 9,11 Z M5.5,11 A6.5,6.5 0 0 0 18.5,11 M12,17.5 V21 M8.5,21 H15.5";
        private const string Circle = "M3,12 A9,9 0 1 1 21,12 A9,9 0 1 1 3,12 Z", Octagon = "M8,3 H16 L21,8 V16 L16,21 H8 L3,16 V8 Z";

        /// <summary>In every theme.</summary>
        private static readonly Dictionary<string, IconDrawing> common = new Dictionary<string, IconDrawing>
        {
            ["fan"] = new IconDrawing("F1 M12,10.5 C7.5,9.3 6.9,1.2 12.9,0.9 C18,0.75 17.4,6.9 13.5,10.5 Z M13.3,12.75 C16.59,9.45 23.9,12.97 21.16,18.31 C18.74,22.8 13.71,19.2 12.55,14.05 Z " +
                "M10.7,12.75 C11.91,17.25 5.2,21.83 1.94,16.79 C-0.74,12.45 4.89,9.9 9.95,11.45 Z M9.6,12 A2.4,2.4 0 1 1 14.4,12 A2.4,2.4 0 1 1 9.6,12 Z", "", true),
            // The emblem on that key, drawn again from its shape.
            [Predator] = new IconDrawing("M3.1,1.5 L5.3,6.1 L9.2,10.1 L11.1,4.6 L11.6,5 L11.6,17.7 L9.8,20 L9,22.5 L8.1,22.5 L7.95,13.4 L5.7,10.4 L5.9,13.4 L7.2,14.9 L7.2,17.9 L3.3,14.2 Z M20.9,1.5 L18.7,6.1 L14.8,10.1 L12.9,4.6 L12.4,5 L12.4,17.7 L14.2,20 L15,22.5 L15.9,22.5 L16.05,13.4 L18.3,10.4 L18.1,13.4 L16.8,14.9 L16.8,17.9 L20.7,14.2 Z", "", true),
            [CapsLock] = new IconDrawing("M12,3 L20,11 H16 V16 H8 V11 H4 Z M8,20.5 H16"),
            [NumLock] = new IconDrawing("M4,4 H20 V20 H4 Z", "M9.5,9.5 L12.5,7.5 V16.5 M9.5,16.5 H15.5"),
            [Locked] = new IconDrawing("M5,11 H19 V21 H5 Z M8,11 V8 A4,4 0 0 1 16,8 V11", "M12,14.5 V17.5"),
            [Unlocked] = new IconDrawing("M5,11 H19 V21 H5 Z M8,11 V6.5 A4,4 0 0 1 16,6.5", "M12,14.5 V17.5"),
            [Touchpad] = new IconDrawing(Pad),
            [TouchpadOff] = new IconDrawing(Pad, "M4,21.5 L20,2.5"),
            [LightBrighter] = new IconDrawing("M3,19 H21 M8,19 A4,4 0 0 1 16,19", "M12,11 V5 M6.5,13.5 L2.5,9.5 M17.5,13.5 L21.5,9.5"),
            [LightDimmer] = new IconDrawing("M3,19 H21 M8,19 A4,4 0 0 1 16,19", "M12,11 V9.5 M6.5,13.5 L5.5,12.5 M17.5,13.5 L18.5,12.5"),
            [Microphone] = new IconDrawing(Mic),
            [FnLock] = new IconDrawing("M4,4 H20 V20 H4 Z", "M8,16.5 V8 H11.5 M8,12 H10.8 M13.5,16.5 V11 M13.5,13 A2,2 0 0 1 17,13 V16.5"),
            [MicrophoneOff] = new IconDrawing(Mic, "M4,3 L20,20"),
            ["Static"] = new IconDrawing("M1,6 H23 V18 H1 Z", "", true),
            ["Breathing"] = new IconDrawing("M1,6 H23 V18 H1 Z", "M7,12 H17 M9,10 H15 M9,14 H15"),
            ["Neon"] = new IconDrawing("M5,6 V18 M19,6 V18", "M12,6 V18"),
            ["Wave"] = new IconDrawing("M1,14 C5,4 9,4 12,12 S19,20 23,10"),
            ["Zoom"] = new IconDrawing("M7,5 H2 V19 H7 M17,5 H22 V19 H17", "M10,10 H14 V14 H10 Z"),
            ["Meteor"] = new IconDrawing("M1,6 L13,11 M1,12 L12,14", "M15,14 A3,3 0 1 1 21,14 A3,3 0 1 1 15,14 Z"),
            ["Twinkle"] = new IconDrawing("M5,5 V11 M2,8 H8 M18,12 V20 M14,16 H22", "M15,4 V7 M13.5,5.5 H16.5"),
            ["Off"] = new IconDrawing("M2,6 H22 V18 H2 Z", "M5,18 L19,6")
        };

        /// <summary>In both drawn themes.</summary>
        private static readonly Dictionary<string, IconDrawing> shared = new Dictionary<string, IconDrawing>
        {
            [Plus] = new IconDrawing("M12,4 V20 M4,12 H20"),
            [Trash] = new IconDrawing("M6,7 V18 L8,21 H16 L18,18 V7", "M3,7 H21 M9,7 V3 H15 V7 M10,11 V17 M14,11 V17"),
            [Layers] = new IconDrawing("M12,3 L21,8 L12,13 L3,8 Z", "M3,13 L12,18 L21,13"),
            [Warning] = new IconDrawing("M12,3 L22,20 H2 Z", "M12,9 V14 M12,16.5 V17.5"),
            [Copy] = new IconDrawing("M8,8 H20 V21 H8 Z", "M5,16 H4 V3 H16 V5"),
            [Memory] = new IconDrawing("M2,7 H22 V17 H2 Z", "M6,10 V14 M10,10 V14 M14,10 V14 M18,10 V14")
        };

        private static readonly Dictionary<string, IconDrawing> synthwave = new Dictionary<string, IconDrawing>
        {
            [Home] = new IconDrawing("M4,11.5 L12,4.5 L20,11.5 M6,10 V18 Q6,20 8,20 H16 Q18,20 18,18 V10", "M10,20 V15.5 Q12,13 14,15.5 V20"),
            [Modes] = new IconDrawing("M3,7 H8 M14,7 H21 M3,17 H11 M17,17 H21", "M8,7 A3,3 0 1 1 14,7 A3,3 0 1 1 8,7 Z M11,17 A3,3 0 1 1 17,17 A3,3 0 1 1 11,17 Z"),
            [Lights] = new IconDrawing("M9,17 V15.5 Q5.5,13 5.5,9.3 A6.5,6.5 0 1 1 18.5,9.3 Q18.5,13 15,15.5 V17 Z", "M9.5,20.5 H14.5"),
            [Screen] = new IconDrawing("M5,4 H19 Q21,4 21,6 V15 Q21,17 19,17 H5 Q3,17 3,15 V6 Q3,4 5,4 Z", "M8,21 H16 M12,17 V21"),
            [Battery] = new IconDrawing("M5,7 H17 Q19,7 19,9 V15 Q19,17 17,17 H5 Q3,17 3,15 V9 Q3,7 5,7 Z M22,10.5 V13.5", "M7,10.5 V13.5 M11,10.5 V13.5 M15,10.5 V13.5"),
            [Activity] = new IconDrawing("M3.5,3.5 V18.5 Q3.5,20.5 5.5,20.5 H20.5", "M7,15 Q9.5,7 12.5,12 T20,6"),
            [Look] = new IconDrawing("M20,4 Q14,7 10,13 L12,15 Q18,10.5 20,4 Z", "M9,14.5 Q5.5,14.5 5.5,18 Q5.5,20 3.5,20.5 Q11,22 11,16.5"),
            [About] = new IconDrawing(Circle, "M12,11 V16.5 M12,7.4 V7.6"),
            [Help] = new IconDrawing(Circle, "M9.3,9.7 A2.7,2.7 0 1 1 13.2,12 Q12,12.7 12,14 M12,16.8 V17"),
            [Daily] = new IconDrawing("M12,3 Q20,9.5 18.5,14.5 Q17,19 12,19 Q7,19 5.5,14.5 Q4,9.5 12,3 Z", "M12,10 V22"),
            [Games] = new IconDrawing("M8,6.5 H16 Q21,6.5 21.5,14 Q21.5,18 19,18 Q17,18 14.5,15 H9.5 Q7,18 5,18 Q2.5,18 2.5,14 Q3,6.5 8,6.5 Z", "M8,9 V12 M6.5,10.5 H9.5 M15.5,10.5 H16.5"),
            [Maximum] = new IconDrawing("M13.5,3 L6,13 H11.5 L10,21 L18,10.5 H12.5 Z"),
            [Keyboard] = new IconDrawing("M4,6 H20 Q22,6 22,8 V16 Q22,18 20,18 H4 Q2,18 2,16 V8 Q2,6 4,6 Z", "M6,10 H6.5 M10,10 H10.5 M14,10 H14.5 M18,10 H18.5 M7,14 H17"),
            [Cpu] = new IconDrawing("M8,6 H16 Q18,6 18,8 V16 Q18,18 16,18 H8 Q6,18 6,16 V8 Q6,6 8,6 Z M9,2.5 V6 M15,2.5 V6 M9,18 V21.5 M15,18 V21.5 M2.5,9 H6 M2.5,15 H6 M18,9 H21.5 M18,15 H21.5", "M10,10 H14 V14 H10 Z"),
            [Gpu] = new IconDrawing("M2,4 H4 V20 M4,6 H19 Q21,6 21,8 V15 Q21,17 19,17 H4 M8,17 V20 H13 V17", "M9.5,11.5 A3,3 0 1 1 15.5,11.5 A3,3 0 1 1 9.5,11.5 Z"),
            [Laptop] = new IconDrawing("M7,5 H17 Q19,5 19,7 V15 H5 V7 Q5,5 7,5 Z", "M2.5,19 H21.5"),
            [Gauge] = new IconDrawing("M4.5,18 A9,9 0 1 1 19.5,18", "M12,14 L15.5,9"),
            [Thermometer] = new IconDrawing("M9,5.5 A3,3 0 0 1 15,5.5 V13.5 A4.7,4.7 0 1 1 9,13.5 Z", "M12,9 V17"),
            [Restore] = new IconDrawing("M5,4.5 V9.5 H10 M5.5,9.5 A8,8 0 1 1 4.5,14"),
            [Refresh] = new IconDrawing("M19,4.5 V9.5 H14 M18.5,9.5 A8,8 0 1 0 19.5,14"),
            [Save] = new IconDrawing("M6,4 H16 L20,8 V18 Q20,20 18,20 H6 Q4,20 4,18 V6 Q4,4 6,4 Z", "M8,4 V8.5 H14.5 V4 M8,20 V14 H16 V20"),
            [Palette] = new IconDrawing("M12,3 A9,9 0 1 0 12,21 Q14.5,21 14,18.5 Q13.3,15.5 16.5,15.5 H18 Q21,15.5 21,12 A9,9 0 0 0 12,3 Z", "M7.4,11.5 H7.6 M10.9,7.5 H11.1 M15.9,9 H16.1"),
            [Brightness] = new IconDrawing("M8,12 A4,4 0 1 1 16,12 A4,4 0 1 1 8,12 Z", "M12,2.5 V4.5 M12,19.5 V21.5 M2.5,12 H4.5 M19.5,12 H21.5 M5.3,5.3 L6.7,6.7 M17.3,17.3 L18.7,18.7 M18.7,5.3 L17.3,6.7 M5.3,18.7 L6.7,17.3"),
            [Folder] = new IconDrawing("M5,5 H9 L11,8 H19 Q21,8 21,10 V17 Q21,19 19,19 H5 Q3,19 3,17 V7 Q3,5 5,5 Z", "M3,12 H21"),
            [Power] = new IconDrawing("M7.5,6 A8,8 0 1 0 16.5,6", "M12,3 V12"),
            [Document] = new IconDrawing("M7,3 H14 L19,8 V19 Q19,21 17,21 H7 Q5,21 5,19 V5 Q5,3 7,3 Z", "M9,12 H15 M9,16 H15")
        };

        private static readonly Dictionary<string, IconDrawing> cyberpunk = new Dictionary<string, IconDrawing>
        {
            [Home] = new IconDrawing("M3,11 L12,3 L21,11 M6,9 V20 H15 L18,17 V9", "M10,20 V14 H14 V20"),
            [Modes] = new IconDrawing("M3,7 H8 M14,7 H21 M3,17 H11 M17,17 H21", "M8,4 H14 V10 H8 Z M11,14 H17 V20 H11 Z"),
            [Lights] = new IconDrawing("M8,17 V14 L5,11 V7 L8,3 H16 L19,7 V11 L16,14 V17 Z", "M9,21 H15 M12,8 V13"),
            [Screen] = new IconDrawing("M3,4 H21 V14 L18,17 H3 Z", "M8,21 H16 M12,17 V21"),
            [Battery] = new IconDrawing("M2,7 H19 V14 L16,17 H2 Z M22,10 V14", "M6,10 V14 M10,10 V14 M14,10 V13"),
            [Activity] = new IconDrawing("M3,3 V21 H21", "M6,16 L10,10 L13,13 L20,5"),
            [Look] = new IconDrawing("M20,3 L10,13 L12,15 L21,5 Z", "M9,14 L5,16 L3,21 H9 L11,16 Z"),
            [About] = new IconDrawing(Octagon, "M12,11 V17 M12,7 V8.5"),
            [Help] = new IconDrawing(Octagon, "M9,10 V7 H15 V11 L12,13 V14.5 M12,16.5 V18"),
            [Daily] = new IconDrawing("M12,2 L19,9 V14 L14,19 H10 L5,14 V9 Z", "M12,9 V23"),
            [Games] = new IconDrawing("M7,6 H17 L21,10 V18 H17 L14,15 H10 L7,18 H3 V10 Z", "M8,9 V13 M6,11 H10 M15,11 H17.5"),
            [Maximum] = new IconDrawing("M14,2 L5,13 H11 L9,22 L19,10 H13 Z"),
            [Keyboard] = new IconDrawing("M2,6 H22 V15 L19,18 H2 Z", "M6,10 H7.5 M10,10 H11.5 M14,10 H15.5 M18,10 H19 M7,14 H16"),
            [Cpu] = new IconDrawing("M6,6 H18 V15 L15,18 H6 Z M9,2 V6 M15,2 V6 M9,18 V22 M15,18 V22 M2,9 H6 M2,15 H6 M18,9 H22 M18,15 H22", "M10,10 H14 V14 H10 Z"),
            [Gpu] = new IconDrawing("M2,4 H4 V20 M4,6 H21 V14 L18,17 H4 M8,17 V20 H13 V17", "M10,9 H15 V14 H10 Z"),
            [Laptop] = new IconDrawing("M5,15 V5 H16 L19,8 V15 Z", "M2,19 H22"),
            [Gauge] = new IconDrawing("M5,19 L3,13 L6,7 L12,4 L18,7 L21,13 L19,19", "M11,16 L16,9"),
            [Thermometer] = new IconDrawing("M9,3 H15 V13 L18,16 V19 L15,22 H9 L6,19 V16 L9,13 Z", "M12,8 V18"),
            [Restore] = new IconDrawing("M5,4 V10 H11 M5,10 L9,6 H15 L20,11 V15 L15,20 H9 L5,16"),
            [Refresh] = new IconDrawing("M19,4 V10 H13 M19,10 L15,6 H9 L4,11 V15 L9,20 H15 L19,16"),
            [Save] = new IconDrawing("M4,4 H17 L20,7 V20 H4 Z", "M8,4 V9 H15 V4 M8,20 V14 H16 V20"),
            [Palette] = new IconDrawing("M8,3 H16 L21,8 V13 L18,15 H14 V18 L12,21 H8 L3,16 V8 Z", "M7,11 H9 M11,7 H13 M16,10 H18"),
            [Brightness] = new IconDrawing("M9,8 H15 L16,9 V15 L15,16 H9 L8,15 V9 Z", "M12,2 V5 M12,19 V22 M2,12 H5 M19,12 H22 M5,5 L7,7 M17,17 L19,19 M19,5 L17,7 M5,19 L7,17"),
            [Folder] = new IconDrawing("M3,5 H9 L11,8 H21 V16 L18,19 H3 Z", "M3,12 H21"),
            [Power] = new IconDrawing("M7,6 L4,10 V15 L8,20 H16 L20,15 V10 L17,6", "M12,2 V12"),
            [Document] = new IconDrawing("M5,3 H14 L19,8 V21 H5 Z", "M9,12 H15 M9,16 H15")
        };

        /// <summary>Null when the theme uses the icon font.</summary>
        public static IconDrawing Find(string key, DrawingStyle style)
        {
            if (common.TryGetValue(key, out IconDrawing found)) return found;
            if (style == DrawingStyle.Windows) return null;
            return (style == DrawingStyle.Cyberpunk ? cyberpunk : synthwave).TryGetValue(key, out found) || shared.TryGetValue(key, out found) ? found : null;
        }
    }
}
