using System.Text.Json;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A stretch of a dungeon that one can walk all over without going through anything that opens and closes.</summary>
/// <param name="Cells">Its ground, with how many steps each cell is from where one comes in.</param>
public sealed record DungeonRoom(int Id, IReadOnlyDictionary<Place, int> Cells)
{
    /// <summary>How many groups have to be beaten in it.</summary>
    public int Groups { get; init; }
}

/// <summary>What joins two rooms, or lets out of the last one: doors side by side, a teleporter, or a gap that only we close.</summary>
/// <param name="To">The room at the other side; -1 is out of the dungeon.</param>
/// <param name="Always">It is open from the start, by what the client's map says of it.</param>
public sealed record DungeonGate(int Id, int From, int To, bool Always)
{
    public IReadOnlyList<WorldElement> Elements { get; init; } = [];

    /// <summary>The cells nobody steps on while it is closed.</summary>
    public IReadOnlyList<(int X, int Y)> Cells { get; init; } = [];

    /// <summary>One goes back through it as well.</summary>
    public bool BothWays { get; init; }

    /// <summary>Where a teleporter leaves one inside; null for the doors, which are walked through.</summary>
    public Place? Landing { get; init; }

    /// <summary>What the client asks of whoever goes through a teleporter, by its own condition; empty lets anybody through.</summary>
    public string Criterion { get; init; } = "";

    /// <summary>Two teleporters on the same cell: they are never both there.</summary>
    internal bool IsRivalOf(DungeonGate other) => other.Id != Id && other.From == From && this is { Always: false, Elements: [{ Kind: ElementKind.Teleporter } own] }
        && other is { Always: false, Elements: [{ Kind: ElementKind.Teleporter } theirs] } && (own.X, own.Y) == (theirs.X, theirs.Y);
}

/// <summary>
/// The rooms of a dungeon and what closes them. All of it is in the client's own map: its doors are made shut, and a
/// teleporter that is there but cannot be used, or not even seen, is one that opens when its room has been beaten.
/// </summary>
public sealed class DungeonPlan
{
    /// <summary>How much one climbs or drops in a step, and how far a stair may be from the ground it serves.</summary>
    private const int Climb = 4, AtHand = 2;

    /// <summary>How far up or down the ground beside a door may be, and how wide a gap one of a single piece closes.</summary>
    private const int DoorStep = 8, WidestDoor = 4;

    /// <summary>The least ground where there is room for a fight.</summary>
    private const int Smallest = 60;

    /// <summary>The rooms of those whose kind does not say how many.</summary>
    private const int UsualRooms = 3;

    /// <summary>The altar where an archmonster can be called, by the client's table.</summary>
    public const string Altar = "1585";

    private readonly Dictionary<Place, int> _roomOf = [];
    private ILookup<(int, int), DungeonGate> _byCell = Array.Empty<DungeonGate>().ToLookup(_ => (0, 0));
    private ILookup<long, DungeonGate> _byElement = Array.Empty<DungeonGate>().ToLookup(_ => 0L);

    public required Dungeon Dungeon { get; init; }
    public IReadOnlyList<DungeonRoom> Rooms { get; private set; } = [];
    public IReadOnlyList<DungeonGate> Gates { get; private set; } = [];

    /// <summary>Those where one can come in from outside.</summary>
    public IReadOnlyList<int> Entrances { get; private set; } = [];

    /// <summary>Where one comes in, and the room of the boss; null and -1 in one that nobody can go into.</summary>
    public Place? Door { get; private set; }
    public int Last { get; private set; } = -1;

    public int RoomOf(Place place) => _roomOf.GetValueOrDefault(place with { Copy = 0 }, -1);

    /// <summary>The gates that something of the map is part of, and those on a cell: more than one where three rooms meet.</summary>
    public IEnumerable<DungeonGate> GatesOf(long element) => _byElement[element];
    public IEnumerable<DungeonGate> GatesAt(int x, int y) => _byCell[(x, y)];

