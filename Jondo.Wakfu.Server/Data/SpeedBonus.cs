namespace Jondo.Wakfu.Server.Data;

/// <summary>The bonuses of the gauge of the fights, as the client lists them.</summary>
public static class SpeedBonus
{
    /// <summary>The effect of each of those that every side has; the others come with a companion or a boss.</summary>
    public static IReadOnlyList<int> ForAll(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.SpeedBonus).Rows(Read, whole: true).Where(row => row is { ForAll: true, Effects.Length: > 0 }).Select(row => row.Effects[0]).Order()];

    private static (bool ForAll, int[] Effects) Read(RowReader row)
    {
        row.Int();                                       // its number
        row.Int();                                       // whether it is good or bad
        row.Int();                                       // picture
        return (row.Bool(), row.Ints());
    }
}
