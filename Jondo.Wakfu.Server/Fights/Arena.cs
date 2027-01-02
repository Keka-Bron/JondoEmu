using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The ground of a fight: the cells around where it broke out that can be reached from there on foot.</summary>
public sealed partial class Arena
{
    /// <summary>How far from the middle it goes, each way.</summary>
    internal const int Reach = 9;
    private const int Side = 2 * Reach + 1;

    /// <summary>How uneven the ground under one body may be; for its steps there is <see cref="Ground.IsStep"/>.</summary>
    internal const int Uneven = 2;

    private static readonly (int X, int Y)[] Ways = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private readonly Dictionary<(int, int), (short Altitude, ushort Floor)> _ground = [];
    private readonly Dictionary<Cell, byte> _sides = [];
    private readonly int _x, _y;
    private readonly WorldMaps? _maps;
    private readonly Dictionary<(Cell, Cell), bool> _steps = [];
    private readonly Dictionary<(int, int), IReadOnlyList<Ground>> _floors = [];

    /// <param name="maps">The ground of the worlds; without it the arena is flat and open.</param>
    /// <param name="centre">What it goes around, when it is not the middle, from which all its ground is reached.</param>
    /// <param name="level">Whether it is only the ground at the altitude of the middle.</param>
    /// <param name="shut">The cells that something closes, such as the doors of a dungeon.</param>
    /// <param name="taken">The floors that something takes up, such as a statue or a tree: nobody goes there, and the client draws them shut.</param>
    /// <param name="within">All that it may have; nothing when it is not said.</param>
    /// <param name="reach">How far it goes each way, when it is less than the most.</param>
    /// <param name="whole">All its cells, where they are told one by one: then it is as long as they are, and has those that no step gets to.</param>
    public Arena(Place middle, WorldMaps? maps, bool level = false, (int X, int Y)? centre = null, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null, IReadOnlySet<Cell>? within = null, int? reach = null,
        IReadOnlySet<(int X, int Y)>? whole = null)
    {
        int far = Math.Min(reach ?? Reach, Reach);
        _taken = taken;
        World = middle.World;
        _maps = maps;
        _flat = [new Ground(middle.Altitude, 0, false, 0, 0, 0)];
        (int cx, int cy) = centre ?? (middle.X, middle.Y);
        (_x, _y) = (cx - Reach, cy - Reach);
        Queue<Cell> left = new([new Cell(middle.X, middle.Y, middle.Altitude)]);
        // Somebody can be where a thing has come to stand: the ground goes on from there, and that cell is not of it.
        Start = left.Peek();
        if (!IsTaken(Start))
            _ground[(middle.X, middle.Y)] = GroundAt(maps, middle.X, middle.Y, Start) ?? (middle.Altitude, 0);
        Dictionary<(int, int), int> pieces = [];
        bool IsOut(int x, int y) => whole is not null ? !whole.Contains((x, y)) : Math.Abs(x - cx) > far || Math.Abs(y - cy) > far;
        Spread();
        Piece();
        // A step that is too high for anybody leaves some of it apart, such as what a monster stands on away from the rest: each goes on from the floor most level with the nearest cell.
        foreach (var (x, y) in (whole ?? new HashSet<(int X, int Y)>()).OrderBy(cell => Math.Abs(cell.X - middle.X) + Math.Abs(cell.Y - middle.Y)).ThenBy(cell => cell))
            if (!_ground.ContainsKey((x, y)) && shut?.Invoke(x, y) != true && Apart(x, y) is { } ground)
            {
                _ground[(x, y)] = ground;
                left.Enqueue(new Cell(x, y, ground.Altitude));
                Spread();
                Piece();
            }

        // Of a square that is told as such the edge is its outer row, and not what is beside something in the middle: behind the drums of the dojo the client lights the whole row.
        if (reach > 0 && whole is null)
            _edge = [.. _ground.Keys.Where(cell => Math.Abs(cell.Item1 - cx) == far || Math.Abs(cell.Item2 - cy) == far)];

        if (pieces.Values.Distinct().Count() > 1)
            _apart = [.. pieces.GroupBy(each => each.Value).OrderByDescending(piece => piece.Count()).ThenBy(piece => piece.Key).Skip(1).SelectMany(piece => piece.Select(each => each.Key))];

        void Piece()
        {
            int one = pieces.Count;
            foreach (var cell in whole is null ? [] : _ground.Keys.Where(cell => !pieces.ContainsKey(cell)).ToList())
                pieces[cell] = one;
        }

        (short Altitude, ushort Floor)? Apart(int x, int y)
        {
            int beside = _ground.Count == 0 ? middle.Altitude : _ground.MinBy(each => Math.Abs(each.Key.Item1 - x) + Math.Abs(each.Key.Item2 - y)).Value.Altitude;
            return FloorsOf(x, y).Select((floor, at) => (floor.Altitude, Floor: (ushort)at, floor.Walkable)).Where(floor => floor.Walkable && !IsTaken(new Cell(x, y, floor.Altitude)))
                .OrderBy(floor => Math.Abs(floor.Altitude - beside)).Select(floor => ((short, ushort)?)(floor.Altitude, floor.Floor)).FirstOrDefault();
        }

        void Spread()
        {
            while (left.TryDequeue(out Cell from))
                foreach (var (dx, dy) in Ways)
                {
                    (int x, int y) = (from.X + dx, from.Y + dy);
                    if (IsOut(x, y) || _ground.ContainsKey((x, y)) || shut?.Invoke(x, y) == true)
                        continue;
                    if (GroundAt(maps, x, y, from) is not { } ground || level && ground.Altitude != middle.Altitude || within?.Contains(new Cell(x, y, ground.Altitude)) == false)
                        continue;
                    _ground[(x, y)] = ground;
                    left.Enqueue(new Cell(x, y, ground.Altitude));
                }
        }
    }

