using Anemos.Config;

namespace Anemos.Hardware
{
    /// <summary>Sensor ids of GetGamingSysInfo.</summary>
    public enum Sensor { CpuTemp = 1, CpuFan = 2, ChassisTemp = 3, GpuFan = 6, GpuTemp = 10 }

    public enum FanMode { Unknown = 0, Auto = 1, Max = 2, Custom = 3, Mixed = 4 }

    /// <summary>Values of the graphics switch, GetGamingMiscSetting(0x02). A change takes effect when Windows restarts.</summary>
    public enum GraphicsMode { Optimus = 1, NvidiaOnly = 2, Automatic = 3 }

    public static class Graphics
    {
        /// <summary>Only the modes whose write was tested on this laptop (docs/HARDWARE.md) may be written.</summary>
        public static bool Tested(GraphicsMode mode) => mode == GraphicsMode.Optimus || mode == GraphicsMode.NvidiaOnly || mode == GraphicsMode.Automatic;

        public static string Name(GraphicsMode mode) => mode == GraphicsMode.NvidiaOnly ? "NVIDIA only" : mode.ToString();
    }

    /// <summary>The laptop's own fan and sensor interface. Tests replace it with a simulated one.</summary>
    public interface ILaptop
    {
        /// <summary>When true, every write fails before it reaches the hardware.</summary>
        bool ReadOnly { get; }

        /// <summary>Sensor value, or 0 when the laptop reports no valid one.</summary>
        int ReadSensor(Sensor sensor);

        FanMode ReadFanMode();

        /// <summary>Adds 0-100 % to the firmware speed of both fans, and takes control of them if asked.</summary>
        void SetBoost(int percent, bool takeControl);

        /// <summary>Gives the fans back to the firmware.</summary>
        void SetAuto();

        /// <summary>The laptop's own mode now, or null when it is one that Anemos does not use.</summary>
        LaptopMode? ReadLaptopMode();

        /// <summary>Sets the laptop's own mode and checks that it kept it.</summary>
        void SetLaptopMode(LaptopMode mode);

        /// <summary>True when the battery stops charging at 80 %, false at 100 %, null when the laptop has no such limit.</summary>
        bool? ReadBatteryLimit();

        /// <summary>Turns the 80 % limit on or off and checks that the laptop kept it. The laptop remembers it by itself.</summary>
        void SetBatteryLimit(bool on);

        /// <summary>The graphics mode for the next start of Windows, or null when the laptop gives an unknown value.</summary>
        GraphicsMode? ReadGraphicsMode();

        /// <summary>Asks for a graphics mode at the next start of Windows and checks that the laptop kept it. Only tested modes.</summary>
        void SetGraphicsMode(GraphicsMode mode);
    }
}
