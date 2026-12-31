using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The languages Wakfu knows but Ankama no longer writes, translated here (content/i18n/CODE/wakfu, inside the launcher). The client's English with
    /// ours over it goes to a file of the launcher's own folder, so what is not translated is read in English and the player's copy is only read.
    /// </summary>
    internal static class WakfuTexts
    {
        /// <summary>Goes up when what is written here changes for the same texts.</summary>
        private const int Shape = 1;

        private static readonly Assembly Launcher = typeof(WakfuTexts).Assembly;
        private const string Resource = "WakfuTexts.";

        /// <summary>The codes of the languages translated here.</summary>
        public static IReadOnlyList<string> Languages { get; } =
            [.. Launcher.GetManifestResourceNames().Where(name => name.StartsWith(Resource, StringComparison.Ordinal)).Select(name => name[Resource.Length..])];

        /// <summary>Where the client finds the texts of a language, as its settings say it; null if the client brings it itself or nobody has translated it.</summary>
        public static string? For(string clientRoot, string folder, string language)
            => Languages.Contains(language) && !File.Exists(TextsOf(clientRoot, language)) ? Make(clientRoot, folder, language, Ours(language)) : null;

        /// <summary>The jar is made again only when the client or the translation is another, and written whole or not at all.</summary>
        internal static string Make(string clientRoot, string folder, string language, IReadOnlyDictionary<string, string> ours)
        {
            string english = TextsOf(clientRoot, "en");
            string name = $"i18n-{Mark(english, string.Concat(ours.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => each.Key + "\t" + each.Value + "\n")))}";
            Once(folder, $"i18n-*_{language}.jar", $"{name}_{language}.jar", zip => Translate(english, zip, language, ours));
            // The client puts the language before the «.jar» of the address.
            return AddressOf(Path.Combine(folder, name + ".jar")) + "texts";
        }

        /// <summary>A jar as Java is told where it is, whatever letters its folder has.</summary>
        internal static string AddressOf(string jar) => $"jar:{new Uri(Path.GetFullPath(jar)).AbsoluteUri.Replace("!", "%21")}!/";

        private static string TextsOf(string clientRoot, string language) => Path.Combine(clientRoot, "contents", "i18n", $"i18n_{language}.jar");

        /// <summary>Names a file by what it was made from.</summary>
        internal static string Mark(string source, string rest)
        {
            var file = new FileInfo(source);
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Shape} {file.Length} {file.LastWriteTimeUtc.Ticks} {rest}")))[..16];
        }

        internal static void Once(string folder, string kind, string name, Action<ZipArchive> write)
        {
            string wanted = Path.Combine(folder, name), draft = Path.Combine(folder, $"{name}.{Environment.ProcessId}.part");
            if (File.Exists(wanted)) return;
            Directory.CreateDirectory(folder);
            try
            {
                using (var zip = ZipFile.Open(draft, ZipArchiveMode.Create)) write(zip);
                File.Move(draft, wanted, overwrite: true);
            }
            finally
            {
                File.Delete(draft);
            }
            foreach (string old in Directory.EnumerateFiles(folder, kind).Where(file => Path.GetFileName(file) != name).ToList())
            {
                // One that a client is playing with goes the next time.
                try { File.Delete(old); }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            }
        }

        /// <summary>The client reads two files: what it shows, and the same without capitals or accents, where it searches.</summary>
        private static void Translate(string english, ZipArchive into, string language, IReadOnlyDictionary<string, string> ours)
        {
            var shown = ours.ToDictionary(each => each.Key, each => WithPlurals(each.Value));
            using var source = ZipFile.OpenRead(english);
            foreach (var (ending, texts) in new[] { ("", shown), ("_cleaned", shown.ToDictionary(each => each.Key, each => Plain(each.Value))) })
            {
                var entry = source.GetEntry($"texts_en{ending}.properties") ?? throw new InvalidDataException($"No English in {english}.");
                using var from = new StreamReader(entry.Open(), Encoding.UTF8);
                using var to = new StreamWriter(into.CreateEntry($"texts_{language}{ending}.properties", CompressionLevel.Fastest).Open(), new UTF8Encoding(false)) { NewLine = "\n" };
                while (from.ReadLine() is { } line)
                {
                    int equals = line.IndexOf('=');
                    to.WriteLine(equals > 0 && texts.TryGetValue(line[..equals], out string? text) ? line[..(equals + 1)] + text : line);
                }
            }
        }

        private static readonly Regex Plural = new(@"\{n(\d*):([^{}|]*)\|([^{}|]*)\|([^{}|]*)\}", RegexOptions.CultureInvariant);

        /// <summary>
        /// The client's conditions only compare a number with another, so {n1:клетка|клетки|клеток} is spelled out ten by ten for the ones in use:
        /// 1, 21, 31..., then those that end in 2, 3 or 4, and the rest. From 60 on, always the last form.
        /// </summary>
        internal static string WithPlurals(string text) => Plural.Replace(text, found =>
        {
            string number = found.Groups[1].Length > 0 ? found.Groups[1].Value : "1", one = found.Groups[2].Value, few = found.Groups[3].Value, many = found.Groups[4].Value;
            string spelled = many;
            foreach (int ten in new[] { 50, 40, 30, 20, 0 })
                spelled = $"{{[{ten + 10}<{number}]?{{[{ten + 1}={number}]?{one}:{{[{ten + 1}>{number}][{ten + 5}<{number}]?{few}:{many}}}}}:{spelled}}}";
            return spelled;
        });

        /// <summary>As the client leaves what the player looks for.</summary>
        internal static string Plain(string text)
            => string.Concat(text.ToLowerInvariant().Normalize(NormalizationForm.FormD).Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark));

        /// <summary>Our texts by the client's key, as they are written in the client's own files.</summary>
        internal static IReadOnlyDictionary<string, string> Ours(string language)
        {
            var texts = new Dictionary<string, string>();
            using var pack = new ZipArchive(Launcher.GetManifestResourceStream(Resource + language)!);
            foreach (var entry in pack.Entries)
            {
                using var from = new StreamReader(entry.Open(), Encoding.UTF8);
                while (from.ReadLine() is { } line)
                    if (line.IndexOf('\t') is > 0 and var tab) texts[line[..tab]] = line[(tab + 1)..];
            }
            return texts;
        }
    }
}
