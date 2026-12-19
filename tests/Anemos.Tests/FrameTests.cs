using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Anemos.Config;
using Anemos.Hardware;
using Anemos.Setup;

namespace Anemos.Tests
{
    /// <summary>The frame rate of games: the numbers, what counts as a game, and the file of PresentMon. Nothing is captured here.</summary>
    public static class FrameTests
    {
        private const string Header = "\uFEFFApplication,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,TimeInMs,MsBetweenSimulationStart,MsBetweenPresents,MsInPresentAPI";

        private static string Frame(string ms, string chain = "0x1", string program = "game.exe") => $"{program},18872,{chain},DXGI,0,512,31.2384,NA,{ms},0.33510000000000";

        private static FrameTimes Times(IEnumerable<string> lines)
        {
            var times = new FrameTimes();
            times.Add(Header);
            foreach (string line in lines) times.Add(line);
            return times;
        }

        public static void CountsTheAverageAndTheSlowestFrames()
        {
            // 396 frames of 10 ms and 4 of 25 ms: the slowest 1 % are those four.
            var times = Times(Enumerable.Range(0, 400).Select(i => Frame(i % 100 == 7 ? "25.0000" : "10.0000")));
            var rate = times.Take();
            Check.Between(rate.Average, 98.5, 98.6, "average");
            Check.Between(rate.Low, 39.9, 40.1, "slowest 1 %");
            Check.That(times.Take() == null, "every frame counts once");
        }

        public static void TooFewFramesGiveNoNumber()
        {
            Check.That(Times(Enumerable.Repeat(Frame("10.0"), 100)).Take() == null, "one second is not enough");
            Check.That(Times(new string[0]).Take() == null, "no frames");
            Check.That(new FrameTimes().Take() == null, "nothing at all");
        }

        public static void OtherLinesDoNotBreakTheNumber()
        {
            var lines = new List<string>();
            for (int i = 0; i < 200; i++)
            {
                lines.Add(Frame("20.0", "0x1", "a, strange, name.exe"));
                if (i % 4 == 0) lines.Add(Frame("3.0", "0x2"));     // a small second image
            }
            lines.AddRange(new[] { Frame("NA"), Frame("-5"), Frame("0"), Frame(""), "", "broken", "a,b,c" });
            Check.Between(Times(lines).Take().Average, 49.9, 50.1, "average");
            var other = new FrameTimes();
            other.Add("Other,Columns");
            other.Add(Frame("10.0"));
            Check.That(other.Take() == null, "another program's table");
        }

        public static void WindowsAndBrowsersAreNotGames()
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Check.That(SurroundingsReader.CanBeGame(@"D:\SteamLibrary\steamapps\common\SampleGame\SampleGame.exe"), "a game");
            foreach (string path in new[] { null, windows + @"\explorer.exe", windows.ToUpperInvariant() + @"\SystemApps\LockApp.exe", @"C:\Program Files\Google\Chrome\Application\Chrome.exe" })
                Check.That(!SurroundingsReader.CanBeGame(path), $"{path} is not a game");
        }

        public static void WithoutPresentMonItSaysSoOnce()
        {
            var messages = new List<string>();
            using (var counter = new FrameCounter(Path.Combine(Path.GetTempPath(), "anemos-nothing-here"), messages.Add))
            {
                foreach (int? process in new int?[] { null, 10, 10, 11, null, 12 }) Check.That(counter.Measure(process) == null, "no number");
            }
            Check.Equal(1, messages.Count, "messages");
        }

        /// <summary>With copies of a harmless program of Windows that take the name of PresentMon.</summary>
        public static void EndsOnlyItsOwnLeftOver()
        {
            string root = Path.Combine(Path.GetTempPath(), "anemos-frames-" + Guid.NewGuid().ToString("N"));
            Process Run(string folder)
            {
                string file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, folder)).FullName, FrameCounter.FileName);
                File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), file);
                return Process.Start(new ProcessStartInfo(file, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true });
            }
            using (Process own = Run("own"), other = Run("other"))
            {
                try
                {
                    FrameCounter.EndLeftOver(Path.Combine(root, "own"));
                    Check.That(own.WaitForExit(1000), "the one left over is still running");
                    Check.That(!other.HasExited, "the one of another program was ended");
                }
                finally
                {
                    foreach (var process in new[] { own, other }) if (!process.HasExited) { process.Kill(); process.WaitForExit(); }
                    Directory.Delete(root, true);
                }
            }
        }

        public static void CarriesTheExpectedPresentMon()
        {
            using (var hash = SHA256.Create())
                Check.Equal("809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A",
                    BitConverter.ToString(hash.ComputeHash(Installer.Resource(FrameCounter.FileName))).Replace("-", ""), "file of version 2.6.1");
            string license = System.Text.Encoding.UTF8.GetString(Installer.Resource("PresentMon-LICENSE.txt"));
            Check.That(license.Contains("Intel Corporation") && license.Contains("MIT LICENSE"), "its license and notices");
        }

        public static void TheOptionIsSaved()
        {
            Check.That(new Settings().FrameRates && Settings.FromJson("{}").FrameRates, "on at first, also after an update");
            Check.That(!Settings.FromJson(new Settings { FrameRates = false }.ToJson()).FrameRates, "off in the file");
        }
    }
}
