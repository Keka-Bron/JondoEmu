using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

internal static class TaxCollectorDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request)
    {
        if (request is not (TaxCollectorFightRequest or TaxCollectorCollectRequest
            or TaxCollectorUpdatesListenStartRequest or ExchangeTaxCollectorEquipmentRequest
            or TaxCollectorOrderedSpellAddRequest or TaxCollectorOrderedSpellRemoveRequest or TaxCollectorOrderedSpellMoveRequest
            or TaxCollectorPresetsUpdatesListenStartRequest or TaxCollectorPresetsUpdatesListenStopRequest
            or TaxCollectorPresetSpellAddRequest or TaxCollectorPresetSpellRemoveRequest or TaxCollectorPresetSpellMoveRequest))
            return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        using var context = SessionContext.Push(session);
        switch (request)
        {
            case TaxCollectorFightRequest: await TaxCollectorHandler.AttackAsync(session); break;
            case TaxCollectorCollectRequest collect: await TaxCollectorHandler.CollectAsync(session, collect.TaxCollectorUid); break;
            case TaxCollectorUpdatesListenStartRequest consult: await TaxCollectorHandler.ConsultAsync(session, consult.TaxCollectorUid); break;
            case ExchangeTaxCollectorEquipmentRequest edit: await TaxCollectorHandler.ModifyAsync(session, edit.TaxCollectorUid); break;
            case TaxCollectorOrderedSpellAddRequest add: await TaxCollectorHandler.SetSpellAsync(session, add); break;
            case TaxCollectorOrderedSpellRemoveRequest remove: await TaxCollectorHandler.RemoveSpellAsync(session, remove); break;
            case TaxCollectorOrderedSpellMoveRequest move: await TaxCollectorHandler.MoveSpellAsync(session, move); break;
            case TaxCollectorPresetsUpdatesListenStartRequest: await TaxCollectorHandler.PresetsAsync(session); break;
            case TaxCollectorPresetsUpdatesListenStopRequest: break; // Edits are saved immediately; no reply.
            case TaxCollectorPresetSpellAddRequest add: await TaxCollectorHandler.SetPresetSpellAsync(session, add); break;
            case TaxCollectorPresetSpellRemoveRequest remove: await TaxCollectorHandler.RemovePresetSpellAsync(session, remove); break;
            case TaxCollectorPresetSpellMoveRequest move: await TaxCollectorHandler.MovePresetSpellAsync(session, move); break;
        }
        return true;
    }
}
