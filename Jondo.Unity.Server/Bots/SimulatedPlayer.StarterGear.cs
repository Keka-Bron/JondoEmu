using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private HashSet<long> _starterItemUids = new();
    private bool _starterKitComplete;
    private DateTime _nextStarterKitAttempt;

    private async Task EnsureStarterEquipmentAsync(GameSession session, CancellationToken stop)
    {
        // Only a managed bot, and only while the Playerbots package runs.
        if (!IsPlayerbotManaged || PlayerbotOptions == null || _characterId == 0 || _starterKitComplete) return;
        _nextStarterKitAttempt = DateTime.UtcNow.AddMinutes(2);
        try
        {
            var (finished, tagged) = PlayerbotStarterKit.Read(_characterId);
            _starterItemUids = tagged;
            if (finished || PlayerbotOptions?.EnableStarterEquipment != true)
            {
                _starterKitComplete = true;
                return;
            }
            var plan = PlayerbotStarterKit.PlanFor(session.State.CharacterLevel, MyElement, _number);
            if (plan.Slots.Count == 0) return;

            // Unlike regular trading, this initial catch-up kit costs no market actions
            // and cannot enter the bot's market listings. All items use real templates,
            // level requirements, stat rolls and ordinary equipment packets.
            foreach (var (slot, piece) in plan.Slots)
            {
                stop.ThrowIfCancellationRequested();
                if (HasPartyCommitment || session.State.IsInFight) return;
                var worn = WornIn(session, slot);
                var existing = worn == null ? null : Outfitter.PieceOf(worn.Template);
                if (PlayerbotStarterKit.IsAdequatelyGeared(existing, piece, MyElement)) continue;
                if (Items(session).Any(i => i.Template == piece.Gid && i.Quantity > 0)) continue;
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session))
                {
                    if (Items(session).Any(i => i.Template == piece.Gid && i.Quantity > 0)) continue;
                    var given = await Equipment.GrantAsync(session, piece.Gid, 1);
                    if (given == null) return;
                    PlayerbotStarterKit.RecordItem(_characterId, given.Uid);
                    _starterItemUids.Add(given.Uid);
                }
            }

            if (HasPartyCommitment || session.State.IsInFight) return;
            await PutOnAsync(session, plan, stop);
            // Do not mark the kit delivered if an item could not be worn. A retry
            // reuses the saved item and cannot duplicate it.
            if (plan.Slots.All(s => WornIn(session, s.Key)?.Template == s.Value.Gid
                || PlayerbotStarterKit.IsAdequatelyGeared(
                    WornIn(session, s.Key) is { } current ? Outfitter.PieceOf(current.Template) : null,
                    s.Value, MyElement)))
            {
                PlayerbotStarterKit.Finish(_characterId);
                _starterKitComplete = true;
                SimulatedPlayers.Journal($"Playerbot {_number}: initial level {session.State.CharacterLevel} outfit equipped ({plan.Slots.Count} slots).");
            }
        }
        catch (PlayerbotActivityPreemptedException) { }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            SimulatedPlayers.Journal($"Playerbot {_number}: kit deferred: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