    /// <summary>The ground reached from a place, as far on every side of the middle between it and another one, when it is not too far.</summary>
    public static Arena Between(Place from, Place other, WorldMaps? maps, Func<int, int, bool>? shut = null, Func<Cell, bool>? taken = null) =>
        Math.Max(Math.Abs(from.X - other.X), Math.Abs(from.Y - other.Y)) < 2 * Reach
            ? new Arena(from, maps, centre: ((from.X + other.X) / 2, (from.Y + other.Y) / 2), shut: shut, taken: taken) : new Arena(from, maps, shut: shut, taken: taken);

    /// <summary>
    /// The ground that holds the most of the room somebody is in, wherever they stand in it. Ours: the client draws the ground it is told, and
    /// the room of a rift is of a size to be one whole, but about its altar, which is at a side, only half of it came in.
    /// </summary>
    public static Arena Fullest(Place from, WorldMaps? maps, Func<Cell, bool>? taken = null)
    {
        var near = new Arena(from, maps, taken: taken);
        HashSet<(int X, int Y)> room = [(from.X, from.Y)];
        Queue<Cell> left = new([new Cell(from.X, from.Y, from.Altitude)]);
        while (left.TryDequeue(out Cell at))
            foreach (var (dx, dy) in Ways)
                if (Math.Abs(at.X + dx - from.X) <= 2 * Reach && Math.Abs(at.Y + dy - from.Y) <= 2 * Reach
                    && near.GroundAt(maps, at.X + dx, at.Y + dy, at) is { } ground && room.Add((at.X + dx, at.Y + dy)))
                    left.Enqueue(new Cell(at.X + dx, at.Y + dy, ground.Altitude));
        var centre = Enumerable.Range(0, Side * Side).Select(each => (X: from.X - Reach + each % Side, Y: from.Y - Reach + each / Side))
            .OrderByDescending(middle => room.Count(each => Math.Abs(each.X - middle.X) <= Reach && Math.Abs(each.Y - middle.Y) <= Reach))
            .ThenBy(middle => Math.Abs(middle.X - from.X) + Math.Abs(middle.Y - from.Y)).First();
        return new Arena(from, maps, centre: centre, taken: taken);
    }

    public long World { get; }

    /// <summary>The cell from which all of its ground is reached.</summary>
    public Cell Start { get; }

    private readonly Func<Cell, bool>? _taken;

    private bool IsTaken(Cell cell) => _taken?.Invoke(cell) == true;

    /// <summary>Whether a place is on its ground, or on something that stands in the middle of it.</summary>
    public bool Holds(Place place) => At(place.X, place.Y) is not null || new Cell(place.X, place.Y, place.Altitude) is var cell && IsTaken(cell) && (cell == Start || Around(cell).Any());

    public int Count => _ground.Count;

    private readonly HashSet<(int, int)>? _apart;

    /// <summary>Whether it is of its ground but no step goes between it and the rest: nobody begins there, as neither would get to the others nor the others to them.</summary>
    internal bool IsApart(Cell cell) => _apart?.Contains((cell.X, cell.Y)) == true;

    private HashSet<(int, int)>? _edge;

    /// <summary>
    /// Whether a cell is of the edge of the fight, where the area that goes along it acts: beside a cell that is out. What stands in the middle
    /// with ground all around it, such as a rock, is not out.
    /// </summary>
    public bool IsEdge(Cell cell) => (_edge ??= Edge()).Contains((cell.X, cell.Y)) && At(cell.X, cell.Y) == cell;

