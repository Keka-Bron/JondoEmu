using System.IO.Compression;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// Nobody can see somebody who faces a side from which the client has no drawing of him: many of its people are only drawn from the front. <c>drawn_sides.json</c> says from which
/// sides it can show each kind of ours, and each monster that it has not drawn from the four it may look; <c>JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter SidesTests</c> writes it again from the client.
/// </summary>
public sealed partial class SidesTests
{
    private const string Table = DrawnSides.File, Ways = DrawnSides.Ways;
    private static readonly string Folder = new WakfuSettings().ContentFolder;

    private static (string Name, int Kind, int Side)[] People =>
    [
        .. NpcContent.Load(Folder).Npcs.Select(npc => ($"{npc.Name}, {npc.World}: {npc.X}, {npc.Y}", npc.Kind, (int)npc.Direction)),
        .. Residents.Keepers.Select(kind => ("a keeper of a territory", kind, (int)Residents.KeepersSide)),
        ("the clerk of a haven world", HavenWorldHandler.Clerk, HavenWorldHandler.TowardsTheBridge),
    ];

    [Fact]
    public void Everybody_faces_a_side_that_the_client_can_draw()
    {
        IReadOnlyDictionary<int, string> sides = DrawnSides.Load(Folder);
        string[] unknown = [.. People.Where(each => !sides.ContainsKey(each.Kind)).Select(each => $"{each.Kind} ({each.Name})")];
        Assert.True(unknown.Length == 0, $"{Table} does not have {string.Join("; ", unknown)}: JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter SidesTests writes it");
        // What has no drawing at all in the client is seen from no side.
        string[] unseen = [.. People.Where(each => sides[each.Kind] is { Length: > 0 } drawn && !drawn.Contains((char)('0' + each.Side))).Select(each => $"{each.Name} faces {each.Side} and is drawn for {sides[each.Kind]}")];
        Assert.True(unseen.Length == 0, string.Join("\n", unseen));
    }

    /// <summary>The side of a monster is by lot, among those that can be seen, and it does not walk away from them.</summary>
    [Theory]
    [InlineData(3022)]
    [InlineData(4021)]
    public async Task A_monster_drawn_from_few_sides_is_never_turned_to_another(int kind)
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        MonsterArea area = MonsterArea.Load(Folder).First(each => each.Monsters.Contains(kind)) with { Monsters = [kind], Boss = 0, Leader = 0, When = "" };
        await using var groups = new MonsterGroups(new WorldMaps(folder), kinds, [], new HandClock(), new Random(7)) { Sides = DrawnSides.Load(Folder) };
        HashSet<int> seen = [];
        for (int time = 0; time < 30; time++)
            foreach (MonsterGroup group in await groups.BringAsync(area))
            {
                foreach (int _ in Enumerable.Range(0, 5))
                    groups.Stray(group, []);
                seen.UnionWith(group.Monsters.Select(each => (int)each.Direction));
            }

        Assert.Equal([1, 3], seen.Order());
        Assert.Equal(Ways, groups.WaysOf(kinds.Values.First(each => !groups.Sides.ContainsKey(each.Id))));
    }

    /// <summary>Nor does it in a fight, where everybody begins by looking at the other side.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(5, 3)]
    [InlineData(7, 1)]
    public void A_fighter_drawn_from_few_sides_looks_the_nearest_way_it_has(int wanted, int looks)
    {
        const int amybia = 3022, drawnFromAll = 1;
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), kinds) { Sides = DrawnSides.Load(Folder) };
        Assert.Equal(looks, new Fighter(spells.Of(kinds[amybia], 200, -1, default), 1, default) { Direction = wanted }.Direction);
        Assert.Equal(wanted, new Fighter(new Challenger(-1, 1, drawnFromAll, 1, default), 1, default) { Direction = wanted }.Direction);
    }

    [Fact]
    public void The_table_of_the_sides_is_the_one_of_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        using ZipArchive people = ZipFile.OpenRead(Path.Combine(folder, "contents", "animations", "npcs", "npcs.jar")), players = ZipFile.OpenRead(Path.Combine(folder, "contents", "animations", "players", "players.jar"));
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        HashSet<int> ours = [.. People.Select(each => each.Kind)];
        var drawn = kinds.Keys.Order().Select(kind => (Kind: kind, Sides: SidesOf(kinds[kind].Look, people, players)))
            .Where(each => ours.Contains(each.Kind) || each.Sides.Length > 0 && !Ways.All(each.Sides.Contains)).GroupBy(each => each.Sides, each => each.Kind).OrderBy(same => same.Key, StringComparer.Ordinal)
            .ToDictionary(same => same.Key, same => same.ToArray());
        string json = "{\n" + string.Join(",\n", drawn.Select(each => $"  \"{each.Key}\": [{string.Join(", ", each.Value)}]")) + "\n}\n";
        if (Environment.GetEnvironmentVariable("JONDO_WRITE_PAGES") is "1")
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "content", "wakfu", Table), json);
        else
            Assert.Equal(DrawnSides.Read(json).OrderBy(each => each.Key), DrawnSides.Load(Folder).OrderBy(each => each.Key));
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;

    /// <summary>The sides for which there is somebody standing, or what the client takes in its place; it turns round what it has of 1, 0 and 5 to draw 3, 4 and 7 (aqs.fS).</summary>
    private static string SidesOf(int look, params ZipArchive[] drawings)
    {
        HashSet<char> own = [];
        foreach (ZipArchiveEntry entry in drawings.Select(each => each.GetEntry($"{look}.anm")).OfType<ZipArchiveEntry>())
        {
            using StreamReader reader = new(entry.Open(), System.Text.Encoding.Latin1);
            own.UnionWith(Standing().Matches(reader.ReadToEnd()).Select(each => each.Value[0]));
        }

        return string.Concat("01234567".Where(side => own.Contains(side switch { '3' => '1', '4' => '0', '7' => '5', _ => side })));
    }

    [GeneratedRegex("[0-7]_(AnimStatique|Cadre|AnimStatiqueCadre)(?![-A-Za-z0-9])")]
    private static partial Regex Standing();
}
