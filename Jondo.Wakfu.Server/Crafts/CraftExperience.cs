namespace Jondo.Wakfu.Server.Crafts;

/// <summary>The levels of the crafts, with the client's own sums.</summary>
public static class CraftExperience
{
    /// <summary>What one gets for something of one's level.</summary>
    public const int Each = 100;

    /// <summary>What is this far below one's level begins to teach less, and a bit further, nothing.</summary>
    private const int Easy = 20, Teaches = 10;

    /// <summary>The level where the sum changes.</summary>
    private const int Turning = 21;

    private const float Early = 18.75f, Late = 33.333332f;

    /// <summary>All the experience a level takes.</summary>
    public static long Of(int level) => level <= 1 ? 0
        : level <= Turning ? (long)Math.Ceiling(Early * (level - 1) * (level - 1)) : (long)Math.Ceiling(Late * (level - 6) * (level - 6));

    public static int LevelAt(long experience) => experience <= 0 ? 1
        : experience <= Of(Turning) ? (int)(1 + Math.Sqrt(experience / Early)) : (int)(6 + Math.Sqrt(experience / Late));

    /// <param name="ratio">How much better than usual it is.</param>
    public static long Gain(int level, int of, float ratio)
    {
        double above = level - (of + Easy), all = Each * ratio;
        return above >= Teaches ? 0 : (long)Math.Round(above <= 0 ? all : all * (1 + Math.Cos(above * Math.PI / Teaches)) / 2);
    }
}
