using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class BreedingDispatchTests
{
    [Fact]
    public async Task Rename_refusal_is_delivered_to_the_requesting_sessions_transport()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var owner = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        owner.BindAccount(99_000_057, 1);
        owner.State.CharacterId = owner.AccountId;
        owner.EnterWorld();
        var other = new GameSession(codec, _ => throw new InvalidOperationException("Reply reached the wrong session"));
        using var scope = SessionContext.Push(other);

        var rename = new PaddockRideRenameRequest("unknown", "Mare", PaddockLine.Stable);
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner, codec.Encode(new(rename, -12)),
            new(owner, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatch")));
        var reply = Assert.Single(replies);
        Assert.Equal(new PaddockRideRenameResponse(PaddockRideRenameResult.Unknown1), reply.Content);
        Assert.Equal(-12, reply.Uid);
        Assert.Same(other, SessionContext.Actual);
    }

    [Fact]
    public async Task Breeding_packets_cannot_reach_gameplay_before_entry()
    {
        var codec = new GameCodec();
        var actor = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected send"));
        actor.BindAccount(99_000_056, 1);
        actor.State.CharacterId = actor.AccountId;
        var requests = new List<GameRequest>
        {
            new PaddockBreedingInitRequest(), new PaddockTabOpenRequest(), new PaddockTabCloseRequest(),
            new PaddockSelectRequest(new PaddockSelectionCasePaddockNumber(1)),
            new PaddockGaugeEnableRequest(PaddockGauge.Feeder), new PaddockGaugeDisableRequest(PaddockGauge.Feeder),
            new PaddockGaugeFillRequest(new Dictionary<int,int>()), new PaddockGaugeSimulationRequest(new Dictionary<int,int>()),
            new PaddockRideExtractRequest(["12"]),
            new PaddockRideInsertRequest([12], PaddockLine.Paddock),
            new PaddockRideReturnRequest(["12"], PaddockLine.Stable), new PaddockRideMoveRequest(["12"], PaddockLine.Paddock),
            new PaddockRideRenameRequest("12", "A", PaddockLine.Stable), new PaddockRideCloneRequest("12", "13"),
            new PaddockMatingPreviewRequest("12", "13", null), new PaddockMatingRequest("12", "13", 0),
        };
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(actor, codec.Encode(new(request, 0)),
                new(actor, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatch")));
    }
}
