using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class InteractiveUseDispatchTests
{
    [Theory]
    [InlineData(false, 14, 123, null)] // Valid click before entry.
    [InlineData(true, -1, 123, null)]
    [InlineData(true, 14, -1, null)]
    [InlineData(true, 14, 123, -1)]
#if JONDO_PROTOCOL_3_8_1_2
    [InlineData(true, 14, 123, 1)] // Outbound action flows are not yet beta-compatible.
#endif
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
