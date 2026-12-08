using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// An explicitly captured map instance, not an ambient SessionContext lookup.
/// Recipients are snapshotted at send time; events include the sender unless excluded.
/// </summary>
public sealed class GameMapAudience
{
    private readonly MapAudienceScope _scope;
    private readonly IGameCodec _codec;

    internal GameMapAudience(MapAudienceScope scope, IGameCodec codec)
    {
        _scope = scope;
        _codec = codec;
    }

    public long MapId => _scope.MapId;
    internal bool SameInstance(GameMapAudience other) => _scope == other._scope;

    /// <summary>A map as everybody on it shares it: not one owner's haven bag, not one house's inside.</summary>
    internal bool Plain => _scope.BagOwner is null && _scope.House is null;

    public async Task<int> SendAsync(GameEvent message, Guid? exceptSessionId = null, long? fightId = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var targets = Recipients(exceptSessionId, fightId);
        // All current sessions use the pinned Game profile. Encode once, then use
        // each recipient's existing transport; never acquire their gameplay locks.
        byte[] packet = _codec.Encode(new GameFrame(message));
        int sent = await SessionRegistry.SendToAsync(targets, packet);
        if (Plain) await OpenWorldView.ForwardAsync(_scope.MapId, message, fightId);
        return sent;
    }

    internal GameSession[] Recipients(Guid? exceptSessionId = null, long? fightId = null)
        => SessionRegistry.All()
            .Where(s => _scope.Contains(s) && s.Id != exceptSessionId && SessionRegistry.Hears(s.State.FightId, fightId))
            .ToArray();
}

internal readonly record struct MapAudienceScope(
    long MapId, long? BagOwner, (long MapId, int ElementId, int Instance)? House)
{
    internal static MapAudienceScope Capture(SessionState state) => new(
        state.MapId,
        Merkasako.IsHavenBag(state.MapId) ? MerkasakoHandler.BagOwnerOf(state) : null,
        Houses.IsInterior(state.MapId) ? HouseHandler.HouseOf(state) : null);

    internal bool Contains(GameSession session) => session.IsInWorld && session.MapId == MapId &&
        (!BagOwner.HasValue || MerkasakoHandler.BagOwnerOf(session.State) == BagOwner.Value) &&
        (!House.HasValue || HouseHandler.HouseOf(session.State) == House.Value);
}
