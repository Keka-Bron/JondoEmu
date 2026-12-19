using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("forgemagic")]
public sealed class WardrobeFlowTests : IDisposable
{
    private const long Account = 8_977_000_001, OtherAccount = Account + 1, Map = 990_977_001;
    private readonly long _owner, _other;

    public WardrobeFlowTests()
    {
        _owner = Create(Account, "Wardrobe-Owner");
        _other = Create(OtherAccount, "Wardrobe-Other");
        CosmeticCollection.Forget(Account);
        CosmeticCollection.Forget(OtherAccount);
        AppearanceUnlocks.Forget(Account);
        AppearanceUnlocks.Forget(OtherAccount);
    }

    public void Dispose()
    {
        CosmeticCollection.Forget(Account);
        CosmeticCollection.Forget(OtherAccount);
        AppearanceUnlocks.Forget(Account);
        AppearanceUnlocks.Forget(OtherAccount);
        DatabaseManager.DeleteCharacter(_owner, Account);
        DatabaseManager.DeleteCharacter(_other, OtherAccount);
    }

    [Fact]
    public async Task Live_entry_uses_explicit_owner_and_recipient_codecs_and_detached_repeat_snapshots()
    {
        var character = DatabaseManager.GetCharacterById(_owner)!;
        Wardrobe.SaveTitle(_owner, 77);
        Wardrobe.SaveOrnament(_owner, 135);
        var saved = Outfits.Create(_owner, "Saved", 17, Outfits.Worn(character) with { Head = 617, Body = 110, Idle = 24 });
        Assert.NotNull(saved);
        AppearanceUnlocks.Add(Account, AppearanceUnlocks.Kind.Head, [616, 617]);
        AppearanceUnlocks.Add(OtherAccount, AppearanceUnlocks.Kind.Head, [999]);
        Assert.NotNull(CosmeticCollection.Add(Account, 9256, "[[118,7,0,0]]"));
        Assert.NotNull(CosmeticCollection.Add(OtherAccount, 9257, ""));
        var codec = new RecordingCodec();
        var otherCodec = new RecordingCodec();
        await using var pipe = await ClientPipe.OpenAsync(Account, _owner, Map, codec: codec);
        await using var other = await ClientPipe.OpenAsync(OtherAccount, _other, Map, codec: otherCodec);
        using var context = SessionContext.Push(other.Session);
        using var turn = await pipe.Session.EnterTurnAsync();
        await WardrobeHandler.SendOwnedAsync(pipe.Session).WaitAsync(TimeSpan.FromSeconds(5));
        var (collection, list) = await NextEntryAsync(pipe);
        await other.NextEvent<GameRolePlayShowActorsEvent>();
        Assert.Equal(new[] { 616, 617 }, collection.Heads);
        Assert.Equal(9256, Assert.Single(collection.Objects).Gid);
        Assert.Equal(new[] { AppearanceIds.DefaultOutfit(_owner), saved.Uuid }, list.Outfits.Select(row => row.Uuid));
        Assert.Equal(character.HeadId, list.Current!.HeadId);
        Assert.Equal(617, list.Outfits[1].HeadId);
        Assert.Equal(77, list.Current.TitleId);
        Assert.Equal(135, list.Current.OrnamentId);
        Assert.IsType<GameRolePlayShowActorsEvent>(Assert.Single(otherCodec.Frames).Content);
        Assert.Equal(8, codec.Frames.Count);
        Assert.All(codec.Frames.Concat(otherCodec.Frames), frame => Assert.Null(frame.Uid));
        // Keep the original server objects: decoded copies cannot reveal later mutation.
        var sent = codec.Frames.Select(frame => frame.Content);
        var firstList = Assert.Single(sent.OfType<OutfitsLoadedEvent>());
        var firstCollection = Assert.Single(sent.OfType<CosmeticInventoryLoadedEvent>());
        Assert.Same(other.Session, SessionContext.Actual);
        Assert.Equal(0, pipe.Session.UnoCadaVez.CurrentCount);

        CosmeticCollection.Forget(Account);
        AppearanceUnlocks.Forget(Account);
        Assert.True(Outfits.Delete(_owner, saved.Uuid));
        pipe.Session.State.FightId = 97;
        pipe.Session.State.IsInFight = true;
        await WardrobeHandler.SendOwnedAsync(pipe.Session);
        var (refreshed, remaining) = await NextEntryAsync(pipe);
        Assert.Empty(refreshed.Objects);
        Assert.Empty(refreshed.Heads);
        Assert.Single(remaining.Outfits);
        Assert.Equal(16, codec.Frames.Count);
        Assert.Single(otherCodec.Frames); // A fighting source does not refresh the roleplay map.
        Assert.Equal(2, firstList.Outfits.Count);
        Assert.Single(firstCollection.Objects);
    }

