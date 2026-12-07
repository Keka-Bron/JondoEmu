using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InteractiveUseDispatchTests
{
    [Fact]
    public async Task Chest_close_only_releases_and_notifies_the_requesting_session()
    {
        var codec = new GameCodec();
        var replies = new List<GameFrame>();
        var actor = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
        var other = new GameSession(codec, _ => throw new InvalidOperationException("Close reached the wrong client"));
        actor.BindAccount(99_000_041, 1);
        actor.State.CharacterId = actor.AccountId;
        actor.EnterWorld();
        actor.State.IsChestOpen = other.State.IsChestOpen = true;
        using var scope = SessionContext.Push(other);
#if JONDO_PROTOCOL_3_8_1_2
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(actor,
            codec.Encode(new(new DialogLeaveRequest(), 0)), new(actor, new GameEntryBackend()),
            () => throw new InvalidOperationException("Unexpected legacy dispatch")));
#else
        await ChestHandler.CloseAsync(actor);
#endif
        Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), Assert.Single(replies).Content);
        Assert.False(actor.State.IsChestOpen);
        Assert.True(other.State.IsChestOpen);
        Assert.Same(other, SessionContext.Actual);
    }

    [Theory]
    [InlineData(false, 14, 123, null)] // Valid click before entry.
    [InlineData(true, -1, 123, null)]
    [InlineData(true, 14, -1, null)]
    [InlineData(true, 14, 123, -1)]
    [InlineData(true, 14, 123, 1)] // A copy ID cannot make an unknown element usable.
    public async Task Refused_clicks_are_consumed_before_gameplay(bool inWorld, int skill, int element, int? copy)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected reply"));
        session.BindAccount(99_000_040, 1);
        session.State.CharacterId = session.AccountId;
        session.State.MapId = 12_000_040;
        if (inWorld) session.EnterWorld();

        var request = new InteractiveUseRequest(skill, element, copy);
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session,
            codec.Encode(new(request, 0)), new GameEntryService(session, new GameEntryBackend()),
            () => throw new InvalidOperationException("Click fell through to legacy dispatch")));
        Assert.Empty(session.State.ElementsUsed);
        Assert.Null(session.State.HouseDialog);
    }
}
