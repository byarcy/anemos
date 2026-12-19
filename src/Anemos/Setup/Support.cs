using System;
using Microsoft.Win32;

namespace Anemos.Setup
{
    /// <summary>The one laptop that Anemos may write to. Its values were only tested on this model with this processor (docs/SAFETY.md).</summary>
    internal static class Support
    {
        private const string Model = "PHN16S-71", Processor = "275HX";

        /// <summary>Why Anemos must not write to this laptop, or null when it may. It only reads.</summary>
        public static string Problem() => Problem(Probe.Model(), ProcessorName());

        internal static string Problem(string model, string processor)
        {
            if (!Has(model, Model)) return $"This laptop is '{Name(model)}', and Anemos only supports the Acer Predator {Model}.";
            if (!Has(processor, Processor)) return $"This processor is '{Name(processor)}', and Anemos only supports the Intel Core Ultra 9 {Processor}.";
            return null;
        }

        private static bool Has(string text, string wanted) => text != null && text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string Name(string text) => string.IsNullOrWhiteSpace(text) ? "unknown" : text.Trim();

        private static string ProcessorName()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) return key?.GetValue("ProcessorNameString") as string;
        }
    }
}
