using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The ground of a fight in the open, which the client calls a dynamic one and works nothing out of: it is told every cell. It is laid over the map from where the fight
/// begins, as far as one walks: cliffs, water and houses are out of it, and it spreads round them until it has the cells it has to have. A rock, a doorstep or a tree in the
/// middle is no cell of it either, and the client draws it flat, as something in the way (aJA.c and aJx.a). Only at the edge is there a cell under a tree.
/// </summary>
public sealed partial class Arena
{
    /// <summary>
    /// How far it goes by how many there are to beat, the last for four or more. From 25 fights that a player measured in the game: whatever the shape of the place, they had
    /// 79, 114, 154 or 202 cells besides those of the edge, which are the cells of a circle of these radii (pi*r*r, and the next whole number).
    /// </summary>
    private static readonly int[] Radii = [5, 6, 7, 8];

    /// <summary>
    /// The way it spreads. It goes from one cell to those beside it in this order, first those within the radius, and when there are no more on from where it was, until it
    /// has all. With that the square and the edge of the fights he measured on open fields are what they were; those by the cliffs of Astrub are a row off, or two.
    /// </summary>
    private static readonly (int X, int Y)[] Outwards = [(-1, 0), (0, -1), (1, 0), (0, 1)];

    /// <summary>Ours: how far from the middle it may get to have them all; the farthest of those measured is 12.</summary>
    private const int Farthest = 2 * Reach;

    /// <summary>Ours: with fewer cells than these about the second one, it is looked at whether there are more about the first.</summary>
    private const int Fair = 50;

    /// <summary>There is no fight on fewer cells than these, and one more for each of the monsters.</summary>
    internal const int Least = 12;

    /// <summary>Ours: how many steps away the ground may begin for whoever stands where there is none: no farther than one goes.</summary>
    private const int StepsOut = Reach;

    /// <summary>A cell with a tree or a statue on it: the client lets nobody into it for as long as that stands.</summary>
    private readonly record struct Hurdle(short Altitude, ushort Floor);

    private readonly Dictionary<(int, int), Hurdle> _hurdles = [];

    /// <summary>Whether it is one of these, and not the ground of a room.</summary>
    internal bool Outdoor { get; private init; }

    /// <summary>The cells of it where something stands.</summary>
    internal IEnumerable<Cell> Hurdles => _hurdles.Select(each => new Cell(each.Key.Item1, each.Key.Item2, each.Value.Altitude));

    /// <summary>The cells of its edge, those where a tree stands too: what goes along it is there when the tree falls.</summary>
    internal IEnumerable<Cell> EdgeCells => Outdoor ? All.Concat(Hurdles).Where(cell => _edge!.Contains((cell.X, cell.Y))) : All.Where(IsEdge);

    /// <summary>What can be aimed at: its cells, whatever stands there, as in the client (fgy.a).</summary>
    internal Cell? Aimed(int x, int y) => At(x, y) ?? (_hurdles.TryGetValue((x, y), out Hurdle hurdle) ? new Cell(x, y, hurdle.Altitude) : null);

    /// <summary>How far one goes, by how many there are to beat.</summary>
    internal static int RadiusFor(int enemies) => Radii[Math.Clamp(enemies, 1, Radii.Length) - 1];

    /// <summary>How many cells it has besides those of the edge.</summary>
    internal static int CellsFor(int enemies) => (int)Math.Ceiling(Math.PI * RadiusFor(enemies) * RadiusFor(enemies));

    /// <summary>The ground of a fight that breaks out in the open between two.</summary>
    /// <param name="enemies">How many the second one and those with it are.</param>
    /// <param name="shut">The cells that something closes.</param>
    /// <param name="taken">The floors that something takes up, such as a statue or a tree.</param>
    /// <returns>Null when one of them is in a house and the other is not, or when it cannot be begun.</returns>
    internal static Arena? InTheOpen(Place first, Place second, int enemies, WorldMaps? maps, WorldRooms? rooms = null, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null)
    {
        var near = new Arena(second, maps, shut: shut, taken: taken, reach: 0);
        Cell one = near.Standing(first), other = near.Standing(second);
        // Whoever steps onto it from where they stand is of it too; not whoever is behind a door that is shut.
        Arena For(Arena its)
        {
            foreach (Cell from in new[] { one, other })
                if (its.At(from.X, from.Y) != from && !near.IsInside(from) && near.StepOut(from, enemies, rooms, shut) is { } onto && its.At(onto.X, onto.Y) == onto)
                    its._steppedOut.Add((from.X, from.Y));
            return its;
        }

        Arena? ground = near.OpenGround(one, other, enemies, rooms, shut);
        if (ground is not null && ground.IsEnough(enemies))
            return For(ground);
        // A doorstep is no ground for a fight, and there are floors that one steps off and not onto, such as those under a low arch: then it begins beside them.
        // Nobody walks off some others, and then it is where the other one of the two is. Nobody is taken out of a house, nor into one.
        Cell? onto = near.IsInside(one) ? one : near.StepOut(one, enemies, rooms, shut), its = near.IsInside(other) ? other : near.StepOut(other, enemies, rooms, shut);
        if ((onto ?? its) is not { } mine || (its ?? onto) is not { } theirs || near.IsInside(mine) != near.IsInside(one) || near.IsInside(theirs) != near.IsInside(other)
            || near.OpenGround(mine, theirs, enemies, rooms, shut) is not { } beside || beside.Count <= (ground?.Count ?? 0))
            return ground;
        return For(beside);
    }

