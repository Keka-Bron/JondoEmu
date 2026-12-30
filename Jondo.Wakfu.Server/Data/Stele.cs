namespace Jondo.Wakfu.Server.Data;

/// <summary>Something a stele can make the boss of its dungeon be.</summary>
/// <param name="Weight">How much harder it is; the better winnings ask for more of it.</param>
public sealed record SteleTrial(int Id, int Weight, int State);

/// <summary>Something the boss leaves because of a stele.</summary>
/// <param name="Fixed">Part of the fixed tier bonus.</param>
public sealed record SteleReward(int Id, int Item, int Quantity, bool Fixed);

/// <summary>The winnings there are from some difficulty on.</summary>
/// <param name="Choices">How many of those to choose from it shows.</param>
public sealed record SteleTier(int Id, int Weight, int Choices, IReadOnlyList<SteleReward> Choose, IReadOnlyList<SteleReward> Always);

/// <summary>A stone in the room of a boss that makes it harder, for more.</summary>
/// <param name="Prices">The activation cost, followed by the price per additional pick.</param>
public sealed record Stele(int Id, string When, IReadOnlyList<(int Item, int Quantity)> Prices, IReadOnlyList<SteleTrial> Trials, IReadOnlyList<SteleTier> Tiers)
{
    /// <summary>Whether what there is to choose changes from time to time.</summary>
    public bool Rotates { get; init; }

    /// <summary>All that there is to choose in a stele that changes, whatever the difficulty.</summary>
    public IReadOnlyList<SteleReward> Pool { get; init; } = [];

    /// <summary>Whether it only wakes for those who are there at the level of the dungeon.</summary>
    public bool OnlyCompetitive => When.Contains("GetInstanceLevelMax");

    public static IReadOnlyDictionary<int, Stele> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Stele).Rows(Read, whole: true).ToDictionary(stele => stele.Id);

    private static Stele Read(RowReader row)
    {
        int id = row.Int();
        row.Int();                                       // how it looks
        bool rotates = row.Bool();
        string when = row.Text();
        (int, int)[] first = Costs(row), second = Costs(row);
        SteleTrial[] trials = row.Many(() => new SteleTrial(row.Int(), row.Int(), row.Int()));
        SteleReward[] pool = Rewards(row);
        return new Stele(id, when, [.. first, .. second], trials, row.Many(() =>
        {
            int tier = row.Int(), weight = row.Int();
            row.Int();                                   // how many of them are free: one in all that stand somewhere
            int limit = row.Short();
            var fixedBonus = Rewards(row);
            return new SteleTier(tier, weight, limit, Rewards(row), fixedBonus);
        })) { Rotates = rotates, Pool = pool };
    }

    private static (int, int)[] Costs(RowReader row) => row.Many(() =>
    {
        (int, int) price = (row.Int(), row.Int());
        row.Long();                                      // what each one more would cost, where several can be used
        return price;
    });

    private static SteleReward[] Rewards(RowReader row) => row.Many(() =>
    {
        var reward = new SteleReward(row.Int(), row.Int(), row.Int(), row.Bool());
        row.Int();
        return reward;
    });
}
