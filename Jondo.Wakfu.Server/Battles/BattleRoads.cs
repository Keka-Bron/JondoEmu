using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Battles;

/// <summary>The ground of a battle: the camp of each side, closed but for its door, and what there is between them.</summary>
internal sealed class BattleRoads
{
    private const int Climb = 4, Door = 4;

    private readonly WorldMaps _maps;
    private readonly long _world;
    private readonly HashSet<(int, int)> _walls;
    private readonly HashSet<(int, int)>[] _camps;

    public BattleRoads(WorldMaps maps, WorldElements elements, long world, Place attackers, Place defenders)
    {
        (_maps, _world) = (maps, world);
        _walls = [.. elements.Of(world).Values.Where(element => element.Blocks).Select(element => (element.X, element.Y))];
        Come = [attackers, defenders];
        _camps = [.. Come.Select(from => Reach(from).Keys.Select(cell => (cell.X, cell.Y)).ToHashSet())];
        Outside = [Before(elements, 0), Before(elements, 1)];
        Dictionary<Place, Place> way = Reach(Outside[0]);
        Field = [.. way.Keys];
        List<Place> road = [];
        for (Place at = way.Keys.MinBy(cell => Far(cell, Outside[1])); ; at = way[at])
        {
            road.Add(at);
            if (way[at] == at)
                break;
        }

        road.Reverse();
        int middle = road.Count / 2;
        Roads = [road[..(middle + 1)], [.. road.Skip(middle).Reverse()]];
    }

    /// <summary>Where each side comes in, and where its door leads.</summary>
    public Place[] Come { get; }
    public Place[] Outside { get; }

    public IReadOnlyList<Place> Field { get; }

    /// <summary>From the door of each side to the middle.</summary>
    public IReadOnlyList<Place>[] Roads { get; }

    /// <summary>The side whose camp a place is in; null outside of both.</summary>
    public int? CampOf(Place place) => _camps[0].Contains((place.X, place.Y)) ? 0 : _camps[1].Contains((place.X, place.Y)) ? 1 : null;

    private Place Before(WorldElements elements, int side)
    {
        foreach (WorldElement door in elements.Of(_world).Values.Where(element => element.Parameter == (side == 0 ? BattleHandler.AttackersDoor : BattleHandler.DefendersDoor)))
            foreach (var (x, y) in Enumerable.Range(1, Door).SelectMany(far => new[] { (0, far), (far, 0), (0, -far), (-far, 0) }))
                foreach (Ground ground in _maps.At(_world, door.X + x, door.Y + y))
                    if (ground.Walkable && !_camps[side].Contains((door.X + x, door.Y + y)) && Math.Abs(ground.Altitude - door.Altitude) <= 2 * Climb)
                        return new Place(_world, door.X + x, door.Y + y, ground.Altitude);
        return Come[side];
    }

    /// <summary>All one can walk to, and where from.</summary>
    private Dictionary<Place, Place> Reach(Place start)
    {
        Dictionary<Place, Place> from = new() { [start] = start };
        var left = new Queue<Place>([start]);
        while (left.TryDequeue(out Place at))
            foreach (var (x, y) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
                foreach (Ground ground in _maps.At(_world, at.X + x, at.Y + y))
                    if (ground.Walkable && Math.Abs(ground.Altitude - at.Altitude) <= Climb && !_walls.Contains((at.X + x, at.Y + y)))
                    {
                        Place next = at with { X = at.X + x, Y = at.Y + y, Altitude = ground.Altitude };
                        if (from.TryAdd(next, at))
                            left.Enqueue(next);
                    }

        return from;
    }

    private static int Far(Place one, Place other) => Math.Abs(one.X - other.X) + Math.Abs(one.Y - other.Y);
}
