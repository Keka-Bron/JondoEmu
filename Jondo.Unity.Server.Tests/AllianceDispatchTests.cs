using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class AllianceDispatchTests
{
    [Fact]
    public async Task Before_world_entry_all_core_requests_are_claimed_without_delivery_or_legacy_fallback()
    {
        var codec = new GameCodec();
        var owner = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected send"));
        owner.BindAccount(910011, 1);
        owner.State.CharacterId = 910012;
        GameRequest[] requests = [
            new AllianceCreationValidRequest(null, "", ""), new AllianceNameAndTagModificationValidRequest("", ""),
            new AllianceEmblemModificationValidRequest(null), new AllianceModificationValidRequest(null, "", ""),
            new AllianceRecruitmentAutomaticJoinRequest(""), new AllianceKickRequest(0), new AllianceInsiderInformationRequest(),
            new AllianceInvitationRequest(0), new AllianceInvitationAnswerRequest(false),
            new AllianceApplicationRequest(), new AllianceApplicationListenRequest(false), new AllianceApplicationListRequest(0, 0),
            new AllianceApplicationSubmitRequest("", ""), new AllianceApplicationUpdateRequest("", ""),
            new AllianceApplicationDeletionRequest(), new AllianceApplicationAnswerRequest(false, 0),
            new AllianceRecruitmentInformationRequest(), new AllianceRecruitmentUpdateRequest(null),
            new AllianceSummaryRequest(0, 0, default, false, default, "", false, false, 0, 0, [], [], []), new AllianceFactsRequest(""),
            new AllianceRanksRequest(), new AllianceRankCreationRequest(0, "", 0), new AllianceRankUpdateRequest(null),
            new AllianceRankDeletionRequest(0, 0), new AllianceRankUpdateAllRequest([]), new AllianceRightsUpdateRequest([], 0),
            new AllianceRankChangeRequest(0, 0), new AllianceMotdSetRequest(""), new AllianceBulletinSetRequest(""),
            new AllianceMemberStartWarningOnConnectionRequest(), new AllianceMemberStopWarningOnConnectionRequest(),
            new AVAStateUpdateRequest(false), new AllianceFightListenStartRequest(), new AllianceFightListenStopRequest(),
            new AllianceFightJoinRequest(null), new AllianceFightLeaveRequest(null), new AllianceFightReplaceRequest(null, 0),
            new PrismAttackRequest(), new PrismExchangeRequest(), new PrismTeleportationRequest(), new FreeSoulRequest(),
            new NuggetsListenStartRequest(), new AllianceNuggetsListenStopRequest(), new AllianceNuggetsDistributionRequest([])
        ];
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner,
                codec.Encode(new(request, -9)), new(owner, new GameEntryBackend()),
                () => throw new InvalidOperationException($"Legacy dispatch for {request.GetType().Name}")));
    }
}
