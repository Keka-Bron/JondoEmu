namespace Jondo.Wakfu.Server.Data;

/// <summary>What a challenge of a fight adds to the wisdom and to the prospecting of those who meet it, when its condition holds.</summary>
public sealed record FightChallengeReward(string When, int Wisdom, int Prospecting);

/// <summary>One of the extra objectives of a fight, such as finishing everybody off at close quarters.</summary>
public sealed record FightChallenge(int Id, int Weight, string When, int State)
{
    /// <summary>The effects by which its state says that it is met, and that it is not any more; without the first one it is met by winning.</summary>
    public int Met { get; init; }
    public int Failed { get; init; }

    /// <summary>Whether any fight may have it; the others are only of some monsters.</summary>
    public bool IsCommon { get; init; }

    /// <summary>The other challenges it does not go with, and the monsters it does not go with.</summary>
    public IReadOnlyList<int> NotWith { get; init; } = [];
    public IReadOnlyList<int> NotAgainst { get; init; } = [];

    public IReadOnlyList<FightChallengeReward> Rewards { get; init; } = [];

    /// <summary>Those of the client (aLs and fjh there).</summary>
    public static IReadOnlyList<FightChallenge> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.FightChallenge).Rows(row => new FightChallenge(row.Int(), row.Int(), row.Text(), row.Int())
        {
            Met = row.Int(), Failed = row.Int(), IsCommon = row.Int() is var _ && row.Bool(), NotWith = row.Ints(), NotAgainst = row.Ints(),
            Rewards = [.. row.Many(() => (row.Int(), Reward: Read(row))).Select(each => each.Reward)],
        }, whole: true)];

    private static FightChallengeReward Read(RowReader row)
    {
        string when = row.Text();
        int wisdom = row.Short();
        return new FightChallengeReward(when, wisdom, row.Short());
    }
}

/// <summary>A monster that brings challenges of its own: how many there are of the common ones when it is there, and how many of its own.</summary>
public sealed record MonsterChallenges(int Monster, int Common, int Own, IReadOnlyList<int> From)
{
    public static IReadOnlyDictionary<int, MonsterChallenges> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.FightChallengeMonster).Rows(row => new MonsterChallenges(row.Int(), row.Short(), row.Short(), row.Ints()), whole: true)
            .ToDictionary(each => each.Monster);
}