    /// <summary>How many rooms are beaten before that of the boss opens.</summary>
    private int _before;

    /// <summary>What is open once some rooms have been beaten.</summary>
    /// <param name="keeps">For the gates that something else than a room opens, whether it keeps them shut; null for the rest.</param>
    /// <returns>The rooms one can get to, and the gates that are open.</returns>
    public (HashSet<int> Rooms, HashSet<int> Gates) Open(IReadOnlySet<int> beaten, Func<DungeonGate, bool?>? keeps = null)
    {
        HashSet<int> rooms = [.. Entrances], gates = [.. Gates.Where(gate => keeps?.Invoke(gate) is { } kept ? !kept : gate.Always).Select(gate => gate.Id)];
        for (bool more = true; more;)
        {
            more = false;
            foreach (DungeonGate gate in Gates)
            {
                if (keeps?.Invoke(gate) == true)
                    continue;
                if (!gates.Contains(gate.Id) && (rooms.Contains(gate.From) && Lets(gate.From, gate.To) || gate.BothWays && rooms.Contains(gate.To) && Lets(gate.To, gate.From)))
                    more |= gates.Add(gate.Id);
                if (!gates.Contains(gate.Id))
                    continue;
                if (gate.To >= 0 && rooms.Contains(gate.From))
                    more |= rooms.Add(gate.To);
                if (gate.BothWays && rooms.Contains(gate.To))
                    more |= rooms.Add(gate.From);
            }
        }

        // Of two teleporters in one place there is the one to where there is still something to do.
        foreach (DungeonGate gate in Gates.Where(gate => gates.Contains(gate.Id)).ToList())
            if (Gates.Where(other => gates.Contains(other.Id) && other.IsRivalOf(gate)).ToList() is { Count: > 0 } rivals
                && rivals.Append(gate).OrderBy(each => each.To >= 0 && beaten.Contains(each.To) ? 1 : 0).ThenBy(each => each.To == Last ? 0 : 1).ThenBy(each => each.Id).First() != gate)
                gates.Remove(gate.Id);
        return (rooms, gates);

        bool Lets(int room, int next)
        {
            if (next == Last && room != Last && beaten.Count(each => each != Last) < _before)
                return false;
            // A door inside a room closes nothing, and one with nobody in it opens when all that could be beaten so far has been.
            return next == room || (Rooms[room].Groups > 0 ? beaten.Contains(room) : rooms.All(each => Rooms[each].Groups == 0 || beaten.Contains(each)));
        }
    }

    /// <summary>
    /// Where one goes on to from a room that has been beaten: the nearest one, by gates that are open, where there is still somebody to beat, and the gate that leads
    /// into it. What is as near and is but another way in from outside does not count.
    /// </summary>
    /// <param name="lets">Whether one may go through a gate that is open.</param>
    /// <returns>Null from the last room, when there is none, and when it is for the player to choose among some that are as near.</returns>
    public (DungeonRoom Room, DungeonGate Gate)? After(int room, IReadOnlySet<int> beaten, Func<DungeonGate, bool?>? keeps = null, Func<DungeonGate, bool>? lets = null)
    {
        if (room == Last)
            return null;
        HashSet<int> open = Open(beaten, keeps).Gates, seen = [room];
        for (List<int> here = [room]; here.Count > 0;)
        {
            List<(int Room, DungeonGate Gate)> beyond = [.. here.SelectMany(from => Gates.Where(gate => open.Contains(gate.Id) && lets?.Invoke(gate) != false)
                .Select(gate => (Room: gate.From == from ? gate.To : gate.BothWays && gate.To == from ? gate.From : -1, Gate: gate))).Where(each => each.Room >= 0 && !seen.Contains(each.Room)).DistinctBy(each => each.Room)];
            if (beyond.Where(each => Rooms[each.Room].Groups > 0 && !beaten.Contains(each.Room)).ToList() is { Count: > 0 } found)
            {
                if (found.Count > 1)
                    found.RemoveAll(each => Entrances.Contains(each.Room));
                return found.Count == 1 ? (Rooms[found[0].Room], found[0].Gate) : null;
            }

            here = [.. beyond.Select(each => each.Room)];
            seen.UnionWith(here);
        }

        return null;
    }

