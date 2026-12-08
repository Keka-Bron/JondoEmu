#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class DecemberProtocolTests
{
    [Fact]
    public async Task Raw_repricing_request_does_not_dispatch_or_reply()
    {
        var session = new GameSession(new GameCodec(), _ => throw new InvalidOperationException("Unexpected repricing reply"));
        session.BindAccount(99_000_054, 1);
        session.State.CharacterId = session.AccountId;
        session.EnterWorld();
        var request = Pb.New().Msg(2, Pb.New().Var(1, 7).Msg(2, Pb.New().Str(1, "type.ankama.com/keb"))).Build();
        Assert.Equal(GameEntryResult.Unhandled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatcher")));
    }
}
#endif
