using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Anemos.Config;
using Anemos.Control;
using Anemos.UI;

namespace Anemos.Tests
{
    /// <summary>"--measure": what the window costs, with a simulated laptop and drawn by the processor as in the real program. To compare two versions. "--measure open" only opens it.</summary>
    internal static class Measure
    {
        public static int Run(bool onlyOpen)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var self = Process.GetCurrentProcess();
            double Cpu() { self.Refresh(); return self.TotalProcessorTime.TotalMilliseconds; }
            double Spent(Action action) { double before = Cpu(); action(); return Cpu() - before; }

            using (var manager = new ModeManager(() => new FakeLaptop(), new FakePower(), new FakeLights(), () => 50, new Settings(), s => { }, text => { }, null))
            {
                MainWindow window = null;
                var clock = Stopwatch.StartNew();
                double seen = 0;
                double making = Spent(() =>
                {
                    window = new MainWindow(manager, FakeScreen.Manager()) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, ShowInTaskbar = false };
                    Screenshot.Wait(1);         // the real program makes its window when it starts, and opens it later
                });
                double made = clock.Elapsed.TotalMilliseconds - 1000;
                clock.Restart();
                double open = Spent(() =>
                {
                    window.ContentRendered += (sender, e) => seen = clock.Elapsed.TotalMilliseconds;
                    window.Show();
                    Screenshot.Wait(1.5);
                });
                if (onlyOpen)
                {
                    Console.WriteLine($"made in {made:0} ms, processor {making:0} ms | first picture {seen:0} ms after opening, processor {open:0} ms");
                    window.Quitting = true;
                    window.Close();
                    return 0;
                }
                var pages = (TabControl)window.FindName("Pages");
                Snapshot Now(int i) => new Snapshot
                {
                    Mode = ModeId.Daily, Settings = ModeSettings.Default(ModeId.Daily), ShownCpu = 60 + i % 7, ShownGpu = 50 + i % 3, Boost = 5, Fans = FanState.Holding, Power = PowerState.Applied,
                    Reading = new Reading { Cpu = 60 + i % 7, Gpu = 50 + i % 3, Chassis = 47, CpuFan = 2500 + 40 * (i % 5), GpuFan = 2450 + 40 * (i % 4) }
                };
                window.Update(Now(0));
                Screenshot.Wait(1);
                double idle = Spent(() => Screenshot.Wait(6));
                const int updates = 100;
                double home = Spent(() => { for (int i = 1; i <= updates; i++) { window.Update(Now(i)); Screenshot.Wait(0.06); } });
                const int rounds = 3;
                double tabs = Spent(() => { for (int i = 0; i < rounds; i++) foreach (var tab in pages.Items) { pages.SelectedItem = tab; Screenshot.Wait(0.15); } });
                pages.SelectedIndex = 0;
                Screenshot.Wait(0.3);
                var themes = new[] { ThemeChoice.Cyberpunk, ThemeChoice.Light, ThemeChoice.Dark, ThemeChoice.Synthwave };
                double paint = Spent(() => { for (int i = 0; i < rounds; i++) foreach (var theme in themes) { Look.Use(theme); Screenshot.Wait(0.15); } });
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                self.Refresh();
                Console.WriteLine($"make {making:0} ms | open {open:0} ms | update {home / updates:0.0} ms | tab {tabs / rounds / pages.Items.Count:0} ms | theme {paint / rounds / themes.Length:0} ms | 6 s without changes {idle:0} ms | memory {self.PrivateMemorySize64 / 1048576.0:0} MB, managed {GC.GetTotalMemory(false) / 1048576.0:0.0} MB");
                window.Quitting = true;
                window.Close();
            }
            return 0;
        }
    }
}
