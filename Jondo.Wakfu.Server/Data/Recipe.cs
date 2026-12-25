namespace Jondo.Wakfu.Server.Data;

/// <summary>Something that can be made of other things.</summary>
/// <param name="Craft">The craft it is of, and the level of it one needs.</param>
public sealed record Recipe(int Id, int Craft, int Level, long Milliseconds, int Experience)
{
    public string When { get; init; } = "";

    /// <summary>How likely it is to come out, in hundredths.</summary>
    public int Luck { get; init; } = 100;

    public IReadOnlyList<(int Item, int Quantity)> Ingredients { get; init; } = [];
    public IReadOnlyList<(int Item, int Quantity)> Products { get; init; } = [];

    public static IReadOnlyDictionary<int, Recipe> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Recipe).Rows(Read, whole: true).ToDictionary(recipe => recipe.Id);

    private static Recipe Read(RowReader row)
    {
        int id = row.Int(), craft = row.Int();
        long time = row.Long();
        string when = row.Text();
        row.Text();                                      // who may see it
        row.Bool();
        int level = row.Int();
        row.Ints();
        int experience = row.Int();
        row.Ints();                                      // the kinds of tables it is made on
        int luck = row.Int();
        row.Bool();
        row.Long();                                      // from when until when
        row.Long();
        row.Int();                                       // the item it is an improvement of
        return new Recipe(id, craft, level, time, experience)
        {
            When = when, Luck = luck,
            Ingredients = row.Many(() =>
            {
                (int, int) one = (row.Int(), row.Short());
                row.Short();
                return one;
            }),
            Products = row.Many<(int, int)>(() => (row.Int(), row.Short())),
        };
    }
}

/// <summary>A table of the world to make things on, and which.</summary>
public sealed record CraftTable(int Id, int Craft, IReadOnlySet<int> Recipes)
{
    public static IReadOnlyDictionary<int, CraftTable> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.CraftTable).Rows(row =>
        {
            int id = row.Int();
            row.Int();                                   // how it looks and what one seems to do on it
            row.Int();
            return new CraftTable(id, row.Int(), row.Ints().ToHashSet());
        }, whole: true).ToDictionary(table => table.Id);
}
