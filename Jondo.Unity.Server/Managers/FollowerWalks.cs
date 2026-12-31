using System.Collections.Concurrent;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The walks of the characters that have no client of their own -- a player's heroes --, by the time the clients that see them
/// take to show them.
/// </summary>
/// <remarks>
/// A client told to move somebody puts it at once on the first cell of the path, wherever it was. Whoever sends a follower
/// elsewhere while it is walking has to start from the cell it has really got to, and say it when it gets there: from the end
/// of its last walk, as it was done, it jumped there and went on.
/// </remarks>
internal sealed class FollowerWalks(TimeProvider clock)
{
    public static FollowerWalks Live { get; private set; } = new(TimeProvider.System);

    /// <summary>Tests put their own clock.</summary>
    internal static void UseForTests(TimeProvider? clock) => Live = new FollowerWalks(clock ?? TimeProvider.System);

    /// <param name="Reached">When each cell is reached, since the walk began.</param>
    private sealed record Walk(long MapId, IReadOnlyList<int> Cells, TimeSpan[] Reached, long Began);

    private readonly ConcurrentDictionary<long, Walk> _walks = new();
    private readonly ConcurrentDictionary<long, Walk> _masters = new();
    private readonly ConcurrentDictionary<long, double> _lag = new();

    /// <summary>What a client is late at each cell when nothing has been measured: it only changes cell when it draws, 60 times a second.</summary>
    private const double UsualLag = 8;
    /// <summary>More than this at each cell is not the client's drawing but something else.</summary>
    private const double MostLag = 60;

    private Walk Begin(long mapId, IReadOnlyList<int> path, Gait gait, double lag, long at)
    {
        var reached = new TimeSpan[path.Count];
        for (int i = 1; i < path.Count; i++)
            reached[i] = reached[i - 1] + TimeSpan.FromMilliseconds(gait.Step(path[i - 1], path[i]) + lag);
        return new Walk(mapId, path, reached, at);
    }

    private TimeSpan Since(Walk walk) => clock.GetElapsedTime(walk.Began);

    /// <summary>Where a follower steps next, and in how long: its own cell and no time when it stands.</summary>
    /// <param name="cell">Where it ends up, by its position; a walk that led anywhere else is over.</param>
    public (int Cell, TimeSpan In) Next(long follower, long mapId, int cell)
    {
        if (!_walks.TryGetValue(follower, out var walk) || walk.MapId != mapId || walk.Cells[^1] != cell) return (cell, TimeSpan.Zero);
        var walked = Since(walk);
        for (int i = 0; i < walk.Cells.Count; i++)
            if (walk.Reached[i] >= walked) return (walk.Cells[i], walk.Reached[i] - walked);
        return (cell, TimeSpan.Zero);
    }

    /// <summary>How long it still takes to get to the end.</summary>
    public TimeSpan ArrivesIn(long follower, long mapId, int cell)
        => _walks.TryGetValue(follower, out var walk) && walk.MapId == mapId && walk.Cells[^1] == cell && walk.Reached[^1] - Since(walk) is var left
           && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>
    /// Sends a follower along a path, from the moment it is on its first cell: now, or when the walk it is on takes it there.
    /// </summary>
    /// <param name="cell">Where its last walk ended, by its position.</param>
    /// <param name="show">Tells the clients; not when it has been sent somewhere else meanwhile.</param>
    public Task SetOffAsync(long follower, long master, long mapId, int cell, IReadOnlyList<int> path, Gait gait, Func<Task> show)
    {
        TimeSpan wait = TimeSpan.Zero;
        if (_walks.TryGetValue(follower, out var on) && on.MapId == mapId && on.Cells[^1] == cell)
        {
            var walked = Since(on);
            for (int i = 0; i < on.Cells.Count; i++)
                if (on.Cells[i] == path[0] && on.Reached[i] > walked) { wait = on.Reached[i] - walked; break; }
        }

        long now = clock.GetTimestamp();
        var walk = Begin(mapId, path, gait, _lag.GetValueOrDefault(master, UsualLag), now + (long)(wait.TotalSeconds * clock.TimestampFrequency));
        _walks[follower] = walk;
        return wait > TimeSpan.Zero ? LaterAsync() : show();

        async Task LaterAsync()
        {
            await Task.Delay(wait, clock).ConfigureAwait(false);
            if (_walks.TryGetValue(follower, out var last) && ReferenceEquals(last, walk)) await show().ConfigureAwait(false);
        }
    }

    /// <summary>It is somewhere else, or nowhere: what it was walking does not count.</summary>
    public void Forget(long follower) => _walks.TryRemove(follower, out _);

    // ----- how late the client is -------------------------------------------------------------------------------

    /// <summary>A player sets off; how long the client takes to walk it says how long it takes with those that follow.</summary>
    public void PlayerSetsOff(long player, long mapId, IReadOnlyList<int> path, Gait gait)
        => _masters[player] = Begin(mapId, path, gait, 0, clock.GetTimestamp());

    /// <summary>The player's client says it has got to a cell: the end of its walk, or where it leaves it to go elsewhere.</summary>
    public void PlayerIsAt(long player, long mapId, int cell)
    {
        if (!_masters.TryRemove(player, out var walk) || walk.MapId != mapId) return;
        int steps = Math.Max(walk.Cells.ToList().LastIndexOf(cell), 0);
        // One or two cells say more of the network than of the client.
        if (steps < 3) return;
        _lag[player] = Math.Clamp((Since(walk) - walk.Reached[steps]).TotalMilliseconds / steps, 0, MostLag);
    }

    /// <summary>How the clients show a character walking.</summary>
    internal static Gait GaitOf(GameSession session, int cells, bool careful = false)
        => Gait.Of(cells, Mounts.Ridden(session) != null, careful || (session.Stream != null && OverloadRestriction.IsOverloaded(session.State)), Merkasako.IsHavenBag(session.MapId));
}
