using System;
using System.Runtime.InteropServices;
using Anemos.Config;
using Anemos.Hardware;

namespace Anemos.Control
{
    /// <summary>
    /// The laptop's graphics mode (Optimus, Automatic or NVIDIA only), which changes at the next start of Windows. Only when the user chooses one:
    /// Anemos never keeps or restores it. Everything runs on the control thread.
    /// </summary>
    internal sealed class GraphicsControl
    {
        private readonly Func<ILaptop> laptop;
        private readonly Settings settings;
        private readonly Action save;
        private readonly Func<DateTime> bootTime;
        private readonly bool readOnly;
        private readonly Action<string> log, notice;

        /// <param name="laptop">The laptop is opened later, on the control thread.</param>
        /// <param name="settings">Locked while it is read or changed, because the window reads it too.</param>
        /// <param name="bootTime">When Windows started, in UTC, or null for the real one.</param>
        public GraphicsControl(Func<ILaptop> laptop, Settings settings, Action save, Func<DateTime> bootTime, bool readOnly, Action<string> log, Action<string> notice)
        {
            this.laptop = laptop;
            this.settings = settings;
            this.save = save;
            this.bootTime = bootTime ?? BootTime;
            this.readOnly = readOnly;
            this.log = log;
            this.notice = notice;
        }

        /// <summary>The mode for the next start of Windows, or null when it is not known.</summary>
        public GraphicsMode? Next { get; private set; }

        /// <summary>The mode in use since this start of Windows, or null when it is not known.</summary>
        public GraphicsMode? InUse { get; private set; }

        /// <summary>Asks for a mode at the next start of Windows.</summary>
        public void Choose(GraphicsMode wanted)
        {
            if (readOnly) return;
            if (!Hardware.Graphics.Tested(wanted)) { log($"The GPU mode {wanted} was not tested on this laptop, so it is not written."); return; }
            Read();
            if (Next == wanted) return;
            try
            {
                laptop().SetGraphicsMode(wanted);
                log(wanted == InUse ? $"GPU mode back to {Hardware.Graphics.Name(wanted)}, the one in use: no restart is needed."
                    : $"GPU mode set to {Hardware.Graphics.Name(wanted)}. It takes effect when Windows restarts.");
            }
            catch (Exception error)
            {
                log($"The GPU mode could not be set to {wanted}: {error.Message}");
                notice("The GPU mode could not be changed.");
            }
            Read();
        }

        /// <summary>
        /// The laptop reports the mode asked for, also before the restart that applies it. So the first reading after each start of Windows
        /// is kept as the mode in use, also when Anemos starts again later.
        /// </summary>
        public void Read()
        {
            try
            {
                var found = laptop().ReadGraphicsMode();
                if (found != Next) log(found == null ? "The laptop gives an unknown GPU mode." : $"GPU mode for the next start of Windows: {Hardware.Graphics.Name(found.Value)}.");
                Next = found;
                DateTime boot = bootTime();
                bool newStart;
                lock (settings)
                {
                    // Two minutes of margin: the clock of Windows may be corrected after it starts.
                    newStart = !(settings.GraphicsBoot is DateTime before && Math.Abs((before - boot).TotalMinutes) < 2);
                    if (newStart && found != null) settings.SetGraphicsInUse(found.Value, boot);
                    InUse = newStart ? found : settings.GraphicsInUse;
                }
                if (newStart && found != null)
                {
                    log($"Windows started with the GPU mode {Hardware.Graphics.Name(found.Value)}.");
                    save();
                }
            }
            catch (Exception error) { log($"GPU mode: {error.Message}"); }
        }

        [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();

        /// <summary>When Windows started, in UTC. The count of GetTickCount64 includes the time asleep.</summary>
        internal static DateTime BootTime() => DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64());
    }
}