    /// <summary>The cells of a room where those who come by a gate stand, each on its own: those of its open ground first, from the nearest to the gate on.</summary>
    public IEnumerable<Place> Beyond(DungeonGate gate, DungeonRoom room)
    {
        HashSet<(int X, int Y)> shut = [.. gate.Cells];
        List<Place> first = gate.Landing is { } landing ? [landing] : [.. room.Cells.Keys.Where(cell => shut.Any(door => Math.Abs(door.X - cell.X) + Math.Abs(door.Y - cell.Y) == 1))];
        if (first.Count > 1)
        {
            // In the middle of a wide door, and not at its end.
            var (x, y) = ((first.Min(cell => cell.X) + first.Max(cell => cell.X)) / 2.0, (first.Min(cell => cell.Y) + first.Max(cell => cell.Y)) / 2.0);
            first = [first.MinBy(cell => Math.Abs(cell.X - x) + Math.Abs(cell.Y - y))];
        }

        ILookup<(int, int), Place> floor = room.Cells.Keys.ToLookup(cell => (cell.X, cell.Y));
        List<Place> all = [.. first];
        HashSet<Place> seen = [.. first];
        for (int at = 0; at < all.Count; at++)
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                foreach (Place beside in floor[(all[at].X + dx, all[at].Y + dy)].Where(cell => Math.Abs(cell.Altitude - all[at].Altitude) <= Climb))
                    if (seen.Add(beside))
                        all.Add(beside);

        // On open ground, with floor all around: in a passage behind a door the client draws its walls over whoever stands there.
        bool IsOpen(Place cell) => Enumerable.Range(0, 9).All(way => floor[(cell.X + way / 3 - 1, cell.Y + way % 3 - 1)].Any(other => Math.Abs(other.Altitude - cell.Altitude) <= Climb) && !shut.Contains((cell.X + way / 3 - 1, cell.Y + way % 3 - 1)));
        return all.OrderBy(cell => IsOpen(cell) ? 0 : 1);
    }

    /// <summary>The gaps that nothing of the client's map closes, by world: ours, for the few dungeons where one could walk around a door.</summary>
    internal static IReadOnlyDictionary<long, IReadOnlyList<(int X, int Y)>> Gaps(string? contentFolder)
    {
        if (contentFolder is null || Path.Combine(contentFolder, "dungeons.json") is var file && !File.Exists(file))
            return new Dictionary<long, IReadOnlyList<(int, int)>>();
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document.RootElement.GetProperty("gaps").EnumerateArray().ToDictionary(each => each.GetProperty("world").GetInt64(),
            each => (IReadOnlyList<(int, int)>)[.. each.GetProperty("cells").EnumerateArray().Select(cell => (cell[0].GetInt32(), cell[1].GetInt32()))]);
    }

    /// <param name="landings">Where those who come from outside land.</param>
    /// <param name="exitsOf">Where a teleporter leads.</param>
    /// <param name="locks">What else shuts a way, besides its doors: what one opens them with, where that stands in the gap.</param>
    internal static DungeonPlan Of(Dungeon dungeon, WorldMaps maps, IReadOnlyCollection<WorldElement> elements, Func<WorldElement, IReadOnlyList<TeleporterExit>> exitsOf,
        IReadOnlyList<Place> landings, IReadOnlyList<(int X, int Y)> gaps, IReadOnlyList<long>? locks = null)
    {
        DungeonPlan Make(bool hidden)
        {
            var plan = new DungeonPlan { Dungeon = dungeon };
            new Builder(plan, maps, elements, exitsOf, gaps, locks ?? [], hidden).Make(landings);
            return plan;
        }

        // Some doors are made open and not seen, as if a script shut them: they count when the rest leave a room short.
        DungeonPlan plan = Make(hidden: false);
        return plan.Rooms.Any(room => room.Groups > 1) && Make(hidden: true) is var other && other.Rooms.Count > 0 && other.Rooms.All(room => room.Groups <= 1) ? other : plan;
    }

