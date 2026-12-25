using System.IO.Compression;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The client's data tables against what the client says elsewhere: its texts and its ground.</summary>
public sealed class DataTests
{
    [Fact]
    public void Monsters_are_those_the_client_has_a_name_for()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, Monster> monsters = Monster.All(client);
        HashSet<int> named = NamesOf(client, 7);
        Assert.True(monsters.Count > 2_500, $"only {monsters.Count} monsters");
        Assert.True(monsters.Keys.Count(named.Contains) > monsters.Count * 0.9, "most of them have no name");
        Assert.All(monsters.Values, monster =>
        {
            Assert.True(monster.MinLevel >= 0 && monster.MaxLevel >= monster.MinLevel, $"{monster}");
            Assert.True(monster.Health >= 0, $"{monster}");
        });
        // A handful of event bosses go up to 30000.
        Assert.True(monsters.Values.Count(monster => monster.MaxLevel > 1_000) < 20);
    }

    [Fact]
    public void Every_zaap_has_ground_beside_it()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyList<Zaap> zaaps = Zaap.All(client);
        Assert.True(zaaps.Count > 40, $"only {zaaps.Count} zaaps");
        Zaap[] afloat = [.. zaaps.Where(zaap => maps.Nearest(zaap.World, zaap.X, zaap.Y, reach: 3) is null)];
        Assert.True(afloat.Length == 0, string.Join(", ", afloat.Select(zaap => zaap.ToString())));
    }

    private static HashSet<int> NamesOf(string client, int kind)
    {
        using ZipArchive archive = ZipFile.OpenRead(Path.Combine(client, "contents", "i18n", "i18n_en.jar"));
        using var texts = new StreamReader(archive.GetEntry("texts_en.properties")!.Open());
        HashSet<int> ids = [];
        string start = $"content.{kind}.";
        while (texts.ReadLine() is { } line)
            if (line.StartsWith(start, StringComparison.Ordinal) && line.IndexOf('=') is > 0 and var equals
                && int.TryParse(line.AsSpan(start.Length, equals - start.Length), out int id))
                ids.Add(id);
        return ids;
    }
}
