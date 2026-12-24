using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace Anemos.Setup
{
    /// <summary>
    /// Anemos has administrator rights, so it must not work from a folder where any program can write, such as Downloads: another program could replace its
    /// file while it is open, or put a library next to it. There it only copies itself to a folder of the administrators, runs that copy, and removes it at the end.
    /// </summary>
    internal static class SafeCopy
    {
        private const string Prefix = "copy-";

        private static string ThisFile => Assembly.GetExecutingAssembly().Location;

        /// <summary>This is the installed copy or one that was made here, so only administrators can change its folder.</summary>
        public static bool IsThis => Installer.IsInstalledCopy || IsIn(Log.Folder, ThisFile, SafeFolder.Administrators);

        internal static bool IsIn(string root, string file, SecurityIdentifier owner)
        {
            string folder = Path.GetDirectoryName(file);
            return string.Equals(Path.GetDirectoryName(folder), root, StringComparison.OrdinalIgnoreCase) && SafeFolder.IsSafe(root, owner) && SafeFolder.IsSafe(folder, owner);
        }

        /// <summary>Runs a safe copy with the same options and returns its exit code. The data folder must be ready.</summary>
        public static int Run(string[] options)
        {
            try { return Run(Log.Folder, ThisFile, options, SafeFolder.Administrators); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is Win32Exception)
            {
                Log.Write($"The copy of Anemos did not start: {error}");
                MessageBox.Show("Anemos could not start: " + error.Message, "Anemos", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        internal static int Run(string root, string file, string[] options, SecurityIdentifier owner)
        {
            // Left by a restart of Windows. A newer one may be starting now.
            foreach (string old in Directory.GetDirectories(root, Prefix + "*"))
                if (Directory.GetCreationTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Remove(old, 1);

            string folder = Path.Combine(root, Prefix + Guid.NewGuid().ToString("N"));
            SafeFolder.Prepare(folder, SafeFolder.Users, owner);
            try
            {
                string copy = Path.Combine(folder, "Anemos.exe");
                File.WriteAllBytes(copy, File.ReadAllBytes(file));
                // The current folder is the one of the download, and Windows also looks for libraries there.
                using (var process = Process.Start(new ProcessStartInfo(copy, Join(options)) { UseShellExecute = false, WorkingDirectory = folder }))
                {
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            finally { Remove(folder, 10); }
        }

        /// <summary>No option of Anemos has quotes or ends in a backslash.</summary>
        internal static string Join(string[] options) => string.Join(" ", options.Select(option => $"\"{option.Replace("\"", "").TrimEnd('\\')}\""));

        private static void Remove(string folder, int tries)
        {
            for (int i = 0; i < tries; i++)
            {
                if (i > 0) Thread.Sleep(200);       // Windows or an antivirus may still have the file
                try { Directory.Delete(folder, true); return; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