    /// <summary>Whether a fight with so many can be had on it.</summary>
    internal bool IsEnough(int enemies) => Count >= Least + enemies && All.Count(MayStart) >= 2 * enemies;

    /// <summary>The cells of those who step onto it from beside it.</summary>
    private readonly HashSet<(int X, int Y)> _steppedOut = [];

    /// <summary>Whether somebody who stands at a place fights on it: whoever is on its ground, and those who step onto it.</summary>
    internal bool IsFor(Place place) => Holds(place) || _steppedOut.Contains((place.X, place.Y));

    /// <summary>
    /// The nearest floor with ground for a fight that somebody can walk to, though it could not walk back: its own when there is ground there. It is never in a house,
    /// nor so far up or down that it could be another storey.
    /// </summary>
    private Cell? StepOut(Cell from, int enemies, WorldRooms? rooms, Func<int, int, bool>? shut)
    {
        HashSet<Cell> small = [], seen = [from];
        Queue<(Cell Cell, int Steps)> left = new([(from, 0)]);
        while (left.TryDequeue(out var at))
        {
            if (HasRoomAround(at.Cell, enemies, rooms, shut, small))
                return at.Cell;
            if (at.Steps == StepsOut || _maps is null || Floor(at.Cell) is not { } here)
                continue;
            foreach (var (dx, dy) in Ways)
            {
                (int x, int y) = (at.Cell.X + dx, at.Cell.Y + dy);
                if (shut?.Invoke(x, y) == true)
                    continue;
                foreach (Ground floor in FloorsOf(x, y).Where(floor => floor is { Walkable: true, IsInside: false } && Math.Abs(floor.Altitude - from.Altitude) < Ground.Tall && Ground.AreJoined(here, floor))
                             .OrderBy(floor => Math.Abs(floor.Altitude - at.Cell.Altitude)))
                    if (new Cell(x, y, floor.Altitude) is var next && !IsTaken(next) && IsStep(at.Cell, next) && seen.Add(next))
                        left.Enqueue((next, at.Steps + 1));
            }
        }

        return null;
    }

    /// <summary>Whether there are enough cells to fight on about one that is itself good for it.</summary>
    /// <param name="small">Those known to be of a place that is too small.</param>
    private bool HasRoomAround(Cell middle, int enemies, WorldRooms? rooms, Func<int, int, bool>? shut, HashSet<Cell> small)
    {
        bool IsGood(Cell cell) => (_maps is null || Floor(cell) is { NoFights: false, IsWater: false }) && !IsTaken(cell) && shut?.Invoke(cell.X, cell.Y) != true;
        if (small.Contains(middle) || !IsGood(middle))
            return false;
        HashSet<Cell> reached = [middle];
        Queue<Cell> left = new(reached);
        while (reached.Count < Least + enemies && left.TryDequeue(out Cell at))
            foreach (Cell next in Beside(at))
                if (Distance(next, middle) <= Reach && IsGood(next) && reached.Add(next))
                    left.Enqueue(next);
        // What is behind a wall is not of the ground: with enough of them it is still to be seen how many are left.
        if (reached.Count >= Least + enemies)
        {
            if (OpenGround(middle, middle, enemies, rooms, shut)! is var ground && ground.IsEnough(enemies))
                return true;
            reached = [.. ground.All];
        }

        small.UnionWith(reached);
        return false;
    }

