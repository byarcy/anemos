using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Anemos.Setup;

namespace Anemos.Tests
{
    /// <summary>
    /// Other programs must not be able to change what Anemos reads or runs with administrator rights. The tests have no such rights, so the user who runs them
    /// takes the place of the administrators.
    /// </summary>
    public static class SafeFolderTests
    {
        private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User;

        /// <summary>A temporary folder with a "data" folder that this user made before Anemos, with one file.</summary>
        private sealed class Place : IDisposable
        {
            public readonly string Root = Path.Combine(Path.GetTempPath(), "anemos-safe-" + Guid.NewGuid().ToString("N"));
            public string Data => Path.Combine(Root, "data");
            public string[] Aside => Directory.GetFileSystemEntries(Root, "data.untrusted-*");

            public Place() => Directory.CreateDirectory(Root);

            public string Make(string name)
            {
                string folder = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
                var security = new DirectorySecurity();
                security.SetOwner(Me);
                Directory.SetAccessControl(folder, security);
                File.WriteAllText(Path.Combine(folder, "config.json"), "planted");
                return folder;
            }

            public void Dispose()
            {
                // Links first: only the link goes, and not the place where it goes.
                foreach (string entry in Directory.GetDirectories(Root))
                    if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) Directory.Delete(entry);
                Directory.Delete(Root, true);
            }
        }

        public static void AFolderOfSomebodyElseIsNeverUsed()
        {
            using (var place = new Place())
            {
                place.Make("data");
                Check.That(SafeFolder.IsSafe(place.Data, Me), "it belongs to this user");
                Check.That(!SafeFolder.IsSafe(place.Data, SafeFolder.Administrators), "and not to the administrators");
                // Without administrator rights the new folder cannot be made, but the old one must be gone already.
                try { SafeFolder.Prepare(place.Data, SafeFolder.Users, SafeFolder.Administrators); }
                catch (Exception) { }
                Check.That(!File.Exists(Path.Combine(place.Data, "config.json")), "the planted file is still there");
                Check.Equal("planted", File.ReadAllText(Path.Combine(place.Aside.Single(), "config.json")), "nothing is lost");
            }
        }

