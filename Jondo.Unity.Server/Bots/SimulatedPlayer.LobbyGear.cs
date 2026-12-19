using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    // An on-demand companion must not wander to marketplaces while the owner waits in a dungeon
    // room. Give it a reasonably level-matched set directly, once on its genuine game session,
    // then equip each piece through the same inventory opcode ordinary clients use.
    private static readonly ConcurrentDictionary<(int Level, Outfitter.Element Element, int Style), Outfitter.Plan>
        LobbyOutfits = new();

    private async Task OutfitLobbyAsync(GameSession session, CancellationToken stop)
    {
        await OutfitCosmeticsAsync(session, stop);
        int level = Math.Clamp(session.State.CharacterLevel, 1, 200);
        // Level and element alone made every companion wear exactly the same set.
        // Reuse a stable style per bot instead of a single cached uniform outfit.
        var plan = LobbyOutfits.GetOrAdd((level, MyElement, _number % 32), key =>
            Outfitter.Diverse(key.Level, key.Element, Outfitter.Craftable.Value, key.Style));

        foreach (var (slot, piece) in plan.Slots)
        {
            if (stop.IsCancellationRequested || session.State.IsInFight) return;
            if (WornIn(session, slot)?.Template == piece.Gid || InBag(session, piece.Gid) != null)
                continue;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
                await Equipment.GiveAsync(session, piece.Gid, 1);
        }
        if (!session.State.IsInFight)
        {
            await PutOnAsync(session, plan, stop);
            await OutfitMountAsync(session, stop);
        }
    }
}