    private sealed class Builder(DungeonPlan plan, WorldMaps maps, IReadOnlyCollection<WorldElement> elements, Func<WorldElement, IReadOnlyList<TeleporterExit>> exitsOf, IReadOnlyList<(int X, int Y)> gaps, IReadOnlyList<long> locks, bool hidden)
    {
        private readonly long _world = plan.Dungeon.World;
        private readonly Dictionary<(int, int), List<short>> _floor = [];
        private readonly List<List<(int X, int Y)>> _barriers = [];
        private readonly List<IReadOnlyList<WorldElement>> _doors = [];
        private readonly HashSet<(int, int)> _walls = [];
        private readonly List<Dictionary<Place, int>> _rooms = [];
        private readonly List<DungeonGate> _gates = [];
        private readonly List<WorldElement> _stairs = [.. elements.Where(element => element.Kind == ElementKind.Teleporter)];

        public void Make(IReadOnlyList<Place> landings)
        {
            foreach (MapBlock block in maps.BlocksOf(_world).Values)
                for (int x = block.X; x < block.X + MapBlock.Side; x++)
                    for (int y = block.Y; y < block.Y + MapBlock.Side; y++)
                        if (block.At(x, y).Where(ground => ground.Walkable).Select(ground => ground.Altitude).ToList() is { Count: > 0 } floors)
                            _floor[(x, y)] = floors;
            Barriers();
            List<Place> starts = [.. landings.Select(place => Near(place.X, place.Y, place.Altitude)).OfType<Place>()];
            if (starts.Count == 0)
                starts = [.. _stairs.Where(stair => IsOpen(stair) && exitsOf(stair).Any(exit => exit.World != _world)).Select(stair => Near(stair.X, stair.Y, stair.Altitude)).OfType<Place>().Take(1)];
            if (starts.Count == 0)
                return;
            plan.Door = starts[0];
            foreach (Place start in starts)
                Flood(start, 0);
            int[] entrances = [.. starts.Select(RoomAt).Distinct()];
            for (int room = 0; room < _rooms.Count; room++)
                Leave(room);
            plan.Entrances = entrances;
            Finish();
        }

        private static bool IsOpen(WorldElement stair) => stair is { Visible: true, Usable: true };

        /// <summary>Doors that touch are one, and one alone in a gap closes all of it.</summary>
        private void Barriers()
        {
            List<WorldElement> left = [.. elements.Where(element => element is { Blocks: true, Kind: ElementKind.Door or ElementKind.Trigger or ElementKind.StopTrigger or ElementKind.ZoneTrigger }
                || hidden && element is { Kind: ElementKind.Door, State: not 0 } || locks.Contains(element.Id))];
            while (left.Count > 0)
            {
                List<WorldElement> one = [left[0]];
                left.RemoveAt(0);
                for (int at = 0; at < one.Count; at++)
                    foreach (WorldElement beside in left.Where(other => Math.Abs(other.X - one[at].X) + Math.Abs(other.Y - one[at].Y) == 1).ToList())
                    {
                        left.Remove(beside);
                        one.Add(beside);
                    }

                HashSet<(int X, int Y)> cells = [.. one.Select(door => (door.X, door.Y)), .. one.SelectMany(door => door.Cells).Select(cell => (cell.X, cell.Y))];
                foreach (WorldElement door in one)
                {
                    List<(int, int)> across = Gap(door, 1, 0), along = Gap(door, 0, 1);
                    List<(int, int)> gap = across.Count <= along.Count ? across : along;
                    if (gap.Count <= WidestDoor)
                        cells.UnionWith(gap);
                }

                _barriers.Add([.. cells]);
                // The first Bovis gate also has a blocking interaction on the same cell.
                if (_world == 1002 && one.Any(door => door.Id == 25596))
                    one.AddRange(elements.Where(element => element is { Id: 25581, Kind: ElementKind.Activable }));
                _doors.Add(one);
            }

            foreach ((int X, int Y) gap in gaps)
            {
                _barriers.Add([gap]);
                _doors.Add([]);
            }

            foreach (List<(int X, int Y)> cells in _barriers)
                _walls.UnionWith(cells);
        }

