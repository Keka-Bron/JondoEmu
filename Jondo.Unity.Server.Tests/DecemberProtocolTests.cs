#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class DecemberProtocolTests
{
    [Fact]
    public async Task Bulletin_and_appearance_actions_before_world_entry_do_not_touch_game_data_or_use_raw_routes()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected early reply"));
        session.BindAccount(99_000_058, 1);
        Jondo.Unity.Protocol.Game.GameRequest[] requests = [
            new Jondo.Unity.Protocol.Game.GuildBulletinSetRequest("Never saved"),
            new Jondo.Unity.Protocol.Game.LineageSelectRequest(6),
            new Jondo.Unity.Protocol.Game.OutfitRefreshLookRequest(),
            new Jondo.Unity.Protocol.Game.OutfitEquipRequest("Never equipped")];
        foreach (var request in requests)
            Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, codec.Encode(new(request, -7)),
                new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected raw dispatcher")));
    }

    [Fact]
    public void Guild_bulletin_keeps_the_author_and_converts_stored_milliseconds_to_protocol_seconds()
    {
        var message = Jondo.Unity.Server.Handlers.GuildHandler.BulletinMessage(
            new Jondo.Unity.Server.Managers.GuildStore.Notice("Saved bulletin", 1_798_000_000_123, 12345, "Author"));
        Assert.Equal(new Jondo.Unity.Protocol.Game.SocialNoticeInformation("Saved bulletin", 1_798_000_000, "Author", 12345), message.BulletinInfo);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Guild_connection_notifications_only_change_the_selected_world_session(bool inWorld, bool start)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected notification reply"));
        session.BindAccount(99_000_056, 1);
        if (inWorld) { session.State.CharacterId = 99_000_057; session.EnterWorld(); }
        session.State.WarnGuildConnections = !start;
        Jondo.Unity.Protocol.Game.GameRequest content = start
            ? new Jondo.Unity.Protocol.Game.GuildMemberWarnOnConnectionStartRequest()
            : new Jondo.Unity.Protocol.Game.GuildMemberWarnOnConnectionStopRequest();
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, codec.Encode(new(content, 37)),
            new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatcher")));
        Assert.Equal(inWorld ? start : !start, session.State.WarnGuildConnections);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Guild_tab_without_a_world_character_is_claimed_without_raw_routing(bool authenticated)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => throw new InvalidOperationException("Unexpected guild reply"));
        if (authenticated) session.BindAccount(99_000_055, 1);
        var request = codec.Encode(new(new Jondo.Unity.Protocol.Game.GuildInformationRequest(
            Jondo.Unity.Protocol.Game.GuildInformationType.InfoGeneral), -37));
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatcher")));
    }

    [Fact]
    public async Task Repricing_no_lot_is_answered_with_nothing()
        => Assert.False(await ReachesTheRawHandlersAsync("keb"));

    /// <summary>A request absent from both reviewed dictionaries stays rejected and observable.</summary>
    [Fact]
    public async Task A_request_without_a_reviewed_raw_twin_is_not_sent_to_raw_handlers()
        => Assert.False(await ReachesTheRawHandlersAsync("zz0"));

    private static async Task<bool> ReachesTheRawHandlersAsync(string letters)
    {
        var session = new GameSession(new GameCodec(), _ => throw new InvalidOperationException("Unexpected reply"));
        session.BindAccount(99_000_054, 1);
        session.State.CharacterId = session.AccountId;
        session.EnterWorld();
        var request = Pb.New().Msg(2, Pb.New().Var(1, 7).Msg(2, Pb.New().Str(1, "type.ankama.com/" + letters))).Build();
        bool raw = false;
        Assert.Equal(letters == "zz0" ? GameEntryResult.Unhandled : GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()), () => { raw = true; return Task.CompletedTask; }));
        return raw;
    }
}
#endif
