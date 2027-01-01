using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// Where each side starts from. The client draws the cells that it is told: in the rooms whose cells of the game are known
/// they are those, and everywhere else they are drawn by lot over the whole ground.
/// </summary>
public sealed partial class Arena
{
    // At doorways the walkable perimeter can touch the authored deployment tiles.
    private HashSet<(int, int)>? _deployment;

    /// <summary>The cells of the edge, where the game's own are known.</summary>
    private IReadOnlySet<(int X, int Y)>? _told;

    /// <summary>The ground of a fight whose cells are those the game has.</summary>
    public static Arena Of(Placement placement, WorldMaps? maps, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null) =>
        new(placement.Start, maps, centre: placement.Middle,
            // The western spectator gallery is walkable outside combat, and the passage behind the altar's ground too.
            shut: (x, y) => placement is { World: 1087, Room: 1 } && x < 33 || y < placement.FirstRow || shut?.Invoke(x, y) == true,
            taken: taken, whole: placement.Ground)
        {
            _deployment = [.. placement.Players, .. placement.Monsters],
            _told = placement.Ground is null ? null : placement.Edge,
        };

    /// <summary>Gives each side the cells the game has for it.</summary>
    /// <returns>The middles of the two sides; null when this ground has not them, and then nothing is given.</returns>
    public (Cell First, Cell Second)? Share(Placement placement)
    {
        _deployment ??= [.. placement.Players, .. placement.Monsters];
        _edge?.ExceptWith(_deployment);
        Cell[] first = [.. placement.Players.Select(cell => At(cell.X, cell.Y)).OfType<Cell>().Where(cell => !IsApart(cell))];
        Cell[] second = [.. placement.Monsters.Select(cell => At(cell.X, cell.Y)).OfType<Cell>().Where(cell => !IsApart(cell) || placement.Own.Any(own => (own.X, own.Y) == (cell.X, cell.Y)))];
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

    /// <summary>
    /// Gives cells to each side by lot, as the client's own ground of a fight does (QN.oO): out of all of them, one for a side and
    /// the next one for the other, wherever they are. So they are mixed, and never the same from one fight to the next.
    /// Ours: only those of the room where it breaks out, as the client hides what is behind the door, and none of those with
    /// something drawn over whoever stands there.
    /// </summary>
    /// <param name="cells">How many each side has.</param>
    /// <param name="needed">How many each one cannot do without.</param>
    /// <returns>Whether they were drawn; when the ground is too little, or is of no world, it is cut in two halves.</returns>
    public bool Share(Cell first, Cell second, int cells, int needed, Random lots)
    {
        _sides.Clear();
        IReadOnlyList<Cell> good = [.. All.Where(MayStart).OrderBy(cell => cell.X).ThenBy(cell => cell.Y)];
        if (Rooms is { } rooms && rooms.Together(World, good, first, second) is var room && room.Count >= 2 * needed)
            good = room;
        if (PreferInteriorStarts && LargestMutualRegion(good) is var connected && connected.Count >= 2 * needed)
            good = connected;
        if (good.Where(IsClear).ToArray() is var clear && clear.Length >= 2 * needed)
            good = clear;
        // In rooms with no authored starts the client darkens the perimeter. Keep the
        // full choice of starting cells on small maps if the interior cannot fit both sides.
        int each = Math.Min(Math.Max(cells, needed), good.Count / 2);
        if (PreferInteriorStarts && good.Where(c => !IsEdge(c)).ToArray() is var inside && inside.Length >= 2 * (CompactStarts ? needed : each))
        {
            good = inside;
            each = Math.Min(each, inside.Length / 2);
        }
        if (_maps is null || each < needed)
        {
            Share(first, second, Math.Max(cells, needed));
            return false;
        }

        Cell[] mixed = [.. good];
        lots.Shuffle(mixed);
        for (int at = 0; at < 2 * each; at++)
            _sides[mixed[at]] = (byte)(at % 2);
        return true;
    }

    // A dungeon room may start on a ledge with a way down but no way back.
    // Partition the full walking graph, including tiles which cannot be starting
    // positions. Keep the original draw order within the largest eligible region.
    private IReadOnlyList<Cell> LargestMutualRegion(IReadOnlyList<Cell> candidates)
    {
        HashSet<Cell> eligible = [.. candidates];
        HashSet<Cell> best = [];
        Dictionary<Cell, int> index = [], low = [];
        Stack<Cell> path = new();
        HashSet<Cell> active = [];

        void Visit(Cell cell)
        {
            index[cell] = low[cell] = index.Count;
            path.Push(cell);
            active.Add(cell);
            foreach (var next in Around(cell))
            {
                if (!index.ContainsKey(next))
                {
                    Visit(next);
                    low[cell] = Math.Min(low[cell], low[next]);
                }
                else if (active.Contains(next))
                    low[cell] = Math.Min(low[cell], index[next]);
            }
            if (low[cell] != index[cell]) return;
            HashSet<Cell> region = [];
            Cell member;
            do
            {
                member = path.Pop();
                active.Remove(member);
                if (eligible.Contains(member)) region.Add(member);
            } while (member != cell);
            if (region.Count > best.Count) best = region;
        }

        foreach (var cell in candidates)
            if (!index.ContainsKey(cell)) Visit(cell);
        return best.Count == candidates.Count ? candidates : candidates.Where(best.Contains).ToArray();
    }

    /// <summary>
    /// The same ground without what is on the other side of a door. The client draws only the room of its player: with the street and a
    /// house in one fight, whoever goes in sees some cells in the dark, and nobody of those outside.
    /// Ours: of the two places it breaks out between, it stays on the side of the first one that has ground enough.
    /// </summary>
    /// <param name="least">How many cells it cannot do without; with fewer it stays as it was.</param>
    public Arena OnOneSide(Place first, Place second, WorldMaps? maps, int least, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null)
    {
        if (Rooms is not { } rooms)
            return this;
        IReadOnlyList<Cell> all = [.. All.OrderBy(cell => cell.X).ThenBy(cell => cell.Y)];
        foreach (Place from in new[] { first, second }.Where(place => At(place.X, place.Y) is { } cell && cell.Altitude == place.Altitude))
        {
            HashSet<Cell> room = [.. rooms.Together(World, all, new Cell(from.X, from.Y, from.Altitude))];
            if (room.Count == all.Count)
                return this;
            if (room.Contains(new Cell(from.X, from.Y, from.Altitude)) && new Arena(from, maps, centre: (_x + Reach, _y + Reach), shut: shut, taken: taken, within: room) is var side && side.Count >= least)
            {
                side.Rooms = rooms;
                return side;
            }
        }

        return this;
    }

    /// <summary>What the client draws together; nothing is hidden without it.</summary>
    public WorldRooms? Rooms { private get; set; }

    /// <summary>How much over the highest ground of a fight the client still draws what there is (aJx.a).</summary>
    private const int DrawnOver = 4;

    /// <summary>Whether nothing that the client draws in a fight is over a cell, such as a lintel: whoever stands there is inside of it.</summary>
    private bool IsClear(Cell cell)
    {
        int highest = _highest ??= _ground.Values.Max(ground => ground.Altitude);
        return !FloorsOf(cell.X, cell.Y).Any(each => each.Altitude > cell.Altitude && !each.Walkable && each.Altitude - each.Height <= highest + DrawnOver);
    }

    internal bool PreferInteriorStarts { get; init; }

    /// <summary>Small story rooms can offer fewer deployment cells to keep both sides off harmful borders.</summary>
    internal bool CompactStarts { get; init; }

    private int? _highest;

    /// <summary>A cell is no longer, or is now, one of those a side may start from.</summary>
    internal void Give(Cell cell, int? side)
    {
        if (side is { } own)
            _sides[cell] = (byte)own;
        else
            _sides.Remove(cell);
    }
}
