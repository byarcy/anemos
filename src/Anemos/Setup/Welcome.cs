using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Anemos.Config;
using Anemos.Hardware;
using Anemos.UI;

namespace Anemos.Setup
{
    /// <summary>What a double click on a copy outside Program Files shows: a question that offers to install it. Nothing is installed before an answer.</summary>
    internal static class Welcome
    {
        private const string XtuPage = "https://www.intel.com/content/www/us/en/download/17881/intel-extreme-tuning-utility-intel-xtu.html";

        public enum Choice { Nothing, Install, Open, OnlyLook, GetXtu }

        internal sealed class Offer
        {
            public string Title, Text, First, Second;
            public Choice OnFirst, OnSecond;
        }

        /// <param name="problem">Why this laptop is not supported, or null.</param>
        /// <param name="installed">The installed version, or null.</param>
        internal static Offer For(string problem, bool xtu, string installed, string version)
        {
            if (problem != null)
                return new Offer
                {
                    Title = "Anemos does not support this laptop",
                    Text = problem + "\n\nYou can still look at its readings. Anemos then changes nothing and installs nothing.",
                    First = "Close", OnFirst = Choice.Nothing, Second = "Only look", OnSecond = Choice.OnlyLook
                };
            if (!xtu)
                return new Offer
                {
                    Title = "Anemos needs Intel XTU",
                    Text = "Anemos changes the CPU limits with Intel Extreme Tuning Utility, a free program of Intel. Install it, restart Windows if it asks, and open this file again.",
                    First = "Close", OnFirst = Choice.Nothing, Second = "Open Intel's page", OnSecond = Choice.GetXtu
                };
            if (installed == null)
                return new Offer
                {
                    Title = $"Install Anemos v{version}?",
                    Text = "Anemos controls the fans, the CPU limits, the lights and the screen of this laptop. It starts with Windows, which you can turn off in its About tab. " +
                        "To remove it, use \"Installed apps\" in the Windows settings.\n\nClose PredatorSense while you use it. Anemos is not made by Acer, Intel or NVIDIA, and it comes without any warranty.",
                    First = "Only look", OnFirst = Choice.OnlyLook, Second = "Install", OnSecond = Choice.Install
                };
            int order = System.Version.TryParse(installed, out var there) && System.Version.TryParse(version, out var here) ? here.CompareTo(there) : 1;
            if (order > 0)
                return new Offer
                {
                    Title = $"Update Anemos to v{version}?",
                    Text = $"v{installed} is installed. Your modes, profiles and settings stay. Anemos closes for some seconds and opens again.",
                    First = "Not now", OnFirst = Choice.Nothing, Second = "Update", OnSecond = Choice.Install
                };
            return new Offer
            {
                Title = order == 0 ? "Anemos is already installed" : "A newer Anemos is installed",
                Text = order == 0 ? $"v{installed} is installed, the same version as this file." : $"v{installed} is installed, and this file is the older v{version}.",
                First = order == 0 ? "Install again" : $"Install v{version}", OnFirst = Choice.Install, Second = "Open Anemos", OnSecond = Choice.Open
            };
        }

        internal static QuestionWindow Window(Offer offer, Action<Choice> chosen)
        {
            var window = new QuestionWindow(offer.Title, offer.Text, offer.First, offer.Second);
            window.Answered += second => chosen(second ? offer.OnSecond : offer.OnFirst);
            return window;
        }

        public static int Run()
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            Look.Use(Settings.Load(Settings.DefaultPath, Log.Write).Theme);
            var choice = Choice.Nothing;
            Window(For(Support.Problem(), XtuWorker.Installed, Installer.InstalledVersion, Program.Version), answer => choice = answer).ShowDialog();
            switch (choice)
            {
                case Choice.Install: return Install();
                case Choice.Open: Installer.Open(); return 0;
                case Choice.OnlyLook: return OnlyLook();
                // Through the desktop, so that the browser does not get the administrator rights of Anemos.
                case Choice.GetXtu: Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), XtuPage)?.Dispose(); return 0;
                default: return 0;
            }
        }

        private static Process Again(string option) =>
            Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, option) { UseShellExecute = false });

        /// <summary>It waits, because this copy of Anemos is removed when this process ends, see SafeCopy.</summary>
        private static int OnlyLook()
        {
            using (var look = Again("--read-only"))
            {
                look.WaitForExit();
                return look.ExitCode;
            }
        }

        /// <summary>The installation runs in a process of its own, so that the notice stays on the screen. It says itself what went wrong.</summary>
        private static int Install()
        {
            var notice = new NoticeWindow();
            notice.Display("Installing Anemos. It opens by itself when it is ready.", Palette.Daily, TimeSpan.FromMinutes(3));
            using (var install = Again("--install"))
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                timer.Tick += (sender, e) => { if (install.HasExited) { timer.Stop(); frame.Continue = false; } };
                timer.Start();
                Dispatcher.PushFrame(frame);
                notice.Close();
                return install.ExitCode;
            }
        }
    }
}
