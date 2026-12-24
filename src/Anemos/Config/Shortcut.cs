using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace Anemos.Config
{
    /// <summary>What a shortcut changes: the view or the position of the overlay, or the Fn lock.</summary>
    public enum ShortcutUse { View, Position, FnLock }

    /// <summary>A combination of keys that works in every program, such as Ctrl+Shift+F9.</summary>
    public sealed class Shortcut
    {
        public static readonly Shortcut Default = new Shortcut(ModifierKeys.Control | ModifierKeys.Shift, Key.F9), DefaultPosition = new Shortcut(ModifierKeys.Control | ModifierKeys.Shift, Key.F10),
            DefaultFnLock = new Shortcut(ModifierKeys.None, Key.Pause);

        /// <summary>The keyboard of the laptop has no Pause key: it sends it for Fn + B (docs/HARDWARE.md). It is the only shortcut without Ctrl or Alt.</summary>
        private const string FnB = "Fn+B";

        private static readonly (ModifierKeys Key, string Name)[] Names = { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift") };

        private Shortcut(ModifierKeys modifiers, Key key)
        {
            Modifiers = modifiers;
            Key = key;
        }

        public ModifierKeys Modifiers { get; }
        public Key Key { get; }

        /// <summary>Null when the keys would take a usual command away from other programs: a function key needs Ctrl or Alt, and a letter or a digit needs two.</summary>
        public static Shortcut Create(ModifierKeys modifiers, Key key)
        {
            if (key == Key.Pause) return modifiers == ModifierKeys.None ? new Shortcut(modifiers, key) : null;
            bool function = key >= Key.F1 && key <= Key.F24, sign = key >= Key.A && key <= Key.Z || key >= Key.D0 && key <= Key.D9;
            bool main = modifiers.HasFlag(ModifierKeys.Control) || modifiers.HasFlag(ModifierKeys.Alt);
            if (!main || modifiers.HasFlag(ModifierKeys.Windows) || !function && !(sign && Names.Count(name => modifiers.HasFlag(name.Key)) >= 2)) return null;
            return modifiers == ModifierKeys.Alt && key == Key.F4 ? null : new Shortcut(modifiers, key);
        }

        /// <summary>The name of each key, in order.</summary>
        public IEnumerable<string> Parts => Key == Key.Pause ? FnB.Split('+') : Names.Where(name => Modifiers.HasFlag(name.Key)).Select(name => name.Name)
            .Concat(new[] { Key >= Key.D0 && Key <= Key.D9 ? Key.ToString().Substring(1) : Key.ToString() });

        public override string ToString() => string.Join("+", Parts);

        /// <summary>Null when the text is not a shortcut that Anemos accepts.</summary>
        public static Shortcut Parse(string text)
        {
            if (text == FnB) return Create(ModifierKeys.None, Key.Pause);
            string[] parts = (text ?? "").Split('+');
            var modifiers = ModifierKeys.None;
            foreach (string part in parts.Take(parts.Length - 1))
            {
                var found = Names.FirstOrDefault(name => name.Name == part);
                if (found.Name == null) return null;
                modifiers |= found.Key;
            }
            string last = parts[parts.Length - 1];
            if (last.Length == 1 && char.IsDigit(last[0])) last = "D" + last;
            return Enum.TryParse(last, false, out Key key) && key.ToString() == last && key != Key.Pause ? Create(modifiers, key) : null;
        }
    }
}
