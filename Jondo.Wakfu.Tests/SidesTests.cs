using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// Nobody can see somebody who faces a side from which the client has no drawing of him: many of its people are only drawn from the front. <c>drawn_sides.json</c> says from which
/// sides it can show each kind of ours; <c>JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter SidesTests</c> writes it again from the client.
/// </summary>
public sealed partial class SidesTests
{
    private const string Table = "drawn_sides.json";
    private static readonly string Folder = new WakfuSettings().ContentFolder;

    private static (string Name, int Kind, int Side)[] People =>
    [
        .. NpcContent.Load(Folder).Npcs.Select(npc => ($"{npc.Name}, {npc.World}: {npc.X}, {npc.Y}", npc.Kind, (int)npc.Direction)),
        .. Residents.Keepers.Select(kind => ("a keeper of a territory", kind, (int)Residents.KeepersSide)),
        ("the clerk of a haven world", HavenWorldHandler.Clerk, HavenWorldHandler.TowardsTheBridge),
    ];

    private static Dictionary<int, string> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, int[]>>(json)!.SelectMany(each => each.Value.Select(kind => (kind, each.Key))).ToDictionary(each => each.kind, each => each.Key);

    [Fact]
    public void Everybody_faces_a_side_that_the_client_can_draw()
    {
        Dictionary<int, string> sides = Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Table)));
        string[] unknown = [.. People.Where(each => !sides.ContainsKey(each.Kind)).Select(each => $"{each.Kind} ({each.Name})")];
        Assert.True(unknown.Length == 0, $"{Table} does not have {string.Join("; ", unknown)}: JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter SidesTests writes it");
        // What has no drawing at all in the client is seen from no side.
        string[] unseen = [.. People.Where(each => sides[each.Kind] is { Length: > 0 } drawn && !drawn.Contains((char)('0' + each.Side))).Select(each => $"{each.Name} faces {each.Side} and is drawn for {sides[each.Kind]}")];
        Assert.True(unseen.Length == 0, string.Join("\n", unseen));
    }

    [Fact]
    public void The_table_of_the_sides_is_the_one_of_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        using ZipArchive people = ZipFile.OpenRead(Path.Combine(folder, "contents", "animations", "npcs", "npcs.jar")), players = ZipFile.OpenRead(Path.Combine(folder, "contents", "animations", "players", "players.jar"));
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var drawn = People.Select(each => each.Kind).Distinct().Order().GroupBy(kind => SidesOf(kinds[kind].Look, people, players)).OrderBy(same => same.Key, StringComparer.Ordinal)
            .ToDictionary(same => same.Key, same => same.ToArray());
        string json = "{\n" + string.Join(",\n", drawn.Select(each => $"  \"{each.Key}\": [{string.Join(", ", each.Value)}]")) + "\n}\n";
        if (Environment.GetEnvironmentVariable("JONDO_WRITE_PAGES") is "1")
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Here())!, Table), json);
        else
            Assert.Equal(Read(json).OrderBy(each => each.Key), Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Table))).OrderBy(each => each.Key));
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
