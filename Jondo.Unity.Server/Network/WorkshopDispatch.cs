using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class WorkshopDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int requestUid)
    {
        if (request is not (ExchangeSetCraftRecipeRequest or ExchangeCraftCountRequest or ExchangeReadyRequest
            or ExchangeSmithMagicRuneRequest or ExchangeDraconicRuneRequest or ExchangeRuneProposalAnswerRequest or ExchangeDecraftRequest or ExchangeMultiCraftRequest
            or ExchangeAcceptRequest or ExchangeObjectMoveFromBagRequest or ExchangeMoveKamaRequest
            or JobCrafterDirectorySettingsRequest or JobBookSubscriptionRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        using var actor = SessionContext.Push(session);
        switch (request)
        {
            case ExchangeSetCraftRecipeRequest recipe:
                await WorkshopHandler.SelectRecipeAsync(session, recipe.RecipeId);
                break;
            case ExchangeCraftCountRequest count:
                await WorkshopHandler.CountAsync(session, count.Count);
                break;
            case ExchangeReadyRequest ready:
                if (!await CommissionHandler.ReadyAsync(session, ready.Ready) && !await TradeHandler.ReadyAsync(session, ready.Ready)
                    && !await NpcBarterHandler.ReadyAsync(session, ready.Ready))
                    await WorkshopHandler.CraftAsync(session, ready.Ready);
                break;
            case ExchangeSmithMagicRuneRequest rune:
                await WorkshopHandler.RuneAsync(session, rune.ObjectUid, requestUid);
                break;
            case ExchangeDraconicRuneRequest draconic:
                await WorkshopHandler.FuseDraconicAsync(session, ChoiceOf(draconic.Case));
                break;
            case ExchangeRuneProposalAnswerRequest answer:
                await WorkshopHandler.AnswerRuneProposalAsync(session, answer.ProposalId, answer.Accepted);
                break;
            case ExchangeDecraftRequest decraft:
                await WorkshopHandler.BreakAsync(session, decraft);
                break;
            case ExchangeMultiCraftRequest invite:
                await CommissionHandler.InviteAsync(session, invite);
                break;
            case ExchangeAcceptRequest:
                if (!await CommissionHandler.AcceptAsync(session)) await TradeHandler.AcceptAsync();
                break;
            case ExchangeObjectMoveFromBagRequest move:
                await CommissionHandler.MoveAsync(session, move);
                break;
            case ExchangeMoveKamaRequest payment:
                if (!await CommissionHandler.PaymentAsync(session, payment.Quantity)
                    && !await BankHandler.KamasAsync(session, payment.Quantity)
                    && !await HouseHandler.KamasAsync(session))
                    await TradeHandler.KamasAsync(session, payment.Quantity);
                break;
            case JobCrafterDirectorySettingsRequest settings:
                await ArtisanHandler.SettingsAsync(session, settings.Settings);
                break;
            case JobBookSubscriptionRequest toggle:
                await ArtisanHandler.ToggleListingAsync(session, toggle.JobsId);
                break;
        }
        return true;
    }

    private static Forgemagic.DraconicChoice? ChoiceOf(ExchangeDraconicRuneRequestCase? request)
        => (request as ExchangeDraconicRuneRequestCaseChoice)?.Value.Case switch
    {
        DraconicRuneChoiceCasePower => new(Forgemagic.DraconicKind.Power, 0, 0),
        DraconicRuneChoiceCaseOffence { Value: var offence } => new(Forgemagic.DraconicKind.Offence, offence.SourceElement, 0),
        DraconicRuneChoiceCaseDefence { Value: var defence }
            => new(Forgemagic.DraconicKind.Defence, defence.SourceElement, defence.TargetElement),
        _ => null,
    };
}
