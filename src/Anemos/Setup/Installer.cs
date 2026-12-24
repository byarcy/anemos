using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using Anemos.Hardware;
using Anemos.UI;
using Microsoft.Win32;

namespace Anemos.Setup
{
    /// <summary>
    /// Copies the app to Program Files. Windows starts it at logon from its list of startup apps, through a small program that runs a
    /// scheduled task, so there is no UAC prompt. A second task opens the window from the Start menu shortcut, a third one runs the guard,
    /// and a fourth one waits for the Predator key while Anemos is closed.
    /// </summary>
    internal static class Installer
    {
        private const string LogonTask = "Anemos", OpenTask = "Anemos Open", GuardTask = "Anemos Guard", KeyTask = "Anemos Key";
        private const string NoDirect3DName = "d3d9.dll", StarterName = "AnemosStart.exe", LicenseName = "PresentMon-LICENSE.txt";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Anemos";

        internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Anemos");
        private static readonly string Executable = Path.Combine(Folder, "Anemos.exe");
        private static readonly string OldIcon = Path.Combine(Folder, "Anemos.ico");        // until v0.12; now it is inside the executable
        private static readonly string NoDirect3D = Path.Combine(Folder, NoDirect3DName);
        private static readonly string Starter = Path.Combine(Folder, StarterName);
        private static readonly string PresentMon = Path.Combine(Folder, FrameCounter.FileName);
        private static readonly string PresentMonLicense = Path.Combine(Folder, LicenseName);
        private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Anemos.lnk");

        /// <summary>The start with Windows of the installed copy.</summary>
        public static ILogonStart AtLogon => new LogonStart();

        public static bool IsInstalledCopy => string.Equals(Assembly.GetExecutingAssembly().Location, Executable, StringComparison.OrdinalIgnoreCase);

        /// <summary>For example "0.11", or null when Anemos is not installed.</summary>
        public static string InstalledVersion
        {
            get
            {
                if (!File.Exists(Executable)) return null;
                using (var key = Registry.LocalMachine.OpenSubKey(UninstallKey)) return key?.GetValue("DisplayVersion") as string;
            }
        }

        /// <summary>Another process of the installed copy: its file cannot be replaced or deleted. Versions before v0.13.4 did not take the lock.</summary>
        public static bool InstalledCopyRuns => Runs(Executable);

        internal static bool Runs(string executable)
        {
            int me;
            using (var self = Process.GetCurrentProcess()) me = self.Id;
            bool found = false;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
                using (process)
                {
                    try { found |= process.Id != me && string.Equals(process.MainModule.FileName, executable, StringComparison.OrdinalIgnoreCase); }
                    catch (Exception error) when (error is Win32Exception || error is InvalidOperationException) { }        // it ended in this moment
                }
            return found;
        }

        public static void Open() => TaskScheduler.Run(OpenTask);

        public static int Install()
        {
            string problem = Support.Problem();
            if (problem != null) return Fail(problem);
            if (!XtuWorker.Installed) return Fail("Intel XTU is not installed. Anemos needs it to change the CPU limits.");
            if (!Program.StopRunningCopy()) return Fail("The running copy of Anemos did not end. Quit it and try again.");
            try
            {
                TaskScheduler.Stop(GuardTask);      // its file could not be replaced
                EndKeyTask();

                Directory.CreateDirectory(Folder);
                FrameCounter.EndLeftOver(Folder);       // its file could not be replaced
                // Only the contents: the mark of a downloaded file would make Windows ask again when Anemos is removed.
                if (!IsInstalledCopy) File.WriteAllBytes(Executable, File.ReadAllBytes(Assembly.GetExecutingAssembly().Location));
                File.Delete(OldIcon);
                File.WriteAllBytes(NoDirect3D, NoDirect3DLibrary());
                File.WriteAllBytes(PresentMon, Resource(FrameCounter.FileName));
                File.WriteAllBytes(PresentMonLicense, Resource(LicenseName));

                var startup = new LogonStart();
                File.WriteAllBytes(Starter, Resource(StarterName));
                TaskScheduler.Register(LogonTask, TaskXml("--logon"));
                TaskScheduler.Register(OpenTask, TaskXml(""));
                TaskScheduler.Register(GuardTask, GuardXml());
                TaskScheduler.Register(KeyTask, KeyXml());
                startup.Add(Starter);
                CreateShortcut();
                SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero);      // Windows shows the new icon at once
                using (var key = Registry.LocalMachine.CreateSubKey(UninstallKey))
                {
                    key.SetValue("DisplayName", "Anemos");
                    key.SetValue("DisplayVersion", Program.Version);
                    key.SetValue("Publisher", "byarcy");
                    key.SetValue("DisplayIcon", Executable);
                    key.SetValue("InstallLocation", Folder);
                    key.SetValue("UninstallString", $"\"{Executable}\" --uninstall");
                    key.SetValue("NoModify", 1);
                    key.SetValue("NoRepair", 1);
                }
                Log.Write($"Installed v{Program.Version} in {Folder}.");
                Open();
                return 0;
            }
            catch (Exception error)
            {
                Log.Write($"ERROR during the installation: {error}");
                return Fail("The installation failed: " + error.Message);
            }
        }

