using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Arena
{
    internal int Border { get; set; } = 0;
    internal bool Outdoor { get; private set; }

    private IEnumerable<Cell> Walking(Cell from) => Around(from).Where(next => IsStep(next, from));
    internal bool Interior(Cell cell) => !IsEdge(cell) && Walking(cell).Count() == Ways.Length;

    // Keep the walk between the two participants, including bends around obstacles.
    // Grow from that path in layers. The size budget is a server tuning parameter.
    internal bool ShapeOutdoor(Place first, Place second, int opponents, WorldRooms? rooms = null)
    {
        if (WayWithin(first, second, rooms) is not { } previous)
            return false;
        Cell a = new(first.X, first.Y, first.Altitude), b = new(second.X, second.Y, second.Altitude);
        Queue<Cell> pending = [];
        HashSet<Cell> kept = [];
        for (Cell cell = b; kept.Add(cell); cell = previous[cell])
            pending.Enqueue(cell);
        int budget = Math.Clamp(72 + 12 * opponents + 3 * kept.Count, 80, 200);
        if (kept.Count > budget)
            return false;
        while (kept.Count < budget && pending.TryDequeue(out var from))
            foreach (var next in Walking(from))
                if (kept.Count < budget && kept.Add(next))
                    pending.Enqueue(next);
        if (kept.Count < 50)
            return false;
        foreach (var cell in All.Except(kept).ToArray())
            _ground.Remove((cell.X, cell.Y));
        return Outdoor = All.Count(Interior) >= 2 * Math.Max(6, opponents);
    }

    /// <summary>
    /// The way between two, by the cell that each is come to from, over the ground that can be seen from both: what is behind a threshold goes from the
    /// ground, whether or not there is room to shape a fight in what is left. Null when there is no way.
    /// </summary>
    internal Dictionary<Cell, Cell>? WayWithin(Place first, Place second, WorldRooms? rooms)
    {
        Cell a = new(first.X, first.Y, first.Altitude), b = new(second.X, second.Y, second.Altitude);
        if (At(a.X, a.Y) != a || At(b.X, b.Y) != b)
            return null;
        // Astrub streets and rooms share a world and can even share an altitude.
        // On this map the low topology bit changes across the building thresholds.
        const long astrub = 527;
        if (World == astrub && rooms?.GroupsOf(World, a) is not null)
        {
            // Restrict movement as well as deployment before tracing the path.
            var visible = rooms.Together(World, All.ToArray(), a, b).ToHashSet();
            if (!visible.Contains(a) || !visible.Contains(b))
                return null;
            foreach (var cell in All.Except(visible).ToArray())
                _ground.Remove((cell.X, cell.Y));
        }
        else if (World == astrub && _maps is not null && Floor(a) is { } origin)
        {
            bool OtherSide(Cell cell) => Floor(cell) is { } ground && ((ground.Properties ^ origin.Properties) & 1) != 0;
            if (OtherSide(b))
                return null;
            foreach (var cell in All.Where(OtherSide).ToArray())
                _ground.Remove((cell.X, cell.Y));
        }
        Dictionary<Cell, Cell> previous = new() { [a] = a };
        Queue<Cell> pending = new([a]);
        while (!previous.ContainsKey(b) && pending.TryDequeue(out var here))
            foreach (var next in Walking(here))
                if (previous.TryAdd(next, here))
                    pending.Enqueue(next);
        return previous.ContainsKey(b) ? previous : null;
    }
}
