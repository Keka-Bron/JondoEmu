using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace StuffHelper.Core
{
    /// <summary>
    /// The way in and out of Dofusbook: the address of a set, opened in the player's browser, and the reading of a set
    /// the player copied from its page.
    /// </summary>
    /// <remarks>
    /// The mod never asks Dofusbook anything itself. The site refuses automated requests to its API (403) and its terms
    /// forbid collecting its data, so the player browses and copies.
    /// </remarks>
    public static class Dofusbook
    {
        public const int MaxLevel = 200, LevelMargin = 20;

        public static (int Min, int Max) LevelsAround(int level)
            => (Math.Clamp(level - LevelMargin, 1, MaxLevel), Math.Clamp(level + LevelMargin, 1, MaxLevel));

        private static readonly Regex Picture = new Regex(@"<img\b[^>]*?\salt\s*=\s*(?:""(?<n>[^""]*)""|'(?<n>[^']*)')",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex Tag = new Regex("<[^>]*>", RegexOptions.CultureInvariant);

        /// <summary>
        /// The names a copied page holds, folded, as often as it holds them. An item of a set is a picture whose text is
        /// its name, and most pages also write the names out, one per line. Whichever way names the most items is the
        /// one read, never both: the rest of a page mentions items the set does not have. A list written by hand works
        /// as well, and one whose line breaks were lost is searched for the names themselves.
        /// </summary>
        /// <param name="known">The folded names of the items that can be worn.</param>
        public static List<string> ItemNames(string html, string text, ICollection<string> known)
        {
            html ??= "";
            text ??= "";
            var ways = new[]
            {
                Named(Picture.Matches(html).Cast<Match>().Select(match => WebUtility.HtmlDecode(match.Groups["n"].Value)), known),
                Named(text.Split('\n', '\r', '\t', ';'), known),
                Named(Tag.Split(html).SelectMany(part => WebUtility.HtmlDecode(part).Split('\n', '\r')), known),
            };
            var best = ways.OrderByDescending(names => names.Distinct().Count()).First(); // The first of equals.
            return best.Count > 0 ? best : NamesWithin(text, known);
        }

        private static List<string> Named(IEnumerable<string> lines, ICollection<string> known)
            => lines.Select(Fold).Where(line => line.Length > 0 && known.Contains(line)).ToList();

        /// <summary>The names inside one long line, in its order. Single words are left out: they are too common.</summary>
        private static List<string> NamesWithin(string text, ICollection<string> known)
        {
            // A page is a few thousand characters: anything much longer is not one, and would hold the game up.
            if (text.Length > 30000) return new List<string>();
            string line = Fold(text);
            var found = new List<(int At, string Name)>();
            foreach (string name in known.Where(name => name.Contains(' ')).OrderByDescending(name => name.Length))
            {
                for (int at = line.IndexOf(name, StringComparison.Ordinal); at >= 0; at = line.IndexOf(name, at + name.Length, StringComparison.Ordinal))
                {
                    int end = at + name.Length;
                    bool whole = (at == 0 || !char.IsLetterOrDigit(line[at - 1])) && (end == line.Length || !char.IsLetterOrDigit(line[end]));
                    if (!whole) continue;
                    found.Add((at, name));
                    // Taken, so that a shorter name is not found inside it.
                    line = line.Substring(0, at) + new string('\n', name.Length) + line.Substring(end);
                }
            }
            return found.OrderBy(one => one.At).Select(one => one.Name).ToList();
        }

        private const string Accented = "àáâãäåçèéêëìíîïñòóôõöùúûüýÿ", Plain = "aaaaaaceeeeiiiinooooouuuuyy";

        /// <summary>Without accents, case or doubled spaces, and with one kind of apostrophe.</summary>
        /// <remarks>By hand: the client runs without cultures, where .NET neither decomposes nor lowers accented letters.</remarks>
        public static string Fold(string text)
        {
            var folded = new StringBuilder(text.Length);
            foreach (char letter in text.Replace("œ", "oe").Replace("Œ", "oe"))
            {
                if (letter is >= '\u0300' and <= '\u036F' || CharUnicodeInfo.GetUnicodeCategory(letter) == UnicodeCategory.Format) continue;
                if (char.IsWhiteSpace(letter))
                {
                    if (folded.Length > 0 && folded[folded.Length - 1] != ' ') folded.Append(' ');
                    continue;
                }
                char c = letter is >= 'À' and <= 'Þ' and not '×' ? (char)(letter + 32) : char.ToLowerInvariant(letter);
                int accent = Accented.IndexOf(c);
                folded.Append(accent >= 0 ? Plain[accent] : c == '’' ? '\'' : c);
            }
            return folded.ToString().Trim();
        }

        private static readonly Regex ShortLink = new Regex(@"https://d-bk\.net/[\w/-]+", RegexOptions.CultureInvariant);
        private static readonly Regex Heading = new Regex(@"^[ \t]*(\S[^\r\n]{0,79}?)[ \t]*\r?\n\d+\s+PdV\b", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>The short link a copied page gives to share its set, or null.</summary>
        public static string LinkIn(string text)
        {
            var link = ShortLink.Match(text ?? "");
            return link.Success ? link.Value : null;
        }

        /// <summary>The set's title in a copied page: the line above its life points. Empty when there is none.</summary>
        public static string TitleIn(string text)
        {
            var title = Heading.Match(text ?? "");
            return title.Success ? title.Groups[1].Value : "";
        }

        /// <summary>
        /// The page a copied fragment comes from: Windows writes it in the clipboard's header. Null unless it is
        /// Dofusbook's, since it is opened again later.
        /// </summary>
        public static string SourceOf(string clipboardHtml)
        {
            var source = Regex.Match(clipboardHtml ?? "", @"^SourceURL:(\S+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
            return source.Success && IsDofusbook(source.Groups[1].Value) ? source.Groups[1].Value : null;
        }

        private static readonly Regex Id = new Regex(@"^\d{1,12}(-[\p{L}\p{N}_-]+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex IdInAddress = new Regex(@"/equipement/([^/?#]+)", RegexOptions.CultureInvariant);

        /// <summary>
        /// The id of a set out of what the player typed: the id itself ("17922892-sadi-terre-pvm-50") or the address of
        /// its page. Null when it is neither.
        /// </summary>
        public static string StuffId(string typed)
        {
            string id = (typed ?? "").Trim();
            if (id.Contains('/'))
            {
                if (!id.Contains("://")) id = "https://" + id;
                if (!IsDofusbook(id)) return null;
                var match = IdInAddress.Match(id);
                if (!match.Success) return null;
                id = Uri.UnescapeDataString(match.Groups[1].Value);
            }
            return Id.IsMatch(id) ? id : null;
        }

        /// <summary>The page of a set out of its id, its address or its short link, or null.</summary>
        public static string PageOf(string typed)
        {
            string id = StuffId(typed);
            return id != null ? StuffUrl(id) : LinkIn(typed) is string link && link == typed.Trim() ? link : null;
        }

        public static string StuffUrl(string id)
            => "https://www.dofusbook.net/desktop/fr/equipement/" + Uri.EscapeDataString(id) + "/objets";

        public static bool IsDofusbook(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
               (uri.Host == "dofusbook.net" || uri.Host.EndsWith(".dofusbook.net", StringComparison.Ordinal) ||
                uri.Host == "d-bk.net"); // Its short links.

        /// <summary>A set's name out of its address or its id ("17922892-sadi-terre-pvm-50"), or empty.</summary>
        public static string NameOf(string url)
        {
            string id = StuffId(url);
            int dash = id == null ? -1 : id.IndexOf('-');
            string name = dash < 0 ? "" : id.Substring(dash + 1).Replace('-', ' ').Trim();
            return name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }
    }
}