        private const int AssociationsChanged = 0x08000000;

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int what, uint flags, IntPtr first, IntPtr second);

        public static int Uninstall()
        {
            if (!Program.StopRunningCopy()) return Fail("Anemos did not end. Quit it and try again.");
            try
            {
                new LogonStart().Remove();
                TaskScheduler.Stop(GuardTask);
                EndKeyTask();
                TaskScheduler.Delete(KeyTask);
                TaskScheduler.Delete(LogonTask);
                TaskScheduler.Delete(OpenTask);
                TaskScheduler.Delete(GuardTask);
                bool supported = Support.Problem() == null;
                if (supported) FansToAuto();
                new RunMark(RunMark.DefaultPath).Delete();
                // Anemos left its safe values. Without Anemos, the laptop gets its own back.
                bool factory = supported && new XtuClient(false).Apply(PowerLimits.Factory).Ok;
                FrameCounter.EndLeftOver(Folder);
                File.Delete(Shortcut);
                Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
                Log.Write("Uninstalled.");
                MessageBox.Show($"Anemos was removed and the fans are in Auto.\n\n{(factory ? "The CPU limits are those of the factory." : "The CPU limits stay until the next restart.")} Refresh rates that were added to the screen stay and work without Anemos. The configuration and the log are in {Log.Folder}.",
                    "Anemos", MessageBoxButton.OK, MessageBoxImage.Information);
                RemoveLater(Folder, Executable, NoDirect3D, Starter, PresentMon, PresentMonLicense)?.Dispose();       // the last step: the message waits for the user
                return 0;
            }
            catch (Exception error)
            {
                Log.Write($"ERROR during the removal: {error}");
                return Fail("Anemos could not be removed: " + error.Message);
            }
        }

        /// <summary>
        /// This program cannot delete its own file while it runs, so a hidden command of Windows does it afterwards. It tries once per second, because an antivirus
        /// may also have a file open for a moment. Only these files go, and the folder if nothing else is in it.
        /// </summary>
        internal static Process RemoveLater(string folder, params string[] files) =>
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                $"/c for /l %i in (1,1,20) do @if exist \"{folder}\" (ping -n 2 127.0.0.1 >nul & del /q {string.Join(" ", files.Select(file => $"\"{file}\""))} 2>nul & rmdir \"{folder}\" 2>nul)")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
            });

        /// <summary>The empty library that keeps Direct3D, and with it NVIDIA's driver, out of Anemos.</summary>
        internal static byte[] NoDirect3DLibrary() => Resource(NoDirect3DName);

        /// <summary>A file that travels inside this executable.</summary>
        internal static byte[] Resource(string name)
        {
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var copy = new MemoryStream())
            {
                resource.CopyTo(copy);
                return copy.ToArray();
            }
        }

        /// <summary>The guard only works while Anemos is open, and once after it if Anemos could not end properly. Only in an installed copy.</summary>
        public static void Watch(bool on)
        {
            try { TaskScheduler.SetEnabled(GuardTask, on); }
            catch (Exception error) { Log.Write($"The guard could not be turned {(on ? "on" : "off")}: {error.Message}"); }
        }

        /// <summary>While Anemos is closed, its starter waits for the Predator key and opens it. Windows gives the key to only one of them at a time.</summary>
        public static void WaitForKey(bool on)
        {
            try { if (on) TaskScheduler.Run(KeyTask); else TaskScheduler.Stop(KeyTask); }
            catch (Exception error) { Log.Write($"The Predator key {(on ? "cannot open Anemos while it is closed" : "could not be taken back")}: {error.Message}"); }
        }

        /// <summary>Waits until it has ended, because its file may be replaced next.</summary>
        private static void EndKeyTask()
        {
            TaskScheduler.Stop(KeyTask);
            for (int i = 0; i < 50 && Runs(Starter); i++) Thread.Sleep(100);
        }

        /// <summary>Without administrator rights, because it stays open.</summary>
        internal static string KeyXml() => TaskXml("--key", "", "IgnoreNew", "PT0S", Starter, "LeastPrivilege");

        public static void FansToAuto()
        {
            using (var laptop = new AcerWmi(false))
                if (!new Control.FanLoop(laptop, Log.Write, Thread.Sleep).RestoreAuto())
                    throw new InvalidOperationException("The fans could not be confirmed in Auto.");
        }

        private static string User => WindowsIdentity.GetCurrent().User.Value;

        /// <summary>The guard runs when the screen is unlocked and every five minutes, and ends at once. It does not wake the laptop.</summary>
        internal static string GuardXml() => TaskXml(Guard.Switch,
            "<TimeTrigger><Repetition><Interval>PT5M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition><StartBoundary>2026-01-01T00:02:00</StartBoundary><Enabled>true</Enabled></TimeTrigger>" +
            $"<SessionStateChangeTrigger><Enabled>true</Enabled><StateChange>SessionUnlock</StateChange><UserId>{User}</UserId></SessionStateChangeTrigger>", "IgnoreNew", "PT5M");

        /// <param name="instances">The second copy that the shortcut starts only tells the first one to show its window.</param>
        internal static string TaskXml(string arguments, string triggers = "", string instances = "Parallel", string timeLimit = "PT0S", string program = null, string rights = "HighestAvailable")
        {
            string user = User;
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Author>byarcy</Author><Description>Anemos: fan and power modes</Description></RegistrationInfo>
  <Triggers>{triggers}</Triggers>
  <Principals><Principal id=""Author""><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>{rights}</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>{instances}</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>{timeLimit}</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>{SecurityElement.Escape(program ?? Executable)}</Command><Arguments>{arguments}</Arguments></Exec></Actions>
</Task>";
        }

        private static void CreateShortcut()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            link.Arguments = $"/run /tn \"{OpenTask}\"";
            link.WindowStyle = 7;
            link.IconLocation = Executable + ",0";
            link.Description = "Fan and power modes";
            link.Save();
        }

        private static int Fail(string message)
        {
            Log.Write(message);
            MessageBox.Show(message, "Anemos", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
    }
}
