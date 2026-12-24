using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace Anemos.UI
{
    /// <summary>
    /// A solid icon on a square of 24 by 24. The body is made of the shapes and the thick lines, without the cuts and without a thin groove around the
    /// detail, so the detail looks set into the metal. The pieces are joined once, the first time that the icon is drawn.
    /// </summary>
    internal sealed class IconDrawing
    {
        private const double Groove = 1.7;
        private readonly Lazy<Geometry> body, detail;

        /// <param name="wide">Width of the lines.</param>
        /// <param name="thin">Width of the cut lines.</param>
        /// <param name="fine">Width of the lines of the detail.</param>
        public IconDrawing(string solid = "", string lines = "", string cut = "", string cutLines = "", string detail = "", string detailLines = "", double wide = 2.4, double thin = 1.5, double fine = 2)
        {
            this.detail = new Lazy<Geometry>(() => Finish(Join(Shape(detail), Thick(Shape(detailLines), fine))));
            body = new Lazy<Geometry>(() =>
            {
                Geometry all = Join(Shape(solid), Thick(Shape(lines), wide)), away = Join(Shape(cut), Thick(Shape(cutLines), thin)), inner = Detail;
                if (inner != null) away = Join(away, Join(inner, Thick(inner, Groove)));
                return Finish(away == null ? all : Geometry.Combine(all, away, GeometryCombineMode.Exclude, null));
            });
        }

        public Geometry Body => body.Value;
        /// <summary>The part with a color, or null.</summary>
        public Geometry Detail => detail.Value;

        private static Geometry Shape(string text) => text == "" ? null : Geometry.Parse(text);

        private static Geometry Thick(Geometry lines, double width) =>
            lines?.GetWidenedPathGeometry(new Pen(Brushes.Black, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, 0.01, ToleranceType.Absolute);

        private static Geometry Join(Geometry a, Geometry b) => a == null ? b : b == null ? a : Geometry.Combine(a, b, GeometryCombineMode.Union, null);

        private static Geometry Finish(Geometry shape)
        {
            if (shape == null) return null;
            if (shape.CanFreeze) shape.Freeze();
            return shape;
        }
    }

    /// <summary>
    /// The icons, one set for light and dark: what changes is their metal. The key is the character of Windows' icon font with the same meaning, or a name for
    /// the icons that the font does not have.
    /// </summary>
    internal static class IconSet
    {
        public const string Home = "\uE80F", Modes = "\uE9E9", Lights = "\uEA80", Screen = "\uE7F4", Battery = "\uEBAA", Activity = "\uE9D2", Look = "\uE771", About = "\uE946",
            Daily = "\uE8BE", Games = "\uE7FC", Maximum = "\uE945", Keyboard = "\uE765", Cpu = "\uEEA1", Gpu = "\uF211", Laptop = "\uE7F8", Gauge = "\uEC4A", Thermometer = "\uE9CA",
            Restore = "\uE777", Save = "\uE74E", Palette = "\uE790", Brightness = "\uE706", Refresh = "\uE72C", Plus = "\uE710", Trash = "\uE74D", Layers = "\uE81E",
            Folder = "\uE838", Warning = "\uE7BA", Copy = "\uE8C8", Help = "\uE9CE", Memory = "\uE950", Power = "\uE7E8", Document = "\uE8A5", Plug = "\uE83E", Speaker = "\uE767",
            Fan = "fan", Predator = "Predator", CapsLock = "CapsLock", NumLock = "NumLock", Locked = "Locked", Unlocked = "Unlocked", Touchpad = "Touchpad", TouchpadOff = "TouchpadOff",
            LightBrighter = "LightBrighter", LightDimmer = "LightDimmer", Microphone = "Microphone", MicrophoneOff = "MicrophoneOff", FnLock = "FnLock";

        private const string Pad = "M4.5,4 H19.5 Q21.5,4 21.5,6 V18 Q21.5,20 19.5,20 H4.5 Q2.5,20 2.5,18 V6 Q2.5,4 4.5,4 Z", PadLines = "M2.5,14.5 H21.5 M12,14.5 V20";
        private const string Mic = "M8.5,5.5 A3.5,3.5 0 0 1 15.5,5.5 V11 A3.5,3.5 0 0 1 8.5,11 Z", MicLines = "M5,11 A7,7 0 0 0 19,11 M12,18 V21.4 M8.2,21.4 H15.8";
        private const string Key = "M5.5,3 H18.5 Q21,3 21,5.5 V18.5 Q21,21 18.5,21 H5.5 Q3,21 3,18.5 V5.5 Q3,3 5.5,3 Z";
        private const string Disc = "M2.3,12 A9.7,9.7 0 1 1 21.7,12 A9.7,9.7 0 1 1 2.3,12 Z", DiscHole = "M5,12 A7,7 0 1 1 19,12 A7,7 0 1 1 5,12 Z";
        private const string Bar = "M3,6 H21 Q23,6 23,8 V16 Q23,18 21,18 H3 Q1,18 1,16 V8 Q1,6 3,6 Z", Rise = "M6.8,18.8 A5.2,5.2 0 0 1 17.2,18.8 Z M3,20 H21 Q22,20 22,21 Q22,22 21,22 H3 Q2,22 2,21 Q2,20 3,20 Z";
        private const string LockBody = "M6.2,10.5 H17.8 Q20,10.5 20,12.7 V19.8 Q20,22 17.8,22 H6.2 Q4,22 4,19.8 V12.7 Q4,10.5 6.2,10.5 Z", KeyHole = "M10.2,15 A1.8,1.8 0 1 1 13.8,15 Q13.8,16 12.9,16.5 V19 H11.1 V16.5 Q10.2,16 10.2,15 Z";

        private static readonly Dictionary<string, IconDrawing> all = new Dictionary<string, IconDrawing>
        {
            [Home] = new IconDrawing("F1 M12,2.2 L22.4,11.6 L20.6,13.6 L19.4,12.5 V20 Q19.4,21.4 18,21.4 H6 Q4.6,21.4 4.6,20 V12.5 L3.4,13.6 L1.6,11.6 Z M16.2,3.2 H19 V9 L16.2,6.6 Z", detail: "M9.6,21.4 V16 Q9.6,13.6 12,13.6 Q14.4,13.6 14.4,16 V21.4 Z"),
            [Modes] = new IconDrawing(lines: "M3,7 H21 M3,17 H21", detail: "M5.6,7 A3.2,3.2 0 1 1 12,7 A3.2,3.2 0 1 1 5.6,7 Z M12.2,17 A3.2,3.2 0 1 1 18.6,17 A3.2,3.2 0 1 1 12.2,17 Z", wide: 2.6),
            [Lights] = new IconDrawing("M12,1.6 A7,7 0 0 1 16.2,14.2 Q15.2,15.2 15.2,16.4 H8.8 Q8.8,15.2 7.8,14.2 A7,7 0 0 1 12,1.6 Z M9,17.6 H15 V19.4 H9 Z M9.6,20.6 H14.4 Q14.2,22.6 12,22.6 Q9.8,22.6 9.6,20.6 Z", detailLines: "M9.7,8 L11,11 L13,7.6 L14.3,10.6", fine: 1.5),
            [Screen] = new IconDrawing("M3.8,2.8 H20.2 Q22.4,2.8 22.4,5 V15.4 Q22.4,17.6 20.2,17.6 H14.2 V19.4 H16.4 Q17.6,19.4 17.6,21.4 H6.4 Q6.4,19.4 7.6,19.4 H9.8 V17.6 H3.8 Q1.6,17.6 1.6,15.4 V5 Q1.6,2.8 3.8,2.8 Z", detail: "M4.4,5.4 H19.6 V15 H4.4 Z"),
            [Battery] = new IconDrawing("M4,6 H18 Q20.2,6 20.2,8.2 V15.8 Q20.2,18 18,18 H4 Q1.8,18 1.8,15.8 V8.2 Q1.8,6 4,6 Z M21.2,9.8 Q23,9.8 23,12 Q23,14.2 21.2,14.2 Z", cut: "M3.9,8 H18.1 V16 H3.9 Z", detail: "M5.2,9.4 H8.2 V14.6 H5.2 Z M9.6,9.4 H12.6 V14.6 H9.6 Z M14,9.4 H17 V14.6 H14 Z"),
            [Activity] = new IconDrawing(lines: "M3.2,3 V20.8 H21.4", detailLines: "M7.2,15.6 L11,10 L14,13 L20.6,5", fine: 2.4),
            [Look] = new IconDrawing("M21.6,2.4 Q22.8,3.6 21.7,5.1 L15.2,13.4 L10.6,8.8 L18.9,2.3 Q20.4,1.2 21.6,2.4 Z M9.7,9.7 L14.3,14.3 L12.8,15.9 Q11.4,13 8.1,11.2 Z", detail: "M7,12.4 Q11.6,14 11.4,17.4 Q10.8,22 2.6,21.8 Q4.6,20.2 4.2,17 Q4,12.8 7,12.4 Z"),
            [About] = new IconDrawing(Disc, cut: DiscHole, detail: "M10.7,10.6 H13.3 V17 H10.7 Z M10.5,7.8 A1.5,1.5 0 1 1 13.5,7.8 A1.5,1.5 0 1 1 10.5,7.8 Z"),
            [Help] = new IconDrawing(Disc, cut: DiscHole, detail: "M10.8,16.4 A1.2,1.2 0 1 1 13.2,16.4 A1.2,1.2 0 1 1 10.8,16.4 Z", detailLines: "M9.6,9.6 A2.5,2.5 0 1 1 13,11.9 Q12,12.4 12,13.4"),
            [Daily] = new IconDrawing("M21,2.6 Q22.4,13 17,17.4 Q11.8,21 7.2,17 Q3,12 7.8,7.2 Q12.4,3 21,2.6 Z", "M3.4,21.4 L7.6,16.8", cutLines: "M7.4,16.8 L16,8", wide: 2.2, thin: 1.2),
            [Games] = new IconDrawing("M7.6,5.4 H16.4 Q20.4,5.4 21.6,10.8 L22.8,16 Q23.4,19.6 20.6,19.6 Q18.9,19.6 17.6,18 L15.8,15.6 H8.2 L6.4,18 Q5.1,19.6 3.4,19.6 Q0.6,19.6 1.2,16 L2.4,10.8 Q3.6,5.4 7.6,5.4 Z",
                cut: "M7,7.8 H9 V9.6 H10.8 V11.6 H9 V13.4 H7 V11.6 H5.2 V9.6 H7 Z M13.4,12.2 A1.3,1.3 0 1 1 16,12.2 A1.3,1.3 0 1 1 13.4,12.2 Z M16.2,9.2 A1.3,1.3 0 1 1 18.8,9.2 A1.3,1.3 0 1 1 16.2,9.2 Z"),
            [Maximum] = new IconDrawing("M14.8,1.2 L4.4,13.6 H10.8 L8.8,22.8 L19.6,9.8 H13 Z"),
            [Keyboard] = new IconDrawing("M3.6,5 H20.4 Q22.8,5 22.8,7.4 V16.6 Q22.8,19 20.4,19 H3.6 Q1.2,19 1.2,16.6 V7.4 Q1.2,5 3.6,5 Z",
                cut: "M4,7.6 H6 V9.4 H4 Z M7.5,7.6 H9.5 V9.4 H7.5 Z M11,7.6 H13 V9.4 H11 Z M14.5,7.6 H16.5 V9.4 H14.5 Z M18,7.6 H20 V9.4 H18 Z M4,11 H6 V12.8 H4 Z M7.5,11 H9.5 V12.8 H7.5 Z M11,11 H13 V12.8 H11 Z M14.5,11 H16.5 V12.8 H14.5 Z M18,11 H20 V12.8 H18 Z",
                detail: "M7.4,14.8 H16.6 V16.6 H7.4 Z"),
            [Cpu] = new IconDrawing("M7,4.8 H17 Q19.2,4.8 19.2,7 V17 Q19.2,19.2 17,19.2 H7 Q4.8,19.2 4.8,17 V7 Q4.8,4.8 7,4.8 Z",
                "M8.2,1.8 V5 M12,1.8 V5 M15.8,1.8 V5 M8.2,19 V22.2 M12,19 V22.2 M15.8,19 V22.2 M1.8,8.2 H5 M1.8,12 H5 M1.8,15.8 H5 M19,8.2 H22.2 M19,12 H22.2 M19,15.8 H22.2", detail: "M8.8,8.8 H15.2 V15.2 H8.8 Z", wide: 1.7),
            [Gpu] = new IconDrawing("M1.2,3.4 H3.6 Q4.4,3.4 4.4,4.2 V5.8 H20.6 Q22.8,5.8 22.8,8 V15 Q22.8,17.2 20.6,17.2 H14.6 V19.6 H7 V17.2 H4.4 V21.2 H2.4 V5.4 H1.2 Z", detail: "M6.6,11.5 A2.9,2.9 0 1 1 12.4,11.5 A2.9,2.9 0 1 1 6.6,11.5 Z M14.8,11.5 A2.9,2.9 0 1 1 20.6,11.5 A2.9,2.9 0 1 1 14.8,11.5 Z"),
            [Laptop] = new IconDrawing("M5.6,3.6 H18.4 Q20.4,3.6 20.4,5.6 V16 H3.6 V5.6 Q3.6,3.6 5.6,3.6 Z M1.2,17 H22.8 V18 Q22.8,20.4 20.4,20.4 H3.6 Q1.2,20.4 1.2,18 Z", detail: "M6.2,6.2 H17.8 V13.8 H6.2 Z"),
            [Gauge] = new IconDrawing(lines: "M4.8,18.4 A9.2,9.2 0 1 1 19.2,18.4", detail: "M17.2,6.8 L14.2,14.2 A2.4,2.4 0 1 1 10.7,11.6 Z", wide: 2.8),
            [Thermometer] = new IconDrawing("M8.6,5 A3.4,3.4 0 0 1 15.4,5 V12.8 A5.4,5.4 0 1 1 8.6,12.8 Z", detail: "M11.1,8 H12.9 V14.3 A2.8,2.8 0 1 1 11.1,14.3 Z"),
            [Restore] = new IconDrawing("M2.2,3.2 L3.8,11.6 L11.6,8.4 Z", "M6.4,8 A7.7,7.7 0 1 1 4.6,14.4", wide: 2.6),
            [Refresh] = new IconDrawing("M21.8,3.2 L20.2,11.6 L12.4,8.4 Z", "M17.6,8 A7.7,7.7 0 1 0 19.4,14.4", wide: 2.6),
            [Save] = new IconDrawing("M4.8,2.6 H16.6 L21.4,7.4 V19.2 Q21.4,21.4 19.2,21.4 H4.8 Q2.6,21.4 2.6,19.2 V4.8 Q2.6,2.6 4.8,2.6 Z", cut: "M7,2.6 H15.4 V8.4 H7 Z M6.4,13 H17.6 V21.4 H6.4 Z", detail: "M11.8,3.6 H13.8 V7.2 H11.8 Z M8,14.6 H16 V16 H8 Z M8,17.8 H16 V19.2 H8 Z"),
            [Palette] = new IconDrawing("M12,2.2 A9.8,9.8 0 1 0 12,21.8 Q15,21.8 14.4,18.8 Q13.8,15.8 16.8,15.8 H18.6 Q21.8,15.8 21.8,12 A9.8,9.8 0 0 0 12,2.2 Z",
                detail: "M5.3,12.6 A1.5,1.5 0 1 1 8.3,12.6 A1.5,1.5 0 1 1 5.3,12.6 Z M7.5,7.8 A1.5,1.5 0 1 1 10.5,7.8 A1.5,1.5 0 1 1 7.5,7.8 Z M12.7,6.6 A1.5,1.5 0 1 1 15.7,6.6 A1.5,1.5 0 1 1 12.7,6.6 Z M16.3,10.6 A1.5,1.5 0 1 1 19.3,10.6 A1.5,1.5 0 1 1 16.3,10.6 Z"),
            [Brightness] = new IconDrawing(lines: "M12,1.8 V4.2 M12,19.8 V22.2 M1.8,12 H4.2 M19.8,12 H22.2 M4.8,4.8 L6.5,6.5 M17.5,17.5 L19.2,19.2 M19.2,4.8 L17.5,6.5 M4.8,19.2 L6.5,17.5", detail: "M7.2,12 A4.8,4.8 0 1 1 16.8,12 A4.8,4.8 0 1 1 7.2,12 Z", wide: 2.2),
            [Plus] = new IconDrawing(lines: "M12,4.4 V19.6 M4.4,12 H19.6", wide: 3.8),
            [Trash] = new IconDrawing("M5,8.2 H19 L17.8,20 Q17.6,22.2 15.6,22.2 H8.4 Q6.4,22.2 6.2,20 Z M3.4,4.4 H8.4 V3.4 Q8.4,1.8 10,1.8 H14 Q15.6,1.8 15.6,3.4 V4.4 H20.6 Q21.4,4.4 21.4,5.6 Q21.4,6.8 20.6,6.8 H3.4 Q2.6,6.8 2.6,5.6 Q2.6,4.4 3.4,4.4 Z", cutLines: "M9.2,11 L9.6,19 M12,11 V19 M14.8,11 L14.4,19", thin: 1.2),
            [Layers] = new IconDrawing("M12,1.8 L22.6,7.6 L12,13.4 L1.4,7.6 Z M1.4,12 L4.4,10.4 L12,14.6 L19.6,10.4 L22.6,12 L12,17.8 Z", detail: "M1.4,16.4 L4.4,14.8 L12,19 L19.6,14.8 L22.6,16.4 L12,22.2 Z"),
            [Folder] = new IconDrawing("M3.4,3.8 H8.6 Q9.4,3.8 10,4.6 L11.4,6.4 H19.6 Q21.4,6.4 21.4,8.2 V9.4 H1.8 V5.4 Q1.8,3.8 3.4,3.8 Z M1.4,10.6 H22.6 L21,18.4 Q20.6,20.2 18.8,20.2 H5.2 Q3.4,20.2 3,18.4 Z", detail: "M8.6,14.4 H15.4 V16.2 H8.6 Z"),
            [Warning] = new IconDrawing("M12,1.8 Q13.2,1.8 13.8,2.9 L22.7,18.8 Q23.6,21.4 21,21.4 H3 Q0.4,21.4 1.3,18.8 L10.2,2.9 Q10.8,1.8 12,1.8 Z", cut: "M10.6,7.8 H13.4 L12.9,14.6 H11.1 Z M10.6,17.4 A1.4,1.4 0 1 1 13.4,17.4 A1.4,1.4 0 1 1 10.6,17.4 Z"),
            [Copy] = new IconDrawing("M9,6.8 H19.4 Q21.4,6.8 21.4,8.8 V20.2 Q21.4,22.2 19.4,22.2 H9 Q7,22.2 7,20.2 V8.8 Q7,6.8 9,6.8 Z M4.6,1.8 H15 Q17,1.8 17,3.8 V5.4 H8.4 Q5.6,5.4 5.6,8.2 V17.2 H4.6 Q2.6,17.2 2.6,15.2 V3.8 Q2.6,1.8 4.6,1.8 Z", detail: "M10,10.6 H18.4 V12.2 H10 Z M10,13.8 H18.4 V15.4 H10 Z M10,17 H15.6 V18.6 H10 Z"),
            [Memory] = new IconDrawing("M2.4,5.6 H21.6 Q22.6,5.6 22.6,6.6 V9 Q21,10 22.6,11.4 V15.4 H1.4 V11.4 Q3,10 1.4,9 V6.6 Q1.4,5.6 2.4,5.6 Z M2.6,16.2 H5 V18.6 H2.6 Z M6.4,16.2 H8.8 V18.6 H6.4 Z M10.8,16.2 H13.2 V18.6 H10.8 Z M15.2,16.2 H17.6 V18.6 H15.2 Z M19,16.2 H21.4 V18.6 H19 Z", detail: "M4.6,8 H7.4 V13 H4.6 Z M8.8,8 H11.6 V13 H8.8 Z M13,8 H15.8 V13 H13 Z M17.2,8 H19.4 V13 H17.2 Z"),
            [Power] = new IconDrawing(lines: "M7.4,5.8 A8.2,8.2 0 1 0 16.6,5.8", detailLines: "M12,2.4 V11.4", wide: 2.8, fine: 2.8),
            [Document] = new IconDrawing("M6.4,1.8 H14.2 L20.2,7.8 V20.2 Q20.2,22.2 18.2,22.2 H6.4 Q4.4,22.2 4.4,20.2 V3.8 Q4.4,1.8 6.4,1.8 Z", cutLines: "M13.8,2.4 V8.2 H19.6", detail: "M7.4,11.6 H17.2 V13.2 H7.4 Z M7.4,14.8 H17.2 V16.4 H7.4 Z M7.4,18 H14 V19.6 H7.4 Z", thin: 1),
            [Plug] = new IconDrawing("F1 M7.4,1.8 Q8.8,1.2 9.8,2.2 V6 H14.2 V2.2 Q15.2,1.2 16.6,1.8 V6 H18.6 V11 Q18.6,16 13.4,16.8 V22.4 H10.6 V16.8 Q5.4,16 5.4,11 V6 H7.4 Z", detail: "M12.9,7.4 L9.2,11.8 H11.4 L10.9,15 L14.8,10.4 H12.6 Z"),
            [Speaker] = new IconDrawing("M3,8.6 H6.8 L12.6,3.6 V20.4 L6.8,15.4 H3 Q1.8,15.4 1.8,14.2 V9.8 Q1.8,8.6 3,8.6 Z", detailLines: "M16,8.6 Q18.4,12 16,15.4 M19,5.8 Q23.2,12 19,18.2"),
            [Fan] = new IconDrawing("F1 M12,10.5 C7.5,9.3 6.9,1.2 12.9,0.9 C18,0.75 17.4,6.9 13.5,10.5 Z M13.3,12.75 C16.59,9.45 23.9,12.97 21.16,18.31 C18.74,22.8 13.71,19.2 12.55,14.05 Z " +
                "M10.7,12.75 C11.91,17.25 5.2,21.83 1.94,16.79 C-0.74,12.45 4.89,9.9 9.95,11.45 Z", detail: "M9.6,12 A2.4,2.4 0 1 1 14.4,12 A2.4,2.4 0 1 1 9.6,12 Z"),
            // The emblem on that key, drawn again from its shape.
            [Predator] = new IconDrawing("M3.1,1.5 L5.3,6.1 L9.2,10.1 L11.1,4.6 L11.6,5 L11.6,17.7 L9.8,20 L9,22.5 L8.1,22.5 L7.95,13.4 L5.7,10.4 L5.9,13.4 L7.2,14.9 L7.2,17.9 L3.3,14.2 Z M20.9,1.5 L18.7,6.1 L14.8,10.1 L12.9,4.6 L12.4,5 L12.4,17.7 L14.2,20 L15,22.5 L15.9,22.5 L16.05,13.4 L18.3,10.4 L18.1,13.4 L16.8,14.9 L16.8,17.9 L20.7,14.2 Z"),
            [CapsLock] = new IconDrawing("M12,2.2 L21.4,12 H16.6 V16.6 H7.4 V12 H2.6 Z M7.4,18.6 H16.6 V21.6 H7.4 Z"),
            [NumLock] = new IconDrawing(Key, cutLines: "M9.4,9.4 L12.4,7.4 V16.6 M9.4,16.6 H15.4", thin: 2),
            [Locked] = new IconDrawing(LockBody, "M8,11 V7 A4,4 0 0 1 16,7 V11", cut: KeyHole),
            [Unlocked] = new IconDrawing(LockBody, "M8,11 V6.2 A4,4 0 0 1 16,6.2 V6.8", cut: KeyHole),
            [Touchpad] = new IconDrawing(Pad, cutLines: PadLines),
            [TouchpadOff] = new IconDrawing(Pad, cutLines: PadLines, detailLines: "M4,21.8 L20,2.2"),
            [LightBrighter] = new IconDrawing(Rise, detailLines: "M12,11 V4.6 M6.4,13.4 L2.6,9.6 M17.6,13.4 L21.4,9.6", fine: 2.2),
            [LightDimmer] = new IconDrawing(Rise, detailLines: "M12,11 V9.6 M6.4,13.4 L5.4,12.4 M17.6,13.4 L18.6,12.4", fine: 2.2),
            [Microphone] = new IconDrawing(Mic, MicLines, wide: 2.2),
            [MicrophoneOff] = new IconDrawing(Mic, MicLines, detailLines: "M4,3 L20,20", wide: 2.2),
            [FnLock] = new IconDrawing(Key, cutLines: "M7.6,16.4 V7.8 H11.4 M7.6,12 H10.6 M13.4,16.4 V11 M13.4,13 A2,2 0 0 1 17,13 V16.4", thin: 1.8),
            ["Static"] = new IconDrawing(Bar),
            ["Breathing"] = new IconDrawing(Bar, detail: "M6.5,12 Q7.5,9 12,9 Q16.5,9 17.5,12 Q16.5,15 12,15 Q7.5,15 6.5,12 Z"),
            ["Neon"] = new IconDrawing("M4.6,4.4 Q6.8,4.4 6.8,6.6 V17.4 Q6.8,19.6 4.6,19.6 Q2.4,19.6 2.4,17.4 V6.6 Q2.4,4.4 4.6,4.4 Z M19.4,4.4 Q21.6,4.4 21.6,6.6 V17.4 Q21.6,19.6 19.4,19.6 Q17.2,19.6 17.2,17.4 V6.6 Q17.2,4.4 19.4,4.4 Z", detail: "M12,4.4 Q14.2,4.4 14.2,6.6 V17.4 Q14.2,19.6 12,19.6 Q9.8,19.6 9.8,17.4 V6.6 Q9.8,4.4 12,4.4 Z"),
            ["Wave"] = new IconDrawing(lines: "M2,14 C5,4 9,4 12,12 S19,20 22,10", wide: 3.2),
            ["Zoom"] = new IconDrawing(lines: "M7,4.6 H2.6 V19.4 H7 M17,4.6 H21.4 V19.4 H17", detail: "M9,9 H15 V15 H9 Z"),
            ["Meteor"] = new IconDrawing(lines: "M2,5.4 L12,10 M2,12 L10.8,13.8", detail: "M13.8,14.6 A4.2,4.2 0 1 1 22.2,14.6 A4.2,4.2 0 1 1 13.8,14.6 Z"),
            ["Twinkle"] = new IconDrawing("M8,2.6 L9.8,8.2 L15.4,10 L9.8,11.8 L8,17.4 L6.2,11.8 L0.6,10 L6.2,8.2 Z M18,12.2 L19.2,16 L23,17.2 L19.2,18.4 L18,22.2 L16.8,18.4 L13,17.2 L16.8,16 Z", detail: "M18,2.4 L18.9,5.1 L21.6,6 L18.9,6.9 L18,9.6 L17.1,6.9 L14.4,6 L17.1,5.1 Z"),
            ["Off"] = new IconDrawing(Bar, cut: "M3.2,8.2 H20.8 V15.8 H3.2 Z", detailLines: "M5.4,19.6 L18.6,4.4", fine: 2.2)
        };

        /// <summary>Their shapes are made when they are first used. This makes them all.</summary>
        public static void MakeAll()
        {
            foreach (var icon in all.Values) _ = icon.Body;
        }

        /// <summary>Null when there is no icon with that name.</summary>
        public static IconDrawing Find(string key) => key != null && all.TryGetValue(key, out IconDrawing found) ? found : null;
    }
}
