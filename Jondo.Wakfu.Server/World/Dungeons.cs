using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The dungeons with their monsters inside. The client says who is in each one, not where: groups stand in the open
/// ground along the way from where one comes in, and the boss at the far end of it.
/// </summary>
public sealed class Dungeons
{
    /// <summary>How much one climbs or drops in a step, and how far a stair may be from the ground it serves.</summary>
    private const int Climb = 4, AtHand = 2;

    /// <summary>How much ground around a cell counts, and how much of it makes room for a fight.</summary>
    private const int Around = 5, Open = 50;

    /// <summary>How far groups stay from the way in and from one another.</summary>
    private const int FromTheDoor = 6, Apart = 18;

    /// <summary>The rooms of those whose kind does not say how many.</summary>
    private const int UsualRooms = 3;

    /// <summary>The part of the way where the boss may be.</summary>
    private const double FarEnd = 0.85;

    private const int FewestTogether = 2, MostTogether = 4, WithBoss = 4;

    private readonly Dictionary<long, Dungeon> _byWorld;
    private readonly WorldMaps _maps;
    private readonly WorldElements _elements;
    private readonly IReadOnlyDictionary<int, Teleporter> _teleporters;
    private readonly IReadOnlyDictionary<int, Monster> _kinds;

    public Dungeons(string clientFolder, WorldMaps maps, IReadOnlyDictionary<int, Monster> kinds)
    {
        (_maps, _elements, _teleporters, _kinds) = (maps, new WorldElements(clientFolder), Teleporter.All(clientFolder), kinds);
        _byWorld = Dungeon.All(clientFolder).Values.Where(dungeon => dungeon.World != 0 && dungeon.Monsters.Count > 0)
            .DistinctBy(dungeon => dungeon.World).ToDictionary(dungeon => dungeon.World);
    }

    public IReadOnlyCollection<Dungeon> All => _byWorld.Values;

    /// <summary>The dungeon a world is; null for the rest.</summary>
    public Dungeon? Of(long world) => _byWorld.GetValueOrDefault(world);

    /// <summary>The boss of a dungeon: of its monsters, the one of highest level.</summary>
    public int BossOf(Dungeon dungeon) =>
        dungeon.Monsters.Where(_kinds.ContainsKey).Reverse().OrderByDescending(kind => _kinds[kind].MinLevel).FirstOrDefault();

    /// <summary>Where the monsters of a world are, if it is a dungeon; the boss is in the last place.</summary>
    public IReadOnlyList<MonsterArea> AreasOf(long world)
    {
        if (!_byWorld.TryGetValue(world, out Dungeon? dungeon) || !_maps.Exists(world))
            return [];
        List<Place> spots = SpotsOf(dungeon);
        int boss = BossOf(dungeon);
        if (spots.Count == 0 || boss == 0)
            return [];
        int[] others = [.. dungeon.Monsters.Where(kind => kind != boss && _kinds.ContainsKey(kind))];
        if (others.Length == 0)
            spots.RemoveRange(0, spots.Count - 1);
        return
        [
            .. spots.Select((spot, at) => new MonsterArea(world, spot.X, spot.Y, 2, 1, others.Length > 0 ? others : [boss])
            {
                Name = $"Dungeon {dungeon.Id}, {at + 1}", Dungeon = dungeon.Id, Boss = at == spots.Count - 1 ? boss : 0,
                Smallest = at == spots.Count - 1 ? Math.Min(WithBoss, others.Length + 1) : FewestTogether,
                Biggest = at == spots.Count - 1 ? Math.Min(WithBoss, others.Length + 1) : MostTogether,
            }),
        ];
    }

    private List<Place> SpotsOf(Dungeon dungeon)
    {
        int groups = (dungeon.Rooms is >= 0 and <= 4 ? Math.Max(1, dungeon.Rooms) : UsualRooms) - 1;
        List<Place> joined = SpotsOn(StepsInto(dungeon, alsoApart: false), groups);
        return joined.Count > groups ? joined : SpotsOn(StepsInto(dungeon, alsoApart: true), groups);
    }

    private static List<Place> SpotsOn(Dictionary<Place, int> steps, int groups)
    {
        if (steps.Count == 0)
            return [];
        Dictionary<(int, int), int> floor = [];
        foreach (Place cell in steps.Keys)
            floor[(cell.X, cell.Y)] = steps[cell];
        int Room(Place cell)
        {
            int room = 0;
            for (int x = cell.X - Around; x <= cell.X + Around; x++)
                for (int y = cell.Y - Around; y <= cell.Y + Around; y++)
                    room += floor.TryGetValue((x, y), out int far) && Math.Abs(far - steps[cell]) <= 4 * Around ? 1 : 0;
            return room;
        }

        List<(Place Cell, int Steps, int Room)> all = [.. steps.Select(step => (step.Key, step.Value, Room(step.Key)))];
        List<(Place Cell, int Steps, int Room)> open = [.. all.Where(each => each.Room >= Open)];
        if (open.Count == 0)
            open = [all.MaxBy(each => each.Room)];
        double end = open.Max(each => each.Steps) * FarEnd;
        var boss = open.Where(each => each.Steps >= end).MaxBy(each => (each.Room, each.Steps));
        List<(Place Cell, int Steps, int Room)> spots = [];
        foreach (var each in open.OrderByDescending(each => each.Room).ThenBy(each => each.Steps))
            if (spots.Count < groups && each.Steps >= FromTheDoor && spots.Append(boss).All(other =>
                    Math.Max(Math.Abs(other.Cell.X - each.Cell.X), Math.Abs(other.Cell.Y - each.Cell.Y)) >= Apart || Math.Abs(other.Steps - each.Steps) >= 3 * Apart))
                spots.Add(each);
        return [.. spots.OrderBy(each => each.Steps).Select(each => each.Cell), boss.Cell];
    }

