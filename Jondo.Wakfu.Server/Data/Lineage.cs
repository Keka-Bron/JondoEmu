namespace Jondo.Wakfu.Server.Data;

/// <summary>One of the six dragons a Bellaphone can follow: it says what its Bellaura does.</summary>
/// <param name="States">What it is in a fight at each level of it, from none on.</param>
/// <param name="IsFirst">Whether it goes with whoever has not chosen.</param>
public sealed record Lineage(int Id, IReadOnlyList<int> States, bool IsFirst)
{
    /// <summary>The one breed that has them.</summary>
    public const int Breed = 20;

    public int StateAt(int level) => States[Math.Clamp(level, 0, States.Count - 1)];

    public static IReadOnlyList<Lineage> All(string clientFolder) => [.. GameTable.Open(clientFolder, TableId.BellaphoneLineage).Rows(Read, whole: true).OrderBy(each => each.Id)];

    private static Lineage Read(RowReader row)
    {
        int id = row.Int();
        int[] states = row.Ints();
        row.Ints();                                      // the spells it makes better
        return new Lineage(id, states, row.Bool());
    }
}