    /// <summary>The ground between two floors, as far as there is any from where they are.</summary>
    /// <returns>Null when one of them is in a house and the other is not, or when it cannot be begun.</returns>
    private Arena? OpenGround(Cell one, Cell other, int enemies, WorldRooms? rooms, Func<int, int, bool>? shut)
    {
        bool indoors = IsIndoors(other);
        if (IsIndoors(one) != indoors && (indoors || IsInside(one)))
            return null;
        // From a doorstep nobody goes into the house, nor up its stairs.
        bool inside = IsInside(one) || IsInside(other);
        IReadOnlyList<Cell>? way = WayInTheOpen(one, other, indoors, inside, shut);
        Arena From(Cell middle, bool isIndoors)
        {
            var ground = new Arena(new Place(World, middle.X, middle.Y, middle.Altitude), _maps, shut: shut, taken: _taken, reach: 0) { Outdoor = true, Rooms = rooms };
            ground.Spread(middle, enemies, isIndoors, inside, rooms, shut, [middle, other, one]);
            return ground;
        }

        // Ours: it is not known which cell of the two the game begins from, only that it is a whole one.
        Arena ground = From(way is not null && way.Count / 2 <= RadiusFor(enemies) ? way[way.Count / 2] : other, indoors);
        // The other one can be on a ledge with nothing around: then it is fought where the first one is.
        if (ground.Count < Fair && way is null && From(one, IsIndoors(one)) is var own && own.Count > ground.Count)
            ground = own;
        return ground.Count == 0 ? null : ground;
    }

    /// <summary>
    /// The floor somebody is on: whoever has been brought beside something, and has not walked yet, can be told at the height of that thing and not at that of the floor.
    /// </summary>
    private Cell Standing(Place place) => _maps is not null && FloorsOf(place.X, place.Y).Where(floor => floor.Walkable).OrderBy(floor => Math.Abs(floor.Altitude - place.Altitude)).Take(1).ToArray() is [var floor]
        ? new Cell(place.X, place.Y, floor.Altitude) : new Cell(place.X, place.Y, place.Altitude);

    private bool IsIndoors(Cell cell) => _maps is not null && Floor(cell) is { NoFights: true };

    private bool IsInside(Cell cell) => _maps is not null && Floor(cell) is { IsInside: true };

    /// <summary>The way on foot from one to the other, when it is not too long for both to be in one ground.</summary>
    private IReadOnlyList<Cell>? WayInTheOpen(Cell from, Cell to, bool indoors, bool inside, Func<int, int, bool>? shut)
    {
        Dictionary<Cell, Cell> before = new() { [from] = from };
        Queue<Cell> left = new([from]);
        while (left.TryDequeue(out Cell at))
        {
            if (at == to)
            {
                List<Cell> way = [at];
                while (at != from)
                    way.Add(at = before[at]);
                way.Reverse();
                return way.Count <= 2 * Reach + 1 ? way : null;
            }

            foreach (Cell next in Beside(at))
                if (Distance(next, to) <= 2 * Reach && Distance(next, from) <= 2 * Reach && shut?.Invoke(next.X, next.Y) != true
                    && (next == to || !IsTaken(next) && IsIndoors(next) == indoors && (inside || !IsInside(next))) && before.TryAdd(next, at))
                    left.Enqueue(next);
        }

        return null;
    }

    /// <summary>The floors beside one that are a step away both ways, the most level of each cell, whatever stands there.</summary>
    private IEnumerable<Cell> Beside(Cell from)
    {
        foreach (var (dx, dy) in Outwards)
        {
            (int x, int y) = (from.X + dx, from.Y + dy);
            if (_maps is null)
                yield return new Cell(x, y, from.Altitude);
            else if (FloorsOf(x, y).Where(floor => floor.Walkable).Select(floor => new Cell(x, y, floor.Altitude)).Where(cell => IsStep(from, cell) && IsStep(cell, from))
                         .OrderBy(cell => Math.Abs(cell.Altitude - from.Altitude)).Take(1).ToArray() is [var next])
                yield return next;
        }
    }

