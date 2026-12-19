using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using Anemos.Setup;
using Choice = Anemos.Setup.Welcome.Choice;

namespace Anemos.Tests
{
    /// <summary>Which laptop is supported, and what a double click on a downloaded copy offers.</summary>
    public static class WelcomeTests
    {
        private const string Laptop = "Predator PHN16S-71", Processor = "Intel(R) Core(TM) Ultra 9 275HX";

        public static void OnlyTheTestedLaptopIsSupported()
        {
            Check.Equal(null, Support.Problem(Laptop, Processor), "the tested laptop");
            Check.Equal(null, Support.Problem("predator phn16s-71 ", "Genuine Intel Core Ultra 9 275hx"), "another way to write it");
            Check.Equal("This laptop is 'Predator PHN16-73', and Anemos only supports the Acer Predator PHN16S-71.", Support.Problem("Predator PHN16-73", Processor), "another model");
            Check.Equal("This processor is 'Intel(R) Core(TM) Ultra 7 255HX', and Anemos only supports the Intel Core Ultra 9 275HX.",
                Support.Problem(Laptop, "Intel(R) Core(TM) Ultra 7 255HX"), "another processor");
            foreach (string missing in new[] { null, "", " " })
            {
                Check.That(Support.Problem(missing, Processor).Contains("'unknown'"), "no model");
                Check.That(Support.Problem(Laptop, missing).Contains("'unknown'"), "no processor");
            }
        }

        public static void TheOfferFitsTheSituation()
        {
            void Offers(string what, Welcome.Offer offer, Choice first, Choice second, string text)
            {
                Check.Equal(first, offer.OnFirst, what + ", first button");
                Check.Equal(second, offer.OnSecond, what + ", second button");
                Check.That((offer.Title + offer.Text + offer.First + offer.Second).Contains(text), what + ": " + text);
            }
            Offers("new", Welcome.For(null, true, null, "0.12"), Choice.OnlyLook, Choice.Install, "v0.12");
            Offers("update", Welcome.For(null, true, "0.11", "0.12"), Choice.Nothing, Choice.Install, "v0.11 is installed");
            Offers("small update", Welcome.For(null, true, "0.9.2", "0.10"), Choice.Nothing, Choice.Install, "Update");
            Offers("unreadable version", Welcome.For(null, true, "?", "0.12"), Choice.Nothing, Choice.Install, "Update");
            Offers("same", Welcome.For(null, true, "0.12", "0.12"), Choice.Install, Choice.Open, "Install again");
            Offers("older file", Welcome.For(null, true, "0.12.1", "0.12"), Choice.Install, Choice.Open, "older v0.12");
            Offers("without XTU", Welcome.For(null, false, null, "0.12"), Choice.Nothing, Choice.GetXtu, "Intel XTU");
            // Another laptop is never offered an installation, whatever else it has.
            foreach (bool xtu in new[] { false, true })
                foreach (string installed in new[] { null, "0.11", "0.12", "0.13" })
                    Offers("another laptop", Welcome.For("Another one.", xtu, installed, "0.12"), Choice.Nothing, Choice.OnlyLook, "Another one.");
        }

        public static void TheWelcomeQuestionAnswers()
        {
            foreach (bool second in new[] { false, true })
            {
                var answer = Choice.Open;
                var offer = Welcome.For(null, true, null, "0.12");
                var window = Welcome.Window(offer, choice => answer = choice);
                window.Left = -5000;
                window.Show();
                Screenshot.Wait(0.3);
                Screenshot.Button(window, second ? offer.Second : offer.First).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check.Equal(second ? Choice.Install : Choice.OnlyLook, answer, "answer");
                Check.That(!window.IsVisible, "the question closed");
            }
            bool answered = false;
            var closed = Welcome.Window(Welcome.For(null, true, null, "0.12"), choice => answered = true);
            closed.Left = -5000;
            closed.Show();
            closed.Close();
            Check.That(!answered, "closing it installs nothing");
        }

        public static void ThisCopyIsNotTheInstalledOne()
        {
            Check.That(!Installer.IsInstalledCopy, "the tests run from the build folder");
            Check.That(Installer.InstalledVersion == null || Version.TryParse(Installer.InstalledVersion, out _), "installed version " + Installer.InstalledVersion);
        }
    }
}
