using System;
using System.IO;
using System.Linq;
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

    internal static byte[] Payload(GamePayload message)
        => Codec.ReadEnvelope(Codec.Encode(new(message, message is GameEvent ? null : -1))).Content.Value.ToByteArray();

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
    public async Task Hall_change_reloads_the_owner_and_tells_the_guild_but_theme_staging_stays_in_the_hall()
    {
        const long leader = 9_970_100_101, member = leader + 1, outside = leader + 2;
        MapManager.Initialize();
        var guild = GuildStore.Create(leader, "Rooms", 165, 8, 1, 2);
        GuildStore.Join(member, guild.Id);
        GuildStore.Join(outside, guild.Id);
        await using var a = await ClientPipe.OpenAsync(leader, leader, 99093249);
        await using var b = await ClientPipe.OpenAsync(member, member, 99094273);
        await using var c = await ClientPipe.OpenAsync(outside, outside, 88212760);
        await using var visitor = await ClientPipe.OpenAsync(outside + 1, outside + 1, 99094273);
        await b.DispatchAsync(new GuildHallSelectRequest());
        await a.DispatchAsync(new GuildHallThemeSelectRequest(1));
        Assert.Null(GuildHalls.ChoiceOf(guild.Id));
        a.Session.State.CellId = 410;
        await a.DispatchAsync(new GuildHallSelectRequest());
        Assert.Equal(8, GuildHalls.ChoiceOf(guild.Id)!.HallId);
        bool reloaded = false, notified = false;
        for (int i = 0; i < 12; i++)
        {
            var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(a.FromServer).WaitAsync(TimeSpan.FromSeconds(5));
            var frame = Codec.Decode(bytes);
            if (frame.Content is MapCurrentEvent) reloaded = true;
            if (frame.Content is not GuildHallChangedEvent changed) continue;
            Assert.True(reloaded);
            Assert.Equal(8, changed.HallId);
            Assert.Null(frame.Uid);
            notified = true;
            break;
        }
        Assert.True(notified);
        Assert.Equal(new GuildHallChangedEvent(8), await b.NextEvent<GuildHallChangedEvent>());
        Assert.Equal(new GuildHallChangedEvent(8), await c.NextEvent<GuildHallChangedEvent>());
        await a.DispatchAsync(new GuildHallThemeSelectRequest(5)); // locked at level one
        await b.DispatchAsync(new GuildHallThemeSelectRequest(1)); // no management right
        await a.DispatchAsync(new GuildHallThemeSelectRequest(1));
        foreach (var pipe in new[] { a, b })
        {
            Assert.Equal(new GuildHallRefreshThemeEvent(1), await pipe.NextEvent<GuildHallRefreshThemeEvent>());
            Assert.Equal(GuildRaidStagings.PlayEvent(1), await pipe.NextEvent<StagingEvent>());
            await pipe.Quiet();
        }
        await c.Quiet();
        await visitor.Quiet();
    }

    [Fact]
    public async Task Rank_and_week_changes_record_the_explicit_actor_with_or_without_an_ambient_session()
    {
        const long leader = 9_970_100_108;
        var guild = GuildStore.Create(leader, "Journal", 165, 8, 1, 2);
        GuildActivity.Choose(guild.Id, 1, [], DateTimeOffset.UtcNow);
        var owner = GameSession.SinSocket();
        owner.State.CharacterId = leader;
        owner.State.CharacterName = "Author";
        Assert.Null(SessionContext.Actual);
        await GuildHandler.SaveTierAsync(owner, new(2));
        Assert.Null(SessionContext.Actual);

        var other = GameSession.SinSocket();
        other.State.CharacterId = leader + 1;
        other.State.CharacterName = "Bystander";
        using var context = SessionContext.Push(other);
        await GuildHandler.CreateRankAsync(owner, new(2, "Officer", 91_006));
        await GuildHandler.SaveMissionPreferencesAsync(owner, new(new([3], [2])), -1);
        Assert.Same(other, SessionContext.Actual);

        var log = GuildStore.LogOf(guild.Id);
        foreach (int field in new[] { GuildLogProtocol.NextWeekly, GuildLogProtocol.RankChange, GuildLogProtocol.MissionConfiguration })
        {
            var entry = Assert.Single(log, line => line.Field == field);
            Assert.Equal((leader, "Author"), (entry.CharacterId, entry.Name));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reroll_correlates_only_the_owner_and_sends_a_fresh_card_before_the_balance_to_peers(bool dispatch)
    {
        const long leader = 9_970_100_106, member = leader + 1;
        var guild = GuildStore.Create(leader, "Missions", 165, 8, 1, 2);
        GuildStore.Join(member, guild.Id);
        await using var a = await ClientPipe.OpenAsync(leader, leader, 91700006, "Author");
        await using var b = await ClientPipe.OpenAsync(member, member, 91700007, "Bystander");
        var now = DateTimeOffset.UtcNow;
        GuildActivity.Choose(guild.Id, 1, [], now);
        var drawn = GuildMissions.Of(guild.Id, now);
        var old = drawn.First(d =>
        {
            var source = GuildMissions.MissionOf(d.MissionId);
            return GuildMissions.All.Any(m => m.RankId == source.RankId && m.SuperCategoryId == source.SuperCategoryId
                && GuildMissions.FirstObjectiveOf(m) > 0 && drawn.All(other => other.MissionId != m.Id));
        });
        int cost = GuildActivity.TierOf(1).RerollCost;
        for (int i = 0; i < cost; i += GuildStore.ContributionGuildKamas) GuildStore.Contribute(leader, guild.Id);
        var reroll = new GuildMissionRerollRequest(old.Uuid);
        await b.DispatchAsync(reroll, uid: 0);
        Assert.Equal(cost, GuildStore.ById(guild.Id).GuildKamas);
        using var context = SessionContext.Push(b.Session);
        if (dispatch) await a.DispatchAsync(reroll, uid: -33);
        else await GuildHandler.RerollMissionAsync(a.Session, reroll, -33);
        Assert.Same(b.Session, SessionContext.Actual);
        var entry = Assert.Single(GuildStore.LogOf(guild.Id), line => line.Field == GuildLogProtocol.MissionReroll);
        Assert.Equal((leader, "Author"), (entry.CharacterId, entry.Name));
        var reply = await a.NextResponse<GuildMissionRerollResponse>(-33);
        var replaced = Assert.IsType<GuildMissionRerollResponseCaseSuccess>(reply.ResultCase).Value;
        Assert.Equal(old.Uuid, replaced.PreviousMissionUuid);
        Assert.NotEqual(old.Uuid, replaced.Mission!.Uuid);
        Assert.Equal(replaced.Mission.Uuid, (await b.NextEvent<GuildMissionUpdatedEvent>()).Mission!.Uuid);
        foreach (var pipe in new[] { a, b })
        {
            Assert.Equal(0, (await pipe.NextEvent<GuildKamasUpdatedEvent>()).GuildKamas);
            await pipe.Quiet();
        }
    }

    [Fact]
    public async Task Shop_refusal_and_purchase_use_the_active_contract_and_charge_only_once()
    {
        const long leader = 9_970_100_105;
        var guild = GuildStore.Create(leader, "Oracles", 165, 8, 1, 2);
        await using var owner = await ClientPipe.OpenAsync(leader, leader, 91700005);
        await owner.DispatchAsync(new GuildShopBuyBoostRequest(2), uid: 0);
#if JONDO_MODERN_PROTOCOL
        var refused = await owner.NextResponse<GuildShopBuyBoostResponse>(0);
        Assert.Equal(2, refused.BoostId);
        Assert.IsType<GuildShopBuyBoostResponseCaseError>(refused.Result);
#else
        Assert.False((await owner.NextEvent<GuildShopBuyBoostEvent>()).Success);
#endif
        Assert.Null(GuildStore.OracleDeadline(guild.Id, 2));
        for (int i = 0; i < 3; i++) GuildStore.Contribute(leader, guild.Id);
        await owner.DispatchAsync(new GuildShopListRequest());
        var shop = Assert.IsType<GuildShopListEventCaseSuccess>((await owner.NextEvent<GuildShopListEvent>()).ResultCase).Value;
        Assert.Equal(1, shop.ActiveAccountCount);
        Assert.Equal(30, GuildStore.ById(guild.Id).GuildKamas);
        Assert.Equal(20, shop.Boosts[2].Price);
        await owner.DispatchAsync(new GuildShopBuyBoostRequest(2), uid: -42);
#if JONDO_MODERN_PROTOCOL
        var bought = await owner.NextResponse<GuildShopBuyBoostResponse>(-42);
        Assert.Equal(2, bought.BoostId);
        Assert.IsType<GuildShopBuyBoostResponseCaseSuccess>(bought.Result);
#else
        Assert.True((await owner.NextEvent<GuildShopBuyBoostEvent>()).Success);
#endif
        Assert.Equal(10, (await owner.NextEvent<GuildKamasUpdatedEvent>()).GuildKamas);
        Assert.Equal(10, GuildStore.ById(guild.Id).GuildKamas);
        var pending = await owner.NextEvent<GuildBoostStateRefreshEvent>();
        Assert.Equal(2, pending.BoostId);
        Assert.Equal(GuildStore.OracleDeadline(guild.Id, 2),
            Assert.IsType<GuildShopBoostStateCaseUnavailable>(pending.State!.StateCase).Value.Date);
        await owner.Quiet();
    }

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
    public async Task Tier_preserves_both_lists_and_reply_uid_and_impossible_counts_do_not_charge(int uid)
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
        await Dispatch(pipe.Session, new GuildContributionRequest(4));
        await Dispatch(pipe.Session, new GuildContributionRequest(6));
        await Dispatch(pipe.Session, new GuildContributionRequest(int.MaxValue));
        Assert.Equal(3 * GuildStore.ContributionKamas, pipe.Session.State.Kamas);
        Assert.Equal(0, GuildStore.ContributedBy(leader));
    }

    /// <summary>
    /// The contribution window takes as many as are left this week (MAX) and sends them in one request: four of them
    /// with one made are 40,000 kamas, 40 for the guild, 40 tokens and 400 activity points, as it shows before paying.
    /// </summary>
    [Theory]
    [InlineData(1, 4)]
    [InlineData(0, 5)]
    [InlineData(2, 2)]
    public async Task Several_contributions_at_once_are_all_made(int before, int asked)
    {
        long leader = 9_970_100_050 + before;
        var guild = GuildStore.Create(leader, "Several" + before, 165, 8, 1, 2);
        GuildActivity.Choose(guild.Id, 1, [], DateTimeOffset.UtcNow);
        for (int i = 0; i < before; i++) GuildStore.Contribute(leader, guild.Id);
        await using var pipe = await ClientPipe.OpenAsync(leader, leader, 91700050);
        pipe.Session.State.Kamas = 10 * GuildStore.ContributionKamas;

        // One more than are left: none is made.
        await Dispatch(pipe.Session, new GuildContributionRequest(GuildStore.ContributionsPerWeek - before + 1));
        Assert.Equal(10 * GuildStore.ContributionKamas, pipe.Session.State.Kamas);
        Assert.Equal(GuildStore.ContributionsPerWeek - before, GuildStore.ContributionsLeft(leader));

        await Dispatch(pipe.Session, new GuildContributionRequest(asked));
        int left = GuildStore.ContributionsPerWeek - before - asked;
        Assert.Equal((10 - asked) * GuildStore.ContributionKamas, pipe.Session.State.Kamas);
        Assert.Equal(left, GuildStore.ContributionsLeft(leader));
        Assert.Equal((before + asked) * GuildStore.ContributionGuildKamas, GuildStore.ById(guild.Id).GuildKamas);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(asked * GuildActivity.ContributionTokens, GuildActivity.TokensOf(leader, now));
        Assert.Equal(asked * GuildActivity.ContributionActivityPoints, GuildActivity.Of(guild.Id, now).Points);
        GuildContributionResultEvent? told = null;
        for (int i = 0; i < 32 && told == null; i++)
            told = Codec.Decode(await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5))).Content as GuildContributionResultEvent;
        Assert.Equal(new GuildContributionResultEvent(asked * (long)GuildStore.ContributionKamas, left), told);
    }
}
