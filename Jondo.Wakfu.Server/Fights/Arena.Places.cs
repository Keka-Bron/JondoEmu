using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// Where each side starts from. The client has no cells of its own for it: it draws those that it is told. The game has the
/// two sides apart from each other, on cells here and there that are not the same from one fight to the next.
/// </summary>
public sealed partial class Arena
{
    /// <summary>Ours: how far the cells of a side go from the middle of them, and how far they stay at the least from those of the other.</summary>
    private const int Spread = 4, Apart = 4;

    /// <summary>Ours: how near and how far the middles of the two sides are; the more ground there is, the farther.</summary>
    private const int NearestMiddles = 6, FarthestMiddles = 11;
    private const double ShareOfGround = 0.6;

    /// <summary>How many pairs of middles are looked at: few enough for the best one not to be always the same.</summary>
    private const int Tries = 24;

    /// <summary>The ground of a fight whose cells are those the game has.</summary>
    public static Arena Of(Placement placement, WorldMaps? maps, Func<int, int, bool>? shut = null) =>
        new(placement.Start, maps, centre: placement.Middle, shut: shut);

    /// <summary>Gives each side the cells the game has for it.</summary>
    /// <returns>The middles of the two sides; null when this ground has not them, and then nothing is given.</returns>
    public (Cell First, Cell Second)? Share(Placement placement)
    {
        Cell[] first = [.. placement.Players.Select(cell => At(cell.X, cell.Y)).OfType<Cell>()];
        Cell[] second = [.. placement.Monsters.Select(cell => At(cell.X, cell.Y)).OfType<Cell>()];
        if (first.Length == 0 || second.Length == 0)
            return null;
        _sides.Clear();
        foreach (Cell cell in first)
            _sides[cell] = 0;
        foreach (Cell cell in second)
            _sides[cell] = 1;
        Cell Among(Cell[] side) => side.MinBy(one => side.Sum(other => Distance(one, other)));
        return (Among(first), Among(second));
    }

    /// <summary>Gives cells to each side, by lot, on ground from which one goes to the other and sees it.</summary>
    /// <param name="cells">How many each side has at the most.</param>
    /// <param name="needed">How many each one cannot do without.</param>
    /// <returns>The middles of the two sides; null when the ground is too little to draw anything, or is of no world, and is cut in two halves.</returns>
    public (Cell First, Cell Second)? Share(Cell first, Cell second, int cells, int needed, Random lots)
    {
        if (_maps is null)
        {
            Share(first, second, cells);
            return null;
        }

        _sides.Clear();
        Cell[] all = [.. All.OrderBy(cell => cell.X).ThenBy(cell => cell.Y)];
        int far = Math.Clamp((int)(Math.Sqrt(all.Length) * ShareOfGround), NearestMiddles, FarthestMiddles);
        var sight = new Sight(SeenAt, (_, _) => false);
        for (; far >= NearestMiddles; far--)
        {
            (Cell, Cell)? best = null;
            List<Cell>[] shared = [[], []];
            double score = double.MinValue;
            for (int left = Tries; left > 0; left--)
            {
                Cell one = all[lots.Next(all.Length)];
                Cell[] others = [.. all.Where(cell => Distance(one, cell) == far)];
                if (others.Length == 0)
                    continue;
                Cell other = others[lots.Next(others.Length)];
                if (Distance(one, first) + Distance(other, second) > Distance(one, second) + Distance(other, first))
                    (one, other) = (other, one);
                if (!sight.IsClear(one, other))
                    continue;
                Dictionary<Cell, int> fromOne = StepsFrom(one), fromOther = StepsFrom(other);
                if (!fromOne.TryGetValue(other, out int walk) || walk > 2 * far)
                    continue;
                List<Cell> Of(Dictionary<Cell, int> own, Cell middle, Cell facing) => [.. all.Where(cell => own.TryGetValue(cell, out int steps)
                    && steps <= Spread + 1 && Distance(cell, middle) <= Spread && Distance(cell, facing) - Distance(cell, middle) >= Apart)];
                List<Cell> mine = Of(fromOne, one, other), theirs = Of(fromOther, other, one);
                if (Math.Min(mine.Count, theirs.Count) < needed)
                    continue;
                // Room for both, and not far from where they have met.
                double value = Math.Min(Math.Min(mine.Count, theirs.Count), 2 * cells) - (Distance(one, first) + Distance(other, second)) / 2.0;
                if (value > score)
                    (best, shared, score) = ((one, other), [mine, theirs], value);
            }

            if (best is not { } middles)
                continue;
            for (int side = 0; side < shared.Length; side++)
                foreach (Cell cell in HereAndThere(shared[side], cells, Math.Max(needed, LeastCells), lots))
                    _sides[cell] = (byte)side;
            return middles;
        }

        Share(first, second, cells);
        return null;
    }

    /// <summary>Ours: how many cells a side has at the least, for those who come later.</summary>
    private const int LeastCells = 10;

    /// <summary>Some of the cells: those that touch none of the others taken, and more only when they are too few.</summary>
    private static IEnumerable<Cell> HereAndThere(List<Cell> from, int cells, int least, Random lots)
    {
        Cell[] mixed = [.. from];
        lots.Shuffle(mixed);
        List<Cell> taken = [];
        foreach (Cell cell in mixed)
            if (taken.Count < cells && taken.TrueForAll(each => Distance(each, cell) > 1))
                taken.Add(cell);
        return taken.Concat(mixed.Except(taken).Take(Math.Max(0, least - taken.Count)));
    }

    private Dictionary<Cell, int> StepsFrom(Cell start)
    {
        Dictionary<Cell, int> steps = new() { [start] = 0 };
        Queue<Cell> left = new([start]);
        while (left.TryDequeue(out Cell here))
            foreach (Cell next in Around(here))
                if (steps.TryAdd(next, steps[here] + 1))
                    left.Enqueue(next);
        return steps;
    }

    /// <summary>A cell is no longer, or is now, one of those a side may start from.</summary>
    internal void Give(Cell cell, int? side)
    {
        if (side is { } own)
            _sides[cell] = (byte)own;
        else
            _sides.Remove(cell);
    }
}
