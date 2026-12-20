using System;
using Microsoft.Win32;

namespace Anemos.Setup
{
    /// <summary>Whether Windows starts Anemos when the user signs in.</summary>
    internal interface ILogonStart
    {
        /// <summary>Null when this copy is not installed.</summary>
        bool? On { get; }

        void Set(bool on);
    }

    /// <summary>
    /// The entry of Anemos in Windows' list of startup apps, the one that Task Manager and Settings show. The choice is kept only there,
    /// in the same mark that Task Manager writes, so every switch shows the same.
    /// </summary>
    internal sealed class LogonStart : ILogonStart
    {
        public const string Name = "Anemos";

        private const string Windows = @"SOFTWARE\Microsoft\Windows\CurrentVersion\";

        private readonly RegistryKey hive;
        private readonly string entries, marks;

        public LogonStart() : this(Registry.LocalMachine, Windows) { }

        /// <summary>Tests use a key of their own.</summary>
        internal LogonStart(RegistryKey hive, string folder)
        {
            this.hive = hive;
            entries = folder + "Run";
            marks = folder + @"Explorer\StartupApproved\Run";
        }

        public bool? On
        {
            get
            {
                using (var key = hive.OpenSubKey(entries))
                    if (key?.GetValue(Name) == null) return null;
                using (var key = hive.OpenSubKey(marks)) return IsOn(key?.GetValue(Name) as byte[]);
            }
        }

        /// <summary>An odd first byte means off. An entry without a mark is on.</summary>
        internal static bool IsOn(byte[] mark) => mark == null || mark.Length == 0 || (mark[0] & 1) == 0;

        public void Set(bool on)
        {
            if (On == null) throw new InvalidOperationException("Anemos is not in the list of startup apps.");
            // The rest of the mark is the time when it was turned off.
            var mark = new byte[12];
            mark[0] = (byte)(on ? 2 : 3);
            if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(mark, 4);
            using (var key = hive.CreateSubKey(marks)) key.SetValue(Name, mark, RegistryValueKind.Binary);
        }

        /// <summary>Puts the program in the list. A mark of before stays, so an update keeps the choice of the user.</summary>
        public void Add(string program)
        {
            using (var key = hive.CreateSubKey(entries)) key.SetValue(Name, $"\"{program}\"");
        }

        public void Remove()
        {
            using (var key = hive.OpenSubKey(entries, true)) key?.DeleteValue(Name, false);
            using (var key = hive.OpenSubKey(marks, true)) key?.DeleteValue(Name, false);
        }
    }
}
