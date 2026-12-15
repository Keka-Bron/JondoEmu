using System;
using System.IO;
using Jondo.Unity.World.Client;

namespace Jondo.Unity.Studio.Ui
{
    internal static class StudioLanguage
    {
        internal static GameLanguage ReadDefault(string path, Action<string> report)
        {
            string? configured = null;
            try
            {
                foreach (string line in File.ReadLines(path))
                {
                    string entry = line.Trim();
                    if (entry.StartsWith('#')) continue;
                    if (entry.StartsWith("export ", StringComparison.Ordinal)) entry = entry[7..].TrimStart();
                    int separator = entry.IndexOf('=');
                    if (separator < 0 || entry[..separator].Trim() != "DEFAULT_LANG") continue;
                    configured = entry[(separator + 1)..].Trim();
                }
            }
            catch (FileNotFoundException) { return GameLanguage.Spanish; }
            catch (DirectoryNotFoundException) { return GameLanguage.Spanish; }
            catch (IOException ex)
            {
                report(Words.T("language.configUnreadable", path, ex.Message));
                return GameLanguage.Spanish;
            }
            catch (UnauthorizedAccessException ex)
            {
                report(Words.T("language.configUnreadable", path, ex.Message));
                return GameLanguage.Spanish;
            }

            if (configured == null) return GameLanguage.Spanish;
            string value;
            if (configured.StartsWith('"') || configured.StartsWith('\''))
            {
                int end = configured.IndexOf(configured[0], 1);
                string trailing = end < 0 ? "" : configured[(end + 1)..].Trim();
                if (end < 0 || (trailing.Length > 0 && !trailing.StartsWith('#')))
                {
                    report(Words.T("language.configInvalid", path));
                    return GameLanguage.Spanish;
                }
                value = configured[1..end].Trim();
            }
            else
            {
                int comment = configured.IndexOf('#');
                value = (comment < 0 ? configured : configured[..comment]).Trim();
            }

            switch (value.ToLowerInvariant())
            {
                case "es": return GameLanguage.Spanish;
                case "en": return GameLanguage.English;
                case "fr": return GameLanguage.French;
                default:
                    report(Words.T("language.configInvalid", path));
                    return GameLanguage.Spanish;
            }
        }
    }
}
