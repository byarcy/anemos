using System;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Threading;
using Anemos.Config;

namespace Anemos.Hardware
{
    /// <summary>
    /// Acer's WMI interface (root\WMI, AcerGamingFunction and BatteryControl), exposed by the laptop itself.
    /// Command values are documented in docs/HARDWARE.md. Use each instance from one thread only.
    /// </summary>
    internal sealed class AcerWmi : ILaptop, IDisposable
    {
        private const ulong BothFansAuto = 0x410009;
        private const ulong BothFansCustom = 0xC30009;
        private const ulong CpuFan = 1, GpuFan = 4;
        private const ulong GraphicsSwitch = 0x02, SupportedModes = 0x0A, CurrentMode = 0x0B;

        // Function 2 of the same battery call starts a calibration that takes hours: only function 1 may ever be sent.
        private const byte MainBattery = 1, ChargeLimit = 1;

        private readonly ManagementObject acer, battery;
        private readonly InvokeMethodOptions options = new InvokeMethodOptions { Timeout = TimeSpan.FromSeconds(10) };

        public AcerWmi(bool readOnly)
        {
            ReadOnly = readOnly;
            acer = Find("AcerGamingFunction") ?? throw new InvalidOperationException("Acer's WMI interface was not found.");
            try { battery = Find("BatteryControl"); }
            catch (ManagementException) { }     // no battery limit then, but the fans must keep working
        }