    [Fact]
    public async Task Real_codec_frames_preserve_entry_order_empty_cosmetics_and_head_policy_in_windows()
    {
        await using var pipe = await ClientPipe.OpenAsync(Account, _owner, Map);
        var ambient = GameSession.SinSocket();
        ambient.State.CharacterId = _other;
        using var context = SessionContext.Push(ambient);
        await WardrobeHandler.SendOwnedAsync(pipe.Session);
        var (cosmetics, outfits) = await NextEntryAsync(pipe);
        Assert.Empty(cosmetics.Objects);
        var outfit = Assert.Single(outfits.Outfits);
        Assert.Equal(1, outfit.HeadId);
        Assert.NotNull(outfit.Colors);
        Assert.NotNull(outfit.EntityLook);
        // The window and the outfit list use the same corrected semantic outfit.
        using (SessionContext.Push(pipe.Session))
        {
            var character = DatabaseManager.GetCharacterById(_owner)!;
            var stored = new Outfits.Outfit("distinct", 99, "Saved", -1, false, DateTime.UtcNow,
                Outfits.Worn(character) with { Head = 617 });
            Assert.Equal(617, WardrobeMessages.Live.Outfit(character, stored).HeadId);
        }
        Assert.Same(ambient, SessionContext.Actual);
        await CosmeticCollectionHandler.SendAsync(pipe.Session);
        Assert.Empty((await pipe.NextEvent<CosmeticInventoryLoadedEvent>()).Heads);
    }

    [Fact]
    public async Task Save_persists_explicit_owner_before_notification_failure_and_stops_before_acknowledgement()
    {
        var failure = new IOException("title notification");
        var codec = new RecordingCodec { Failure = failure };
        var owner = new GameSession(codec, _ => throw new InvalidOperationException("Encoding failed first."));
        owner.State.CharacterId = _owner;
        owner.State.IsWardrobeDraftLoaded = true;
        owner.State.WardrobeDraftTitle = 77;
        owner.State.WardrobeDraftOrnament = 135;
        var ambient = GameSession.SinSocket();
        ambient.State.CharacterId = _other;
        using var context = SessionContext.Push(ambient);
        using var turn = await owner.EnterTurnAsync();
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => WardrobeHandler.SaveAsync(owner, 0)));
        Assert.IsType<TitleSelectedEvent>(Assert.Single(codec.Frames).Content);
        Assert.Equal((77, 135), Wardrobe.Of(_owner));
        Assert.Equal((0, 0), Wardrobe.Of(_other));
        Assert.Same(ambient, SessionContext.Actual);
        Assert.Equal(0, owner.UnoCadaVez.CurrentCount);
    }

    [Fact]
    public async Task Save_orders_private_notifications_and_map_refresh_before_the_correlated_acknowledgement()
    {
        await using var pipe = await ClientPipe.OpenAsync(Account, _owner, Map);
        await using var observer = await ClientPipe.OpenAsync(OtherAccount, _other, Map);
        pipe.Session.State.IsWardrobeDraftLoaded = true;
        pipe.Session.State.WardrobeDraftTitle = 77;
        pipe.Session.State.WardrobeDraftOrnament = 135;
        var ambient = GameSession.SinSocket();
        ambient.State.CharacterId = _other;
        using var context = SessionContext.Push(ambient);
        using var turn = await pipe.Session.EnterTurnAsync();
        await pipe.DispatchAsync(new OutfitSaveRequest(), new(pipe.Session, new GameEntryBackend()), -71).WaitAsync(TimeSpan.FromSeconds(5));
        await NextAnnouncementAsync(pipe);
        Assert.True((await pipe.NextResponse<OutfitSaveResponse>(-71)).Success);
        await observer.NextEvent<GameRolePlayShowActorsEvent>();
        await observer.Quiet();
        Assert.Equal((77, 135), Wardrobe.Of(_owner));
        Assert.Equal((0, 0), Wardrobe.Of(_other));
        Assert.Same(ambient, SessionContext.Actual);
    }

    private static async Task<(CosmeticInventoryLoadedEvent, OutfitsLoadedEvent)> NextEntryAsync(ClientPipe pipe)
    {
        await pipe.NextEvent<TitlesAndOrnamentsEvent>();
        var cosmetics = await pipe.NextEvent<CosmeticInventoryLoadedEvent>();
        var outfits = await pipe.NextEvent<OutfitsLoadedEvent>();
        await pipe.NextEvent<OutfitAuraChangedEvent>();
        await NextAnnouncementAsync(pipe);
        return (cosmetics, outfits);
    }

    private static async Task NextAnnouncementAsync(ClientPipe pipe)
    {
        await pipe.NextEvent<TitleSelectedEvent>();
        await pipe.NextEvent<OrnamentSelectedEvent>();
        await pipe.NextEvent<GameRolePlayShowActorsEvent>();
        var preview = await pipe.NextEvent<OutfitLookUpdatedEvent>();
        Assert.Equal(AppearanceIds.Look(pipe.Session.CharacterId), preview.OutfitId);
    }

    private static long Create(long account, string name)
    {
        long id = DatabaseManager.CreateCharacter(account, 1, name, 11, 0, 1, [-1, -1, -1, -1, -1], 191105026, 200, 0, 0, []);
        Assert.True(id > 0);
        return id;
    }

    private sealed class RecordingCodec : IGameCodec
    {
        private readonly GameCodec _wire = new();
        internal readonly List<GameFrame> Frames = [];
        internal IOException? Failure;
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (Failure != null) throw Failure;
            return _wire.Encode(frame);
        }
        public GameFrame Decode(ReadOnlySpan<byte> packet) => throw new InvalidOperationException("No wardrobe reparsing.");
    }
}
