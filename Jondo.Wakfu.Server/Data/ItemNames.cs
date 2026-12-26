using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What each item is called in each language of the client (<c>contents/i18n</c>), to look for them by name.</summary>
public sealed class ItemNames(string clientFolder)
{
    private const string Key = "content.15.";

    /// <summary>By the client's own numbers.</summary>
    private static readonly string[] Languages = ["fr", "en", "es", "pt"];
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyDictionary<int, string>>> _names = new();

    public string Of(int item, int language)
    {
        string name = Languages[language >= 0 && language < Languages.Length ? language : 1];
        return _names.GetOrAdd(name, each => new(() => Read(each))).Value.GetValueOrDefault(item, "");
    }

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
            return names;
        using ZipArchive archive = ZipFile.OpenRead(file);
        using var reader = new StreamReader(archive.GetEntry($"texts_{language}.properties")!.Open());
        while (reader.ReadLine() is { } line)
            if (line.StartsWith(Key, StringComparison.Ordinal) && line.IndexOf('=') is var equals and > 0 && int.TryParse(line.AsSpan(Key.Length, equals - Key.Length), out int item))
                names[item] = line[(equals + 1)..];
        return names;
    }
}
