using System;
using System.Text;

namespace Anemos.Config
{
    /// <summary>A copy of every value of a mode, kept under a name. It belongs to no mode, and it changes nothing until the user saves it in one.</summary>
    public sealed class Profile
    {
        public const int MaxName = 24, MaxCount = 20;

        public string Name { get; }

        public ModeSettings Values { get; }

        public Profile(string name, ModeSettings values)
        {
            Name = CleanName(name);
            Values = Ranges.Clamp(values);
        }

        /// <summary>One line without spaces at its ends, or "" when nothing is left.</summary>
        public static string CleanName(string name)
        {
            var clean = new StringBuilder();
            foreach (char c in name ?? "")
            {
                bool space = char.IsWhiteSpace(c) || char.IsControl(c);
                if (!space) clean.Append(c);
                else if (clean.Length > 0 && clean[clean.Length - 1] != ' ') clean.Append(' ');
            }
            if (clean.Length > MaxName) clean.Length = char.IsHighSurrogate(clean[MaxName - 1]) ? MaxName - 1 : MaxName;
            return clean.ToString().Trim();
        }

        public bool Is(string name) => string.Equals(Name, CleanName(name), StringComparison.OrdinalIgnoreCase);
    }
}