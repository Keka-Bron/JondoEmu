using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>How many sockets an item turns out to have, and of which colours; with the client's own chances.</summary>
public static class SocketRolls
{
    public const int Red = 1, Green = 2, Blue = 3, White = 4;

    private static readonly int[] OfCount = [30, 67, 38, 15], OfColour = [100, 100, 100, 32];

    public static int Count(Item kind, Random dice) => Math.Clamp(Draw(OfCount, dice), Math.Max(1, kind.FewestSockets), kind.MostSockets);

    /// <summary>White takes any bonus.</summary>
    public static int Colour(Random dice) => Draw(OfColour, dice);

    /// <summary>The number, from 1 on, of what is drawn.</summary>
    private static int Draw(int[] weights, Random dice)
    {
        int left = dice.Next(weights.Sum()), drawn = 0;
        while ((left -= weights[drawn]) >= 0)
            drawn++;
        return drawn + 1;
    }
}
