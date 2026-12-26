namespace Jondo.Wakfu.Server.Data;

/// <summary>What a law of a nation is about; those that somebody looks after here.</summary>
public enum LawKind
{
    FightProtected = 18,
    CollectProtected = 20,
}

/// <summary>One of the laws a nation may have, and what it costs to break it, or gives to follow it.</summary>
/// <param name="Points">Points of citizenship.</param>
/// <param name="Percent">And how much of those one has, in hundredths.</param>
public sealed record NationLaw(int Id, LawKind Kind, int Points, int Percent)
{
    public static IReadOnlyList<NationLaw> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.NationLaw).Rows(row =>
    {
        int id = row.Int(), kind = row.Int();
        row.Texts();
        return new NationLaw(id, (LawKind)kind, row.Int(), row.Int());
    })];
}
