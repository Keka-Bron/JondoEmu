namespace Jondo.Wakfu.Server.Data;

/// <summary>A kind of monster, as the client's own table has it.</summary>
public sealed record Monster(int Id, int Family, int MinLevel, int MaxLevel)
{
    public int Health { get; init; }
    public int WakfuPoints { get; init; }
    public int ActionPoints { get; init; }
    public int MovementPoints { get; init; }

    public static IReadOnlyDictionary<int, Monster> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Monster).Rows(Read).ToDictionary(monster => monster.Id);

    private static Monster Read(RowReader row)
    {
        var monster = new Monster(row.Int(), row.Int(), row.Short(), row.Short());
        row.Float();
        row.Float();
        return monster with
        {
            Health = row.Int(), WakfuPoints = row.Int(), ActionPoints = row.Int(), MovementPoints = row.Int(),
        };
    }
}