        public static void ALinkIsNeverFollowed()
        {
            using (var place = new Place())
            {
                string target = place.Make("target"), before = Directory.GetAccessControl(target).GetSecurityDescriptorSddlForm(AccessControlSections.All & ~AccessControlSections.Audit);
                using (var link = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{place.Data}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                    link.WaitForExit();
                Check.That(File.Exists(Path.Combine(place.Data, "config.json")), "the link works");
                Check.That(!SafeFolder.IsSafe(place.Data, Me), "a link is not safe, whoever made it");

                string aside = SafeFolder.Prepare(place.Data, SafeFolder.Users, Me);
                Check.Equal(place.Aside.Single(), aside, "the link has another name");
                Check.That(SafeFolder.IsSafe(place.Data, Me) && Directory.GetFileSystemEntries(place.Data).Length == 0, "a new and empty folder");
                Check.Equal(before, Directory.GetAccessControl(target).GetSecurityDescriptorSddlForm(AccessControlSections.All & ~AccessControlSections.Audit), "permissions of the other place");
                Check.Equal("planted", File.ReadAllText(Path.Combine(target, "config.json")), "content of the other place");
            }
        }

        public static void AFileWithTheNameOfTheFolderIsNotInTheWay()
        {
            using (var place = new Place())
            {
                File.WriteAllText(place.Data, "planted");
                Check.That(!SafeFolder.IsSafe(place.Data, Me), "a file is not a folder");
                SafeFolder.Prepare(place.Data, SafeFolder.Users, Me);
                Check.That(SafeFolder.IsSafe(place.Data, Me), "a new folder");
            }
        }

        public static void ASafeFolderKeepsItsFiles()
        {
            using (var place = new Place())
            {
                Check.That(!SafeFolder.IsSafe(place.Data, Me), "a missing folder is not safe");
                string file = Path.Combine(place.Data, "config.json");
                Check.Equal(null, SafeFolder.Prepare(place.Data, SafeFolder.Users, Me), "nothing was in the way");
                File.WriteAllText(file, "mine");
                // As in ProgramData, where every user can write.
                var open = new DirectorySecurity();
                open.AddAccessRule(new FileSystemAccessRule(SafeFolder.Users, FileSystemRights.Modify, AccessControlType.Allow));
                Directory.SetAccessControl(place.Data, open);
                Check.Equal(null, SafeFolder.Prepare(place.Data, SafeFolder.Users, Me), "the same folder again");
                Check.Equal("mine", File.ReadAllText(file), "file");
                var security = Directory.GetAccessControl(place.Data);
                var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                Check.That(security.AreAccessRulesProtected, "the permissions of the folder above do not count");
                Check.That(rules.Where(rule => rule.IdentityReference.Equals(SafeFolder.Users)).All(rule => (rule.FileSystemRights & (FileSystemRights.Write | FileSystemRights.Delete)) == 0), "the users can only read");
                Check.Equal(3, rules.Select(rule => rule.IdentityReference).Distinct().Count(), "Windows, the owner and the reader");
            }
        }

        /// <summary>With a harmless program of Windows in the place of Anemos.</summary>
        public static void TheSafeCopyRunsAndGoesAway()
        {
            using (var place = new Place())
            {
                string ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
                SafeFolder.Prepare(place.Data, SafeFolder.Users, Me);
                string old = Directory.CreateDirectory(Path.Combine(place.Data, "copy-old")).FullName, recent = Directory.CreateDirectory(Path.Combine(place.Data, "copy-recent")).FullName;
                Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-2));
                Check.Equal(0, SafeCopy.Run(place.Data, ping, new[] { "-n", "1", "127.0.0.1" }, Me), "exit code");
                Check.Equal(1, SafeCopy.Run(place.Data, ping, new[] { "-nonsense" }, Me), "exit code of an error");
                Check.Throws(() => SafeCopy.Run(place.Data, Path.Combine(place.Root, "missing.exe"), new string[0], Me), "a missing file");
                Check.Equal(recent, Directory.GetFileSystemEntries(place.Data).Single(), "what is left");
            }
        }

        public static void OnlyACopyInTheDataFolderIsSafe()
        {
            using (var place = new Place())
            {
                SafeFolder.Prepare(place.Data, SafeFolder.Users, Me);
                string copy = Path.Combine(Directory.CreateDirectory(Path.Combine(place.Data, "copy-1")).FullName, "Anemos.exe");
                Check.That(SafeCopy.IsIn(place.Data, copy, Me), "a safe copy");
                Check.That(!SafeCopy.IsIn(place.Data, copy, SafeFolder.Administrators), "the same place, made by somebody else");
                Check.That(!SafeCopy.IsIn(place.Data, Path.Combine(place.Data, "Anemos.exe"), Me), "the data folder itself");
                Check.That(!SafeCopy.IsIn(place.Data, Path.Combine(place.Root, "Anemos.exe"), Me), "another folder");
                Check.That(!SafeCopy.IsIn(place.Data, @"C:\Anemos.exe", Me), "no folder");
            }
            Check.That(!SafeCopy.IsThis, "the tests run from the build folder");
            Check.Equal("\"--mode\" \"Daily\"", SafeCopy.Join(new[] { "--mode", "Daily" }), "options");
            Check.Equal("\"a b\" \"c\"", SafeCopy.Join(new[] { "a\" b", "c\\" }), "strange options");
        }

        public static void LibrariesComeOnlyFromWindows()
        {
            var program = typeof(Installer).Assembly;
            Check.Equal(DllImportSearchPath.System32, program.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths, "where Windows looks");
            var libraries = program.GetTypes().SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Select(method => method.GetCustomAttribute<DllImportAttribute>()?.Value).Where(name => name != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Check.That(libraries.Count > 5, "libraries found");
            foreach (string name in libraries)
                Check.That(name == "nvapi64.dll" || File.Exists(Path.Combine(Environment.SystemDirectory, name)), $"{name} is not a library of Windows");      // NVIDIA's driver may be missing
        }
    }
}
