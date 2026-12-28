namespace Jondo.Wakfu.Server.Data;

/// <summary>The experience each level asks for, worked out as the client does: so many monsters of the level before.</summary>
public static class Experience
{
    /// <summary>What is left of the experience that the client keeps for quests and challenges: five of each thirteen, and half more for those who pay, as all do here.</summary>
    public const double OfRewards = 5.0 / 13 * 1.5;

    // Fixed achievement rewards in the 1.94.3 journal, rounded before
    // secondary-character bonuses. Level-based rewards use a different scale.
    internal static long FixedQuest(int value) => (long)Math.Round(value * 1.1538m, MidpointRounding.AwayFromZero);

    public const int MaxLevel = 246;

    private static readonly long[] Totals = Build();

    /// <summary>All the experience a character has when it gets to that level.</summary>
    public static long Of(int level) => Totals[Math.Clamp(level, 1, MaxLevel) - 1];

    public static int LevelAt(long experience)
    {
        int found = Array.BinarySearch(Totals, experience);
        return Math.Max(1, found >= 0 ? found + 1 : ~found);
    }

    /// <summary>What an ordinary monster of that level is worth: the measure the whole table is made with.</summary>
    public static long OfMonster(int level)
    {
        level = Math.Max(1, level);
        double worth = level < 57
            ? 100.0 * level + 1.5 * Math.Pow(level, 2.2) + 630.0 * Math.Pow(level / 20.0, 4)
            : 8860.0 * Math.Pow(2, level / 21.0);
        return (long)Math.Floor(worth + 0.5);
    }

    private static double MonstersAt(int level) => level switch
    {
        < 98 => Math.Pow(level, 0.8),
        < 170 => Math.Pow(level - 79, 1.25),
        < 200 => Math.Pow(level - 105, 1.35),
        _ => Math.Pow(level - 119, 1.4),
    };

    private static long[] Build()
    {
        var totals = new long[MaxLevel];
        double sum = 0;
        for (int level = 1; level < totals.Length; level++)
        {
            sum += OfMonster(level) * Math.Max(1, MonstersAt(level));
            totals[level] = (long)Math.Floor(sum);
        }

        return totals;
    }
}
