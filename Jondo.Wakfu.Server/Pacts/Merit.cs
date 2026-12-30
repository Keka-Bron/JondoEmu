namespace Jondo.Wakfu.Server.Pacts;

/// <summary>What fighting others is worth.</summary>
public static class Merit
{
    /// <summary>The orbs of glory of the battles.</summary>
    internal const int Orb = 24268;

    /// <summary>The client's: each rank takes so many points more, and only some fit in the last ones, counted from the top.</summary>
    private const int PerRank = 2000, Ranks = 10;
    private static readonly IReadOnlyDictionary<int, int> Room = new Dictionary<int, int> { [9] = 1, [8] = 1 + 7, [7] = 1 + 7 + 42 };

    /// <summary>Ours: the most a fight gives, and how far apart two have to be for one of them to be ten times as likely to win.</summary>
    private const int Most = 400, Apart = 4 * PerRank;

    public static byte RankOf(int merit, int place)
    {
        int rank = Math.Clamp(merit / PerRank, 0, Ranks - 1);
        while (Room.TryGetValue(rank, out int fit) && (place < 0 || place >= fit))
            rank--;
        return (byte)rank;
    }

    /// <summary>What beating somebody gives, more the more it was worth; the other loses half of it.</summary>
    public static int Gain(double winner, double loser) => (int)Math.Round(Most / (1 + Math.Pow(10, (winner - loser) / Apart)));
}
