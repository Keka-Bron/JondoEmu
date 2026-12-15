using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IArenaPlayerInformationBackend
{
    DateTime UtcNow { get; }
    IReadOnlyList<KoliseoLadder.Standing> Standings(long characterId, int level);
    DateTime? BannedUntil(long characterId, DateTime nowUtc);
    void LeaveQueue(long characterId);
}

/// <summary>Shares entry/return construction and owns the arena-return send ordering.</summary>
internal sealed class ArenaPlayerInformationService(IArenaPlayerInformationBackend backend)
{
    internal static ArenaPlayerInformationService Live { get; } = new(new LiveBackend());

    internal ArenaUpdatePlayerInformationEvent Snapshot(long characterId, int level)
    {
        var now = backend.UtcNow;
        return ArenaPlayerInformationMessages.Snapshot(backend.Standings(characterId, level),
            backend.BannedUntil(characterId, now), now);
    }

    internal async Task ReturnAsync(GameSession session, int? uid = null)
    {
        long characterId = session.CharacterId;
        backend.LeaveQueue(characterId);
        await session.SendAsync(Snapshot(characterId, session.State.CharacterLevel));
        if (uid is { } requestId)
            await session.SendAsync(new ReadyToLeaveArenaResponse(), requestId);
        await session.SendAsync(ArenaMessages.LeftQueue);
    }

    private sealed class LiveBackend : IArenaPlayerInformationBackend
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public IReadOnlyList<KoliseoLadder.Standing> Standings(long characterId, int level)
            => KoliseoLadder.AllOf(characterId, level);
        public DateTime? BannedUntil(long characterId, DateTime nowUtc)
            => KoliseoOffers.BannedUntil(characterId, nowUtc);
        public void LeaveQueue(long characterId) => KoliseoQueue.Leave(characterId);
    }
}
