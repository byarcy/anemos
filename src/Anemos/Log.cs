using System;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text;
using Anemos.Setup;

namespace Anemos
{
    /// <summary>Log files with rotation: anemos.log, anemos.1.log and anemos.2.log, and the same for lights.log with the messages to the lighting chip.</summary>
    internal static class Log
    {
        private const long MaxBytes = 1024 * 1024;
        private static readonly object Gate = new object();

        public static readonly string Folder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Anemos");

        public static readonly string ActivityFolder = Path.Combine(Folder, "activity");

        private static string FileName(string name, int age) => Path.Combine(Folder, age == 0 ? $"{name}.log" : $"{name}.{age}.log");

        /// <summary>Creates the data folder so that only administrators can write to it, see SafeFolder. It throws when that is not possible.</summary>
        public static void PrepareFolder() => Prepare(Folder, SafeFolder.Users);

        /// <summary>The names of the programs in use are personal: the other users of the laptop cannot read them.</summary>
        public static void PrepareActivityFolder() => Prepare(ActivityFolder, WindowsIdentity.GetCurrent().User);

        private static void Prepare(string folder, SecurityIdentifier reader)
        {
            string aside = SafeFolder.Prepare(folder, reader, SafeFolder.Administrators);
            if (aside != null) Write($"{folder} was not made by an administrator, so Anemos does not use it. It is now {aside}.");
        }

        public static void Write(string message) => Append("anemos", "yyyy-MM-dd HH:mm:ss", message);

        /// <summary>With milliseconds, to compare them with the blinks of the keyboard.</summary>
        public static void WriteLights(string message) => Append("lights", "yyyy-MM-dd HH:mm:ss.fff", message);

        private static void Append(string name, string time, string message)
        {
            lock (Gate)
            {
                try
                {
                    var current = new FileInfo(FileName(name, 0));
                    if (current.Exists && current.Length > MaxBytes)
                    {
                        File.Delete(FileName(name, 2));
                        if (File.Exists(FileName(name, 1))) File.Move(FileName(name, 1), FileName(name, 2));
                        File.Move(FileName(name, 0), FileName(name, 1));
                    }
                    File.AppendAllText(FileName(name, 0), $"{DateTime.Now.ToString(time, CultureInfo.InvariantCulture)}  {message}{Environment.NewLine}", new UTF8Encoding(false));
                }
                catch (IOException) { }                    // a log problem must never stop the fan control
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
