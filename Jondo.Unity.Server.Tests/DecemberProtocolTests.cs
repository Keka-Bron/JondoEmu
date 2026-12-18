#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class DecemberProtocolTests
{
    [Fact]
    public async Task Repricing_no_lot_is_answered_with_nothing()
        => Assert.False(await ReachesTheRawHandlersAsync("keb"));

    /// <summary>A request nobody has named goes to the raw handlers, which read it through the dictionary.</summary>
    [Fact]
    public async Task An_unnamed_request_is_left_to_the_raw_handlers()
        => Assert.True(await ReachesTheRawHandlersAsync("zz0"));

    private static async Task<bool> ReachesTheRawHandlersAsync(string letters)
    {
        var session = new GameSession(new GameCodec(), _ => throw new InvalidOperationException("Unexpected reply"));
        session.BindAccount(99_000_054, 1);
        session.State.CharacterId = session.AccountId;
        session.EnterWorld();
        var request = Pb.New().Msg(2, Pb.New().Var(1, 7).Msg(2, Pb.New().Str(1, "type.ankama.com/" + letters))).Build();
        bool raw = false;
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()), () => { raw = true; return Task.CompletedTask; }));
        return raw;
    }
}
#endif