        private List<(int, int)> Gap(WorldElement door, int dx, int dy)
        {
            List<(int, int)> gap = [(door.X, door.Y)];
            foreach (int way in new[] { 1, -1 })
                for (int far = 1; far <= WidestDoor; far++)
                {
                    (int, int) cell = (door.X + way * far * dx, door.Y + way * far * dy);
                    if (!_floor.TryGetValue(cell, out List<short>? floors) || !floors.Any(floor => Math.Abs(floor - door.Altitude) <= Climb))
                        break;
                    gap.Add(cell);
                }

            return gap;
        }

        private Place? Near(int x, int y, int altitude)
        {
            for (int far = 0; far <= AtHand + 1; far++)
                for (int dx = -far; dx <= far; dx++)
                    for (int dy = -far; dy <= far; dy++)
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == far && !_walls.Contains((x + dx, y + dy)) && _floor.TryGetValue((x + dx, y + dy), out List<short>? floors))
                            return new Place(_world, x + dx, y + dy, floors.MinBy(floor => Math.Abs(floor - altitude)));
            return null;
        }

        private int RoomAt(Place place) => plan._roomOf.GetValueOrDefault(place, -1);

        /// <summary>A room is all that one gets to on foot.</summary>
        private void Flood(Place start, int steps)
        {
            int room = _rooms.Count;
            if (!plan._roomOf.TryAdd(start, room))
                return;
            Dictionary<Place, int> cells = new() { [start] = steps };
            Queue<Place> next = new([start]);
            while (next.TryDequeue(out Place at))
                foreach ((int dx, int dy) in _ways)
                    if (!_walls.Contains((at.X + dx, at.Y + dy)) && _floor.TryGetValue((at.X + dx, at.Y + dy), out List<short>? floors))
                        foreach (short floor in floors)
                            if (Math.Abs(floor - at.Altitude) <= Climb && new Place(_world, at.X + dx, at.Y + dy, floor) is var beside && plan._roomOf.TryAdd(beside, room))
                            {
                                cells[beside] = cells[at] + 1;
                                next.Enqueue(beside);
                            }

            _rooms.Add(cells);
        }

        private static readonly (int, int)[] _ways = [(1, 0), (-1, 0), (0, 1), (0, -1)];

