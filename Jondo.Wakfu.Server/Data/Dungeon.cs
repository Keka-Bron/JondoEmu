namespace Jondo.Wakfu.Server.Data;

/// <summary>A dungeon: the world it is in, the one it is entered from, and who waits inside.</summary>
/// <param name="Rooms">How many it has, by the kind the client gives it; 0 is a boss on its own, and rifts have their own numbers.</param>
/// <param name="Monsters">Its kinds of monsters, the boss among them.</param>
public sealed record Dungeon(int Id, int Level, long Entry, long World, int Rooms, IReadOnlyList<int> Monsters)
{
    /// <summary>Whether whoever goes in chooses how hard it is.</summary>
    public bool HasStasis { get; init; }

    /// <summary>
    /// Whether it is always played for the competition, whatever is asked for: the box is ticked in the window of its door and cannot be changed. So are the
    /// bosses on their own and the dungeons for three.
    /// </summary>
    public bool AlwaysCompetitive { get; init; }

    /// <summary>
    /// Those whose boss is only scored, by the list that the client has of them in its code (eZe): it does not ask how hard they are to be, which is always the
    /// second level of stasis, and nobody is lowered in them.
    /// </summary>
    public bool IsScored => Id is 131 or 219 or 181 or 203 or 204 or 206 or (>= 220 and <= 225);

    // The layout and the scaling profile can differ, e.g. Nox is a standalone fight with short dungeon scaling.
    public string StasisTooltip { get; init; } = "";

    public int StasisProfile
    {
        get
        {
            const string prefix = "stasis.dungeon.tooltip.bonus.type.";
            if (!StasisTooltip.StartsWith(prefix, StringComparison.Ordinal))
                return Rooms;
            var type = StasisTooltip.AsSpan(prefix.Length);
            int separator = type.IndexOf('.');
            return int.TryParse(separator < 0 ? type : type[..separator], out int profile) && profile is >= 0 and <= 4
                ? profile : Rooms;
        }
    }

    /// <summary>The highest level a player may have to go in for the competition: dungeons go by groups of levels.</summary>
    public int HighestLevel => LevelBracket.Holding(Level)?.Level ?? WakfuRules.MostLevel;

    public static IReadOnlyDictionary<int, Dungeon> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Dungeon).Rows(Read, whole: true).ToDictionary(dungeon => dungeon.Id);

    private static Dungeon Read(RowReader row)
    {
        int id = row.Int(), level = row.Short();
        row.Short();
        long entry = row.Long();
        long[] worlds = row.Many(row.Long);
        bool stasis = row.Bool(), always = row.Bool();
        row.Bool();
        row.Ints();
        row.Int();
        string tooltip = row.Text();
        int rooms = row.Short();
        row.Int();
        return new Dungeon(id, level, entry, worlds.Length > 0 ? worlds[0] : 0, rooms, row.Ints()) { HasStasis = stasis, AlwaysCompetitive = always, StasisTooltip = tooltip };
    }
}
