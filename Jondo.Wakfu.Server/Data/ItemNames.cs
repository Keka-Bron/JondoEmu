using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What each thing of a sort is called in each language of the client (<c>contents/i18n</c>).</summary>
/// <param name="sort">The client's number of the texts of that sort.</param>
/// <param name="translations">Where the languages that the client does not bring are written (<c>content/i18n</c>): over its English, as the launcher gives them to it.</param>
public sealed class ItemNames(string clientFolder, int sort = ItemNames.Items, string? translations = null)
{
    public const int Items = 15, Monsters = 7, Protectors = 48, Challenges = 26, Territories = 66, Quests = 62, Teleporters = 89;

    private readonly string Key = $"content.{sort}.";

    /// <summary>By the client's own numbers.</summary>
    private static readonly Dictionary<int, string> Languages = new() { [0] = "fr", [1] = "en", [2] = "es", [3] = "pt", [13] = "ru" };
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<int, string>>> _names = new();

    public string Of(int item, int language)
    {
        string name = Languages.GetValueOrDefault(language, "en");
        return _names.GetOrAdd(name, each => new(() => Read(each))).Value.GetValueOrDefault(item, "");
    }

    /// <param name="language">Its two letters.</param>
    public string Of(int item, string language) => Of(item, NumberOf(language));

    /// <summary>Where they are, by the folder of what is written here for Wakfu, which is beside them.</summary>
    public static string TranslationsBy(string contentFolder) => Path.Combine(contentFolder, "..", "i18n");

    /// <summary>The client's number of a language; that of English for any other.</summary>
    public static int NumberOf(string language) => Languages.FirstOrDefault(each => each.Value == language, new(1, "en")).Key;

    /// <summary>Whether a name has some text in it, or is it; accents and capitals do not count.</summary>
    public bool Matches(int item, int language, string text, bool whole)
    {
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        string name = Of(item, language);
        return whole ? Compare.Compare(name, text, loose) == 0 : Compare.IndexOf(name, text, loose) >= 0;
    }

    private IReadOnlyDictionary<int, string> Read(string language)
    {
        Dictionary<int, string> names = [];
        string file = Path.Combine(clientFolder, "contents", "i18n", $"i18n_{language}.jar");
        if (!File.Exists(file))
            return language == "en" ? names : Translated(language);
        using ZipArchive archive = ZipFile.OpenRead(file);
        using var reader = new StreamReader(archive.GetEntry($"texts_{language}.properties")!.Open());
        while (reader.ReadLine() is { } line)
            if (line.StartsWith(Key, StringComparison.Ordinal) && line.IndexOf('=') is var equals and > 0 && int.TryParse(line.AsSpan(Key.Length, equals - Key.Length), out int item))
                names[item] = line[(equals + 1)..];
        return names;
    }

    /// <summary>English where there is nothing of ours, as the client has it.</summary>
    private Dictionary<int, string> Translated(string language)
    {
        var names = new Dictionary<int, string>(Read("en"));
        if (translations is null || Path.Combine(translations, language, "wakfu") is var folder && !Directory.Exists(folder))
            return names;
        foreach (string line in Directory.EnumerateFiles(folder, "*.tsv").SelectMany(File.ReadLines))
            if (line.StartsWith(Key, StringComparison.Ordinal) && line.IndexOf('\t') is var tab and > 0 && int.TryParse(line.AsSpan(Key.Length, tab - Key.Length), out int item))
                names[item] = line[(tab + 1)..];
        return names;
    }
}
