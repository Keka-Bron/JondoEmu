using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>Finds the places that fences close, as the client does: whatever cannot be left without crossing a fence.</summary>
public static class Paddocks
{
    private static readonly (int X, int Y)[] Ways = [(1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1)];

    /// <param name="cells">The cells of the island.</param>
    /// <param name="fences">Those with a fence of the sort.</param>
    public static List<PaddockSheet> Of(int fence, IEnumerable<(int X, int Y)> cells, IReadOnlySet<(int X, int Y)> fences)
    {
        HashSet<(int X, int Y)> island = [.. cells], left = [.. island.Except(fences)];
        List<(HashSet<(int X, int Y)> Inside, HashSet<(int X, int Y)> Border)> found = [];
        while (left.Count > 0)
        {
            (int X, int Y) first = left.First();
            Queue<(int X, int Y)> next = new([first]);
            HashSet<(int X, int Y)> inside = [first];
            bool closed = true;
            while (closed && next.TryDequeue(out var cell))
            {
                left.Remove(cell);
                closed = island.Contains(cell);
                foreach (var beside in closed ? Beside(cell) : [])
                    if (!fences.Contains(beside) && inside.Add(beside))
                        next.Enqueue(beside);
            }

            left.ExceptWith(inside);
            if (!closed)
                continue;
            HashSet<(int X, int Y)> border = [.. inside.SelectMany(Beside).Where(cell => !inside.Contains(cell))];
            foreach (var cell in border.ToList())
                if (Beside(cell).All(each => inside.Contains(each) || border.Contains(each)))
                {
                    border.Remove(cell);
                    inside.Add(cell);
                }

            found.Add((inside, border));
        }

        while (Swallow(found))
        {
        }

        return [.. found.Select(each => new PaddockSheet(UidOf(each.Border), fence, each.Inside, each.Border))];
    }

    /// <summary>A bit for each way in which there is another fence beside a cell.</summary>
    public static int Joints(int x, int y, Func<(int X, int Y), bool> isFence) =>
        Enumerable.Range(0, Ways.Length).Where(way => isFence((x + Ways[way].X, y + Ways[way].Y))).Sum(way => 1 << way);

    public static IEnumerable<(int X, int Y)> Beside((int X, int Y) cell) => Ways.Select(way => (cell.X + way.X, cell.Y + way.Y));

    /// <summary>A place whose fences are all within another one is part of it.</summary>
    private static bool Swallow(List<(HashSet<(int X, int Y)> Inside, HashSet<(int X, int Y)> Border)> found)
    {
        for (int one = 0; one < found.Count; one++)
            for (int other = 0; other < found.Count; other++)
                if (one != other && found[one].Border.SelectMany(Beside).All(cell => Has(found[one], cell) || Has(found[other], cell)))
                {
                    found[other].Inside.UnionWith(found[one].Inside);
                    found[other].Inside.UnionWith(found[one].Border);
                    found[other].Border.ExceptWith(found[one].Border);
                    found.RemoveAt(one);
                    return true;
                }

        return false;
    }

    private static bool Has((HashSet<(int X, int Y)> Inside, HashSet<(int X, int Y)> Border) place, (int X, int Y) cell) => place.Inside.Contains(cell) || place.Border.Contains(cell);

    /// <summary>The same number for the same fences, so that the creatures in it are always where they were.</summary>
    private static long UidOf(IEnumerable<(int X, int Y)> border) =>
        border.OrderBy(cell => cell.X).ThenBy(cell => cell.Y).Aggregate(17L, (all, cell) => unchecked(all * 1_000_003 + cell.X * 4099 + cell.Y)) & long.MaxValue;
}
