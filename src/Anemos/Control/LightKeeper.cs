using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// Sends the lights apart from the control loop, so that the fans never wait for the lights and the lights never wait for the fans.
    /// While one message travels only the newest one waits: moving a slider does not build a queue.
    /// </summary>
    internal sealed class LightKeeper
    {
        private readonly object gate = new object();
        private readonly ILights chip;
        private readonly Action<string> log, trace;
        private IReadOnlyList<byte[]> next;
        private bool sending, askedByUser;
        private string why, lastError;

        /// <param name="trace">One line for each group of messages: why, and the bytes that were written.</param>
        public LightKeeper(ILights chip, Action<string> log, Action<string> trace)
        {
            this.chip = chip;
            this.log = log;
            this.trace = trace;
        }

        /// <summary>A change that the user asked for did not reach the chip.</summary>
        public event Action Failed;

        public void Send(IReadOnlyList<byte[]> reports, string reason, bool byUser)
        {
            lock (gate)
            {
                next = reports;
                why = reason;
                askedByUser |= byUser;
                if (sending) return;
                sending = true;
            }
            Task.Run(new Action(Work));
        }

        /// <summary>Messages are on their way. Newer ones may take their place.</summary>
        public bool Busy
        {
            get { lock (gate) return sending; }
        }

        /// <summary>Waits for the messages that are on their way. False when they did not end in that time.</summary>
        public bool WaitIdle(TimeSpan longest)
        {
            lock (gate) return !sending || (Monitor.Wait(gate, longest) && !sending);
        }

        private bool Outdated()
        {
            lock (gate) return next != null;
        }

        private void Work()
        {
            while (true)
            {
                IReadOnlyList<byte[]> reports;
                string reason;
                bool byUser;
                lock (gate)
                {
                    if (next == null) { sending = false; Monitor.PulseAll(gate); return; }
                    reports = next;
                    reason = why;
                    byUser = askedByUser;
                    next = null;
                    askedByUser = false;
                }

                string error = null;
                int written = 0;
                try { written = chip.Send(reports, Outdated); }
                catch (Exception problem) { error = problem.Message; }
                trace(error != null ? $"{reason}: FAILED, {error}" : $"{reason}: {string.Join(" ", reports.Take(written).Select(report => BitConverter.ToString(report)))}{(written < reports.Count ? " (the rest is left out, newer ones are waiting)" : "")}");
                if (error != lastError) log(error == null ? "Lights: working again." : $"Lights: {error}");
                lastError = error;
                if (error != null && byUser) Failed?.Invoke();
            }
        }
    }
}
