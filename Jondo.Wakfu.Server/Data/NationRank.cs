namespace Jondo.Wakfu.Server.Data;

/// <summary>What somebody may be in the government of a nation.</summary>
/// <param name="Id">One bit, as the messages have it.</param>
/// <param name="Points">The points of citizenship it takes, to be given it and to keep it.</param>
public sealed record NationRank(long Id, int Points)
{
    public static IReadOnlyDictionary<long, NationRank> All(string clientFolder) => GameTable.Open(clientFolder, TableId.NationRank).Rows(row =>
    {
        int id = row.Int();
        row.Float();                                     // how much more it loses by breaking laws; the client has no use for it
        row.Text();
        return new NationRank(id, row.Int());
    }).ToDictionary(each => each.Id);
}