        private static ManagementObject Find(string type)
        {
            using (var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM " + type))
            using (var found = searcher.Get())
                return found.Cast<ManagementObject>().FirstOrDefault();
        }

        public bool ReadOnly { get; }

        public int ReadSensor(Sensor sensor)
        {
            ulong raw = Call("GetGamingSysInfo", 1 | (ulong)sensor << 8);
            return (raw & 0xFF) != 0 ? 0 : (int)(raw >> 8 & 0xFFFF);
        }

        public FanMode ReadFanMode()
        {
            int cpu = (int)(Call("GetGamingFanBehavior", 1) >> 8 & 3);
            int gpu = (int)(Call("GetGamingFanBehavior", 8) >> 14 & 3);
            return cpu != gpu ? FanMode.Mixed : (FanMode)cpu;
        }

        public void SetBoost(int percent, bool takeControl)
        {
            if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException(nameof(percent));
            if (takeControl) Send("SetGamingFanBehavior", BothFansCustom);
            SendBoost(CpuFan, percent);
            SendBoost(GpuFan, percent);
        }

        private void SendBoost(ulong fan, int percent)
        {
            Send("SetGamingFanSpeed", (ulong)percent << 8 | fan);
            // The laptop keeps the last boost it accepted: read it back, with a second look in case it is slow.
            for (int attempt = 1; ; attempt++)
            {
                int stored = (int)(Call("GetGamingFanSpeed", fan) >> 8 & 0xFF);
                if (stored == percent) return;
                if (attempt == 2) throw new InvalidOperationException($"Fan {fan} kept a boost of {stored} % instead of {percent} %.");
                Thread.Sleep(200);
            }
        }

        public void SetAuto() => Send("SetGamingFanBehavior", BothFansAuto);

        /// <summary>It sees the modes written here, but not the ones that PredatorSense sets.</summary>
        public LaptopMode? ReadLaptopMode()
        {
            var stored = (LaptopMode)(Call("GetGamingMiscSetting", CurrentMode) >> 8 & 0xFF);
            return Enum.IsDefined(typeof(LaptopMode), stored) ? stored : (LaptopMode?)null;
        }

        /// <summary>The keyboard blinks with every write, also when the mode is already the wanted one.</summary>
        public void SetLaptopMode(LaptopMode mode)
        {
            ulong number = (ulong)mode;
            if (!Enum.IsDefined(typeof(LaptopMode), mode) || (Call("GetGamingMiscSetting", SupportedModes) >> 8 >> (int)number & 1) == 0)
                throw new InvalidOperationException($"This laptop has no {mode} mode.");
            Send("SetGamingMiscSetting", number << 8 | CurrentMode);
            ulong stored = Call("GetGamingMiscSetting", CurrentMode) >> 8 & 0xFF;
            if (stored != number) throw new InvalidOperationException($"The laptop stayed in mode {stored} instead of {mode}.");
        }

        /// <summary>It gives the mode asked for, also before the restart that applies it.</summary>
        public GraphicsMode? ReadGraphicsMode()
        {
            ulong raw = Call("GetGamingMiscSetting", GraphicsSwitch);
            if ((raw & 0xFF) != 0) throw new InvalidOperationException($"The laptop rejected the graphics mode query (status {raw & 0xFF}).");
            var stored = (GraphicsMode)(raw >> 8 & 0xFF);
            return Enum.IsDefined(typeof(GraphicsMode), stored) ? stored : (GraphicsMode?)null;
        }

        public void SetGraphicsMode(GraphicsMode mode)
        {
            if (!Enum.IsDefined(typeof(GraphicsMode), mode) || !Graphics.Tested(mode))
                throw new InvalidOperationException($"The graphics mode {mode} was not tested on this laptop.");
            Send("SetGamingMiscSetting", (ulong)mode << 8 | GraphicsSwitch);
            for (int attempt = 1; ReadGraphicsMode() != mode; attempt++)
            {
                if (attempt == 3) throw new InvalidOperationException($"The laptop did not keep the graphics mode {mode}.");
                Thread.Sleep(300);
            }
        }

        public bool? ReadBatteryLimit()
        {
            if (battery == null) return null;
            using (var result = CallBattery("GetBatteryHealthControlStatus", ("uFunctionQuery", ChargeLimit), ("uReserved", new byte[2])))
            {
                if (((byte[])result["uReturn"]).Any(code => code != 0)) throw new InvalidOperationException("The laptop rejected the battery query.");
                if (((byte)result["uFunctionList"] & ChargeLimit) == 0) return null;
                byte status = ((byte[])result["uFunctionStatus"])[0];
                if (status > 1) throw new InvalidOperationException($"Unknown battery limit status {status}.");
                return status == 1;
            }
        }

        public void SetBatteryLimit(bool on)
        {
            if (ReadOnly) throw new InvalidOperationException("Read-only session: hardware writes are blocked.");
            if (ReadBatteryLimit() == null) throw new InvalidOperationException("This laptop has no battery charge limit.");
            using (var result = CallBattery("SetBatteryHealthControl", ("uFunctionMask", ChargeLimit), ("uFunctionStatus", (byte)(on ? 1 : 0)), ("uReservedIn", new byte[5])))
            {
                ushort code = (ushort)result["uReturn"];
                if (code != 0) throw new InvalidOperationException($"The laptop rejected the battery limit (code {code}).");
            }
            for (int attempt = 1; ReadBatteryLimit() != on; attempt++)
            {
                if (attempt == 3) throw new InvalidOperationException("The laptop did not keep the battery limit.");
                Thread.Sleep(300);
            }
        }

        private ManagementBaseObject CallBattery(string method, params (string Name, object Value)[] inputs)
        {
            using (var arguments = battery.GetMethodParameters(method))
            {
                arguments["uBatteryNo"] = MainBattery;
                foreach (var input in inputs) arguments[input.Name] = input.Value;
                return battery.InvokeMethod(method, arguments, options);
            }
        }

        /// <summary>Raw read for the probe. Only methods that read are accepted.</summary>
        public ulong ReadRaw(string method, ulong input)
        {
            if (!method.StartsWith("Get", StringComparison.Ordinal)) throw new ArgumentException("Not a read method.", nameof(method));
            return Call(method, input);
        }

        private void Send(string method, ulong input)
        {
            if (ReadOnly) throw new InvalidOperationException("Read-only session: hardware writes are blocked.");
            ulong status = Call(method, input) & 0xFF;
            if (status != 0) throw new InvalidOperationException($"The laptop rejected {method} (status {status}).");
        }

        private ulong Call(string method, ulong input)
        {
            using (var arguments = acer.GetMethodParameters(method))
            {
                var parameter = arguments.Properties.Cast<PropertyData>().First(p => !p.Name.StartsWith("__", StringComparison.Ordinal));
                arguments[parameter.Name] = parameter.Type == CimType.UInt32 ? (uint)input : (object)input;
                using (var result = acer.InvokeMethod(method, arguments, options))
                {
                    var output = result.Properties.Cast<PropertyData>()
                        .FirstOrDefault(p => !p.Name.StartsWith("__", StringComparison.Ordinal) && p.Name != "ReturnValue");
                    if (output?.Value == null) throw new InvalidOperationException($"Acer's interface returned no data for {method}.");
                    return Convert.ToUInt64(output.Value, CultureInfo.InvariantCulture);
                }
            }
        }

        public void Dispose()
        {
            acer.Dispose();
            battery?.Dispose();
        }
    }
}
