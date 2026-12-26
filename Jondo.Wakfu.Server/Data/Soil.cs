namespace Jondo.Wakfu.Server.Data;

/// <summary>What grows in a kind of ground, and how well: in hundredths, for some resources and for whole kinds of them.</summary>
public sealed record Soil(int Id, IReadOnlyDictionary<int, short> Some, IReadOnlyDictionary<int, short> Kinds)
{
    public int For(Resource resource) => Some.TryGetValue(resource.Id, out short own) ? own : Kinds.GetValueOrDefault((int)resource.Kind);

    public static IReadOnlyDictionary<int, Soil> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Soil).Rows(row => new Soil(row.Int(),
            row.Many(() => (Id: row.Int(), Share: row.Short())).ToDictionary(each => each.Id, each => each.Share),
            row.Many(() => (Id: (int)row.Short(), Share: row.Short())).ToDictionary(each => each.Id, each => each.Share)), whole: true).ToDictionary(soil => soil.Id);
}
