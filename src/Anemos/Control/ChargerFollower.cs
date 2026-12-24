using System;
using Anemos.Config;

namespace Anemos.Control
{
    /// <summary>
    /// Daily on battery, and the earlier mode with the charger, if the user turned that on. A mode that the user chooses on battery stays.
    /// Everything runs on the control thread.
    /// </summary>
    internal sealed class ChargerFollower
    {
        private readonly Func<bool> onBattery;
        private readonly Settings settings;
        private readonly Action save;
        private readonly Func<ModeId?> mode;
        private readonly Action<ModeId> activate;
        private readonly Action<string> log, notice;

        /// <param name="settings">Locked while it is read or changed, because the window reads it too.</param>
        /// <param name="mode">The current mode, or null before the first one.</param>
        /// <param name="activate">Changes the mode. It must call <see cref="Forget"/> when the mode is another one.</param>
        public ChargerFollower(Func<bool> onBattery, Settings settings, Action save, Func<ModeId?> mode, Action<ModeId> activate, Action<string> log, Action<string> notice)
        {
            this.onBattery = onBattery;
            this.settings = settings;
            this.save = save;
            this.mode = mode;
            this.activate = activate;
            this.log = log;
            this.notice = notice;
        }

        /// <summary>The mode that returns with the charger, or null when Anemos did not change it.</summary>
        public ModeId? ModeBefore { get; private set; }

        /// <summary>Another mode, or the same one chosen by the user: nothing returns with the charger.</summary>
        public void Forget() => ModeBefore = null;

        /// <summary>Turns the option on or off. It works at once, also when the laptop already runs on battery.</summary>
        public void Choose(bool on)
        {
            lock (settings) settings.DailyOnBattery = on;
            save();
            Follow();
        }

        /// <summary>The first mode. On battery it is Daily at once, and the wanted one comes with the charger.</summary>
        public void Start(ModeId wanted)
        {
            if (First(wanted) == wanted) { activate(wanted); return; }
            log($"The laptop runs on battery: {wanted} waits for the charger.");
            activate(ModeId.Daily);
            ModeBefore = wanted;
        }

        public const string OnBattery = "Daily mode, on battery";

        /// <summary>The mode that <see cref="Start"/> would choose now.</summary>
        public ModeId First(ModeId wanted)
        {
            bool follows;
            lock (settings) follows = settings.DailyOnBattery;
            return wanted != ModeId.Daily && follows && onBattery() ? ModeId.Daily : wanted;
        }

        /// <summary>The charger was plugged in or unplugged, or the option changed.</summary>
        public void Follow()
        {
            bool wanted, battery = onBattery();
            lock (settings) wanted = settings.DailyOnBattery;
            if (wanted && battery)
            {
                ModeId? before = mode();
                if (before == null || before == ModeId.Daily) return;
                log("The laptop runs on battery.");
                activate(ModeId.Daily);
                ModeBefore = before;
                notice(OnBattery);
            }
            else if (ModeBefore != null)
            {
                ModeId back = ModeBefore.Value;
                log(battery ? "Daily on battery was turned off." : "The charger is plugged in.");
                activate(back);
                notice(ModeManager.ChangedTo(back));
            }
        }
    }
}
