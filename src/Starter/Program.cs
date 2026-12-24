using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Anemos.Starter
{
    /// <summary>
    /// The entry of Anemos in Windows' list of startup apps. Windows does not start from there a program that needs administrator rights,
    /// so this one, which needs none, only runs the scheduled task that starts Anemos.
    /// With --key it waits for the Predator key while Anemos is closed, and then opens it. It works without administrator rights then too.
    /// </summary>
    internal static class Program
    {
        private const string LogonTask = "Anemos", OpenTask = "Anemos Open";

        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--key")
            {
                using (var key = new PredatorKey())
                {
                    if (!key.Hears) return 1;
                    Application.Run();
                }
                return Run(OpenTask);
            }
            return Run(LogonTask);
        }

        private static int Run(string task)
        {
            // Just after signing in, the Task Scheduler may not answer yet.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(5000);
                try
                {
                    using (var run = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/run /tn \"{task}\"")
                        { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        if (run.WaitForExit(10000) && run.ExitCode == 0) return 0;
                    }
                }
                catch (Exception) { }       // there is nobody to tell: the next attempt, or Anemos stays closed
            }
            return 1;
        }
    }
}
