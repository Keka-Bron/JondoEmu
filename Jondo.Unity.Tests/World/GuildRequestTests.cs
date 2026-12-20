using System;
using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("guild raids")]
public sealed class GuildRequestTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"guild-request-{Guid.NewGuid():N}.db");
    private static readonly GameCodec Codec = new();

    public GuildRequestTests() => GuildStore.ConnectionStringOverride = $"Data Source={_file}";

    public void Dispose()
    {
        GuildStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(_file);
        File.Delete(_file);
    }

    internal static async Task Dispatch(GameSession owner, GameRequest request, int uid = -1)
        => Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(owner,
            Codec.Encode(new(request, uid)), new GameEntryService(owner, new GameEntryBackend()),
            () => throw new InvalidOperationException("Unexpected raw fallback")));

    [Fact]
    public async Task Founding_keeps_the_gem_on_refusal_and_persists_the_selected_emblem_on_success()
    {
        const long founder = 9_970_100_004;
        await using var pipe = await ClientPipe.OpenAsync(founder, founder, 91700004);
        using var turn = await pipe.Session.EnterTurnAsync();
        var item = DatabaseManager.AddPieceToInventory(founder, GuildHandler.GuildalogemTemplate, "[]");
        Assert.NotNull(item);
        try
        {
            Equipment.Add(pipe.Session, item.Uid, GuildHandler.GuildalogemTemplate, 1, Equipment.Bag, null);
            var emblem = new SocialEmblem(165, 8, 16744448, 0x304060);
            await Dispatch(pipe.Session, new GuildCreationValidRequest(emblem, ""));
            Assert.NotNull(Equipment.ByUid(pipe.Session, item.Uid));
            Assert.Null(GuildStore.GuildOf(founder));
            await Dispatch(pipe.Session, new GuildCreationValidRequest(emblem, "Example Guild"));
            Assert.Null(Equipment.ByUid(pipe.Session, item.Uid));
            var guild = GuildStore.GuildOf(founder)!;
            Assert.Equal("Example Guild", guild.Name);
            Assert.Equal((165, 8, 16744448, 0x304060),
                (guild.EmblemSymbol, guild.EmblemSymbolColor, guild.EmblemBackground, guild.EmblemSymbolRgb));
        }
        finally
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var clean = db.CreateCommand();
            clean.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $founder AND Uid = $uid";
            clean.Parameters.AddWithValue("$founder", founder);
            clean.Parameters.AddWithValue("$uid", item.Uid);
            clean.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task Recruitment_is_owner_scoped_and_controls_direct_join()
    {
        const long leader = 9_970_100_001, guest = leader + 1;
        var guild = GuildStore.Create(leader, "Typed Guild", 165, 8, 1, 2);
        await using var a = await ClientPipe.OpenAsync(leader, leader, 91700001);
        await using var b = await ClientPipe.OpenAsync(guest, guest, 91700002);
        var profile = new GuildRecruitmentUpdateRequest(new(0, "Hello", 5, [3, 300], SocialRecruitmentType.Automatic,
            [8, 7], false, "", 42, 0, false, false, "Title", false));
        using var wrong = SessionContext.Push(b.Session);
        await Dispatch(a.Session, new GuildRecruitmentUpdateRequest(null));
        await Dispatch(b.Session, profile);
        Assert.False(GuildStore.ProfileOf(guild.Id)?.WhenMs > 0);
        await Dispatch(a.Session, profile);
        var saved = GuildStore.ProfileOf(guild.Id)!;
        Assert.Equal("Hello", saved.Description);
        Assert.Equal("Title", saved.Title);
        Assert.Equal(42, saved.MaxLevel);
        Assert.Equal(GuildHandler.AutomaticRecruitment, saved.F5);
        Assert.Equal(new byte[] { 3, 0xac, 2 }, saved.Tags);
        Assert.Equal(new byte[] { 8, 7 }, saved.F6);
        var join = new GuildJoinAutomaticallyRequest(checked((int)guild.Id));
        b.Session.State.CharacterLevel = 4;
        await Dispatch(b.Session, join);
        Assert.Null(GuildStore.GuildOf(guest));
        b.Session.State.CharacterLevel = 5;
        await Dispatch(b.Session, join);
        Assert.Equal(guild.Id, GuildStore.GuildOf(guest)?.Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-42)]
    public async Task Tier_preserves_both_lists_and_reply_uid_and_unsupported_counts_do_not_charge(int uid)
    {
        const long leader = 9_970_100_003;
        var guild = GuildStore.Create(leader, "Activity", 165, 8, 1, 2);
        await using var pipe = await ClientPipe.OpenAsync(leader, leader, 91700003);
        await Dispatch(pipe.Session, new GuildActivityTierSelectRequest(1, new([1, 130], [3, 4])), uid);
        Assert.Equal(new byte[] { 10, 3, 1, 130, 1, 18, 2, 3, 4 }, GuildActivity.Of(guild.Id, DateTimeOffset.UtcNow).Preferences);
        var packet = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5));
        var reply = Codec.ReadEnvelope(packet);
        Assert.Equal(GameMessageKind.Response, reply.Kind);
        Assert.Equal(uid, reply.Uid);
        pipe.Session.State.Kamas = 3 * GuildStore.ContributionKamas;
        await Dispatch(pipe.Session, new GuildContributionRequest(-1));
        await Dispatch(pipe.Session, new GuildContributionRequest(2));
        Assert.Equal(3 * GuildStore.ContributionKamas, pipe.Session.State.Kamas);
        Assert.Equal(0, GuildStore.ContributedBy(leader));
    }
}
