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

    /// <summary>Where the boss of an intervention stands when it has been called, if it is known.</summary>
    public (int X, int Y)? Meddler { get; init; }

    /// <summary>Who that is in this fight; 0 when nobody has been called.</summary>
    internal int Guest { get; init; }

    internal Placement WithGuest(int breed) => Meddler is not { } own ? this : this with { Guest = breed, Monsters = Monsters.Contains(own) ? Monsters : [.. Monsters, own] };

    /// <summary>
    /// The same, with somebody who always stands in the same cell: that told for it, or else the one most in the middle of those of its side, which is ours. All the others
    /// begin in any of them.
    /// </summary>
    /// <param name="big">Whether it takes more than one cell: where nobody has told its own, it is the first that has room for it (Fight.Take), which is always the same too.</param>
    internal Placement With(int breed, bool big)
    {
        if (Roams)
            return this;
        if (big && !IsTold && FirstMonster == 0)
            return this with { Leader = breed };
        if (FirstMonster != 0 || Monsters.Count == 0)
            return this with { FirstMonster = breed, Leader = breed };
        var own = IsTold ? Monsters[0] : Monsters.OrderBy(cell => Monsters.Sum(other => Math.Abs(other.X - cell.X) + Math.Abs(other.Y - cell.Y))).ThenBy(cell => cell).First();
        return this with { FirstMonster = breed, Leader = breed, Monsters = [own, .. Monsters.Where(cell => cell != own)] };
    }

    /// <summary>The cells where only some kind of monster begins, and who: all of its kind there is room for, and nobody else.</summary>
    internal IReadOnlyList<(int Kind, int X, int Y)> Own { get; init; } = [];

    /// <summary>Who takes its cell before the others.</summary>
    internal int Leader { get; init; }

    /// <summary>Whether the first of the cells of the monsters is that of the boss.</summary>
    internal bool IsTold { get; init; }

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

    /// <summary>Whether its boss begins in any cell of its side, as the others do: it has been seen in more than one.</summary>
    public bool Roams { get; init; }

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
    /// the boss, "I" that of the boss of an intervention, "x" what is in the way and "." nothing. Neither of these two is of the ground: the client draws by itself what there is between two cells of it in a row
    /// or a column (aJA.c), as a block, or flat where its map has only open floor.
    /// </summary>
    internal static Placement Drawn(JsonElement each, long world, int room)
    {
        JsonElement corner = each.GetProperty("corner");
        var cells = each.GetProperty("ground").EnumerateArray().SelectMany((row, y) => row.GetString()!.Select((what, x) =>
            (What: what, Cell: (X: corner[0].GetInt32() + x, Y: corner[1].GetInt32() + y)))).Where(cell => cell.What is not ('.' or 'x')).ToLookup(cell => cell.What, cell => cell.Cell);
        return new Placement(world, room, !each.TryGetProperty("exact", out JsonElement exact) || exact.GetBoolean(), [.. cells['P']], [.. cells['B'], .. cells['M']])
        {
            IsTold = cells['B'].Any(), Ground = cells.SelectMany(same => same).ToHashSet(), Edge = cells['o'].ToHashSet(), Meddler = cells['I'].Select(cell => ((int X, int Y)?)cell).FirstOrDefault(),
            Own = each.TryGetProperty("own", out JsonElement own) ? Three(own) : [], Roams = each.TryGetProperty("roams", out JsonElement roams) && roams.GetBoolean(),
        };
    }

    /// <summary>What comes as a number and the cell where it is.</summary>
    internal static IReadOnlyList<(int What, int X, int Y)> Three(JsonElement all) => [.. all.EnumerateArray().Select(one => (one[0].GetInt32(), one[1].GetInt32(), one[2].GetInt32()))];

    /// <summary>The middles of the chambers of the worlds of stories, by world.</summary>
    internal static IReadOnlyDictionary<long, (int X, int Y)[]> Chambers(string? contentFolder)
    {
        if (contentFolder is null || Path.Combine(contentFolder, "placements.json") is var file && !File.Exists(file))
            return new Dictionary<long, (int X, int Y)[]>();
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return !document.RootElement.TryGetProperty("chambers", out JsonElement chambers) ? new Dictionary<long, (int X, int Y)[]>() : chambers.EnumerateArray().ToDictionary(
            each => each.GetProperty("world").GetInt64(), each => each.GetProperty("middles").EnumerateArray().Select(cell => (cell[0].GetInt32(), cell[1].GetInt32())).ToArray());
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
                    FirstMonster = each.TryGetProperty("firstMonster", out var breed) ? breed.GetInt32() : 0,
                    Roams = each.TryGetProperty("roams", out var roams) && roams.GetBoolean()
                });
        }

        return all.ToLookup(placement => placement.World);

        static (int, int)[] Cells(JsonElement room, string name) => [.. room.GetProperty(name).EnumerateArray().Select(cell => (cell[0].GetInt32(), cell[1].GetInt32()))];
    }
}
