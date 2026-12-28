using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IAlterationSnapshotBackend
{
    DateTime UtcNow { get; }
    IReadOnlyList<Alterations.Active> Of(long characterId);
    IReadOnlyList<Alterations.Active> Expire(long characterId, DateTime nowUtc);
    (IReadOnlyList<Alterations.Active> Listed, IReadOnlyList<Alterations.Active> Spent) CountFight(long characterId, bool won);
    Task RefreshSlotsAsync(GameSession session, bool won);
    Task TellLostAsync(GameSession session, Alterations.Active active, DateTime nowUtc);
}

/// <summary>Owns typed snapshot delivery and post-fight snapshot/slots/loss ordering.</summary>
internal sealed class AlterationSnapshotService(AlterationMessages messages, IAlterationSnapshotBackend backend)
{
    // Client alteration 875 is only an indicator. The reward calculation already
    // applies both bonuses, so never put this entry in the character's alterations.
    internal static IEnumerable<Alterations.Active> Visible(IEnumerable<Alterations.Active> entries, long since)
    {
        if (since <= 0) return entries;
        return entries.Where(a => a.Id != 875).Append(new Alterations.Active
        {
            Id = 875, FromMs = since, Kind = Alterations.Kind.Lasting
        });
    }

    private static long MercenarySince(GameSession session, DateTime now)
    {
        var state = session.State;
        if (!MercenaryRewards.Active(session.CharacterId, session.MapId)) state.MercenarySince = 0;
        else if (state.MercenarySince == 0) state.MercenarySince = new DateTimeOffset(now).ToUnixTimeMilliseconds();
        return state.MercenarySince;
    }

    internal Task RefreshMercenaryAsync(GameSession session)
        => (session.State.MercenarySince != 0) == MercenaryRewards.Active(session.CharacterId, session.MapId)
            ? Task.CompletedTask : ListAsync(session);

    internal Task ListAsync(GameSession session)
    {
        var now = backend.UtcNow;
        return session.SendAsync(messages.Snapshot(Visible(backend.Of(session.CharacterId), MercenarySince(session, now)), now));
    }

    internal async Task AfterFightAsync(GameSession session, bool won)
    {
        using var scope = SessionContext.Push(session);
        var now = backend.UtcNow;
        var expired = backend.Expire(session.CharacterId, now);
        var (listed, spent) = backend.CountFight(session.CharacterId, won);
        // The exhausted entries still belong to the snapshot. Their losses follow
        // slot updates, and the caller's characteristics refresh comes after all of it.
        // During settlement the session can still point at a separate fight map.
        // Keep the entry timestamp until the next roleplay map refreshes eligibility.
        await session.SendAsync(messages.Snapshot(Visible(listed, session.State.MercenarySince), now));
        await backend.RefreshSlotsAsync(session, won);
        foreach (var active in expired.Concat(spent)) await backend.TellLostAsync(session, active, now);
    }
}