    /// <summary>The steps from the way in to each cell, by the ground and its stairs.</summary>
    /// <param name="alsoApart">With what nothing of the client leads to, after the rest.</param>
    private Dictionary<Place, int> StepsInto(Dungeon dungeon, bool alsoApart)
    {
        long world = dungeon.World;
        HashSet<Place> left = [];
        foreach (MapBlock block in _maps.BlocksOf(world).Values)
            for (int x = block.X; x < block.X + MapBlock.Side; x++)
                for (int y = block.Y; y < block.Y + MapBlock.Side; y++)
                    left.UnionWith(block.At(x, y).Where(ground => ground.Walkable).Select(ground => new Place(world, x, y, ground.Altitude)));

        List<WorldElement> stairs = [.. _elements.Of(world).Values.Where(element => element.Kind == ElementKind.Teleporter)];
        ILookup<(int, int), TeleporterExit> ways = stairs
            .SelectMany(stair => ExitsOf(stair).Where(exit => exit.World == world).SelectMany(exit =>
                from dx in Enumerable.Range(-AtHand, 2 * AtHand + 1)
                from dy in Enumerable.Range(-AtHand, 2 * AtHand + 1)
                select (Cell: (stair.X + dx, stair.Y + dy), Exit: exit)))
            .ToLookup(way => way.Cell, way => way.Exit);

        Dictionary<Place, int> steps = [];
        Queue<Place> next = [];
        void Reach(Place? cell, int far)
        {
            if (cell is { } at && left.Remove(at))
            {
                steps[at] = far;
                next.Enqueue(at);
            }
        }

        int last = 0;
        Reach(EntranceOf(dungeon, stairs), 0);
        while (left.Count > 0)
        {
            if (next.Count == 0)
            {
                if (!alsoApart && steps.Count > 0)
                    break;
                List<Place> piece = PieceOf(left);
                if (piece.Count < Open)
                {
                    left.ExceptWith(piece);
                    continue;
                }

                Reach(piece[0], last + 1);
            }

            while (next.TryDequeue(out Place at))
            {
                last = steps[at];
                foreach (Place beside in Beside(at))
                    Reach(beside, last + 1);
                foreach (TeleporterExit exit in ways[(at.X, at.Y)])
                    Reach(_maps.Nearest(world, exit.X, exit.Y, AtHand), last + 1);
            }
        }

        return steps;
    }

    private Place? EntranceOf(Dungeon dungeon, List<WorldElement> stairs)
    {
        TeleporterExit? into = _maps.Exists(dungeon.Entry)
            ? _elements.Of(dungeon.Entry).Values.Where(element => element.Kind == ElementKind.Teleporter).SelectMany(ExitsOf)
                .FirstOrDefault(exit => exit.World == dungeon.World)
            : null;
        if (into is not null)
            return _maps.Nearest(dungeon.World, into.X, into.Y);
        WorldElement? outOf = stairs.FirstOrDefault(stair => ExitsOf(stair).Any(exit => exit.World != dungeon.World));
        return outOf is null ? null : _maps.Nearest(dungeon.World, outOf.X, outOf.Y);
    }

    private IEnumerable<TeleporterExit> ExitsOf(WorldElement stair) =>
        int.TryParse(stair.Parameter, out int id) && _teleporters.TryGetValue(id, out Teleporter? teleporter) ? teleporter.Exits : [];

    private static List<Place> PieceOf(HashSet<Place> ground)
    {
        List<Place> piece = [ground.First()];
        HashSet<Place> seen = [piece[0]];
        for (int at = 0; at < piece.Count; at++)
            foreach (Place beside in Beside(piece[at]))
                if (ground.Contains(beside) && seen.Add(beside))
                    piece.Add(beside);
        return piece;
    }

    private static IEnumerable<Place> Beside(Place cell)
    {
        for (int climb = -Climb; climb <= Climb; climb++)
        {
            short altitude = (short)(cell.Altitude + climb);
            yield return cell with { X = cell.X + 1, Altitude = altitude };
            yield return cell with { X = cell.X - 1, Altitude = altitude };
            yield return cell with { Y = cell.Y + 1, Altitude = altitude };
            yield return cell with { Y = cell.Y - 1, Altitude = altitude };
        }
    }
}
