namespace Jondo.Wakfu.Server.Data;

/// <summary>A thing to use that no map has and that can be put anywhere, as the furniture is.</summary>
/// <param name="State">How it is at first; a seat that says nothing is free, and everything else is as new.</param>
/// <param name="Parameter">What it is made with, as for the ones of the maps.</param>
public sealed record ElementModel(int Id, ElementKind Kind, short State, bool Visible, bool Usable, bool Blocks, bool Hides, string Parameter)
{
    public static IReadOnlyDictionary<int, ElementModel> All(string clientFolder) => GameTable.Open(clientFolder, TableId.ElementModel).Rows(row =>
    {
        int id = row.Int();
        var kind = (ElementKind)row.Short();
        short state = row.Short();
        row.Int();                                       // a cell, which only those of the maps have, and how high it is
        row.Int();
        row.Short();
        row.Short();
        bool visible = row.Bool(), usable = row.Bool(), blocks = row.Bool(), hides = row.Bool();
        row.Byte();                                      // which way it looks at first, and what sets it off
        row.Short();
        string parameter = row.Text();
        row.Int();
        row.Ints();
        for (int left = row.Int(); left > 0; left--)
        {
            row.Int();
            row.Int();
            row.Short();
        }

        for (int left = row.Int(); left > 0; left--)
        {
            row.Short();
            row.Int();
        }

        row.Ints();
        return new ElementModel(id, kind, state >= 0 ? state : kind == ElementKind.Stool ? (short)0 : (short)1, visible, usable, blocks, hides, parameter);
    }).ToDictionary(model => model.Id);
}
