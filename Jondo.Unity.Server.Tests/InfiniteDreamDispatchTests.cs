using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InfiniteDreamDispatchTests
{
    private static readonly GameCodec Wire = new();

    private static async Task Dispatch(GameSession session, GameRequest request, int uid = 0)
    {
        var result = await GameNodeProxy.DispatchPacketAsync(session, Wire.Encode(new(request, uid)),
            new(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy routing"));
        Assert.Equal(GameEntryResult.Handled, result);
    }

    [Fact]
    public async Task Before_world_entry_all_dream_requests_are_consumed_without_delivery()
    {
        var session = new GameSession(Wire, _ => throw new InvalidOperationException("Unexpected delivery"));
        GameRequest[] requests = [new InfiniteDreamTeleportRequest(),
            new InfiniteDreamEnterRequest(new InfiniteDreamEnterCaseNewDream(new("", false, 1))),
            new InfiniteDreamRewardBuyRequest(149), new InfiniteDreamDropTableRequest(),
            new InfiniteDreamRerollRequest(), new InfiniteDreamExitRequest(), new InfiniteDreamInviteGroupRequest(),
            new InfiniteDreamInvitationAnswerRequest(true), new InfiniteDreamRoomClickRequest("3")];
        foreach (var request in requests) await Dispatch(session, request);
        session.BindAccount(99_806_001, 1);
        session.State.CharacterId = session.AccountId;
        foreach (var request in requests) await Dispatch(session, request);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(int.MinValue)]
    public async Task Without_a_run_invalid_entry_is_silent_and_drops_still_answer_the_requester(int uid)
    {
        List<byte[]> packets = [];
        var session = new GameSession(Wire, packet => { packets.Add(packet); return Task.CompletedTask; });
        session.BindAccount(99_806_002, 1);
        session.State.CharacterId = session.AccountId;
        session.EnterWorld();
        using var unrelated = SessionContext.Push(new GameSession(Wire, _ => throw new InvalidOperationException("Wrong recipient")));
        await Dispatch(session, new InfiniteDreamEnterRequest(new InfiniteDreamEnterCaseNone()));
        await Dispatch(session, new InfiniteDreamEnterRequest(new InfiniteDreamEnterCaseNewDream(new("", false, 0))));
        await Dispatch(session, new InfiniteDreamEnterRequest(new InfiniteDreamEnterCaseResumeDream(new())));
        await Dispatch(session, new InfiniteDreamDropTableRequest(), uid);
        var reply = Wire.Decode(Assert.Single(packets));
        Assert.Equal(uid, reply.Uid);
        Assert.Empty(Assert.IsType<InfiniteDreamDropTableResponse>(reply.Content).Drops);
    }
}