        /// <summary>All that leads out of a room, and the rooms it leads to.</summary>
        private void Leave(int room)
        {
            Dictionary<Place, int> cells = _rooms[room];
            for (int at = 0; at < _barriers.Count; at++)
            {
                List<(int X, int Y)> barrier = _barriers[at];
                IReadOnlyList<WorldElement> doors = _doors[at];
                int altitude = doors.Count > 0 ? doors[0].Altitude : _floor.GetValueOrDefault(barrier[0]) is { } own ? own[0] : 0;
                List<Place> around = [.. barrier.SelectMany(cell => _ways.Select(way => (X: cell.X + way.Item1, Y: cell.Y + way.Item2))).Distinct()
                    .Where(cell => !_walls.Contains(cell)).SelectMany(cell => _floor.GetValueOrDefault(cell)?.Where(floor => Math.Abs(floor - altitude) <= DoorStep).Select(floor => new Place(_world, cell.X, cell.Y, floor)) ?? [])];
                if (_gates.Any(gate => gate.Cells == barrier) || around.Where(cells.ContainsKey).ToList() is not { Count: > 0 } here)
                    continue;
                foreach (Place beyond in around)
                    Flood(beyond, here.Min(cell => cells[cell]) + 2);
                int[] others = [.. around.Select(RoomAt).Where(other => other != room).Distinct()];
                foreach (int other in others.Length > 0 ? others : [room])
                    _gates.Add(new DungeonGate(_gates.Count, room, other, Always: false) { Elements = doors, Cells = barrier, BothWays = true });
            }

            foreach (WorldElement stair in _stairs)
                if (cells.Keys.Where(cell => Math.Abs(cell.X - stair.X) <= AtHand && Math.Abs(cell.Y - stair.Y) <= AtHand && Math.Abs(cell.Altitude - stair.Altitude) <= 2 * DoorStep)
                        .Select(cell => (int?)cells[cell]).Min() is { } steps && !_gates.Any(gate => gate.Elements.Contains(stair)))
                {
                    IReadOnlyList<TeleporterExit> exits = exitsOf(stair);
                    int to = -1;
                    Place? landing = null;
                    var inside = exits.FirstOrDefault(exit => exit.World == _world);
                    if (inside is not null)
                    {
                        if (Near(inside.X, inside.Y, inside.Altitude) is not { } there)
                            continue;
                        Flood(there, steps + 1);
                        to = RoomAt(there);
                        landing = there;
                    }
                    else if (exits.Count == 0)
                        continue;

                    _gates.Add(new DungeonGate(_gates.Count, room, to, IsOpen(stair)) { Elements = [stair], Landing = landing, Criterion = inside?.Criterion ?? "" });
                }
        }

