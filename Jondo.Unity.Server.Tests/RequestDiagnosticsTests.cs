#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class RequestDiagnosticsTests
{
    [Fact]
    public async Task A_reviewed_raw_twin_remains_available_without_a_false_rejection()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => Task.CompletedTask);
        session.BindAccount(99_000_161, 1);
        var request = codec.Encode(new(new TokenValidationRequest("synthetic-test-value"), -37));
        Assert.NotNull(RawMessages.Request(request));
        bool raw = false;
        var records = new List<RejectedRequest>();
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new(session, new GameEntryBackend()), () => { raw = true; return Task.CompletedTask; }, records.Add));
        Assert.True(raw);
        Assert.Empty(records);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-37)]
    public async Task Unmapped_requests_keep_alias_profile_identity_and_signed_uid(int uid)
    {
        var session = new GameSession(new GameCodec(), _ => throw new Exception("Unexpected reply"));
        session.BindAccount(99_000_159, 1);
        session.State.CharacterId = 99_000_160;
        session.State.MapId = 123;
        var request = Pb.New().Msg(2, Pb.New().Var(1, uid).Msg(2,
            Pb.New().Str(1, "type.ankama.com/diagnostic_unmapped").Msg(2, Pb.New().Var(1, 42)))).Build();
        var records = new List<RejectedRequest>();
        Assert.Equal(GameEntryResult.Unhandled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new(session, new GameEntryBackend()), () => throw new Exception("Raw routing"), records.Add));
        var record = Assert.Single(records);
        Assert.Equal("diagnostic_unmapped", record.Alias);
        Assert.Equal("3.8.2.5", record.Profile);
        Assert.Equal(uid, record.Uid);
        Assert.Equal("missing_mapping", record.Reason);
        Assert.Equal(session.AccountId, record.AccountId);
        Assert.Equal(session.CharacterId, record.CharacterId);
        Assert.Equal(123, record.MapId);
    }

    [Fact]
    public void Reviewed_compatibility_request_without_a_handler_keeps_original_metadata_and_scenario()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, _ => Task.CompletedTask);
        session.BindAccount(99_000_162, 1);
        session.State.CharacterId = 99_000_163;
        session.State.MapId = 456;
        session.DiagnosticAction = "JEU-01 reconnect";
        var original = codec.Encode(new(new TokenValidationRequest("private-test-token"), -38));
        var records = new List<RejectedRequest>();
        GameNodeProxy.RecordUnmatchedCompatibilityRequest(session, original, records.Add);
        var record = Assert.Single(records);
        Assert.Equal("ktp", record.Alias);
        Assert.Equal(-38, record.Uid);
        Assert.Equal(nameof(TokenValidationRequest), record.Request);
        Assert.Equal("missing_handler", record.Reason);
        Assert.Equal(session.AccountId, record.AccountId);
        Assert.Equal(session.CharacterId, record.CharacterId);
        Assert.Equal(456, record.MapId);
        Assert.Equal("JEU-01 reconnect", record.Action);
        Assert.DoesNotContain("private-test-token", record.ToString());
        GameNodeProxy.RecordUnmatchedCompatibilityRequest(session, original,
            _ => throw new IOException("Unavailable diagnostic sink"));
    }

    [Fact]
    public async Task Invalid_frame_and_broken_diagnostic_sink_do_not_invoke_raw_routes_or_close_session()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        var result = await GameNodeProxy.DispatchPacketAsync(session, [0xff], new(session, new GameEntryBackend()),
            () => throw new Exception("Raw routing"), _ => throw new IOException("Diagnostic disk unavailable"));
        Assert.Equal(GameEntryResult.Unhandled, result);
    }

    [Fact]
    public void Typed_request_metadata_does_not_log_its_user_content()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        var frame = new GameFrame(new ChatChannelMessageRequest("private content", ChatChannel.General), -4);
        var record = RequestDiagnostics.Describe(session, new GameCodec().Encode(frame), frame, "missing_handler");
        Assert.Equal(nameof(ChatChannelMessageRequest), record.Request);
        Assert.Equal("missing_handler", record.Reason);
        Assert.DoesNotContain("private content", record.ToString());
    }
}
#endif
