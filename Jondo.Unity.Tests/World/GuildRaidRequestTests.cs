using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("guild raids")]
public sealed class GuildRaidRequestTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), $"raid-requests-{Guid.NewGuid():N}.db");
    private readonly string? minimum = Environment.GetEnvironmentVariable("JONDO_RAID_MIN_PLAYERS");
    private readonly List<GameSession> sessions = [];
    private readonly GameCodec codec = new();

    public GuildRaidRequestTests()
    {
        GuildStore.ConnectionStringOverride = $"Data Source={file}";
        GuildRaidBoard.Forget();
        GuildRaidManager.Forget();
        Environment.SetEnvironmentVariable("JONDO_RAID_MIN_PLAYERS", "8");
        var guild = GuildStore.Create(7001, "Jondo", 165, 8, 16744448, 9476018);
        GuildStore.SpendGuildKamas(guild.Id, -1000);
        GuildStore.Join(7002, guild.Id);
        GuildStore.Join(7003, guild.Id);
    }

    public void Dispose()
    {
        foreach (var session in sessions) SessionRegistry.Unregister(session);
        Environment.SetEnvironmentVariable("JONDO_RAID_MIN_PLAYERS", minimum);
        GuildRaidManager.Forget();
        GuildRaidBoard.Forget();
        GuildStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(file);
        File.Delete(file);
    }

    private GameSession Connect(long id, out List<GameFrame> received)
    {
        var frames = received = [];
        var session = new GameSession(codec, bytes => { frames.Add(codec.Decode(bytes)); return Task.CompletedTask; });
        session.BindAccount(id + 10000, 1);
        session.State.CharacterId = id;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        sessions.Add(session);
        return session;
    }

    private static Task Send(GameSession session, GameRequest request, int uid = -1)
        => GuildRequestTests.Dispatch(session, request, uid);

    [Fact]
    public async Task Board_actions_use_explicit_targets_groups_and_private_replies()
    {
        var a = Connect(7001, out var captain);
        var b = Connect(7002, out var member);
        Connect(7100, out var outsider);
        using var ambient = SessionContext.Push(b);
        await Send(a, new GuildRaidShowRequest(), 0);
        var tab = Assert.IsType<GuildRaidShowResponse>(Assert.Single(captain).Content);
        Assert.Empty(Assert.IsType<GuildRaidShowResponseCaseSuccess>(tab.Result).Value.InConstitution);
        Assert.Equal(0, captain.Single().Uid);
        captain.Clear();
        await Send(a, new RaidPurchaseRequest(Raids.Gigalodon, 1), -22);
        Assert.Equal(new GameFrame(new RaidPurchaseResponse(RaidPurchaseResult.InvalidGroup), -22), Assert.Single(captain));
        Assert.Empty(member);
        captain.Clear();
        await Send(a, new RaidPurchaseRequest(Raids.Gigalodon, 2));
        Assert.Same(b, SessionContext.Actual);
        Assert.Equal(new GameFrame(new RaidPurchaseResponse(RaidPurchaseResult.Success), -1), captain[0]);
        var uuid = Assert.IsType<RaidPurchasedEvent>(captain[1].Content).RaidUuid;
        Assert.Equal(new GameFrame(new GuildKamasUpdatedEvent(640)), captain[2]);
        Assert.Equal(uuid, Assert.IsType<RaidPurchasedEvent>(Assert.Single(member).Content).RaidUuid);
        await Send(b, new PlayerRaidShowAndListenRequest());
        await Send(b, new RaidJoinRequest(1, uuid));
        Assert.Equal(new RaidJoinResponse(RaidJoinResult.InvalidGroup), member.Last().Content);
        member.Clear();
        await Send(b, new RaidJoinRequest(null, uuid), 0);
        Assert.Equal(new GameFrame(new RaidJoinResponse(RaidJoinResult.Success), 0), member[0]);
        Assert.IsType<RaidUpdatedEvent>(member[1].Content);
        Assert.Equal(uuid, Assert.IsType<PlayerRaidUpdatedEvent>(member[2].Content).PlayerRaid!.RaidUuid);
        captain.Clear();
        await Send(a, new RaidUpdateDescriptionRequest(uuid, uuid));
        await Send(b, new RaidMoveGroupRequest(2));
        Assert.Equal(2, captain.Count);
        Assert.All(captain, f => Assert.Null(f.Uid));
        Assert.Equal(uuid, GuildRaidBoard.Find(uuid).Note.Text);
        await Send(b, new RaidUpdateCaptainRequest("7002", uuid));
        Assert.Equal(new RaidUpdateCaptainResponse(RaidUpdateCaptainResult.NotCaptainAndMissingRight), member.Last().Content);
        await Send(a, new RaidRemoveParticipantRequest(uuid, "7002", true));
        Assert.Equal(new RaidRemoveParticipantResponse(RaidRemoveParticipantResult.Success), captain[^2].Content);
        Assert.IsType<PlayerRaidClearedEvent>(member.Last().Content);
        captain.Clear();
        var unblock = new RaidUnblockRequest(ParticipantKey: "7002", RaidUuid: uuid);
        await Send(b, unblock); // Only the captain can unblock.
        await Send(a, new RaidUnblockRequest(uuid, "7002")); // Swapped fields must not be reinterpreted.
        Assert.Empty(captain);
        Assert.Contains(7002L, GuildRaidBoard.Find(uuid).Blocked);
        await Send(a, unblock);
        Assert.Empty(GuildRaidBoard.Find(uuid).Blocked);
        Assert.IsType<RaidUpdatedEvent>(Assert.Single(captain).Content);
        await Send(b, new PlayerRaidStopListeningRequest());
        await Send(b, new RaidJoinRequest(2, uuid));
        await Send(b, new RaidLeaveRequest());
        Assert.Equal(new RaidLeaveResponse(RaidLeaveResult.Success), member[^2].Content);
        Assert.IsType<RaidUpdatedEvent>(member.Last().Content);
        Assert.Empty(outsider);
    }

    [Fact]
    public async Task Start_refusal_only_prompts_pending_players_and_join_precedes_running_board()
    {
        var raid = GuildRaidBoard.Purchase(7001, Raids.Gigalodon).Raid;
        GuildRaidBoard.Join(7002, raid.Uuid);
        var a = Connect(7001, out var captain);
        var b = Connect(7002, out var member);
        Environment.SetEnvironmentVariable("JONDO_RAID_MIN_PLAYERS", "2");
        await Send(a, new RaidStartRequest(), -10);
        Assert.Equal(new GameFrame(new RaidStartResponse(new RaidStartResponseCaseSuccess(new())), -10), captain[0]);
        Assert.IsType<RaidUpdatedEvent>(captain.Last().Content);
        Assert.Equal(raid.RaidId, Assert.IsType<RaidStartPromptEvent>(member.Last().Content).RaidId);
        await Send(b, new RaidStartAnswerRequest(false), 0);
        Assert.Equal(new GameFrame(new RaidStartAnswerResponse(RaidStartAnswerResult.Accepted), 0), member[^3]);
        Assert.IsType<RaidStartCanceledEventCaseRefused>(Assert.IsType<RaidStartCanceledEvent>(captain[^2].Content).Reason);
        Assert.Equal(GuildRaidBoard.State.Constitution, raid.State);
        await Send(a, new GuildRaidShowRequest()); // Lowered minimum: auto-start prompts even the captain.
        Assert.IsType<RaidStartPromptEvent>(captain.Last().Content);
        await Send(a, new RaidStartAnswerRequest(true));
        await Send(b, new RaidStartAnswerRequest(true));
        foreach (var frames in new[] { captain, member })
        {
            Assert.Equal(raid.Uuid, Assert.IsType<RunningRaidJoinedEvent>(frames[^2].Content).RaidUuid);
            Assert.IsType<RaidUpdatedEventCaseRunning>(Assert.IsType<RaidUpdatedEvent>(frames[^1].Content).State);
        }
    }

    [Fact]
    public async Task Viewers_stop_independently_and_completion_and_claim_do_not_push_responses()
    {
        var board = GuildRaidBoard.Purchase(7001, Raids.Gigalodon).Raid;
        var running = await GuildRaidManager.LaunchAsync(board);
        var a = Connect(7001, out var captain);
        var b = Connect(7002, out var viewer);
        var c = Connect(7100, out var outsider);
        await Send(c, new ShowAndListenRunningRaidRequest(board.Uuid));
        var refused = Assert.IsType<ShowAndListenRunningRaidResponse>(Assert.Single(outsider).Content);
        Assert.IsType<ShowAndListenRunningRaidResponseCaseError>(refused.Result);
        await Send(b, new ShowAndListenRunningRaidRequest(board.Uuid));
        var watched = Assert.IsType<ShowAndListenRunningRaidResponse>(Assert.Single(viewer).Content);
        Assert.Equal("7001", Assert.IsType<ShowAndListenRunningRaidResponseCaseSuccess>(watched.Result).Value.Raid!.CaptainKey);
        await GuildRaidHandler.TellRunningStateAsync(running);
        Assert.IsType<RunningRaidStateUpdatedEvent>(viewer.Last().Content);
        await Send(b, new StopListeningRunningRaidRequest());
        await GuildRaidHandler.TellRunningStateAsync(running);
        Assert.Equal(2, viewer.Count);
        Assert.Single(outsider);
        await Send(a, new PlayerRaidShowAndListenRequest(), -14);
        Assert.Equal(-14, captain.Last().Uid);
        await Send(b, new ShowAndListenRaidLadderRequest());
        Assert.IsType<ShowAndListenRaidLadderResponse>(viewer.Last().Content);
        await Send(c, new ShowAndListenRaidLadderRequest());
        await Send(c, new StopListeningRaidLadderRequest(), 0);
        captain.Clear(); viewer.Clear(); outsider.Clear();
        running.Set(RaidInstance.ScoreVariable, 2000);
        await GuildRaidManager.FinishAsync(running, RaidInstance.Ending.TimeUp);
        Assert.All(captain, f => Assert.Null(f.Uid));
        Assert.Equal(2000, Assert.IsType<RunningRaidFinishedEvent>(captain[0].Content).Score);
        Assert.IsType<PlayerRaidClearedEvent>(captain[1].Content);
        Assert.IsType<RaidPendingRewardEvent>(captain[2].Content);
        Assert.IsType<RaidUpdatedEventCaseFinished>(Assert.IsType<RaidUpdatedEvent>(captain[3].Content).State);
        Assert.Equal(1, Assert.IsType<RaidLadderUpdatedEvent>(viewer[0].Content).GuildEntry!.Position);
        Assert.IsType<RaidUpdatedEvent>(viewer[1].Content);
        Assert.Empty(outsider);
        captain.Clear();
        await Send(a, new RaidClaimRewardsRequest(Raids.Gigalodon), -12);
        Assert.Equal(new GameFrame(new RaidClaimRewardsResponse(RaidClaimRewardsResult.Success), -12), Assert.Single(captain));
        await Send(a, new PlayerRaidShowAndListenRequest(), 0);
        var refreshed = Assert.IsType<PlayerRaidShowAndListenResponse>(captain.Last().Content);
        Assert.Null(refreshed.CurrentRaid);
        Assert.Equal(2000, refreshed.FinishedRaids[board.Uuid].Raid!.Score);
        Assert.Equal(new[] { 38, 39 }, refreshed.ClaimedRewards!.RewardIds);
    }
}
