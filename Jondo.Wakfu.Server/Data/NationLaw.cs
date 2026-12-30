namespace Jondo.Wakfu.Server.Data;

/// <summary>What a law of a nation is about; those that somebody looks after here.</summary>
public enum LawKind
{
    Disobedience = 3,
    Devotion = 4,
    ProposeDuel = 5,
    JoinUngrouped = 11,
    LoseStarted = 13,
    LoseDuel = 14,
    CatchOutlaw = 15,
    KillTeammate = 16,
    FightProtected = 18,
    CollectProtected = 20,
    DomesticTrade = 21,
    ForeignTrade = 22,
    OutlawTrade = 23,
    Opposition = 25,
    OneParty = 24,
    Activism = 26,
    WinBattle = 27,
}

/// <summary>One of the laws a nation may have, and what it costs to break it, or gives to follow it.</summary>
/// <param name="Points">Points of citizenship.</param>
/// <param name="Percent">And how much of those one has, in hundredths.</param>
public sealed record NationLaw(int Id, LawKind Kind, int Points, int Percent)
{
    /// <summary>How much of what a governor may spend on laws it takes.</summary>
    public int Cost { get; init; }

    /// <summary>It is always in force, whatever the governor says.</summary>
    public bool IsLocked { get; init; }

    /// <summary>The nations that may have it; none for all of them.</summary>
    public IReadOnlyList<int> Nations { get; init; } = [];

    /// <summary>Which of the ways to do it it is about: for the battles, the side that has won. Null for any.</summary>
    public int? Way { get; init; }

    public bool IsFor(int nation) => Nations.Count == 0 || Nations.Contains(nation);

    public static IReadOnlyList<NationLaw> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.NationLaw).Rows(row =>
    {
        int id = row.Int(), kind = row.Int();
        string[] ways = [.. row.Texts()];
        var law = new NationLaw(id, (LawKind)kind, row.Int(), row.Int()) { Cost = row.Int(), IsLocked = row.Bool(), Way = ways.Length > 0 && int.TryParse(ways[0], out int way) ? way : null };
        for (int whom = 0; whom < 3; whom++)
            row.Bool();                                  // citizens, foreigners and those of no nation: every law is for all of them
        return law with { Nations = row.Ints() };
    })];
}
