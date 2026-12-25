namespace Jondo.Wakfu.Server.Data;

/// <summary>A family of monsters and the wider one it is part of.</summary>
public sealed record MonsterFamily(int Id, int Parent, int Kind)
{
    public static IReadOnlyDictionary<int, MonsterFamily> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.MonsterType)
            .Rows(row => new MonsterFamily(row.Int(), row.Int(), row.Byte()), whole: true).ToDictionary(family => family.Id);
}
