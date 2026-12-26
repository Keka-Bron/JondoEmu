namespace Jondo.Wakfu.Server.Data;

/// <summary>A change of weather that a territory can buy.</summary>
/// <param name="Lasts">In a unit that the client does not say.</param>
/// <param name="Warmer">In degrees.</param>
/// <param name="Windier">Of the strongest wind, which is 1.</param>
public sealed record ClimateBonus(int Id, int Lasts, int Price, float Warmer, float Windier)
{
    /// <summary>How many times more it rains, which the client only says in its texts: 0 for a sure drought, with no end for sure rain.</summary>
    public double Wetter => Id switch
    {
        8 or 9 => Much,
        11 or 13 or 15 => Some,
        7 or 10 => 1 / Much,
        12 or 14 or 16 => 1 / Some,
        21 => double.PositiveInfinity,
        22 => 0,
        _ => 1,
    };

    /// <summary>Ours: as much as it says "considerably" and "slightly".</summary>
    private const double Much = 4, Some = 2;

    public static IReadOnlyDictionary<int, ClimateBonus> All(string clientFolder) => GameTable.Open(clientFolder, TableId.ClimateBonus).Rows(row =>
    {
        int id = row.Int();
        row.Int();
        row.Text();                                      // when it can be
        return new ClimateBonus(id, row.Int(), row.Short(), row.Float(), row.Float());
    }, whole: true).ToDictionary(bonus => bonus.Id);

    /// <summary>Those that are sold together.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<int>> Lists(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.ClimateBonusList).Rows(row => (Id: row.Int(), Of: row.Ints()), whole: true).ToDictionary(list => list.Id, list => (IReadOnlyList<int>)list.Of);
}
