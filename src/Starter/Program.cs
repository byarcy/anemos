using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Anemos.Starter
{
    /// <summary>
    /// The entry of Anemos in Windows' list of startup apps. Windows does not start from there a program that needs administrator rights,
    /// so this one, which needs none, only runs the scheduled task that starts Anemos.
    /// </summary>
    internal static class Program
    {
        private const string Task = "Anemos";

        private static int Main()
        {
            // Just after signing in, the Task Scheduler may not answer yet.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) Thread.Sleep(5000);
                try
                {
                    using (var run = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/run /tn \"{Task}\"")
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
