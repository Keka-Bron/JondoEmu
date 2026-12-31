using System;

namespace JondoFix
{
    /// <summary>
    /// The language the game is played in. The client only knows the five it has a text table for: for any
    /// other the launcher starts it in English and says the real one in <see cref="Variable"/>, with the
    /// table to read in place of the English one (<c>GameTexts.cs</c>). So a mod asks here and not the client.
    /// </summary>
    internal static class ModLanguage
    {
        internal const string Variable = "JONDO_GAME_LANGUAGE";

        /// <summary>What the client says it plays in, for one started without the launcher; JondoFix sets it.</summary>
        internal static Func<string> OfClient;

        private static string _launched;

        /// <summary>"es", "en", "fr", "de", "pt" or "ru"; never null, and "en" when nobody says.</summary>
        internal static string Code
        {
            get
            {
                _launched ??= Launched(Environment.GetEnvironmentVariable(Variable), Environment.GetCommandLineArgs());
                if (_launched.Length > 0) return _launched;
                try { return Clean(OfClient?.Invoke()) is { Length: > 0 } own ? own : "en"; }
                catch { return "en"; }
            }
        }

        /// <summary>What the launcher passed, or empty.</summary>
        internal static string Launched(string variable, string[] arguments)
        {
            if (Clean(variable) is { Length: > 0 } told) return told;
            for (int i = 0; i + 1 < arguments.Length; i++)
                if (string.Equals(arguments[i], "--langCode", StringComparison.OrdinalIgnoreCase)) return Clean(arguments[i + 1]);
            return "";
        }

        /// <summary>"pt-BR" is "pt"; what is not a code is nothing.</summary>
        private static string Clean(string code)
        {
            code = (code ?? "").Trim().Split('-', '_')[0].ToLowerInvariant();
            return code.Length is 2 or 3 ? code : "";
        }
    }
}
