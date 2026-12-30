using System;
using System.Linq;

namespace StuffHelper.Core
{
    /// <summary>A key with its modifiers, written "Ctrl+F6". The key goes by its name in Unity's input system.</summary>
    public readonly struct Shortcut
    {
        public static readonly Shortcut Default = new Shortcut(true, false, false, "F6");

        public Shortcut(bool ctrl, bool alt, bool shift, string key) { Ctrl = ctrl; Alt = alt; Shift = shift; Key = key; }

        public bool Ctrl { get; }
        public bool Alt { get; }
        public bool Shift { get; }
        public string Key { get; }

        /// <summary>A letter or a digit alone would open the window while the player writes in the chat.</summary>
        public bool Usable => IsFunction(Key) || (IsCharacter(Key) && (Ctrl || Alt));

        public static bool IsFunction(string key)
            => key != null && key.Length > 1 && key[0] == 'F' && int.TryParse(key.Substring(1), out int number) && number is >= 1 and <= 12;

        public static bool IsCharacter(string key)
            => key != null && ((key.Length == 1 && key[0] >= 'A' && key[0] <= 'Z') ||
                               (key.Length == 6 && key.StartsWith("Digit", StringComparison.Ordinal) && char.IsDigit(key[5])));

        /// <summary>The default one when the text is not a usable shortcut.</summary>
        public static Shortcut Parse(string text)
        {
            var parts = (text ?? "").Split('+').Select(part => part.Trim()).ToArray();
            bool Has(string modifier) => parts.Take(parts.Length - 1).Contains(modifier, StringComparer.OrdinalIgnoreCase);
            string key = parts[parts.Length - 1];
            if (key.Length == 1 && char.IsDigit(key[0])) key = "Digit" + key;
            else if (key.Length < 4) key = key.ToUpperInvariant();
            var shortcut = new Shortcut(Has("Ctrl"), Has("Alt"), Has("Shift"), key);
            return shortcut.Usable ? shortcut : Default;
        }

        public override string ToString()
            => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + (Key.StartsWith("Digit", StringComparison.Ordinal) ? Key.Substring(5) : Key);
    }
}
