using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class BreedingDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (PaddockBreedingInitRequest or PaddockTabOpenRequest or PaddockTabCloseRequest or PaddockSelectRequest
            or PaddockRideInsertRequest or PaddockRideReturnRequest or PaddockRideMoveRequest or PaddockRideRenameRequest
            or PaddockGaugeEnableRequest or PaddockGaugeDisableRequest or PaddockGaugeFillRequest or PaddockGaugeSimulationRequest
            or PaddockRideExtractRequest or PaddockRideCloneRequest or PaddockMatingPreviewRequest or PaddockMatingRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        using var actor = SessionContext.Push(session);
        switch (request)
        {
            case PaddockBreedingInitRequest: await BreedingHandler.WindowOpenedAsync(session); break;
            case PaddockTabOpenRequest: await BreedingHandler.PaddockTabShownAsync(session); break;
            case PaddockTabCloseRequest: BreedingHandler.PaddockTabHidden(session); break;
            case PaddockSelectRequest { Selection: PaddockSelectionCasePaddockNumber number }:
                await BreedingHandler.PaddockPickedAsync(session, number.Value, uid); break;
            case PaddockRideInsertRequest insert: await BreedingHandler.TransferFromBagAsync(session, insert, uid); break;
            case PaddockRideReturnRequest back: await BreedingHandler.SendToBagAsync(session, back, uid); break;
            case PaddockRideMoveRequest move: await BreedingHandler.MoveAsync(session, move, uid); break;
            case PaddockRideRenameRequest rename: await BreedingHandler.RenameAsync(session, rename, uid); break;
            case PaddockGaugeEnableRequest enable: await BreedingHandler.EnableGaugeAsync(session, GaugeId(enable.Gauge), uid); break;
            case PaddockGaugeDisableRequest disable: await BreedingHandler.DisableGaugeAsync(session, GaugeId(disable.Gauge), uid); break;
            case PaddockGaugeFillRequest fill: await BreedingHandler.FillGaugesAsync(session, fill.ItemQuantities); break;
            case PaddockGaugeSimulationRequest preview: await BreedingHandler.SimulateFuelAsync(session, preview.ItemQuantities); break;
            case PaddockRideExtractRequest extract: await BreedingHandler.ExtractAsync(session, extract.RideIds); break;
            case PaddockRideCloneRequest clone: await BreedingHandler.CloneAsync(session, clone, uid); break;
            case PaddockMatingPreviewRequest preview: await BreedingHandler.PreviewMatingAsync(session, preview); break;
            case PaddockMatingRequest mate: await BreedingHandler.BreedAsync(session, mate); break;
        }
        return true;
    }

    private static int GaugeId(PaddockGauge gauge) => gauge switch
    {
        PaddockGauge.Slapper => Stable.Slapper,
        PaddockGauge.Patter => Stable.Patter,
        PaddockGauge.Blaster => Stable.Blaster,
        PaddockGauge.DrinkingTrough => Stable.DrinkingTrough,
        PaddockGauge.DragoButt => Stable.DragoButt,
        PaddockGauge.Feeder => Stable.Feeder,
        _ => throw new ArgumentOutOfRangeException(nameof(gauge)),
    };
}