        /// <summary>Which room is the last one, and in which there is somebody to beat.</summary>
        private void Finish()
        {
            int Size(int room) => _rooms[room].Count;
            int RoomBeside(WorldElement? element) => element is null ? -1
                : _rooms.FindIndex(cells => cells.Keys.Any(cell => Math.Abs(cell.X - element.X) <= AtHand && Math.Abs(cell.Y - element.Y) <= AtHand && Math.Abs(cell.Altitude - element.Altitude) <= 2 * DoorStep));
            // The way out that opens at the end leads where one came from; any other goes on to somewhere else.
            HashSet<int> home = [.. _gates.Where(gate => gate is { To: -1, Always: true }).SelectMany(gate => exitsOf(gate.Elements[0])).Select(exit => exit.World)];
            int last = _gates.Where(gate => gate is { To: -1, Always: false }).OrderByDescending(gate => exitsOf(gate.Elements[0]).Any(exit => home.Contains(exit.World)))
                .ThenByDescending(gate => Size(gate.From)).Select(gate => (int?)gate.From).FirstOrDefault() ?? -1;
            foreach (Func<WorldElement, bool> sign in new Func<WorldElement, bool>[] { element => element.Parameter == Altar && element.Kind == ElementKind.Activable, element => element.Kind == ElementKind.Stele })
                if (last < 0)
                    last = RoomBeside(elements.FirstOrDefault(sign));
            if (last < 0)
                last = Enumerable.Range(0, _rooms.Count).Where(room => Size(room) >= Smallest).DefaultIfEmpty(0).Last();

            // The way out may be at the end of a passage: the boss is in the room before it.
            if (Size(last) < Smallest && Ways(plan.Entrances[0], last).OrderBy(each => each.Count).FirstOrDefault() is { } passage)
                last = passage.Where(room => Size(room) >= Smallest).DefaultIfEmpty(last).Last();

            int wanted = plan.Dungeon.Rooms is >= 0 and <= 4 ? Math.Max(1, plan.Dungeon.Rooms) : UsualRooms;
            List<List<int>> ways = Ways(plan.Entrances[0], last);
            HashSet<int> fights = [.. ways.SelectMany(way => way).Where(room => Size(room) >= Smallest), last];
            int Fights(List<int> way) => way.Count(fights.Contains);
            // Of the ways to the boss the true one is that with as many rooms as the client says; the others are ways around.
            List<int> way = ways.OrderBy(each => Math.Abs(Fights(each) - wanted)).ThenBy(Fights).FirstOrDefault() ?? [last];
            // With more rooms than fights there is nobody in those that one can walk out of, nor in the smallest.
            for (int more = Fights(way) - wanted; more > 0; more--)
                fights.Remove(way.Where(room => room != last && fights.Contains(room)).MinBy(room => (IsFree(room, way) ? 0 : 1, Size(room))));
            if (Fights(way) < wanted)
            {
                // With fewer, some are beside the way; and if there are enough of those, the way is only what joins them.
                int[] beside = [.. Enumerable.Range(0, _rooms.Count).Where(room => !ways.Any(each => each.Contains(room)) && Size(room) >= Smallest)
                    .Where(room => _gates.Any(gate => gate.To == room && gate.From != room && way.Contains(gate.From))).OrderByDescending(Size)];
                if (beside.Length + 1 >= wanted && way.All(room => room == last || !fights.Contains(room) || _gates.Any(gate => gate.Always && gate.From == room && beside.Contains(gate.To))))
                    fights.RemoveWhere(room => room != last);
                foreach (int room in beside.Take(wanted - Fights(way)))
                    if (_gates.Where(gate => gate.To == room && gate.From != room).All(gate => gate.Always) || IsRival(room, last))
                        fights.Add(room);
            }

            int before = way.Count(room => room != last && fights.Contains(room)) + fights.Count(room => !ways.Any(each => each.Contains(room)));
            plan._before = before;
            int missing = Math.Max(0, wanted - 1 - before);
            plan.Rooms = [.. _rooms.Select((cells, at) => new DungeonRoom(at, cells) { Groups = (fights.Contains(at) ? 1 : 0) + (at == last ? missing : 0) })];
            plan.Last = last;
            plan.Gates = _gates;
            plan._byElement = _gates.SelectMany(gate => gate.Elements, (gate, element) => (gate, element.Id)).ToLookup(each => each.Id, each => each.gate);
            plan._byCell = _gates.SelectMany(gate => gate.Cells, (gate, cell) => (gate, cell)).ToLookup(each => each.cell, each => each.gate);
        }

        /// <summary>Whether one can go on from a room to the next of a way from the start.</summary>
        private bool IsFree(int room, List<int> way) => way.IndexOf(room) is >= 0 and var at && at + 1 < way.Count && _gates.Any(gate => gate.Always && gate.From == room && gate.To == way[at + 1]);

        /// <summary>Whether two rooms are behind teleporters of the same place, of which only one can be open.</summary>
        private bool IsRival(int room, int other) => _gates.Any(gate => gate.To == room && _gates.Any(each => each.To == other && each.IsRivalOf(gate)));

        private IEnumerable<int> Beyond(int room) => _gates.Where(gate => gate.To >= 0 && gate.To != gate.From && (gate.From == room || gate.BothWays && gate.To == room))
            .Select(gate => gate.From == room ? gate.To : gate.From).Distinct();

        /// <summary>Every way from one room to another that goes through none twice.</summary>
        private List<List<int>> Ways(int from, int to)
        {
            List<List<int>> found = [];
            List<int> way = [];
            int left = 20_000;
            void Go(int room)
            {
                if (left-- <= 0 || way.Contains(room))
                    return;
                way.Add(room);
                if (room == to)
                    found.Add([.. way]);
                else
                    foreach (int beyond in Beyond(room))
                        Go(beyond);
                way.RemoveAt(way.Count - 1);
            }

            Go(from);
            return found;
        }
    }
}