    private HashSet<(int, int)> Edge()
    {
        if (_told is not null)
            return [.. _told];
        HashSet<(int, int)> outside = [(_x - 1, _y - 1)], edge = [];
        Queue<(int X, int Y)> left = new(outside);
        while (left.TryDequeue(out var from))
            foreach (var (dx, dy) in Ways)
            {
                var next = (X: from.X + dx, Y: from.Y + dy);
                if (next.X < _x - 1 || next.Y < _y - 1 || next.X > _x + Side || next.Y > _y + Side)
                    continue;
                if (_ground.ContainsKey(next))
                    edge.Add(next);
                else if (outside.Add(next))
                    left.Enqueue(next);
            }
        if (_deployment is not null)
            edge.ExceptWith(_deployment);
        return edge;
    }

    public IEnumerable<Cell> All => _ground.Select(each => new Cell(each.Key.Item1, each.Key.Item2, each.Value.Altitude));

    public Cell? At(int x, int y) => _ground.TryGetValue((x, y), out var ground) ? new Cell(x, y, ground.Altitude) : null;

    /// <summary>Which side may start from a cell, or null when none.</summary>
    public int? SideOf(Cell cell) => _sides.TryGetValue(cell, out byte side) ? side : null;

    /// <summary>In the open nobody starts from the edge, which the client does not take for a cell to start from (QN.X).</summary>
    internal bool MayStart(Cell cell) => !Outdoor || !IsEdge(cell);

    /// <summary>Cuts the ground in two halves, one towards each, and gives to each side the nearest cells of its own.</summary>
    public void Share(Cell first, Cell second, int cells)
    {
        List<Cell> all = [.. Nearest(first).Where(MayStart).OrderBy(cell => Distance(cell, first) - Distance(cell, second))];
        int half = all.Count / 2;
        foreach (Cell cell in all.Take(half).OrderBy(cell => Distance(cell, first)).Take(cells))
            _sides[cell] = 0;
        foreach (Cell cell in all.Skip(half).OrderBy(cell => Distance(cell, second)).Take(cells))
            _sides[cell] = 1;
    }

    public IEnumerable<Cell> Around(Cell cell) =>
        Ways.Select(way => At(cell.X + way.X, cell.Y + way.Y)).OfType<Cell>()
            .Where(next => IsStep(cell, next));

    /// <summary>Whether somebody goes from a cell to the one beside it in one step, over a ledge if there is one.</summary>
    private bool IsStep(Cell from, Cell to)
    {
        if (_maps is null)
            return true;
        if (!_steps.TryGetValue((from, to), out bool can))
            _steps[(from, to)] = can = Floor(from) is { } here && Floor(to) is { } there
                && Ground.IsStep(FloorsOf(from.X, from.Y), here, FloorsOf(to.X, to.Y), there);
        return can;
    }

    private Ground? Floor(Cell cell)
    {
        foreach (Ground ground in FloorsOf(cell.X, cell.Y))
            if (ground.Walkable && ground.Altitude == cell.Altitude)
                return ground;
        return null;
    }

    /// <summary>The cells from the nearest to the farthest of one.</summary>
    public IEnumerable<Cell> Nearest(Cell from) =>
        _ground.Select(cell => new Cell(cell.Key.Item1, cell.Key.Item2, cell.Value.Altitude))
            .OrderBy(cell => Distance(from, cell)).ThenBy(cell => cell.X).ThenBy(cell => cell.Y);

    public static int Distance(Cell one, Cell other) => Math.Abs(one.X - other.X) + Math.Abs(one.Y - other.Y);

    /// <param name="bodies">How far the bodies on both ends go from their cells: it is counted between their edges.</param>
    public static int Distance(Cell one, Cell other, int bodies) =>
        Math.Max(0, Math.Abs(one.X - other.X) - bodies) + Math.Max(0, Math.Abs(one.Y - other.Y) - bodies);

    /// <summary>The shortest way between two cells round the taken ones, both ends in it; null when there is none.</summary>
    public IReadOnlyList<Cell>? Way(Cell from, Cell to, Func<Cell, bool> taken) => Way(from, cell => cell == to, taken);

    /// <summary>The shortest way from a cell to the first one that will do.</summary>
    public IReadOnlyList<Cell>? Way(Cell from, Func<Cell, bool> arrives, Func<Cell, bool> taken)
    {
        Dictionary<Cell, Cell> before = new() { [from] = from };
        Queue<Cell> left = new([from]);
        while (left.TryDequeue(out Cell cell))
        {
            if (arrives(cell))
            {
                List<Cell> way = [cell];
                while (cell != from)
                    way.Add(cell = before[cell]);
                way.Reverse();
                return way;
            }

            foreach (Cell next in Around(cell))
                if (!before.ContainsKey(next) && !taken(next))
                {
                    before[next] = cell;
                    left.Enqueue(next);
                }
        }

        return null;
    }

