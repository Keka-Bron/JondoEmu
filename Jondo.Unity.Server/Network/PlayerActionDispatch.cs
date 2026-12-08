using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class PlayerActionDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid, GameEntryService entry)
    {
        // Gifts can also be assigned from character selection.
        if (request is GameActionItemConsumeRequest gift)
        {
            if (session.IsAuthenticated) await GiftHandler.ClaimAsync(session, gift.ActionId, gift.PlayerId);
            return true;
        }
        if (request is GameActionItemConsumeAllRequest all)
        {
            if (session.IsAuthenticated) await GiftHandler.ClaimAllAsync(session, all.PlayerId);
            return true;
        }
        if (request is not (PortalUseRequest or ExitRequest or TreasureHuntDigRequest or TreasureHuntGiveUpRequest
            or TreasureHuntLegendaryRequest or ExperienceLimitRequest or AchievementDetailsRequest or AchievementsDetailedRequest
            or AchievementsAlmostFinishedDetailedRequest or AchievementsPioneerRanksRequest or AchievementRewardRequest
            or ActivitySuggestionsRequest or ActivityLockRequest or QuestObjectiveValidationRequest
            or QuestObjectiveFollowRequest or QuestObjectiveUnfollowRequest or QuestsFollowedOrderRefreshRequest
            or TreasureHuntFlagRequest or TreasureHuntFlagRemoveRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;
        using var actor = SessionContext.Push(session);
        switch (request)
        {
            case PortalUseRequest portal:
                long source = session.MapId;
                await DimensionPortalHandler.UseAsync(session, portal.PortalId);
                if (session.MapId != source) entry.OnMapChange();
                break;
            case ExitRequest:
                if (await DungeonHandler.LeaveAsync(session)) entry.OnMapChange();
                break;
            case TreasureHuntFlagRequest flag:
                await TreasureHuntHandler.FlagAsync(session, (int)flag.QuestType, flag.Index); break;
            case TreasureHuntFlagRemoveRequest remove:
                await TreasureHuntHandler.RemoveFlagAsync(session, (int)remove.QuestType, remove.Index); break;
            case TreasureHuntDigRequest dig: await TreasureHuntHandler.DigAsync(session, dig.QuestType); break;
            case TreasureHuntGiveUpRequest abandon: await TreasureHuntHandler.GiveUpAsync(session, (int)abandon.QuestType); break;
            case TreasureHuntLegendaryRequest legendary: await TreasureHuntHandler.LegendaryAskedAsync(session, legendary.LegendaryId); break;
            case ExperienceLimitRequest limit: await ExperienceLimitHandler.SetAsync(session, limit.ExperienceLimitPercentage); break;
            case AchievementDetailsRequest details: await Achievements.DetailsAsync(session, details.AchievementId); break;
            case AchievementsDetailedRequest category: await Achievements.CategoryAsync(session, category.CategoryId); break;
            case AchievementsAlmostFinishedDetailedRequest: await Achievements.SendAlmostFinishedAsync(session); break;
            case AchievementsPioneerRanksRequest: await Achievements.SendPioneerRanksAsync(session, uid); break;
            case AchievementRewardRequest reward: await Achievements.ClaimAsync(session, reward.AchievementId); break;
            case ActivitySuggestionsRequest suggest: await ActivitySuggestionHandler.SuggestAsync(session, suggest); break;
            case ActivityLockRequest toggle: ActivitySuggestionHandler.Toggle(session, toggle.ActivityId); break;
            case QuestObjectiveValidationRequest claim: await QuestHandler.ObjectiveAsync(session, claim.QuestId, claim.ObjectiveId); break;
            case QuestObjectiveFollowRequest follow: await QuestHandler.DetailAsync(session, follow.QuestId); break;
            case QuestObjectiveUnfollowRequest unfollow: QuestHandler.Unfollow(session, unfollow.QuestId, unfollow.ObjectiveId); break;
            case QuestsFollowedOrderRefreshRequest order: FollowedQuests.Order(session.CharacterId, order.Quests); break;
        }
        return true;
    }
}
