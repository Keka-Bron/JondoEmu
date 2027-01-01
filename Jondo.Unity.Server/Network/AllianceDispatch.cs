using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class AllianceDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request)
    {
        if (request is not (AllianceCreationValidRequest or AllianceNameAndTagModificationValidRequest
            or AllianceEmblemModificationValidRequest or AllianceModificationValidRequest
            or AllianceRecruitmentAutomaticJoinRequest or AllianceKickRequest or AllianceInsiderInformationRequest
            or AllianceInvitationRequest or AllianceInvitationAnswerRequest
            or AllianceApplicationRequest or AllianceApplicationListenRequest or AllianceApplicationListRequest
            or AllianceApplicationSubmitRequest or AllianceApplicationUpdateRequest or AllianceApplicationDeletionRequest
            or AllianceApplicationAnswerRequest or AllianceRecruitmentInformationRequest or AllianceRecruitmentUpdateRequest
            or AllianceSummaryRequest or AllianceFactsRequest or AllianceRanksRequest or AllianceRankCreationRequest
            or AllianceRankUpdateRequest or AllianceRankDeletionRequest or AllianceRankUpdateAllRequest
            or AllianceRightsUpdateRequest or AllianceRankChangeRequest or AllianceMotdSetRequest or AllianceBulletinSetRequest
            or AllianceMemberStartWarningOnConnectionRequest or AllianceMemberStopWarningOnConnectionRequest
            or AVAStateUpdateRequest or AllianceFightListenStartRequest or AllianceFightListenStopRequest
            or AllianceFightJoinRequest or AllianceFightLeaveRequest or AllianceFightReplaceRequest
            or PrismAttackRequest or PrismTeleportationRequest or PrismExchangeRequest or FreeSoulRequest
            or NuggetsListenStartRequest or AllianceNuggetsListenStopRequest or AllianceNuggetsDistributionRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        using var context = SessionContext.Push(owner);
        switch (request)
        {
            case AllianceCreationValidRequest create: await AllianceHandler.CreateAsync(owner, create); break;
            case AllianceNameAndTagModificationValidRequest name:
                await AllianceHandler.ModifyAsync(owner, name.AllianceName, name.AllianceTag, null, changeEmblem: false); break;
            case AllianceEmblemModificationValidRequest emblem:
                await AllianceHandler.ModifyAsync(owner, null, null, emblem.AllianceEmblem, changeEmblem: true); break;
            case AllianceModificationValidRequest edit:
                await AllianceHandler.ModifyAsync(owner, edit.AllianceName, edit.AllianceTag, edit.AllianceEmblem, changeEmblem: true); break;
            case AllianceRecruitmentAutomaticJoinRequest join: await AllianceHandler.JoinAsync(owner, join); break;
            case AllianceKickRequest kick: await AllianceHandler.ExpelAsync(owner, kick); break;
            case AllianceInsiderInformationRequest: await AllianceHandler.SheetAsync(owner); break;
            case AllianceInvitationRequest invite: await AllianceHandler.InviteAsync(owner, invite); break;
            case AllianceInvitationAnswerRequest answer: await AllianceHandler.AnswerInvitationAsync(owner, answer); break;
            case AllianceApplicationRequest: await AllianceHandler.OwnApplicationAsync(owner); break;
            case AllianceApplicationListenRequest: break; // No reply; changes go to application managers.
            case AllianceApplicationListRequest list: await AllianceHandler.ApplicationsAsync(owner, list); break;
            case AllianceApplicationSubmitRequest apply: await AllianceHandler.ApplyAsync(owner, apply); break;
            case AllianceApplicationUpdateRequest update: await AllianceHandler.RewriteApplicationAsync(owner, update); break;
            case AllianceApplicationDeletionRequest: await AllianceHandler.DeleteApplicationAsync(owner); break;
            case AllianceApplicationAnswerRequest answer: await AllianceHandler.AnswerApplicationAsync(owner, answer); break;
            case AllianceRecruitmentInformationRequest: await AllianceHandler.RecruitmentCardAsync(owner); break;
            case AllianceRecruitmentUpdateRequest edit: await AllianceHandler.SetRecruitmentAsync(owner, edit); break;
            case AllianceSummaryRequest page: await AllianceHandler.DirectoryAsync(owner, page); break;
            case AllianceFactsRequest card: await AllianceHandler.CardAsync(owner, card); break;
            case AllianceRanksRequest: await AllianceHandler.RanksAsync(owner); break;
            case AllianceRankCreationRequest rank: await AllianceHandler.CreateRankAsync(owner, rank); break;
            case AllianceRankUpdateRequest rank: await AllianceHandler.EditRankAsync(owner, rank); break;
            case AllianceRankDeletionRequest rank: await AllianceHandler.RemoveRankAsync(owner, rank); break;
            case AllianceRankUpdateAllRequest ranks: await AllianceHandler.ReorderRanksAsync(owner, ranks); break;
            case AllianceRightsUpdateRequest rights: await AllianceHandler.SetRightsAsync(owner, rights); break;
            case AllianceRankChangeRequest rank: await AllianceHandler.SetMemberRankAsync(owner, rank); break;
            case AllianceMotdSetRequest motd: await AllianceHandler.SetNoticeAsync(owner, AllianceStore.NoticeMessage, motd.Content); break;
            case AllianceBulletinSetRequest bulletin: await AllianceHandler.SetNoticeAsync(owner, AllianceStore.NoticeBulletin, bulletin.Content); break;
            case AllianceMemberStartWarningOnConnectionRequest: AllianceStore.SetWarnsOnConnection(owner.CharacterId, true); break;
            case AllianceMemberStopWarningOnConnectionRequest: AllianceStore.SetWarnsOnConnection(owner.CharacterId, false); break;
            case AVAStateUpdateRequest ava: await AllianceHandler.AvaSwitchAsync(owner, ava.Enable); break;
            case AllianceFightListenStartRequest: await AllianceFights.ListenAsync(owner); break;
            case AllianceFightListenStopRequest: break; // Membership, not the open tab, controls broadcasts.
            case AllianceFightJoinRequest join: await AllianceFights.JoinAsync(owner, join.FightInformation); break;
            case AllianceFightLeaveRequest leave: await AllianceFights.LeaveAsync(owner, leave.FightInformation); break;
            case AllianceFightReplaceRequest swap: await AllianceFights.JoinAsync(owner, swap.FightInformation, swap.ToReplaceFighterId); break;
            case PrismAttackRequest: await PrismHandler.AttackAsync(owner); break;
            case PrismTeleportationRequest: await PrismHandler.TeleportListAsync(owner); break;
            case PrismExchangeRequest: await PrismHandler.CrystalWindowAsync(owner); break;
            case FreeSoulRequest: await ConquestHandler.FreeSoulAsync(owner); break;
            case NuggetsListenStartRequest: await RecycleHandler.ShowPotAsync(owner); break;
            case AllianceNuggetsListenStopRequest: break;
            case AllianceNuggetsDistributionRequest shares: await RecycleHandler.DistributeAsync(owner, shares); break;
        }
        return true;
    }
}