    private readonly Ground[] _flat;

    private readonly Dictionary<(int, int), IReadOnlyList<Ground>> _seen = [];

    /// <summary>What there is to see in a cell: a fence can be low enough to look over it.</summary>
    public IReadOnlyList<Ground> SeenAt(int x, int y)
    {
        if (_maps is null)
            return _flat;
        if (!_seen.TryGetValue((x, y), out IReadOnlyList<Ground>? seen))
            _seen[(x, y)] = seen = [.. _maps.SeenAt(World, x, y)];
        return seen;
    }

    /// <summary>Everything there is in a cell, of the fight or not, for what goes over it.</summary>
    public IReadOnlyList<Ground> FloorsOf(int x, int y)
    {
        if (_maps is null)
            return _flat;
        if (!_floors.TryGetValue((x, y), out IReadOnlyList<Ground>? floors))
            _floors[(x, y)] = floors = [.. _maps.At(World, x, y)];
        return floors;
    }

    /// <summary>
    /// The square of cells that the client is told, no larger than the ground: in its tactical view the client takes a row or a column with no cell of the fight in it
    /// for one of things in the way, and draws it whole (aJA.c). It stays as it is first told, whatever is cut or sown.
    /// </summary>
    private (int X, int Y, int Width, int Height) Told => _square ??= SquareOf([.. All, .. Hurdles]);

    private (int X, int Y, int Width, int Height)? _square;

    private (int X, int Y, int Width, int Height) SquareOf(Cell[] cells)
    {
        if (cells.Length == 0)
            return (_x, _y, Side, Side);
        (int x, int y) = (cells.Min(cell => cell.X), cells.Min(cell => cell.Y));
        return (x, y, cells.Max(cell => cell.X) - x + 1, cells.Max(cell => cell.Y) - y + 1);
    }

    /// <summary>The first corner of its square, where the client says that what is along its edge is.</summary>
    internal Cell Corner => new(Told.X, Told.Y, _ground.Count == 0 ? (short)0 : _ground.Values.Min(ground => ground.Altitude));

    public int IndexOf(Cell cell) => (cell.Y - Told.Y) * Told.Width + (cell.X - Told.X);

    public FightGround Describe(IReadOnlyList<Cell> standing)
    {
        ushort[] cells = new ushort[Told.Width * Told.Height];
        Array.Fill(cells, FightGround.Outside);
        foreach (var ((x, y), (altitude, floor)) in _ground)
        {
            var cell = new Cell(x, y, altitude);
            cells[IndexOf(cell)] = IsEdge(cell) ? (ushort)(floor | FightGround.Edge) : floor;
        }
        foreach (var ((x, y), hurdle) in _hurdles)
            cells[IndexOf(new Cell(x, y, hurdle.Altitude))] = (ushort)(hurdle.Floor | (_edge?.Contains((x, y)) == true ? FightGround.Edge : 0));
        byte[] sides = new byte[cells.Length];
        Array.Fill(sides, FightGround.NoSide);
        foreach (var (cell, side) in _sides)
            sides[IndexOf(cell)] = side;
        return new FightGround(World, Told.X, Told.Y, Told.Width, Told.Height, cells)
        {
            Sides = sides,
            // The bottom of the board that the client draws, and one under the lowest floor in the game, as the sides of its grounds show: what is no taller
            // than one, such as open floor that is not of the ground, is not drawn without it (aJx.a).
            LowestAltitude = (short)(_ground.Values.Min(ground => ground.Altitude) - 1),
            HighestAltitude = _ground.Values.Max(ground => ground.Altitude),
            Standing = [.. standing.Select((cell, slot) => (slot, IndexOf(cell)))],
        };
    }

    /// <summary>The floor of a cell where a step from another one ends, the most level of them.</summary>
    private (short Altitude, ushort Floor)? GroundAt(WorldMaps? maps, int x, int y, Cell from)
    {
        if (maps is null)
            return (from.Altitude, 0);
        IReadOnlyList<Ground> here = FloorsOf(from.X, from.Y), there = FloorsOf(x, y);
        Ground standing = Floor(from) ?? new Ground(from.Altitude, 0, false, 0, 0, 0);
        (short Altitude, ushort Floor)? best = null;
        for (ushort floor = 0; floor < there.Count; floor++)
            if (Ground.IsStep(here, standing, there, there[floor]) && !IsTaken(new Cell(x, y, there[floor].Altitude))
                && (best is not { } other || Math.Abs(there[floor].Altitude - from.Altitude) < Math.Abs(other.Altitude - from.Altitude)))
                best = (there[floor].Altitude, floor);
        return best;
    }
}
