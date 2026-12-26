namespace Jondo.Wakfu.Server.Data;

/// <summary>A breed a player can be: what it starts with and what each level gives it.</summary>
public sealed record Breed(int Id, string Name)
{
    public required IReadOnlyDictionary<FighterStat, int> Start { get; init; }
    /// <summary>What it is by itself in every fight: some states, each with its level. Those of its own spells that no deck has come with them.</summary>
    public IReadOnlyList<(int State, int Level)> States { get; init; } = [];

    public IReadOnlyDictionary<FighterStat, float> Gain { get; init; } = new Dictionary<FighterStat, float>();

    public int At(FighterStat of, int level) =>
        Start.GetValueOrDefault(of) + (int)MathF.Floor(level * Gain.GetValueOrDefault(of));

    public static IReadOnlyDictionary<int, Breed> All(string clientFolder)
    {
        Dictionary<int, Dictionary<FighterStat, float>> gains = GameTable.Open(clientFolder, TableId.LevelGain)
            .Rows(ReadGain, whole: true).ToDictionary(gain => gain.Breed, gain => gain.Gain);
        return GameTable.Open(clientFolder, TableId.AvatarBreed).Rows(Read, whole: true)
            .Select(breed => gains.TryGetValue(breed.Id, out var gain) ? breed with { Gain = gain } : breed)
            .ToDictionary(breed => breed.Id);
    }

    private static Breed Read(RowReader row)
    {
        int id = row.Int();
        string name = row.Text();
        row.Int();
        var start = new Dictionary<FighterStat, int>
        {
            [FighterStat.Health] = row.Int(),
            [FighterStat.ActionPoints] = row.Int(),
            [FighterStat.MovementPoints] = row.Int(),
            [FighterStat.WakfuPoints] = row.Int(),
            [FighterStat.Initiative] = row.Int(),
            [FighterStat.CriticalHit] = row.Int(),
            [FighterStat.Fumble] = row.Int(),
            [FighterStat.Wisdom] = row.Int(),
            [FighterStat.Lock] = row.Int(),
            [FighterStat.Dodge] = row.Int(),
            [FighterStat.Prospecting] = row.Int(),
            [FighterStat.KnockOutTurns] = row.Int(),
        };
        row.Int();                                       // its blow without a weapon
        row.Bytes();                                     // elements of its spells
        row.Floats();
        short[] states = row.Shorts();                   // each with its level and a mark
        row.Ints();                                      // spells the creation screen shows
        row.Shorts();                                    // what it is good at, for the same screen
        row.Short();
        return new Breed(id, name) { Start = start, States = [.. states.Chunk(3).Where(each => each.Length == 3).Select(each => ((int)each[0], (int)each[1]))] };
    }

    private static (int Breed, Dictionary<FighterStat, float> Gain) ReadGain(RowReader row)
    {
        int breed = row.Short();
        Dictionary<FighterStat, float> gain = [];
        for (int left = row.Int(); left > 0; left--)
            gain[(FighterStat)row.Byte()] = row.Float();
        return (breed, gain);
    }
}
