using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class GuildRaidDispatch
{
    internal static async Task<bool> TryHandleAsync(GameSession owner, GameRequest request, int uid)
    {
        if (request is not (GuildRaidShowRequest or RaidPurchaseRequest or RaidJoinRequest or RaidLeaveRequest
            or RaidUpdateCaptainRequest or RaidUpdateDescriptionRequest or RaidRemoveParticipantRequest
            or RaidUnblockRequest or RaidMoveGroupRequest or RaidStartRequest or RaidStartAnswerRequest
            or ShowAndListenRunningRaidRequest or StopListeningRunningRaidRequest or RunningRaidFinishRequest
            or RunningRaidRestartRequest or RunningRaidLeaveRequest or RunningRaidUpdateCaptainRequest
            or PlayerRaidShowAndListenRequest or PlayerRaidStopListeningRequest or RaidClaimRewardsRequest
            or RaidInvitationRequest or RaidInvitationAnswerRequest or ShowAndListenRaidLadderRequest
            or StopListeningRaidLadderRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(owner, request)) return true;

        using var context = SessionContext.Push(owner);
        switch (request)
        {
            case GuildRaidShowRequest: await GuildRaidHandler.ShowAsync(owner, uid); break;
            case RaidPurchaseRequest buy: await GuildRaidHandler.PurchaseAsync(owner, buy, uid); break;
            case RaidJoinRequest join: await GuildRaidHandler.JoinAsync(owner, join, uid); break;
            case RaidLeaveRequest: await GuildRaidHandler.LeaveAsync(owner, uid); break;
            case RaidUpdateCaptainRequest captain: await GuildRaidHandler.UpdateCaptainAsync(owner, captain, uid); break;
            case RaidUpdateDescriptionRequest note: await GuildRaidHandler.UpdateDescriptionAsync(owner, note); break;
            case RaidRemoveParticipantRequest kick: await GuildRaidHandler.RemoveParticipantAsync(owner, kick, uid); break;
            case RaidUnblockRequest unblock: await GuildRaidHandler.UnblockAsync(owner, unblock); break;
            case RaidMoveGroupRequest move: await GuildRaidHandler.MoveGroupAsync(owner, move); break;
            case RaidStartRequest: await GuildRaidHandler.StartAsync(owner, uid); break;
            case RaidStartAnswerRequest answer: await GuildRaidHandler.AnswerAsync(owner, answer, uid); break;
            case ShowAndListenRunningRaidRequest watch: await GuildRaidHandler.ShowRunningAsync(owner, watch, uid); break;
            case StopListeningRunningRaidRequest: owner.State.WatchedRunningRaid = null; break;
            case RunningRaidFinishRequest:
                await owner.SendAsync(new RunningRaidFinishResponse(await GuildRaidManager.CloseAsync(owner.CharacterId)), uid);
                break;
            case RunningRaidRestartRequest:
                await owner.SendAsync(new RunningRaidRestartResponse(await GuildRaidManager.RestartAsync(owner.CharacterId)), uid);
                break;
            case RunningRaidLeaveRequest: await GuildRaidHandler.RunningLeaveAsync(owner, uid); break;
            case RunningRaidUpdateCaptainRequest handoff: await GuildRaidHandler.RunningCaptainAsync(owner, handoff, uid); break;
            case PlayerRaidShowAndListenRequest:
                owner.State.ListeningPlayerRaids = true;
                await owner.SendAsync(RaidEntryMessages.PlayerRaids(owner.CharacterId, DateTimeOffset.UtcNow), uid);
                break;
            case PlayerRaidStopListeningRequest: owner.State.ListeningPlayerRaids = false; break;
            case RaidClaimRewardsRequest claim: await GuildRaidHandler.ClaimRewardsAsync(owner, claim, uid); break;
            case RaidInvitationRequest invite: await GuildRaidHandler.InviteAsync(owner, invite, uid); break;
            case RaidInvitationAnswerRequest decision: await GuildRaidHandler.InvitationAnswerAsync(owner, decision, uid); break;
            case ShowAndListenRaidLadderRequest:
                owner.State.ListeningRaidLadder = true;
                await owner.SendAsync(RaidEntryMessages.Ladders(GuildStore.GuildOf(owner.CharacterId)?.Id ?? 0, DateTimeOffset.UtcNow), uid);
                break;
            case StopListeningRaidLadderRequest:
                owner.State.ListeningRaidLadder = false;
                await owner.SendAsync(new StopListeningRaidLadderResponse(), uid);
                break;
        }
        return true;
    }
}
