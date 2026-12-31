using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>Wakfu in a language its client no longer brings: its English with ours over it, in the launcher's own folder.</summary>
public sealed class WakfuTextsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jondo-wakfu-ru-").FullName;
    private readonly string _client, _own;

    public WakfuTextsTests()
    {
        // A space and letters of its own, as in the folder of a Russian player.
        (_client, _own) = (Path.Combine(_root, "Клиент Wakfu"), Path.Combine(_root, "Свой 1", "i18n"));
        Directory.CreateDirectory(Path.Combine(_client, "contents", "i18n"));
        Directory.CreateDirectory(Path.Combine(_client, "jre", "bin"));
        File.WriteAllText(WakfuClient.Java(_client), "");
        File.WriteAllText(Path.Combine(_client, "config.properties"), "branch=prod\ni18nPath=jar:file:./contents/i18n/i18n.jar!/texts\n");
        English("play=Play\\nnow\nlevel=Level [#1]\nbad== [#1] %\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void English(string texts)
    {
        string path = Path.Combine(_client, "contents", "i18n", "i18n_en.jar");
        File.Delete(path);
        using var jar = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(jar, "texts_en.properties", Encoding.UTF8.GetBytes(texts));
        Write(jar, "texts_en_cleaned.properties", Encoding.UTF8.GetBytes(texts.ToLowerInvariant()));
    }

    private static void Write(ZipArchive jar, string name, byte[] bytes)
    {
        using var to = jar.CreateEntry(name).Open();
        to.Write(bytes);
    }

    private static string Read(string jar, string name)
    {
        using var zip = ZipFile.OpenRead(jar);
        using var from = new StreamReader(zip.GetEntry(name)!.Open(), Encoding.UTF8);
        return from.ReadToEnd();
    }

    private string Make(params (string Key, string Text)[] ours) => WakfuTexts.Make(_client, _own, "ru", ours.ToDictionary(each => each.Key, each => each.Text));

    private string Jar() => Assert.Single(Directory.GetFiles(_own, "i18n-*"));

    [Fact]
    public void What_is_translated_is_read_in_it_and_the_rest_in_English()
    {
        Make(("play", "Ещё\\nбой"), ("gone", "Нет такого"));
        Assert.Equal("play=Ещё\\nбой\nlevel=Level [#1]\nbad== [#1] %\n", Read(Jar(), "texts_ru.properties"));
        // Where it searches there are neither capitals nor accents.
        Assert.Equal("play=еще\\nбои\nlevel=level [#1]\nbad== [#1] %\n", Read(Jar(), "texts_ru_cleaned.properties"));
    }

    [Fact]
    public void It_is_made_again_only_when_the_texts_or_the_client_change()
    {
        Make(("play", "Играть"));
        string first = Jar();
        DateTime written = File.GetLastWriteTimeUtc(first);
        Make(("play", "Играть"));
        Assert.Equal((first, written), (Jar(), File.GetLastWriteTimeUtc(first)));

        Make(("play", "В бой"));
        string second = Jar();
        Assert.NotEqual(first, second);
        English("play=Play it\nlevel=Level [#1]\nmore=More\n");
        Make(("play", "В бой"));
        Assert.NotEqual(second, Jar());
        Assert.EndsWith("more=More\n", Read(Jar(), "texts_ru.properties"));
    }

    [Fact]
    public void One_that_could_not_be_finished_leaves_nothing_behind()
    {
        File.WriteAllText(Path.Combine(_client, "contents", "i18n", "i18n_en.jar"), "cut short");
        Assert.ThrowsAny<Exception>(() => Make(("play", "Играть")));
        Assert.Empty(Directory.GetFiles(_own, "i18n-*"));
    }

    [Fact]
    public void The_client_starts_with_it_and_with_nothing_of_it_in_its_own_languages()
    {
        string own = Path.Combine(_root, "Свой 1"), before = File.ReadAllText(Path.Combine(_client, "config.properties"));
        var english = WakfuClient.StartInfo(_client, "10.0.0.5", "en", 1, "hash", own);
        Assert.False(Directory.Exists(_own));
        Assert.Contains("i18nPath=jar:file:./contents/i18n/i18n.jar!/texts", File.ReadAllLines(Path.Combine(own, "config.properties")));

        var russian = WakfuClient.StartInfo(_client, "10.0.0.5", "ru", 1, "hash", own);
        Assert.Equal("ru", russian.Environment["WAKFU_LANGUAGE"]);
        // As the client reads it: the address with its letters and spaces written as an address, and the language before «.jar».
        string path = File.ReadAllLines(Path.Combine(own, "config.properties")).Single(line => line.StartsWith("i18nPath="))["i18nPath=jar:".Length..^"!/texts".Length];
        Assert.DoesNotContain(' ', path);
        Assert.All(path, letter => Assert.True(char.IsAscii(letter)));
        Assert.Equal(Jar(), new Uri(path.Replace(".jar", "_ru.jar")).LocalPath);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_client, "config.properties")));
        Assert.Single(Directory.GetFiles(Path.Combine(_client, "contents", "i18n")));
    }

    [Fact]
    public void It_is_offered_for_Wakfu_and_chosen()
    {
        string client = Path.Combine(_client, "config.properties");
        Assert.Contains("ru", GameLanguages.Available(client));
        Assert.Equal("ru", GameLanguages.ForLaunch(Language.Es, "ru", client));
        // One that brings its own is left with its own.
        File.WriteAllText(Path.Combine(_client, "contents", "i18n", "i18n_ru.jar"), "");
        Assert.Null(WakfuTexts.For(_client, _own, "ru"));
        Assert.Single(GameLanguages.Available(client), code => code == "ru");
    }

    [Fact]
    public void The_three_plurals_of_Russian_are_said_with_the_conditions_of_the_client()
    {
        string text = WakfuTexts.WithPlurals("[#2]: {n2:клетка|клетки|клеток}!");
        foreach (var (number, said) in new[] { (0, "клеток"), (1, "клетка"), (2, "клетки"), (4, "клетки"), (5, "клеток"), (11, "клеток"), (12, "клеток"), (14, "клеток"), (20, "клеток"),
                                               (21, "клетка"), (22, "клетки"), (25, "клеток"), (30, "клеток"), (31, "клетка"), (44, "клетки"), (51, "клетка"), (59, "клеток"), (60, "клеток"), (200, "клеток") })
            Assert.Equal($"[#2]: {said}!", Said(text, [9, number]));
        Assert.Equal("nothing {[=1]?:s}", WakfuTexts.WithPlurals("nothing {[=1]?:s}"));
    }

    /// <summary>The conditions as the client works them out: the innermost first, until none is left.</summary>
    private static string Said(string text, int[] numbers)
    {
        var condition = new Regex(@"\{((?:\[[^\[\]{}?:]*\])+)\s*\?([^{}]*):([^{}]*)\}");
        while (condition.IsMatch(text))
            text = condition.Replace(text, found => found.Groups[Regex.Matches(found.Groups[1].Value, @"\[(\d*)([<>=])(\d+)\]").All(each =>
            {
                int asked = each.Groups[1].Length > 0 ? int.Parse(each.Groups[1].Value) : 1, given = numbers[int.Parse(each.Groups[3].Value) - 1];
                return each.Groups[2].Value switch { "<" => given < asked, ">" => given > asked, _ => given == asked };
            }) ? 2 : 3].Value);
        return text;
    }

    /// <summary>What can be seen of our texts without the client: each key once, braces and plurals well written, no letter lost.</summary>
    [Fact]
    public void Our_own_texts_are_well_written()
    {
        string folder = Path.Combine(Paths.ContentDir, "i18n", "ru", "wakfu");
        var seen = new HashSet<string>();
        var wrong = new List<string>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.tsv"))
            foreach (string line in File.ReadAllLines(file))
            {
                string[] parts = line.Split('\t');
                string text = parts[^1], plain = Regex.Replace(text, @"\{n\d*:[^{}|]*\|[^{}|]*\|[^{}|]*\}", "");
                for (string before = ""; before != plain;)
                    (before, plain) = (plain, Regex.Replace(plain, @"\{(?:\[[^\[\]{}?:]*\])+\s*\?[^{}]*:[^{}]*\}", ""));
                if (parts.Length != 2 || parts[0].Length == 0 || text.Length == 0 || !seen.Add(parts[0]) || plain.Contains('{') || plain.Contains('}')
                    || text.Contains('\uFFFD') || Regex.IsMatch(text, @"\\(?![nt\\:|""u ])") || text.EndsWith('\\'))
                    wrong.Add($"{Path.GetFileName(file)}: {line}");
            }
        Assert.NotEmpty(seen);
        Assert.True(wrong.Count == 0, string.Join('\n', wrong.Take(20)));
        Assert.Equal(seen.Count, WakfuTexts.Ours("ru").Count);
    }

    /// <summary>Only where the client is: every text keeps the numbers and the names the client puts in its own.</summary>
    [Fact]
    public void Our_own_texts_keep_what_the_client_puts_in_them()
    {
        if (Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT") is not { Length: > 0 } client) return;
        Dictionary<string, string> In(string code) => Read(Path.Combine(client, "contents", "i18n", $"i18n_{code}.jar"), $"texts_{code}.properties").Split('\n')
            .Where(line => line.Contains('=')).GroupBy(line => line[..line.IndexOf('=')]).ToDictionary(each => each.Key, each => each.Last()[(each.Key.Length + 1)..]);
        var (english, french) = (In("en"), In("fr"));
        // Those with spaces are words for the player, as in [pay 100 kamas].
        static string Marks(string text) => string.Join(' ', Regex.Matches(Regex.Replace(text, @"\{(?:\[[^\[\]{}?:]*\])+\s*\?|\{n\d*:", "{"), @"\[(?:[#£$][^\[\]]*|[^\[\]\s]+)\]").Select(each => each.Value).Distinct().Order(StringComparer.Ordinal));
        // The titles of the classes are written whole: each has its own, and Russian declines the name.
        string[] wrong = [.. WakfuTexts.Ours("ru").Where(each => !each.Key.StartsWith("breedLongName.") && english.TryGetValue(each.Key, out string? text) && Marks(text) != Marks(each.Value) && Marks(french.GetValueOrDefault(each.Key, "")) != Marks(each.Value))
            .Select(each => each.Key + "=" + each.Value)];
        Assert.True(wrong.Length == 0, string.Join('\n', wrong.Take(20)));
    }
}
