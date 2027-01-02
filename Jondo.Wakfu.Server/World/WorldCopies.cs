using System.Collections.Concurrent;

namespace Jondo.Wakfu.Server.World;

/// <summary>Which copy of a world somebody goes into: dungeons are made anew for each party.</summary>
public sealed class WorldCopies
{
    private readonly ConcurrentDictionary<long, Place> _last = new();
    private long _made;

    /// <summary>Whether a world has a copy for each party.</summary>
    public Func<long, bool> IsForParties { get; set; } = _ => false;

    /// <summary>The copy that somebody has for itself alone in a world; 0 in those that are not like that.</summary>
    public Func<long, long> RoomIn { get; set; } = _ => 0;

    /// <summary>Whether what somebody left in a copy is still there.</summary>
    public Func<long, long, bool> IsKept { get; set; } = (_, _) => false;

    /// <summary>Those who go with somebody, itself among them.</summary>
    public Func<WakfuConnection, IReadOnlyList<WakfuConnection>> PartyOf { get; set; } = client => [client];

    /// <summary>Where one comes in to a world that is made anew; null when it is not known.</summary>
    public Func<long, Place?> DoorOf { get; set; } = _ => null;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<(long World, long Copy), long> _after = [];

    /// <summary>The copy that those who leave one for the next leg of the same voyage go into, the same for all its party; whoever comes from the common one gets its own.</summary>
    public long After(Place left) =>
        left.Copy == 0 ? Interlocked.Increment(ref _made) : _after.GetOrAdd((left.World, left.Copy), _ => Interlocked.Increment(ref _made));

    /// <summary>
    /// The place with its copy: where it already is, where its party is, where it was if it has only been in its own
    /// bag or out of the game, or a new one. Whoever leaves a dungeon by its door finds it new when it comes back.
    /// </summary>
    /// <param name="leaving">It stays in its world, or comes from another one; null when it has just come into the game.</param>
    public Place Into(WakfuConnection client, long character, Place place, Place? leaving)
    {
        if (place.Copy != 0)
            return place;
        long copy = 0;
        if (leaving is { } from && from.World == place.World)
            copy = from.Copy;
        else if (RoomIn(place.World) is not 0 and var own)
            copy = own;
        else if (IsForParties(place.World))
        {
            copy = PartyOf(client).Where(each => each != client && each.InWorld).Select(each => each.Character?.Place).FirstOrDefault(other => other?.World == place.World && other?.Copy != 0)?.Copy
                ?? (leaving is null or { Copy: < 0 } && _last.TryGetValue(character, out Place last) && last.World == place.World && IsKept(last.World, last.Copy) ? last.Copy : 0);
            if (copy == 0)
            {
                copy = Interlocked.Increment(ref _made);
                if (leaving is null or { Copy: < 0 } && DoorOf(place.World) is { } door)
                    place = door;                        // the rooms on the way to where it was are shut again
            }
        }

        place = place with { Copy = copy };
        if (copy != 0)
            _last[character] = place;
        return place;
    }
}
