namespace Jondo.Wakfu.Server.Data;

/// <summary>A rank of what its client calls a troupe: all the characters and companions of an account.</summary>
/// <param name="Id">What the conditions compare with.</param>
public sealed record CompanyRank(int Id, int From, int To)
{
    /// <summary>What each level of a character is worth, and each of a companion; its client says so where it explains the ranks.</summary>
    public const int OfCharacter = 3, OfCompanion = 1;

    public static IReadOnlyList<CompanyRank> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.CompanyRank).Rows(row =>
    {
        int id = row.Int();
        row.Short();                                     // its drawing and its number
        row.Short();
        return new CompanyRank(id, row.Short(), row.Short());
    }, whole: true)];

    /// <summary>The rank of so many points; past the last one, the last (eXf.qY).</summary>
    public static int Of(IReadOnlyList<CompanyRank> all, int points) =>
        (all.FirstOrDefault(rank => rank.From <= points && points <= rank.To) ?? all.MaxBy(rank => rank.To))?.Id ?? 0;
}