    private void Spread(Cell middle, int enemies, bool indoors, bool inside, WorldRooms? rooms, Func<int, int, bool>? shut, Cell[] from)
    {
        _ground.Clear();
        int radius = RadiusFor(enemies), most = CellsFor(enemies);
        HashSet<Cell> hidden = [];
        bool IsGround(Cell cell) => shut?.Invoke(cell.X, cell.Y) != true && IsIndoors(cell) == indoors && (inside || !IsInside(cell)) && (_maps is null || Floor(cell) is { IsWater: false }) && !hidden.Contains(cell);
        bool InSight(Cell at, Cell next) => rooms is null || rooms.IsSeen(World, at, next) && rooms.IsSeen(World, next, at);

        Dictionary<(int X, int Y), Cell> Reached()
        {
            Dictionary<(int X, int Y), Cell> reached = [];
            HashSet<(int, int)> met = [];
            Queue<Cell> left = [];
            Queue<Cell>? farther = [];
            void Meet(Cell cell)
            {
                if (IsGround(cell) && !IsTaken(cell) && Math.Max(Math.Abs(cell.X - middle.X), Math.Abs(cell.Y - middle.Y)) <= Farthest && met.Add((cell.X, cell.Y)))
                    (farther is null || (cell.X - middle.X) * (cell.X - middle.X) + (cell.Y - middle.Y) * (cell.Y - middle.Y) <= radius * radius ? left : farther).Enqueue(cell);
            }

            // A tree can have come to stand on the very middle of it: it goes on from beside it.
            Meet(middle);
            if (met.Count == 0)
                foreach (Cell cell in Beside(middle))
                    Meet(cell);
            while (reached.Count < most)
            {
                if (!left.TryDequeue(out Cell at))
                {
                    if (farther is not { Count: > 0 })
                        break;
                    (left, farther) = (farther, null);
                    continue;
                }

                reached.Add((at.X, at.Y), at);
                foreach (Cell next in Beside(at))
                    Meet(next);
            }

            return reached;
        }

        // It has an edge only where the ground goes on past it: a cliff, the water or a wall are an end by themselves.
        List<Cell> EdgeOf(Dictionary<(int X, int Y), Cell> inside) =>
            [.. inside.Values.SelectMany(cell => Beside(cell).Where(next => !inside.ContainsKey((next.X, next.Y)) && IsGround(next) && InSight(cell, next))).DistinctBy(cell => (cell.X, cell.Y))];

        Dictionary<(int X, int Y), Cell> all = Reached();
        List<Cell> edge = EdgeOf(all);
        // The client hides from its player what is behind a wall or a door: that is not of the fight, which has as many cells elsewhere.
        for (int tries = 0; rooms is not null && all.Count > 0 && tries < 8; tries++)
        {
            List<Cell> both = [.. all.Values, .. edge];
            HashSet<Cell> seen = [.. rooms.Together(World, both, [.. from.Where(both.Contains).DefaultIfEmpty(both[0])])];
            if (seen.Count == both.Count)
                break;
            // From a threshold one sees two rooms: it goes on in the one that has been chosen.
            from = [seen.OrderBy(cell => rooms.GroupsOf(World, cell)?.Length ?? 0).First()];
            hidden.UnionWith(both.Where(cell => !seen.Contains(cell)));
            all = Reached();
            edge = EdgeOf(all);
        }

        foreach (Cell cell in all.Values)
            _ground[(cell.X, cell.Y)] = (cell.Altitude, IndexOfFloor(cell));
        _edge = [];
        foreach (Cell cell in edge)
            if (!IsTaken(cell))
            {
                _ground[(cell.X, cell.Y)] = (cell.Altitude, IndexOfFloor(cell));
                _edge.Add((cell.X, cell.Y));
            }

        // What stands in the middle of it is out; at the edge, where there is ground on the other side, it is a cell of it.
        foreach (Cell cell in edge)
            if (IsTaken(cell) && Beside(cell).Any(next => !all.ContainsKey((next.X, next.Y)) && IsGround(next)) && _hurdles.TryAdd((cell.X, cell.Y), new Hurdle(cell.Altitude, IndexOfFloor(cell))))
                _edge.Add((cell.X, cell.Y));
    }

    private ushort IndexOfFloor(Cell cell)
    {
        if (_maps is null)
            return 0;
        IReadOnlyList<Ground> floors = FloorsOf(cell.X, cell.Y);
        for (int floor = 0; floor < floors.Count; floor++)
            if (floors[floor].Walkable && floors[floor].Altitude == cell.Altitude)
                return (ushort)floor;
        return 0;
    }

    /// <summary>
    /// What grows there has changed. A tree that has been sown is in the way from then on, and where one of the edge has been cut there is ground. One in the middle
    /// was no cell of it, and stays so when it is cut.
    /// </summary>
    /// <param name="growing">The cells of what is in the way.</param>
    /// <param name="stands">Whether somebody stands in a cell, which then stays as it is.</param>
    internal void Regrow(IReadOnlySet<(int X, int Y)> growing, Func<Cell, bool> stands)
    {
        if (!Outdoor)
            return;
        foreach (Cell cell in All.Where(cell => growing.Contains((cell.X, cell.Y)) && !stands(cell)).ToList())
        {
            _hurdles[(cell.X, cell.Y)] = new Hurdle(cell.Altitude, _ground[(cell.X, cell.Y)].Floor);
            _grown.Add((cell.X, cell.Y));
            _ground.Remove((cell.X, cell.Y));
        }

        foreach (var (x, y) in _grown.Where(cell => !growing.Contains(cell)).ToList())
        {
            _grown.Remove((x, y));
            if (_hurdles.Remove((x, y), out Hurdle hurdle))
                _ground[(x, y)] = (hurdle.Altitude, hurdle.Floor);
        }
    }

    /// <summary>The cells where there is ground under what grows.</summary>
    private readonly HashSet<(int X, int Y)> _grown = [];

    /// <summary>Says which of what is in the way grows, and so can be cut.</summary>
    internal void KnowTrees(IReadOnlySet<(int X, int Y)> growing) =>
        _grown.UnionWith(_hurdles.Keys.Where(growing.Contains));
}
