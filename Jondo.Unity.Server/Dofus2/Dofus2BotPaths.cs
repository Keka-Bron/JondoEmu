using System.Collections.Concurrent;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>How a simulated player finds its way: the walk to a cell, the ways out of a map, and how long the client's character takes.</summary>
internal static class Dofus2BotPaths
{
    private static readonly (int X, int Y)[] Steps = [(1, 0), (0, -1), (-1, 0), (0, 1), (1, 1), (1, -1), (-1, -1), (-1, 1)];

    /// <summary>The walk between two cells in the eight directions, never between two walls; empty when there is none.</summary>
    public static List<int> Find(long map, int from, int to)
    {
        if (from == to || !Dofus2Maps.IsWalkable(map, to)) return [];
        var before = new Dictionary<int, int> { [from] = -1 };
        var cost = new Dictionary<int, int> { [from] = 0 };
        var open = new PriorityQueue<int, int>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out int cell, out int paid))
        {
            if (cell == to) break;
            if (paid > cost[cell]) continue;
            var (x, y) = Dofus2Maps.Point(cell);
            foreach (var (dx, dy) in Steps)
            {
                int next = Dofus2Maps.CellAt(x + dx, y + dy);
                if (next < 0 || !Dofus2Maps.IsWalkable(map, next)) continue;
                bool across = dx != 0 && dy != 0;
                if (across && (!Open(x + dx, y) || !Open(x, y + dy))) continue;
                int total = cost[cell] + (across ? 3 : 2);
                if (cost.TryGetValue(next, out int known) && known <= total) continue;
                (cost[next], before[next]) = (total, cell);
                open.Enqueue(next, total);
            }
        }
        if (!before.ContainsKey(to)) return [];
        var path = new List<int>();
        for (int cell = to; cell >= 0; cell = before[cell]) path.Add(cell);
        path.Reverse();
        return path;

        bool Open(int x, int y) => Dofus2Maps.CellAt(x, y) is >= 0 and var beside && Dofus2Maps.IsWalkable(map, beside);
    }

    /// <summary>A walk as the client compresses it: its start, where it turns and its end, each with the way it goes on.</summary>
    public static List<uint> Corners(IReadOnlyList<int> path)
    {
        var corners = new List<uint>();
        int before = -1;
        for (int i = 0; i < path.Count; i++)
        {
            int way = i + 1 < path.Count ? Dofus2Maps.Direction(path[i], path[i + 1]) : before;
            if (way != before || i == path.Count - 1) corners.Add((uint)(way << 12 | path[i]));
            before = way;
        }
        return corners;
    }

    /// <summary>What the client's character takes for one step: it runs unless the walk is a very short one.</summary>
    public static int StepTime(int from, int to, bool runs) => (Dofus2Maps.Direction(from, to), runs) switch
    {
        (0 or 4, true) => 255, (2 or 6, true) => 150, (_, true) => 170,
        (0 or 4, false) => 510, (2 or 6, false) => 425, _ => 480,
    };

    public const int ShortWalk = 3;

    /// <summary>A cell where stopping starts nothing: no way out, no hole in the floor, nobody's group.</summary>
    public static bool MayStop(long map, int cell) =>
        Dofus2Maps.IsWalkable(map, cell) && !Dofus2Maps.IsMapChange(map, cell) && Dofus2Interactives.FloorWarp(map, cell) is null
        && !Dofus2Houses.IsWayOut(map, cell) && Dofus2Monsters.At(map, cell) is null;

    private static readonly ConcurrentDictionary<long, List<(long To, int[] Cells)>> Exits = new();

    /// <summary>The streets and fields next to a map, each with the border cells that lead there; worked out once.</summary>
    public static IReadOnlyList<(long To, int[] Cells)> WaysOut(long map) => Exits.GetOrAdd(map, Read);

    private static List<(long, int[])> Read(long map)
    {
        var (top, bottom, left, right) = Dofus2Maps.Neighbours(map);
        var ways = new List<(long, int[])>();
        foreach (var (to, side) in new (long, Func<int, bool>)[]
                 {
                     (top, c => c < 28), (bottom, c => c >= 532), (left, c => c % 14 == 0), (right, c => c % 14 == 13),
                 })
        {
            // Where the server leads elsewhere than the client's file says is no street to stroll along.
            if (to == map || !Dofus2Maps.Exists(to) || !Dofus2Interactives.IsOutdoor(to) || Dofus2Tutorial.Is(to)
                || Dofus2Dungeons.IsRoom(to) || Dofus2Edges.Of(map, to) is not null) continue;
            var cells = Enumerable.Range(0, 560).Where(c => side(c) && Dofus2Maps.IsWalkable(map, c) && Dofus2Maps.IsMapChange(map, c)).ToArray();
            if (cells.Length > 0) ways.Add((to, cells));
        }
        return ways;
    }
}
