namespace Jondo.Unity.World.Maps;

/// <summary>
/// How long the client takes to show a walk on a map, cell by cell: how it moves whoever is told to go along a path.
/// </summary>
/// <remarks>
/// Read in the 3.6.10.11 client (<c>ws.rcw</c>, which picks the way of moving, and <c>wz</c>, with the speeds) and the same
/// in 3.8.2.5: a path of three cells or fewer is walked, a longer one run, and on a mount it is run faster still. Inside a haven
/// bag whoever is on foot runs the short ones too.
/// </remarks>
public sealed record Gait(int Straight, int Horizontal, int Vertical)
{
    public static Gait Walking { get; } = new(480, 510, 425);
    public static Gait Running { get; } = new(136, 204, 120);
    public static Gait Riding { get; } = new(115, 170, 102);

    /// <summary>The longest path that is walked, in cells, the first one among them.</summary>
    public const int LongestWalked = 3;

    /// <param name="cells">How many cells the path has, the one it starts from among them.</param>
    /// <param name="slowly">Whether it cannot run or does not want to: overloaded, or walking with care.</param>
    public static Gait Of(int cells, bool mounted, bool slowly = false, bool havenBag = false)
        => slowly || (cells <= LongestWalked && (mounted || !havenBag)) ? Walking : mounted ? Riding : Running;

    /// <summary>Milliseconds from a cell to the next one of a path.</summary>
    public int Step(int from, int to)
    {
        var (x, y) = MapGeometry.CellToPoint(from);
        var (toX, toY) = MapGeometry.CellToPoint(to);
        int dx = toX - x, dy = toY - y;
        int steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)));
        return steps * (dx == dy ? Horizontal : dx == -dy ? Vertical : Straight);
    }
}
