using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class GuildDispatchTests
{
    private readonly GameCodec codec = new();

    private async Task Dispatch(GameSession owner, GameRequest request, int uid = -9)
        => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner,
            codec.Encode(new(request, uid)), new(owner, new GameEntryBackend()),
            () => throw new InvalidOperationException($"Unexpected legacy dispatch for {request.GetType().Name}")));

    [Fact]
    public async Task Before_world_entry_all_guild_operations_are_claimed_without_mutations_or_delivery()
    {
        var owner = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected send"));
        owner.BindAccount(900011, 1);
        owner.State.CharacterId = 900012;
        owner.State.WarnGuildConnections = false;
        GameRequest[] requests = [
            new GuildCreationValidRequest(null, "Example"), new GuildJoinAutomaticallyRequest(3),
            new GuildInvitationAnswerRequest(true), new GuildRecruitmentUpdateRequest(null),
            new GuildActivityTierSelectRequest(2, null), new GuildContributionRequest(1),
            new GuildModificationNameValidRequest("Example"), new GuildModificationEmblemValidRequest(null),
            new GuildInvitationRequest(900013), new GuildKickRequest(900012), new GuildWindowOpenRequest(),
            new GuildInformationRequest(GuildInformationType.InfoGeneral), new GuildSummaryRequest(), new GuildCardRequest(3),
            new GuildApplicationListenRequest(true), new GuildApplicationsRequest(8, 1), new GuildApplicationGetOwnRequest(),
            new GuildApplicationSubmitRequest("Hello", 3), new GuildApplicationUpdateRequest(3, "Updated"),
            new GuildApplicationDeleteRequest(), new GuildApplicationAnswerRequest(true, 900013),
            new GuildRanksRequest(), new GuildRankCreateRequest(2, "Rank", 9), new GuildRankRemoveRequest(3, 2),
            new GuildRankUpdateRequest(null), new GuildRankUpdateAllRequest([]), new GuildRightsUpdateRequest([41], 2),
            new GuildMemberParametersChangeRequest(900013, 2), new GuildNoteUpdateRequest("", 900013),
            new GuildMotdSetRequest(""), new GuildBulletinSetRequest(""), new GuildLogbookRequest(),
            new GuildMemberWarnOnConnectionStopRequest(), new GuildMemberWarnOnConnectionStartRequest(),
            new GuildWeeklyActivityRequest(), new GuildNextWeeklyActivityRequest(2), new GuildWeeklyRewardsRequest(),
            new GuildWeeklyRewardsClaimRequest(), new GuildMissionPreferencesRequest(), new GuildMissionPreferencesUpdateRequest(new([], [])),
            new GuildMissionListenStartRequest(), new GuildMissionListenStopRequest(), new GuildMissionPoolRequest(),
            new GuildMissionSubscribeRequest(true, "mission"), new GuildMissionRerollRequest("mission"),
            new GuildShopListRequest(), new GuildShopBuyBoostRequest(2), new GuildShopClaimBoostRequest(2),
            new GuildHallSelectRequest(), new GuildHallThemeSelectRequest(1),
        ];
        foreach (var request in requests) await Dispatch(owner, request);
        Assert.False(owner.State.WarnGuildConnections);
    }

    [Fact]
    public async Task Warnings_are_session_only_and_listener_replies_echo_signed_uids()
    {
        List<GameFrame> frames = [];
        var owner = new GameSession(codec, bytes => { frames.Add(codec.Decode(bytes)); return Task.CompletedTask; });
        owner.BindAccount(900011, 1);
        owner.State.CharacterId = 900012;
        owner.EnterWorld();
        await Dispatch(owner, new GuildMemberWarnOnConnectionStartRequest());
        Assert.True(owner.State.WarnGuildConnections);
        await Dispatch(owner, new GuildMemberWarnOnConnectionStopRequest());
        Assert.False(owner.State.WarnGuildConnections);
        await Dispatch(owner, new GuildMissionListenStartRequest(), 0);
        await Dispatch(owner, new GuildMissionListenStopRequest(), -37);
        Assert.Equal(new GameFrame[] { new(new GuildMissionListenStartResponse(), 0), new(new GuildMissionListenStopResponse(), -37) }, frames);
    }
}
