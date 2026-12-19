using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Media;
using Anemos.Config;

namespace Anemos.UI
{
    /// <summary>One slider of the editor.</summary>
    public sealed class EditorRow : INotifyPropertyChanged
    {
        private double value;
        private bool enabled = true;
        private string label, hint;

        public string Label
        {
            get => label;
            set { label = value; Raise(nameof(Label)); }
        }

        public string Hint
        {
            get => hint;
            set { hint = value; Raise(nameof(Hint)); }
        }
        public string Unit { get; set; }
        public double Minimum { get; set; }
        public double Maximum { get; set; }
        public double Step { get; set; } = 1;
        public DoubleCollection Ticks { get; set; } = new DoubleCollection();
        public Action<EditorRow> Changed { get; set; }
        /// <summary>Optional text for a value, instead of the number and the unit.</summary>
        public Func<int, string> Format { get; set; }

        public int Int => (int)Math.Round(value);
        public string Text => Format?.Invoke(Int) ?? $"{Int} {Unit}".TrimEnd();

        public double Value
        {
            get => value;
            set
            {
                if (Math.Abs(this.value - value) < 0.001) return;
                this.value = value;
                Raise(nameof(Value));
                Raise(nameof(Text));
                Changed?.Invoke(this);
            }
        }

        public bool Enabled
        {
            get => enabled;
            set { enabled = value; Raise(nameof(Enabled)); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>What a mode does with the GPU clock.</summary>
    public enum GpuClockChoice { None, Fixed, Automatic }

    /// <summary>Editable copy of one mode. Moving a slider moves the ones that depend on it.</summary>
    public sealed class ModeEditor
    {
        /// <summary>Where the slider stands in a mode without a limit: a moderate one.</summary>
        public const int GpuClockShown = 1500;
        private GpuClockChoice gpuChoice;
        private readonly EditorRow sustained, shortPower, window, target, limit, baseBoost, boost, gpuClock;
        private FanSetting fans;
        private bool ready;

        public ModeEditor()
        {
            sustained = Row("Sustained power", "Power that the CPU can use all the time. Lower is cooler and quieter, but slower.", "W", Ranges.MinSustained, Ranges.MaxSustained);
            shortPower = Row("Peak power", "Power that the CPU can use in short bursts, for example when a program opens.", "W", Ranges.MinShort, Ranges.MaxShort);
            window = Row("Peak duration", "Roughly how long the CPU can stay at peak power before it returns to sustained power.", "s", Ranges.Windows.First(), Ranges.Windows.Last());
            window.Ticks = new DoubleCollection(Ranges.Windows.Select(w => (double)w));
            target = Row("Target temperature", "The fans speed up when the CPU or the GPU is above this temperature.", "°C", Ranges.MinTarget, Ranges.MaxTarget);
            limit = Row("Temperature limit", $"Protection: at this temperature the CPU slows down. Always at least {Ranges.MinMargin} °C above the target.", "°C", Ranges.MinLimit, Ranges.MaxLimit);
            baseBoost = Row("Minimum extra speed", "Fan speed that this mode always adds, also when the laptop is cool. Higher is cooler but noisier. 0 % is the quietest.", "%", 0, Ranges.MaxBoost);
            boost = Row("Maximum extra speed", "Noise limit: how much speed Anemos can add to the fans. Anemos only passes it while the CPU is held at its limit, or if something gets too hot.", "%", Ranges.MinBoost, Ranges.MaxBoost);
            baseBoost.Step = boost.Step = 5;
            gpuClock = Row("Clock limit", "", "MHz", Ranges.MinGpuClock, Ranges.MaxGpuClock);
            gpuClock.Step = Ranges.GpuClockStep;
            FanRows = new[] { target, baseBoost, boost };
            CpuRows = new[] { limit, sustained, shortPower, window };
            GpuRows = new[] { gpuClock };
        }

        /// <summary>The user moved a slider.</summary>
        public event Action Edited;

        public IReadOnlyList<EditorRow> FanRows { get; }

        public IReadOnlyList<EditorRow> CpuRows { get; }

        public IReadOnlyList<EditorRow> GpuRows { get; }

        public LaptopMode Laptop { get; set; }

        public GpuClockChoice GpuChoice
        {
            get => gpuChoice;
            set
            {
                gpuChoice = value;
                gpuClock.Enabled = value != GpuClockChoice.None;
                bool automatic = value == GpuClockChoice.Automatic;
                gpuClock.Label = automatic ? "Lowest clock" : "Clock limit";
                gpuClock.Hint = automatic
                    ? "The lowest clock that the automatic limit may set. Lower holds the target temperature better, but games can get slower."
                    : "The highest clock of the graphics card in this mode. Lower is cooler and quieter in games, but slower.";
            }
        }

        public FanSetting Fans
        {
            get => fans;
            set
            {
                fans = value;
                target.Enabled = baseBoost.Enabled = boost.Enabled = value == FanSetting.Target;
            }
        }

        public void Load(ModeSettings mode)
        {
            ready = false;
            sustained.Value = mode.SustainedWatts;
            shortPower.Value = mode.ShortWatts;
            window.Value = mode.WindowSeconds;
            target.Value = mode.TargetTemp;
            limit.Value = mode.ThermalLimit;
            baseBoost.Value = mode.BaseBoost;
            boost.Value = mode.MaxBoost;
            Fans = mode.Fans;
            Laptop = mode.Laptop;
            gpuClock.Value = mode.GpuClock > 0 ? mode.GpuClock : GpuClockShown;
            GpuChoice = mode.GpuClock == 0 ? GpuClockChoice.None : mode.GpuClockAuto ? GpuClockChoice.Automatic : GpuClockChoice.Fixed;
            ready = true;
        }

        public ModeSettings ToSettings() => Ranges.Clamp(new ModeSettings
        {
            SustainedWatts = sustained.Int, ShortWatts = shortPower.Int, WindowSeconds = window.Int,
            TargetTemp = target.Int, ThermalLimit = limit.Int, BaseBoost = baseBoost.Int, MaxBoost = boost.Int, Fans = Fans, Laptop = Laptop,
            GpuClock = GpuChoice == GpuClockChoice.None ? 0 : gpuClock.Int, GpuClockAuto = GpuChoice == GpuClockChoice.Automatic
        });

        private EditorRow Row(string label, string hint, string unit, double min, double max) =>
            new EditorRow { Label = label, Hint = hint, Unit = unit, Minimum = min, Maximum = max, Value = min, Changed = KeepConsistent };

        private void KeepConsistent(EditorRow changed)
        {
            if (!ready) return;
            Edited?.Invoke();
            if (changed == sustained && shortPower.Value < sustained.Value) shortPower.Value = sustained.Value;
            if (changed == shortPower && sustained.Value > shortPower.Value) sustained.Value = shortPower.Value;
            if (changed == baseBoost && boost.Value < baseBoost.Value) boost.Value = baseBoost.Value;
            if (changed == boost && baseBoost.Value > boost.Value) baseBoost.Value = boost.Value;
            if (changed == target && limit.Value < target.Value + Ranges.MinMargin) limit.Value = target.Value + Ranges.MinMargin;
            if (changed == limit && target.Value > limit.Value - Ranges.MinMargin) target.Value = limit.Value - Ranges.MinMargin;
        }
    }
}
