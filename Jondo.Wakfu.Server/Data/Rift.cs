namespace Jondo.Wakfu.Server.Data;

/// <summary>A place where monsters come in waves, one after another.</summary>
/// <param name="Teleporter">The one that takes there.</param>
/// <param name="Monsters">Those who may come.</param>
public sealed record Rift(int Id, long World, int Level, int Teleporter, IReadOnlyList<int> Monsters)
{
    /// <summary>One of the hard ones, where the bosses come.</summary>
    public bool Ultimate { get; init; }

    /// <summary>
    /// The states of the client for what goes on in a rift: how far the waves have got, on who comes in them, which makes them stronger;
    /// what a party gets for each fighter it lacks and for a hard rift, which adds up; and what each wave adds to the experience and
    /// the loot, with one of its own for the hard ones.
    /// </summary>
    internal const int WaveState = 6807, PartyState = 6808;
    internal int LootState => Ultimate ? 6843 : 6820;

    /// <summary>
    /// The level that one of its monsters is worth. They are raised to that of the players, but what they can do grows by the steps of their own kind, and is nowhere near that
    /// of those who are of that level: a Gobball of 245 has a twentieth of their health. So they are worth no more than in a fight of their own level, or of that of the rift.
    /// </summary>
    internal int WorthAt(Monster kind, int level) => Math.Min(level, Math.Max(kind.MaxLevel, Level));

    /// <summary>
    /// The list of the client that each rift draws from: the six materials of its regions are of the levels of the rifts there are in them (Astrub Rock 21, Sufokia
    /// Marble 66, Frigost Horn 111, Bonta Mallet 141, Moon Residue 171 and Basalt 216), and their lists come in that order. The two of the hard rifts have the
    /// two materials that their keys are made of. The others have none.
    /// </summary>
    internal int Materials => Id switch { 3 => 3338, 4 => 3339, 19 => 3340, 6 => 3341, 7 => 3342, 25 => 3343, 5 => 3374, 8 => 3375, _ => 0 };

    public static IReadOnlyDictionary<int, Rift> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.InfiniteWaves).Rows(row =>
        {
            int id = row.Int();
            var rift = new Rift(id, row.Int(), row.Int(), row.Int(), row.Ints());
            const int ultimate = 6;
            return rift with { Ultimate = row.Many(() => (Outside: row.Long(), Kind: row.Short())).Any(each => each.Kind == ultimate) };
        }, whole: true).ToDictionary(rift => rift.Id);
}
