using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Anemos.Config;

namespace Anemos.Hardware
{
    /// <summary>The five XTU controls this app uses, and the text format shared with the worker process.</summary>
    public sealed class PowerLimits
    {
        public const uint Sustained = 48, Short = 47, ShortEnable = 49, Window = 66, ThermalLimit = 32006;

        public static readonly uint[] Ids = { Sustained, Short, ShortEnable, Window, ThermalLimit };

        private readonly Dictionary<uint, decimal> values = new Dictionary<uint, decimal>();

        public decimal this[uint id]
        {
            get => values[id];
            set => values[id] = value;
        }

        public bool Complete => Ids.All(values.ContainsKey);

        /// <summary>
        /// What Anemos leaves when it ends: the Games that it brings, 35 / 50 W and 92 C. Cooler than the factory and fast enough to use. Never the values of the
        /// user, because one of them could be what went wrong.
        /// </summary>
        public static PowerLimits Safe => From(ModeSettings.Default(ModeId.Games), ModeSettings.Default(ModeId.Games).ThermalLimit);

        /// <summary>What this laptop has after a restart, in Acer's Balanced (docs/HARDWARE.md). Only the uninstaller sets it.</summary>
        public static PowerLimits Factory => new PowerLimits { [Sustained] = 65, [Short] = 140, [ShortEnable] = 1, [Window] = 56, [ThermalLimit] = 97 };

        public static PowerLimits From(ModeSettings mode, int thermalLimit)
        {
            var safe = Ranges.Clamp(mode);
            return new PowerLimits
            {
                [Sustained] = safe.SustainedWatts,
                [Short] = safe.ShortWatts,
                [ShortEnable] = 1,
                [Window] = safe.WindowSeconds,
                [ThermalLimit] = Ranges.Clamp(thermalLimit, Ranges.MinLimit, Ranges.MaxLimit)
            };
        }

        /// <summary>Last check before the hardware: refuses anything outside the ranges of docs/DESIGN.md.</summary>
        public void Validate()
        {
            if (!Complete) throw new ArgumentException("Incomplete power limits.");
            void Check(uint id, decimal min, decimal max)
            {
                if (values[id] < min || values[id] > max) throw new ArgumentOutOfRangeException($"XTU control {id}", values[id], $"Allowed: {min} to {max}.");
            }
            Check(Sustained, Ranges.MinSustained, Ranges.MaxSustained);
            Check(Short, Math.Max(Ranges.MinShort, values[Sustained]), Ranges.MaxShort);
            Check(ShortEnable, 1, 1);
            Check(Window, Ranges.Windows.First(), Ranges.Windows.Last());
            Check(ThermalLimit, Ranges.MinLimit, Ranges.MaxLimit);
        }

        public IEnumerable<uint> DifferentFrom(PowerLimits other) => Ids.Where(id => Math.Abs(values[id] - other[id]) > 0.5m);

        public override string ToString() =>
            string.Join(" ", values.Select(v => $"{v.Key}={v.Value.ToString(CultureInfo.InvariantCulture)}"));

        public static PowerLimits Parse(IEnumerable<string> pairs)
        {
            var result = new PowerLimits();
            foreach (string pair in pairs)
            {
                string[] parts = pair.Split('=');
                uint id = uint.Parse(parts[0], CultureInfo.InvariantCulture);
                if (parts.Length != 2 || !Ids.Contains(id)) throw new FormatException($"Unknown value '{pair}'.");
                result[id] = decimal.Parse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture);
            }
            return result;
        }

        public string Describe() =>
            $"{values[Sustained]:0.#} W sustained, {values[Short]:0.#} W short, {values[Window]:0} s window, {values[ThermalLimit]:0} °C limit";
    }
}
