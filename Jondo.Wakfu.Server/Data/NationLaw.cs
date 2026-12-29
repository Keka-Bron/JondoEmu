namespace Jondo.Wakfu.Server.Data;

/// <summary>What a law of a nation is about; those that somebody looks after here.</summary>
public enum LawKind
{
    Disobedience = 3,
    Devotion = 4,
    CatchOutlaw = 15,
    FightProtected = 18,
    CollectProtected = 20,
    DomesticTrade = 21,
    ForeignTrade = 22,
    Opposition = 25,
    OneParty = 24,
    Activism = 26,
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

    public bool IsFor(int nation) => Nations.Count == 0 || Nations.Contains(nation);

    public static IReadOnlyList<NationLaw> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.NationLaw).Rows(row =>
    {
        int id = row.Int(), kind = row.Int();
        row.Texts();
        var law = new NationLaw(id, (LawKind)kind, row.Int(), row.Int()) { Cost = row.Int(), IsLocked = row.Bool() };
        for (int whom = 0; whom < 3; whom++)
            row.Bool();                                  // citizens, foreigners and those of no nation: every law is for all of them
        return law with { Nations = row.Ints() };
    })];
}
