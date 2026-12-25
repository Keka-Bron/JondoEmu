namespace Jondo.Wakfu.Server.Data;

/// <summary>What each of the ten levels of stasis makes of a dungeon, as the client's own window tells it, in hundredths.</summary>
public static class Stasis
{
    public const int Easy = 1, Normal = 2, Highest = 10;

    private static readonly int[]
        BossHealth = [70, 100, 160, 240, 360, 520, 740, 800, 1000, 1300],
        BossDamage = [70, 100, 130, 190, 200, 210, 230, 240, 260, 280],
        ShortHealth = [70, 100, 160, 240, 400, 550, 800, 900, 1150, 1400],
        ShortDamage = [60, 100, 140, 200, 210, 220, 240, 250, 260, 270],
        LongHealth = [70, 100, 140, 210, 310, 440, 600, 660, 880, 1100],
        LongDamage = [60, 100, 130, 190, 200, 210, 230, 240, 250, 260],
        Winnings = [60, 100, 120, 160, 188, 200, 205, 210, 215, 220],
        CompetitiveWinnings = [60, 100, 140, 250, 400, 550, 600, 650, 680, 710];

    public static int Clamp(int level) => Math.Clamp(level, Easy, Highest);

    /// <param name="rooms">How many the dungeon has; a boss on its own has none.</param>
    public static int Health(int rooms, int level) => (rooms == 0 ? BossHealth : rooms is 3 or 4 ? LongHealth : ShortHealth)[Clamp(level) - 1];

    public static int Damage(int rooms, int level) => (rooms == 0 ? BossDamage : rooms is 3 or 4 ? LongDamage : ShortDamage)[Clamp(level) - 1];

    /// <summary>The experience and the luck with what the monsters leave.</summary>
    public static int Gain(int level, bool competitive) => (competitive ? CompetitiveWinnings : Winnings)[Clamp(level) - 1];
}
