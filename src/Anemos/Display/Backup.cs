using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Anemos.Display
{
    /// <summary>
    /// Saves what the registry had before a change as a .reg file, which Windows can restore with a double click and without this program.
    /// Without an override, the file deletes the key: that is the factory state.
    /// </summary>
    public static class Backup
    {
        /// <returns>Path of the .reg file.</returns>
        public static string Save(string folder, Panel panel, byte[][] present)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{panel.Gpu}");
            string text = RegFile(panel.InstanceId, present);
            File.WriteAllText(path + ".reg", text, Encoding.Unicode);
            if (File.ReadAllText(path + ".reg") != text) throw new IOException("The backup could not be read back.");
            if (panel.Edid != null) File.WriteAllBytes(path + "-edid.bin", panel.Edid);
            return path + ".reg";
        }

        internal static string RegFile(string instanceId, byte[][] present)
        {
            string key = $@"HKEY_LOCAL_MACHINE\{WindowsScreen.OverridePath(instanceId)}";
            var text = new StringBuilder("Windows Registry Editor Version 5.00\r\n\r\n").Append($"[-{key}]\r\n");
            if (present == null) return text.ToString();
            text.Append($"\r\n[{key}]\r\n");
            for (int i = 0; i < present.Length; i++)
                text.Append($"\"{i}\"=hex:{string.Join(",", present[i].Select(b => b.ToString("x2")))}\r\n");
            return text.ToString();
        }
    }
}
