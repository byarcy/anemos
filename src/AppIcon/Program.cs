using System.IO;
using System.Linq;

namespace Anemos.UI
{
    /// <summary>Runs during the build: writes the icon that goes inside Anemos.exe and AnemosStart.exe.</summary>
    internal static class Program
    {
        private static void Main(string[] args)
        {
            byte[] icon = AppIcon.ToFile();
            if (!File.Exists(args[0]) || !File.ReadAllBytes(args[0]).SequenceEqual(icon)) File.WriteAllBytes(args[0], icon);
        }
    }
}
