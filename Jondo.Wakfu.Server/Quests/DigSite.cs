using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Partial attempts at the three trials of scenario 2048 belong to the visit.</summary>
internal sealed class DigSite
{
    private int _chapters;
    private readonly HashSet<long> _identified = [];

    // Generic IE scripts 2422-2425 show backgrounds 333-336, respectively.
    // The second and third chapters are in the opposite order to the element IDs.
    internal static int Chapter(long element) => element switch
    {
        25512 => 1, 25514 => 2, 25513 => 3, 25515 => 4, _ => 0
    };

    internal bool Read(int chapter)
    {
        if (chapter != _chapters + 1 || chapter is < 1 or > 4)
        {
            _chapters = 0;
            return false;
        }
        ++_chapters;
        return true;
    }

    internal bool Identify(long element) =>
        element is 25488 or 25489 or 25490 or 25521 && _identified.Add(element) && _identified.Count == 4;

    private HashSet<long>? _carriers;

    internal void PickUp(IEnumerable<long> carriers) => _carriers = [.. carriers];

    internal enum Result { Walking, Dropped, Delivered }

    internal Result Carry(long leader, IReadOnlyList<Place> path, IReadOnlyDictionary<long, WorldElement> zones, out HashSet<long>? credited)
    {
        credited = null;
        if (_carriers is null || !_carriers.Contains(leader))
            return Result.Walking;

        bool In(Place p, long zone) => zones.TryGetValue(zone, out var trigger) && trigger.Cells.Contains((p.X, p.Y, p.Altitude));
        for (int i = 1; i < path.Count; i++)
        {
            Place from = path[i - 1], to = path[i];
            // Check every crossed cell. Walking alongside a ledge is safe.
            if (In(to, 25492) || (In(from, 25495) && In(to, 25496)) || (In(from, 25496) && In(to, 25495))
                || (In(from, 25498) && In(to, 25497)) || (In(from, 25497) && In(to, 25498)))
            {
                _carriers = null;
                return Result.Dropped;
            }
            if (In(to, 25508))
            {
                credited = _carriers;
                _carriers = null;
                return Result.Delivered;
            }
        }
        return Result.Walking;
    }
}
