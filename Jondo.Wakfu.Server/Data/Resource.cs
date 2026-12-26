namespace Jondo.Wakfu.Server.Data;

/// <summary>The kinds of resources there are, by the client's numbers.</summary>
public enum ResourceKind
{
    Tree = 1,
    Crop = 2,
    Ore = 7,
    Plant = 10,

    /// <summary>Monsters about to come out of the ground.</summary>
    Sprout = 16,
    Fish = 20,

    /// <summary>What somebody plants to open it step by step.</summary>
    Supplies = 25,

    /// <summary>What nobody wants in a ranch: weeds, rocks and dung.</summary>
    Litter = 26,
}

/// <summary>What one can get of a resource at one of its steps.</summary>
/// <param name="Craft">The craft it is for, and at which level of it.</param>
/// <param name="Milliseconds">How long it takes.</param>
/// <param name="LootList">What it gives.</param>
/// <param name="Ratio">The experience of it.</param>
public sealed record Collect(int Id, int Craft, int Level, int Milliseconds, int LootList, float Ratio)
{
    /// <summary>The step it is left at; one it does not have is that of what has been taken.</summary>
    public int Next { get; init; }

    /// <summary>What the client asks of whoever wants it, in its own words.</summary>
    public string When { get; init; } = "";
}

/// <summary>Something that grows, or not, in the ground of the worlds.</summary>
public sealed record Resource(int Id, ResourceKind Kind)
{
    /// <summary>The step of what has just been taken.</summary>
    public const int Taken = 16;

    /// <summary>Whether nobody can stand where it is.</summary>
    public bool Blocks { get; init; }

    /// <summary>The temperatures between which it grows best.</summary>
    public int Coldest { get; init; }
    public int Warmest { get; init; }

    /// <summary>The rain it likes best: 1 none, 2 light, 3 heavy; 0 when it is all the same to it.</summary>
    public int BestRain { get; init; }

    /// <summary>Those that care for no weather have as much between both as there can be.</summary>
    public bool LikesAnyTemperature => Warmest - Coldest is 0 or >= 55;

    /// <summary>Ours: how many times longer it takes to grow; the client only says that it is slower out of what it likes, and how far it can stand.</summary>
    public double SlownessAt(float temperature)
    {
        if (LikesAnyTemperature || (temperature >= Coldest && temperature <= Warmest))
            return 1;
        int more = (Warmest - Coldest) / 2;
        return temperature >= Coldest - more && temperature <= Warmest + more ? 2 : 4;
    }

    /// <summary>The monsters it turns into; 0 is none.</summary>
    public int Family { get; init; }

    public IReadOnlyDictionary<int, IReadOnlyList<Collect>> Steps { get; init; } = new Dictionary<int, IReadOnlyList<Collect>>();

    /// <summary>The craft level it wants; 0 when it is for none.</summary>
    public int Level => Steps.Values.SelectMany(step => step).Where(collect => collect.LootList != 0).Select(collect => collect.Level).DefaultIfEmpty().Min();

    /// <summary>The last of its steps, the rarest one.</summary>
    public bool StaysAsLeft => Kind == ResourceKind.Supplies;

    public int LastStep => Steps.Keys.Where(step => step != Taken).DefaultIfEmpty(1).Max();

    public static IReadOnlyDictionary<int, Resource> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Resource).Rows(Read, whole: false).ToDictionary(resource => resource.Id);

    private static Resource Read(RowReader row)
    {
        int id = row.Int();
        var kind = (ResourceKind)row.Int();
        int rain = row.Int(), coldest = row.Short(), warmest = row.Short();
        bool blocks = row.Bool();
        row.Bool();
        row.Bool();
        row.Bool();
        row.Short();
        row.Ints();                                      // its properties
        int family = row.Ints().FirstOrDefault();
        var steps = row.Many(() =>
        {
            int step = row.Int();
            Collect[] collects = row.Many(() => ReadCollect(row));
            for (int skipped = 0; skipped < 6; skipped++) // how it looks and sounds
                row.Int();
            return (step, collects);
        });
        return new Resource(id, kind)
        {
            Coldest = coldest, Warmest = warmest, BestRain = rain, Blocks = blocks, Family = family, Steps = steps.GroupBy(each => each.step).ToDictionary(same => same.Key, same => (IReadOnlyList<Collect>)same.First().collects),
        };
    }

    private static Collect ReadCollect(RowReader row)
    {
        int id = row.Int(), craft = row.Int(), next = row.Int();
        int level = row.Int();
        row.Int();                                       // how many players it takes, and what they seem to do
        row.Int();
        int milliseconds = row.Int();
        row.Int();
        row.Int();
        string when = row.Text();
        row.Bool();
        int list = row.Int();
        float ratio = row.Float();
        row.Int();
        row.Many(() => (row.Int(), row.Short(), row.Short()));
        row.Int();
        row.Bool();
        return new Collect(id, craft, level, milliseconds, list, ratio) { Next = next, When = when };
    }
}
