using System;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// The battery charge limit (80 % or 100 %). The laptop remembers it. Anemos only writes it when the user chose one and the laptop has another,
    /// for example because another program changed it. Everything runs on the control thread.
    /// </summary>
    internal sealed class BatteryControl
    {
        private readonly Func<ILaptop> laptop;
        private readonly Settings settings;
        private readonly Action save;
        private readonly bool readOnly;
        private readonly Action<string> log, notice;

        /// <param name="laptop">The laptop is opened later, on the control thread.</param>
        /// <param name="settings">Locked while it is read or changed, because the window reads it too.</param>
        public BatteryControl(Func<ILaptop> laptop, Settings settings, Action save, bool readOnly, Action<string> log, Action<string> notice)
        {
            this.laptop = laptop;
            this.settings = settings;
            this.save = save;
            this.readOnly = readOnly;
            this.log = log;
            this.notice = notice;
        }

        /// <summary>True when the battery stops at 80 %, false at 100 %, null when it is not known or not supported.</summary>
        public bool? Limit { get; private set; }

        /// <summary>The user chose 80 % (true) or 100 % (false).</summary>
        public void Choose(bool on)
        {
            if (readOnly) return;
            lock (settings) settings.BatteryLimit = on;
            save();
            Keep(true);
        }

        /// <summary>Reads the limit, and writes the one that the user chose if the laptop has another.</summary>
        /// <param name="byUser">The user is waiting for it, so a problem is told.</param>
        public void Keep(bool byUser)
        {
            bool? wanted;
            lock (settings) wanted = settings.BatteryLimit;
            try
            {
                bool? found = laptop().ReadBatteryLimit();
                if (found != Limit) log(found == null ? "This laptop has no battery charge limit." : $"Battery charge limit: {(found.Value ? 80 : 100)} %.");
                Limit = found;
                if (found == null || wanted == null || wanted == found || readOnly) return;
                laptop().SetBatteryLimit(wanted.Value);
                Limit = wanted;
                log($"Battery charge limit set to {(wanted.Value ? 80 : 100)} %.");
            }
            catch (Exception error)
            {
                log($"Battery charge limit: {error.Message}");
                if (byUser) notice("The battery charge limit could not be changed.");
            }
        }
    }
}
