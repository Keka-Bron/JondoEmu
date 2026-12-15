using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ShopApiKeyTests
{
    private static readonly GameCodec Wire = new();
    private static long _nextAccount = 9_340_000_000;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Authenticated_refresh_returns_only_its_current_launch_key_as_an_event(bool inWorld)
    {
        using var own = new Launch();
        using var other = new Launch();
        var frames = new List<byte[]>();
        var foreignFrames = new List<byte[]>();
        var session = Session(own.Account, frames, inWorld);
        var foreign = Session(other.Account, foreignFrames, inWorld);
        using var ambient = SessionContext.Push(foreign);

        foreach (int uid in new[] { -73, 17 })
        {
            await Refresh(session, uid);
            var frame = frames[^1];
            var envelope = Wire.ReadEnvelope(frame);
            Assert.Equal(GameMessageKind.Event, envelope.Kind);
            Assert.Null(envelope.Uid);
            Assert.Equal(GameBindings.EncodePayload(new BakApiKeyEvent("")).TypeUrl, envelope.Content.TypeUrl);
            Assert.Equal(own.Token, Assert.IsType<BakApiKeyEvent>(Wire.Decode(frame).Content).Token);
            Assert.Equal(own.Account, ClientLaunchRegistry.ResolveToken(own.Token));
        }
        Assert.Equal(2, frames.Count);
        Assert.Empty(foreignFrames);
        Assert.Same(foreign, SessionContext.Actual);

        if (inWorld)
        {
            frames.Clear();
            var maps = new GameEntryMapMessages(TimeProvider.System, () => 5,
                GameEntryMapMessagesTests.EmptySpells, GameEntryMapMessagesTests.EmptyBars);
            await maps.SendAsync(session, MapEntryOpeningMessagesTests.Empty, GameContext.RolePlay, 91_000_801);
            var initial = Assert.Single(frames.Select(bytes => Wire.Decode(bytes).Content).OfType<BakApiKeyEvent>());
            Assert.Equal(own.Token, initial.Token); // The initial block cannot erase the refresh result.
            Assert.Empty(foreignFrames);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_removed_launch_completes_authenticated_refresh_with_no_key(bool removed)
    {
        using var launch = removed ? new Launch() : null;
        long account = launch?.Account ?? Interlocked.Increment(ref _nextAccount);
        if (launch is not null) ClientLaunchRegistry.Remove(launch.Value);
        var frames = new List<byte[]>();
        var session = Session(account, frames);
        await Refresh(session);
        Assert.Equal("", Assert.IsType<BakApiKeyEvent>(Wire.Decode(Assert.Single(frames)).Content).Token);
        Assert.Equal("", ShopApiKeyHandler.SnapshotFor(session).Token);
        Assert.False(ClientLaunchRegistry.TryGetByAccount(account, out _));
    }

    [Fact]
    public async Task A_key_resolving_to_another_account_is_never_sent_or_rebound()
    {
        using var launch = new Launch();
        long foreign = Interlocked.Increment(ref _nextAccount);
        ClientLaunchRegistry.RegisterToken(foreign, launch.Token);
        var frames = new List<byte[]>();
        var session = Session(launch.Account, frames, inWorld: true);
        await Refresh(session);
        Assert.Equal("", Assert.IsType<BakApiKeyEvent>(Wire.Decode(Assert.Single(frames)).Content).Token);
        Assert.Equal("", ShopApiKeyHandler.SnapshotFor(session).Token);
        Assert.Equal(foreign, ClientLaunchRegistry.ResolveToken(launch.Token));
    }

    [Fact]
    public async Task An_unauthenticated_request_never_receives_the_ambient_accounts_key()
    {
        using var launch = new Launch();
        var frames = new List<byte[]>();
        var foreignFrames = new List<byte[]>();
        var session = new GameSession(Wire, bytes => { frames.Add(bytes); return Task.CompletedTask; });
        using var ambient = SessionContext.Push(Session(launch.Account, foreignFrames, inWorld: true));
        await Refresh(session);
        Assert.Empty(frames);
        Assert.Empty(foreignFrames);
        Assert.Equal("", ShopApiKeyHandler.SnapshotFor(session).Token);
        Assert.Equal(launch.Account, ClientLaunchRegistry.ResolveToken(launch.Token));
    }

    [Fact]
    public async Task A_new_launch_replaces_the_old_key_without_creating_or_rebinding_a_token()
    {
        using var old = new Launch();
        var frames = new List<byte[]>();
        var session = Session(old.Account, frames);
        await Refresh(session);
        Assert.Equal(old.Token, Assert.IsType<BakApiKeyEvent>(Wire.Decode(frames[^1]).Content).Token);
        ClientLaunchRegistry.Remove(old.Value);
        await Refresh(session);
        Assert.Equal("", Assert.IsType<BakApiKeyEvent>(Wire.Decode(frames[^1]).Content).Token);
        using var current = new Launch(old.Account);
        await Refresh(session);
        Assert.Equal(current.Token, Assert.IsType<BakApiKeyEvent>(Wire.Decode(frames[^1]).Content).Token);
        Assert.NotEqual(old.Token, current.Token);
        Assert.Equal(old.Account, ClientLaunchRegistry.ResolveToken(old.Token));
        Assert.Equal(old.Account, ClientLaunchRegistry.ResolveToken(current.Token));
    }

    private static GameSession Session(long account, List<byte[]> frames, bool inWorld = false)
    {
        var session = new GameSession(Wire, bytes => { frames.Add(bytes); return Task.CompletedTask; });
        session.BindAccount(account, 290);
        if (inWorld)
        {
            session.State.CharacterId = account + 100;
            session.EnterWorld();
        }
        return session;
    }

    private static async Task Refresh(GameSession session, int uid = -42)
    {
        var request = Wire.Encode(new(new BakApiTokenRequest(), uid));
        Assert.Equal(GameEntryResult.Handled,
            await GameNodeProxy.DispatchPacketAsync(session, request, new(session, new GameEntryBackend()),
                () => throw new InvalidOperationException("A native key refresh must not fall back to legacy routing.")));
    }

    private sealed class Launch : IDisposable
    {
        internal long Account { get; }
        internal string Token { get; } = "synthetic-opaque-shop-key/" + Guid.NewGuid().ToString("N");
        internal ClientLaunchRegistry.Launch Value { get; }
        internal Launch(long? account = null)
        {
            Account = account ?? Interlocked.Increment(ref _nextAccount);
            Value = ClientLaunchRegistry.Register(Account, Token, Guid.NewGuid().ToString("N"), "fr",
                "shop-key-test-" + Guid.NewGuid().ToString("N"));
        }
        public void Dispose() => ClientLaunchRegistry.Remove(Value);
    }
}
