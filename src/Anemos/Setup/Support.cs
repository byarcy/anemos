using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Anemos.Setup
{
    /// <summary>
    /// The one laptop that Anemos may write to. Its values were only tested on this model with this processor (docs/SAFETY.md). Both names come from the registry,
    /// where Windows writes them at each start, because WMI may not answer yet when Anemos starts.
    /// </summary>
    internal static class Support
    {
        private const string Model = "PHN16S-71", Processor = "275HX";

        /// <summary>Why Anemos must not write to this laptop, or null when it may. It only reads.</summary>
        public static string Problem() => Problem(ModelName(), ProcessorName());

        internal static string Problem(string model, string processor)
        {
            if (!Has(model, Model)) return $"This laptop is '{Name(model)}', and Anemos only supports the Acer Predator {Model}.";
            if (!Has(processor, Processor)) return $"This processor is '{Name(processor)}', and Anemos only supports the Intel Core Ultra 9 {Processor}.";
            return null;
        }

        private static bool Has(string text, string wanted) => text != null && text.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0;

        private static string Name(string text) => string.IsNullOrWhiteSpace(text) ? "unknown" : text.Trim();

        internal static string ModelName() => Read("BIOS", "SystemProductName");

        internal static string ProcessorName() => Read(@"CentralProcessor\0", "ProcessorNameString");

        /// <summary>Null when it cannot be read, and then Anemos does not write.</summary>
        private static string Read(string part, string name)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\" + part)) return key?.GetValue(name) as string;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is SecurityException)
            {
                Log.Write($"{name} could not be read: {error.Message}");
                return null;
            }
        }
    }
}
