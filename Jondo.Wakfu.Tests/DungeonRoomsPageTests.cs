using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// <c>docs/wakfu_dungeon_rooms.md</c>: each room of each dungeon, who waits there and where that comes from, for the players who tell them one by one. It is written from the
/// content, never by hand: <c>JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter DungeonRoomsPage</c> renews it, and with no more than <c>dotnet test</c> it has to be the one
/// that the content gives.
/// </summary>
public sealed class DungeonRoomsPageTests
{
    private const int NamesOfDungeons = 137, NamesOfWorlds = 77, English = 1;
    private const string Told = "rooms.json", Groups = "dungeons.json", Cells = "placements.json";
    private static readonly JsonDocumentOptions Loose = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// From where the tests run up to the root of the repository; from where they were written, when they are built somewhere else. The root has docs/ beside the content:
    /// a folder above the build with only a copy of the content, or a link to it, is not the repository.
    /// </summary>
    private static string PageOf([System.Runtime.CompilerServices.CallerFilePath] string written = "")
    {
        foreach (string from in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(written) ?? "" })
            for (DirectoryInfo? at = from.Length == 0 ? null : new(from); at is not null; at = at.Parent)
                if (File.Exists(Path.Combine(at.FullName, "content", "wakfu", Told)) && Directory.Exists(Path.Combine(at.FullName, "docs")))
                    return Path.Combine(at.FullName, "docs", "wakfu_dungeon_rooms.md");
        throw new DirectoryNotFoundException("the root of the repository is not above the tests");
    }

    private static JsonElement Content(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(new WakfuSettings().ContentFolder, file)), Loose).RootElement;

    /// <summary>What the page is made from, without its comments: by it, the page is known to be old where there is no client to write it with.</summary>
    private static string Mark()
    {
        string said = JsonSerializer.Serialize(new object[] { Content(Told), Content(Cells).GetProperty("rooms"), Content(Groups).GetProperty("groups"), Content(Groups).GetProperty("drawn") });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(said)))[..16];
    }

    [Fact]
    public void The_page_of_the_rooms_is_the_one_the_content_gives()
    {
        string file = PageOf();
        if (MapTests.Client is not { } folder)
        {
            Assert.Contains($"<!-- content {Mark()} -->", File.ReadAllText(file));
            return;
        }

        string page = Write(folder);
        if (Environment.GetEnvironmentVariable("JONDO_WRITE_PAGES") is "1")
            File.WriteAllText(file, page);
        Assert.True(File.Exists(file) && File.ReadAllText(file).ReplaceLineEndings("\n") == page,
            "docs/wakfu_dungeon_rooms.md is not the one of this content: JONDO_WRITE_PAGES=1 dotnet test Jondo.Wakfu.Tests --filter DungeonRoomsPage writes it");
    }

    private static string Write(string folder)
    {
        string content = new WakfuSettings().ContentFolder;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, content);
        ItemNames names = new(folder, NamesOfDungeons), worlds = new(folder, NamesOfWorlds), monsters = new(folder, ItemNames.Monsters);
        string NameOf(Dungeon dungeon) => names.Of(dungeon.Id, English) is { Length: > 0 } name ? name.Trim() : worlds.Of((int)dungeon.World, English) is { Length: > 0 } world ? world.Trim() : $"Dungeon of world {dungeon.World}";
        HashSet<long> Worlds(string list) => [.. Content(Groups).GetProperty(list).EnumerateArray().Select(each => each.GetProperty("world").GetInt64())];
        HashSet<long> counted = Worlds("groups"), kindsAlone = Worlds("drawn");
        var told = Content(Told).GetProperty("rooms").EnumerateArray().ToDictionary(each => (each.GetProperty("world").GetInt64(), each.GetProperty("room").GetInt32()),
            each => (Who: !each.TryGetProperty("monsters", out _) ? null : each.TryGetProperty("from", out JsonElement from) && from.GetString() == "wiki" ? "the wiki (wakfu.wiki.gg)" : "players", Cells: !each.TryGetProperty("ground", out _) ? null
                : !each.TryGetProperty("cellsFrom", out JsonElement whose) || whose.GetString() != "wiki" ? "players"
                : each.TryGetProperty("exact", out JsonElement exact) && !exact.GetBoolean() ? "the wiki (wakfu.wiki.gg), a few cells off" : "the wiki (wakfu.wiki.gg)"));
        HashSet<long> drawings = [.. Content(Cells).GetProperty("rooms").EnumerateArray().Where(each => each.TryGetProperty("from", out JsonElement from) && from.GetString() == "players")
            .Select(each => each.GetProperty("world").GetInt64())];

        List<(string Who, string Cells)> sources = [];
        StringBuilder lines = new();
        foreach (Dungeon dungeon in dungeons.All.OrderBy(each => each.Level).ThenBy(NameOf, StringComparer.Ordinal).ThenBy(each => each.World))
        {
            IReadOnlyList<MonsterArea> rooms = dungeons.AreasOf(dungeon.World);
            bool neo = NameOf(dungeon).StartsWith("Neo ", StringComparison.Ordinal);
            for (int at = 0; at < rooms.Count; at++)
            {
                MonsterArea area = rooms[at];
                var its = told.GetValueOrDefault((dungeon.World, at + 1));
                string Called(int kind) => monsters.Of(kind, English) is { Length: > 0 } name ? name.Trim() : $"kind {kind}";
                string[] who = [.. area.Monsters.GroupBy(kind => (Name: Called(kind), Boss: kind == area.Boss)).OrderByDescending(same => same.Key.Boss)
                    .Select(same => (Count: same.Count(), same.Key.Name, same.Key.Boss))
                    .Select(each => (each.Boss ? $"**{each.Name}**" : each.Name) is var name && each.Count > 1 ? $"{each.Count} × {name}" : name)];
                string from = its.Who ?? (kindsAlone.Contains(dungeon.World) ? "**how many of each, drawn by us**; the kinds, players" : area.Monsters.Count == 1 && area.Monsters[0] == area.Boss ? "the client"
                    : counted.Contains(dungeon.World) && !IsEmpty(dungeon.World, at) ? neo ? "players, of the old one" : "players" : "**drawn by us**");
                string cells = its.Cells ?? (area.Placement is not { } placement ? "**drawn by us**" : drawings.Contains(dungeon.World) ? "players"
                    : placement.Exact ? "pictures of the game" : "pictures, a few cells off");
                sources.Add((from, cells));
                string them = string.Join(", ", who);
                lines.Append($"| {NameOf(dungeon)} | {dungeon.Level} | {at + 1} of {rooms.Count}{(area.Boss != 0 ? ", boss" : "")} | {them} | {from} | {cells} |\n");
            }
        }

        int drawnWho = sources.Count(each => each.Who.StartsWith('*')), drawnCells = sources.Count(each => each.Cells.StartsWith('*'));
        return $"""
            # Wakfu: the rooms of the dungeons

            Every room of every dungeon, who waits in it in this server, and where that comes from. In the game each room has the same group in every run, and the same
            cells to start from; the client does not say which. Those that come from the wiki are of wakfu.wiki.gg: who is there, from its pages; the cells, read one by one from
            its pictures of the tactical view. What nobody has told yet is **drawn by us**, once for each room, and stays so until somebody tells the real one.

            **{dungeons.All.Count(each => dungeons.AreasOf(each.World).Count > 0)} dungeons, {sources.Count} rooms.** Who is there: **{sources.Count - drawnWho} known**, {drawnWho} still drawn by us.
            The cells of each side: **{sources.Count - drawnCells} known**, {drawnCells} still drawn by us.

            To tell one: who is there, how many of each, and a picture of the placement of the fight in the tactical view, without names or chat. It goes in
            `content/wakfu/rooms.json`, which explains itself. This page is written by a tool from the content (`DungeonRoomsPageTests`), never by hand.

            <!-- content {Mark()} -->

            | Dungeon | Level | Room | Who is there | The group comes from | The cells come from |
            |---|---|---|---|---|---|

            """.ReplaceLineEndings("\n") + lines;

        // A room that dungeons.json leaves empty has nobody told.
        bool IsEmpty(long world, int at) => Content(Groups).GetProperty("groups").EnumerateArray().First(each => each.GetProperty("world").GetInt64() == world).GetProperty("rooms") is var rooms
            && (at >= rooms.GetArrayLength() || rooms[at].GetArrayLength() == 0);
    }
}
