using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// A stretch of a world where some monsters live. The client does not say where they are, so these are ours: they
/// ship with the server in <c>Content/monsters.json</c>.
/// </summary>
/// <param name="Monsters">The kinds that may come, all of them equally often.</param>
/// <param name="Groups">How many groups there are at a time.</param>
public sealed record MonsterArea(long World, int X, int Y, int Radius, int Groups, IReadOnlyList<int> Monsters)
{
    /// <summary>What it is, for whoever reads the file.</summary>
    public string Name { get; init; } = "";
    /// <summary>The cells the game starts a fight from in this room of a dungeon, where they are known.</summary>
    public Placement? Placement { get; init; }

    /// <summary>The ground of every fight in this room of a dungeon, wherever in it somebody attacks: a cell of it and its middle.</summary>
    [JsonIgnore]
    public (Place Start, int X, int Y)? Field { get; init; }

    /// <summary>A story ally and the conditions for the encounter and for joining the party.</summary>
    public int Ally { get; init; }
    public string AllyWhen { get; init; } = "";
    public string When { get; init; } = "";

    /// <summary>The days it is there, in the client's words of dates, when it is only for a feast; empty is always.</summary>
    public string During { get; init; } = "";

    /// <summary>In a story room the encounter is visible only during its step.</summary>
    public bool Staged { get; init; }
    public int Smallest { get; init; } = 1;
    public int Biggest { get; init; } = 3;

    /// <summary>How often a group is of one, of two and so on, in parts; null when all the sizes come equally.</summary>
    [JsonIgnore]
    public IReadOnlyList<int>? Sizes { get; init; }

    internal int SizeFor(Random dice)
    {
        if (Together)
            return Monsters.Count;
        if (Sizes is null)
            return dice.Next(Smallest, Biggest + 1);
        int left = dice.Next(Sizes.Sum()), size = 0;
        while (left >= Sizes[size])
            left -= Sizes[size++];
        return size + 1;
    }

    /// <summary>The highest level that comes, whatever the kind may reach; zero is no limit.</summary>
    public int MaxLevel { get; init; }

    /// <summary>The level of the kinds that take that of whoever they meet.</summary>
    [JsonIgnore]
    public int Level { get; init; }

    /// <summary>Who is always one of each group, when there is somebody; 0 is nobody.</summary>
    public int Leader { get; init; }

    /// <summary>
    /// How many go in the hordes, and with an archmonster: its leader and seven of the ordinary ones of its family. The game's
    /// developers told it of the hordes when they brought them, and those who play the official game say it of both.
    /// </summary>
    internal const int Horde = 8;

    /// <summary>The most of a kind that go with a leader.</summary>
    internal const int MostAlike = 3;

    /// <summary>
    /// Those who go with a leader: at least one of each kind while there is room, and three of a kind at most. Only a family of
    /// one or two kinds has more of each, for the group to be whole.
    /// </summary>
    internal static IReadOnlyList<T> Following<T>(IReadOnlyList<T> kinds, int count, Random dice)
    {
        List<T> all = [];
        while (kinds.Count > 0 && all.Count < count)
        {
            int most = all.Count < kinds.Count ? 1 : MostAlike;
            T[] next = [.. kinds.Where(kind => all.Count(each => Equals(each, kind)) < most)];
            all.Add(next.Length > 0 ? next[dice.Next(next.Length)] : kinds[dice.Next(kinds.Count)]);
        }

        return all;
    }

    /// <summary>What is drawn for it goes by this number, the same each time; 0 when it is drawn anew for each group.</summary>
    [JsonIgnore]
    public int Lot { get; init; }

    /// <summary>Whether its groups have at least one of each kind and three of a kind at most, as those of a leader have.</summary>
    [JsonIgnore]
    public bool Mixed { get; init; }

    /// <summary>Whether every group is one of each kind, as many times as the kind is there.</summary>
    public bool Together { get; init; }

    /// <summary>Whether they do not come back once they are gone.</summary>
    [JsonIgnore]
    public bool Passing { get; init; }

    /// <summary>The ground they are on, when it is not a circle around a cell.</summary>
    [JsonIgnore]
    public IReadOnlyList<Place>? Ground { get; init; }

    /// <summary>The dungeon it is a room of, and who is always in its group when it is the last one; 0 is none.</summary>
    public int Dungeon { get; init; }
    public int Boss { get; init; }

    /// <summary>The area of the client that goes along the edge of its fights; 0 is one that does nothing.</summary>
    public int Border { get; init; }

    /// <summary>What lies on the ground of its fights from the first turn on, by the number of the client's area, and on which cell.</summary>
    [JsonIgnore]
    public IReadOnlyList<(int Area, int X, int Y)> Laid { get; init; } = [];

    /// <summary>The states its boss is in at the first level or at the second, by lot for each group that comes: they are the rules of that fight.</summary>
    [JsonIgnore]
    public IReadOnlyList<int> Drawn { get; init; } = [];

    /// <summary>The cells its monsters never leave; null when they only keep near their place.</summary>
    [JsonIgnore]
    public Func<Place, bool>? Within { get; init; }

    /// <summary>Which room of it, and how many groups have to be beaten there before this one comes.</summary>
    [JsonIgnore]
    public int Room { get; init; }
    [JsonIgnore]
    public int Order { get; init; }

    private static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    private sealed record QuestAreas(IReadOnlyList<MonsterArea> Areas);

    /// <summary>The places of our own and those where the quests have something to beat.</summary>
    public static IReadOnlyList<MonsterArea> Load(string contentFolder)
    {
        T? Read<T>(string name) where T : class =>
            Path.Combine(contentFolder, name) is var file && File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file), Format) : null;
        return [.. Read<List<MonsterArea>>("monsters.json") ?? [], .. Read<QuestAreas>("quest_monsters.json")?.Areas ?? [],
            .. NpcContent.Stories(contentFolder).SelectMany(story => Read<QuestAreas>(story)?.Areas ?? [])];
    }
}
