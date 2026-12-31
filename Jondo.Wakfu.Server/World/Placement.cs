using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The cells each side starts from in a room of a dungeon, as pictures of the game show them: the client's files have
/// none, the server of the game tells them. Those of <c>content/wakfu/placements.json</c>; other rooms have none.
/// </summary>
/// <param name="Exact">Whether the cells are those of the picture; otherwise sides and shape are, and the whole may be a few cells off.</param>
public sealed record Placement(long World, int Room, bool Exact, IReadOnlyList<(int X, int Y)> Players, IReadOnlyList<(int X, int Y)> Monsters)
{
    /// <summary>Breed assigned to the first monster cell, when the room has a fixed start.</summary>
    public int FirstMonster { get; init; }

    /// <summary>The lowest Y of the ground, where the picture shows it to end before the room does.</summary>
    public int? FirstRow { get; init; }

    /// <summary>Where the ground of the fight is taken from: one of the cells, the nearest to the middle of them all.</summary>
    public Place Start { get; init; }

    /// <summary>All the cells of the ground, where they are told one by one; null where it is what can be reached.</summary>
    public IReadOnlySet<(int X, int Y)>? Ground { get; init; }

    /// <summary>Those of the edge, where the ground is told: some can be in the middle of it.</summary>
    public IReadOnlySet<(int X, int Y)> Edge { get; init; } = new HashSet<(int X, int Y)>();

    /// <summary>What goes along the edge, by the numbers of the client's areas, where the ground is told.</summary>
    public int EdgeArea { get; init; }

    /// <summary>The middle of the ground, or of the cells of both sides when that is all that is known.</summary>
    public (int X, int Y) Middle => MiddleOf(Ground is { } ground ? [.. ground] : [.. Players, .. Monsters]);

    /// <summary>The middle of some cells: the one between the farthest each way, so that all of them are as near as they can be.</summary>
    public static (int X, int Y) MiddleOf(IReadOnlyList<(int X, int Y)> cells) =>
        ((cells.Min(cell => cell.X) + cells.Max(cell => cell.X)) / 2, (cells.Min(cell => cell.Y) + cells.Max(cell => cell.Y)) / 2);

    /// <summary>The grounds of the rifts, by the worlds they are in.</summary>
    public static IReadOnlyDictionary<long, Placement> OfRifts(string? contentFolder)
    {
        Dictionary<long, Placement> all = [];
        if (contentFolder is null || Path.Combine(contentFolder, "placements.json") is var file && !File.Exists(file))
            return all;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!document.RootElement.TryGetProperty("rifts", out JsonElement rifts))
            return all;
        foreach (JsonElement each in rifts.EnumerateArray())
        {
            long world = each.GetProperty("world").GetInt64();
            all[world] = Drawn(each, world, 0) with { EdgeArea = each.GetProperty("edge").GetInt32() };
        }

        return all;
    }

    /// <summary>
    /// A ground drawn one row of the map after another from its corner: "o" the edge, "-" any other cell, "P" and "M" those that each side starts from, "B" the one of
    /// the boss, "x" what is in the way and "." nothing. Neither of these two is of the ground: the client draws by itself what there is between two cells of it in a row
    /// or a column (aJA.c), as a block, or flat where its map has only open floor.
    /// </summary>
    private static Placement Drawn(JsonElement each, long world, int room)
    {
        JsonElement corner = each.GetProperty("corner");
        var cells = each.GetProperty("ground").EnumerateArray().SelectMany((row, y) => row.GetString()!.Select((what, x) =>
            (What: what, Cell: (X: corner[0].GetInt32() + x, Y: corner[1].GetInt32() + y)))).Where(cell => cell.What is not ('.' or 'x')).ToLookup(cell => cell.What, cell => cell.Cell);
        return new Placement(world, room, each.GetProperty("exact").GetBoolean(), [.. cells['P']], [.. cells['B'], .. cells['M']])
        {
            Ground = cells.SelectMany(same => same).ToHashSet(), Edge = cells['o'].ToHashSet(),
        };
    }

    /// <summary>All of them, by world, in the order of the file: that in which the groups of a room are met.</summary>
    public static ILookup<long, Placement> Load(string? contentFolder)
    {
        List<Placement> all = [];
        if (contentFolder is not null && Path.Combine(contentFolder, "placements.json") is var file && File.Exists(file))
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (JsonElement each in document.RootElement.GetProperty("rooms").EnumerateArray())
                all.Add((each.TryGetProperty("ground", out _) ? Drawn(each, each.GetProperty("world").GetInt64(), each.GetProperty("room").GetInt32())
                    : new Placement(each.GetProperty("world").GetInt64(), each.GetProperty("room").GetInt32(), each.GetProperty("exact").GetBoolean(),
                        Cells(each, "players"), Cells(each, "monsters"))) with
                {
                    FirstMonster = each.TryGetProperty("firstMonster", out var breed) ? breed.GetInt32() : 0
                });
        }

        return all.ToLookup(placement => placement.World);

        static (int, int)[] Cells(JsonElement room, string name) => [.. room.GetProperty(name).EnumerateArray().Select(cell => (cell[0].GetInt32(), cell[1].GetInt32()))];
    }
}
