using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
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

    /// <summary>Puts an icon inside a program that has none: Task Manager takes it from there.</summary>
    internal static class ProgramIcon
    {
        private const int Icon = 3, IconGroup = 14;

        public static void Put(string program, byte[] ico)
        {
            IntPtr update = BeginUpdateResource(program, false);
            if (update == IntPtr.Zero) throw new Win32Exception();
            bool done = false;
            try
            {
                int count = BitConverter.ToUInt16(ico, 4);
                var group = new List<byte>(new ArraySegment<byte>(ico, 0, 6));
                for (int i = 0; i < count; i++)
                {
                    int entry = 6 + 16 * i;
                    var picture = new byte[BitConverter.ToInt32(ico, entry + 8)];
                    Buffer.BlockCopy(ico, BitConverter.ToInt32(ico, entry + 12), picture, 0, picture.Length);
                    if (!UpdateResource(update, (IntPtr)Icon, (IntPtr)(i + 1), 0, picture, picture.Length)) throw new Win32Exception();
                    // The same entry as in an .ico file, with the number of the picture in place of its position.
                    group.AddRange(new ArraySegment<byte>(ico, entry, 12));
                    group.AddRange(BitConverter.GetBytes((ushort)(i + 1)));
                }
                if (!UpdateResource(update, (IntPtr)IconGroup, (IntPtr)1, 0, group.ToArray(), group.Count)) throw new Win32Exception();
                done = true;
            }
            finally
            {
                if (!EndUpdateResource(update, !done) && done) throw new Win32Exception();
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name, ushort language, byte[] data, int size);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EndUpdateResource(IntPtr update, bool discard);
    }
}
