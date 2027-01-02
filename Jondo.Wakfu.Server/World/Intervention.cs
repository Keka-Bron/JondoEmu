using System.Text.Json;

namespace Jondo.Wakfu.Server.World;

/// <summary>A stone of a dungeon that brings one boss more to its fight, for a key each time.</summary>
/// <param name="Scene">The scene of the client that shows it.</param>
/// <param name="Look">The moment of it for whoever looks at the stone, and the one for whoever uses it.</param>
/// <param name="Prizes">What it can leave from each level on; the stone has as many levels as there are.</param>
public sealed record InterventionStone(long World, long Element, int Boss, int Scene, int Look, int Use, IReadOnlyList<IReadOnlyList<int>> Prizes)
{
    public const string First = "first", Second = "second", Last = "last", Guest = "guest";

    /// <summary>Nobody of the group goes: the one that comes is one more.</summary>
    public const int OneMore = -1;

    /// <summary>The state of the boss that goes up with each level; 0 when there is one level alone.</summary>
    public int State { get; init; }

    /// <summary>Who of the group goes for it, when the client says so.</summary>
    public string? GivesWay { get; init; }

    /// <summary>Whom the moment of its use asks for: the one that comes, and the boss.</summary>
    public IReadOnlyList<string> Tells { get; init; } = [];

    /// <summary>The moment for when the stone goes out as the stasis changes, and the one that stops its music; 0 when it has none.</summary>
    public int StasisChanged { get; init; }
    public int MusicOff { get; init; }

    public int Levels => State == 0 ? 1 : Math.Max(1, Prizes.Count);
}

/// <summary>All of them, with what the client does not say of them.</summary>
public sealed record Interventions(IReadOnlyList<InterventionStone> Stones)
{
    public string GivesWay { get; init; } = InterventionStone.Last;

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static Interventions Load(string? content) => content is not null && Path.Combine(content, "interventions.json") is var file && File.Exists(file)
        ? JsonSerializer.Deserialize<Interventions>(File.ReadAllText(file), Format) ?? new([]) : new([]);

    /// <summary>How many make a full group, the boss with them: whoever comes to one that is not full is added to it, and to a full one comes in the place of another. A player tells it.</summary>
    public int Full { get; init; } = 8;

    /// <summary>
    /// Which of a group goes: never its boss, nor somebody that another stone has brought. Nobody does while the group is not full, unless the scene of the client
    /// names one of it: then the group of the game is a full one, and ours is smaller only because nobody has told who is in it.
    /// </summary>
    internal int WhoGoes(InterventionStone stone, MonsterGroup group)
    {
        if (stone.GivesWay is null && group.Monsters.Count < Full)
            return InterventionStone.OneMore;
        int[] may = [.. Enumerable.Range(0, group.Monsters.Count).Where(at => group.Monsters[at].Kind.Id != group.Area.Boss && group.Guests.All(guest => guest.Kind != group.Monsters[at].Kind.Id))];
        return may.Length == 0 ? InterventionStone.OneMore : (stone.GivesWay ?? GivesWay) switch
        {
            InterventionStone.First => may[0],
            InterventionStone.Second => may[Math.Min(1, may.Length - 1)],
            _ => may[^1],
        };
    }

    /// <summary>What a boss does not leave in a fight: the prizes of the levels above, and those that are of the stones it has in other dungeons.</summary>
    internal IReadOnlySet<int> Barred(InterventionStone stone, int level)
    {
        HashSet<int> here = [.. stone.Prizes.Take(level).SelectMany(each => each)];
        return Stones.Where(each => each.Boss == stone.Boss).SelectMany(each => each.Prizes).SelectMany(each => each).Where(item => !here.Contains(item)).ToHashSet();
    }
}

/// <summary>Somebody that a stone has brought to a group.</summary>
/// <param name="State">The state it is in at the level of the stone; 0 when it has only its own.</param>
/// <param name="Barred">What it does not leave there.</param>
public sealed record Guest(int Kind, int Level, int State, IReadOnlySet<int> Barred);
