using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

internal static class GuildDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
    {
        if (request is not (GuildCreationValidRequest or GuildJoinAutomaticallyRequest or GuildInvitationAnswerRequest
            or GuildRecruitmentUpdateRequest or GuildActivityTierSelectRequest or GuildContributionRequest
            or GuildHallSelectRequest or GuildHallThemeSelectRequest
            or GuildMemberWarnOnConnectionStartRequest or GuildMemberWarnOnConnectionStopRequest
            or GuildModificationNameValidRequest or GuildModificationEmblemValidRequest or GuildInvitationRequest or GuildKickRequest
            or GuildWindowOpenRequest or GuildInformationRequest or GuildCardRequest or GuildSummaryRequest
            or GuildApplicationListenRequest or GuildApplicationsRequest or GuildApplicationGetOwnRequest
            or GuildApplicationSubmitRequest or GuildApplicationUpdateRequest or GuildApplicationDeleteRequest or GuildApplicationAnswerRequest
            or GuildRanksRequest or GuildRankCreateRequest or GuildRankRemoveRequest or GuildRankUpdateRequest
            or GuildRankUpdateAllRequest or GuildRightsUpdateRequest or GuildMemberParametersChangeRequest
            or GuildNoteUpdateRequest or GuildMotdSetRequest or GuildBulletinSetRequest or GuildLogbookRequest
            or GuildWeeklyActivityRequest or GuildNextWeeklyActivityRequest or GuildWeeklyRewardsRequest or GuildWeeklyRewardsClaimRequest
            or GuildMissionPreferencesRequest or GuildMissionPreferencesUpdateRequest or GuildMissionListenStartRequest
            or GuildMissionListenStopRequest or GuildMissionPoolRequest or GuildMissionSubscribeRequest or GuildMissionRerollRequest
            or GuildShopListRequest or GuildShopBuyBoostRequest or GuildShopClaimBoostRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        using var context = SessionContext.Push(owner);
        switch (request)
        {
            case GuildCreationValidRequest create: await GuildHandler.CreateAsync(owner, create); break;
            case GuildJoinAutomaticallyRequest join: await GuildHandler.JoinDirectlyAsync(owner, join); break;
            case GuildInvitationAnswerRequest answer: await GuildHandler.AnswerInvitationAsync(owner, answer); break;
            case GuildRecruitmentUpdateRequest profile: await GuildHandler.SetProfileAsync(owner, profile); break;
            case GuildActivityTierSelectRequest tier: await GuildHandler.ChooseTierAsync(owner, tier, uid); break;
            case GuildContributionRequest contribution: await GuildHandler.ContributeAsync(owner, contribution); break;
            case GuildHallSelectRequest: await GuildHallHandler.ChooseHallAsync(owner); break;
            case GuildHallThemeSelectRequest theme: await GuildHallHandler.ChooseThemeAsync(owner, theme); break;
            case GuildMemberWarnOnConnectionStartRequest: owner.State.WarnGuildConnections = true; break;
            case GuildMemberWarnOnConnectionStopRequest: owner.State.WarnGuildConnections = false; break;
            case GuildModificationNameValidRequest name: await GuildHandler.RenameAsync(owner, name); break;
            case GuildModificationEmblemValidRequest emblem: await GuildHandler.ReEmblemAsync(owner, emblem); break;
            case GuildInvitationRequest invite: await GuildHandler.InviteFromClientAsync(owner, invite); break;
            case GuildKickRequest kick: await GuildHandler.LeaveAsync(owner, kick); break;
            case GuildWindowOpenRequest: await GuildHandler.OpenWindowAsync(owner); break;
            case GuildInformationRequest tab: await GuildHandler.TabAsync(owner, tab); break;
            case GuildCardRequest card: await GuildHandler.ShowGuildAsync(owner, card); break;
            case GuildSummaryRequest: await GuildHandler.SearchAsync(owner); break;
            case GuildApplicationListenRequest listen: await GuildHandler.MembersAsync(owner, listen); break;
            case GuildApplicationsRequest list: await GuildHandler.ApplicationsAsync(owner, list); break;
            case GuildApplicationGetOwnRequest: await GuildHandler.OwnApplicationAsync(owner); break;
            case GuildApplicationSubmitRequest apply: await GuildHandler.ApplyFromClientAsync(owner, apply); break;
            case GuildApplicationUpdateRequest edit: await GuildHandler.RewriteApplicationAsync(owner, edit); break;
            case GuildApplicationDeleteRequest: await GuildHandler.WithdrawApplicationAsync(owner); break;
            case GuildApplicationAnswerRequest decision: await GuildHandler.AnswerApplicationAsync(owner, decision); break;
            case GuildRanksRequest: await GuildHandler.RanksAsync(owner); break;
            case GuildRankCreateRequest rank: await GuildHandler.CreateRankAsync(owner, rank); break;
            case GuildRankRemoveRequest rank: await GuildHandler.DeleteRankAsync(owner, rank); break;
            case GuildRankUpdateRequest rank: await GuildHandler.EditRankAsync(owner, rank); break;
            case GuildRankUpdateAllRequest ranks: await GuildHandler.UpdateRanksAsync(owner, ranks); break;
            case GuildRightsUpdateRequest rights: await GuildHandler.SetRightsAsync(owner, rights); break;
            case GuildMemberParametersChangeRequest member: await GuildHandler.AssignRankAsync(owner, member); break;
            case GuildNoteUpdateRequest note: await GuildHandler.NoteAsync(owner, note); break;
            case GuildMotdSetRequest motd: await GuildHandler.SetMessageOfTheDayAsync(owner, motd); break;
            case GuildBulletinSetRequest bulletin: await GuildHandler.SetBulletinAsync(owner, bulletin); break;
            case GuildLogbookRequest: await GuildHandler.LogAsync(owner); break;
            case GuildWeeklyActivityRequest: await GuildHandler.WeekAsync(owner, uid); break;
            case GuildNextWeeklyActivityRequest next: await GuildHandler.SaveTierAsync(owner, next); break;
            case GuildWeeklyRewardsRequest: await GuildHandler.WeeklyRewardsAsync(owner, uid); break;
            case GuildWeeklyRewardsClaimRequest: await GuildHandler.CollectWeeklyRewardsAsync(owner, uid); break;
            case GuildMissionPreferencesRequest: await GuildHandler.MissionPreferencesAsync(owner, uid); break;
            case GuildMissionPreferencesUpdateRequest preferences: await GuildHandler.SaveMissionPreferencesAsync(owner, preferences, uid); break;
            case GuildMissionListenStartRequest: await owner.SendAsync(new GuildMissionListenStartResponse(), uid); break;
            case GuildMissionListenStopRequest: await owner.SendAsync(new GuildMissionListenStopResponse(), uid); break;
            case GuildMissionPoolRequest: await GuildHandler.MissionsAsync(owner, uid); break;
            case GuildMissionSubscribeRequest subscribe: await GuildHandler.InterestAsync(owner, subscribe, uid); break;
            case GuildMissionRerollRequest reroll: await GuildHandler.RerollMissionAsync(owner, reroll, uid); break;
            case GuildShopListRequest: await GuildHandler.OpenShopAsync(owner); break;
            case GuildShopBuyBoostRequest buy: await GuildHandler.BuyOracleAsync(owner, buy, uid); break;
            case GuildShopClaimBoostRequest claim: await GuildHandler.ActivateOracleAsync(owner, claim); break;
        }
        return true;
    }
}
