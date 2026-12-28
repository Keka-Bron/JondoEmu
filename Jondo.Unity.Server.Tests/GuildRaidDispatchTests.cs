using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class GuildRaidDispatchTests
{
    private readonly GameCodec codec = new();

    private async Task Dispatch(GameSession owner, GameRequest request, int uid = -9)
        => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner,
            codec.Encode(new(request, uid)), new(owner, new GameEntryBackend()),
            () => throw new InvalidOperationException($"Unexpected legacy dispatch for {request.GetType().Name}")));

    [Fact]
    public async Task Before_world_entry_all_raid_requests_are_consumed_without_delivery_or_subscription()
    {
        var owner = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected send"));
        owner.BindAccount(912301, 1);
        owner.State.CharacterId = 912302;
        GameRequest[] requests = [
            new GuildRaidShowRequest(), new RaidPurchaseRequest(0, null), new RaidJoinRequest(null, ""),
            new RaidLeaveRequest(), new RaidUpdateCaptainRequest("", ""), new RaidUpdateDescriptionRequest("", ""),
            new RaidRemoveParticipantRequest("", "", false), new RaidUnblockRequest("", ""), new RaidMoveGroupRequest(0),
            new RaidStartRequest(), new RaidStartAnswerRequest(false), new ShowAndListenRunningRaidRequest(""),
            new StopListeningRunningRaidRequest(), new RunningRaidFinishRequest(), new RunningRaidRestartRequest(),
            new RunningRaidLeaveRequest(), new RunningRaidUpdateCaptainRequest(""), new PlayerRaidShowAndListenRequest(),
            new PlayerRaidStopListeningRequest(), new RaidClaimRewardsRequest(0), new RaidInvitationRequest(0),
            new RaidInvitationAnswerRequest(false), new ShowAndListenRaidLadderRequest(), new StopListeningRaidLadderRequest(),
        ];
        foreach (var request in requests)
        {
            await Dispatch(owner, request);
            Assert.False(owner.State.ListeningPlayerRaids);
            Assert.False(owner.State.ListeningRaidLadder);
            Assert.Null(owner.State.WatchedRunningRaid);
        }
    }

    [Fact]
    public async Task Stop_requests_and_running_refusals_preserve_delivery_and_signed_correlation()
    {
        List<GameFrame> frames = [];
        var owner = new GameSession(codec, bytes => { frames.Add(codec.Decode(bytes)); return Task.CompletedTask; });
        owner.BindAccount(912301, 1);
        owner.State.CharacterId = 912302;
        owner.EnterWorld();
        owner.State.ListeningPlayerRaids = owner.State.ListeningRaidLadder = true;
        owner.State.WatchedRunningRaid = "watched";
        await Dispatch(owner, new PlayerRaidStopListeningRequest());
        await Dispatch(owner, new StopListeningRunningRaidRequest());
        Assert.False(owner.State.ListeningPlayerRaids);
        Assert.Null(owner.State.WatchedRunningRaid);
        Assert.True(owner.State.ListeningRaidLadder);
        Assert.Empty(frames);
        await Dispatch(owner, new StopListeningRaidLadderRequest(), 0);
        Assert.False(owner.State.ListeningRaidLadder);
        await Dispatch(owner, new RunningRaidFinishRequest(), -1);
        await Dispatch(owner, new RunningRaidRestartRequest(), int.MinValue);
        await Dispatch(owner, new RunningRaidLeaveRequest(), 17);
        await Dispatch(owner, new RunningRaidUpdateCaptainRequest(""), -2);
        owner.State.IsInFight = true;
        await Dispatch(owner, new RaidStartAnswerRequest(true), 0);
        Assert.Equal(new GameFrame[] {
            new(new StopListeningRaidLadderResponse(), 0),
            new(new RunningRaidFinishResponse(RunningRaidFinishResult.NotInRaid), -1),
            new(new RunningRaidRestartResponse(RunningRaidRestartResult.NotInRaid), int.MinValue),
            new(new RunningRaidLeaveResponse(RunningRaidLeaveResult.NotInRaid), 17),
            new(new RunningRaidUpdateCaptainResponse(RunningRaidUpdateCaptainResult.NotInRaid), -2),
            new(new RaidStartAnswerResponse(RaidStartAnswerResult.OccupiedCannotAccept), 0),
        }, frames);
    }
}
