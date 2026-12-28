using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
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
public sealed class GuildStateFlowTests : IDisposable
{
    private static readonly GameCodec Codec = new();
    private const long Leader = 8_195_001, Member = 8_195_002;
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"jondo-guild-state-{Guid.NewGuid():N}.db");
    public GuildStateFlowTests() => GuildStore.ConnectionStringOverride = $"Data Source={_file}";
    public void Dispose()
    {
        GuildStore.ConnectionStringOverride = null;
        TestDatabases.ReleasePool(_file);
        try { File.Delete(_file); } catch (IOException) { }
    }

    private static GuildStore.Guild Create(long leader = Leader) => GuildStore.Create(leader, "BeforeGuild", 101, 202, 0x123456, 0xabcdef);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Conditional_entry_uses_actual_membership_contributions_hall_and_header_after_ranks(bool guilded)
    {
        var guild = Create();
        var custom = GuildStore.CreateRank(guild.Id, "Custom", 91_001, 2);
        if (guilded) GuildStore.Join(Member, guild.Id, custom.Id);
        if (guilded) { GuildStore.Contribute(Member, guild.Id); GuildStore.Contribute(Member, guild.Id); }
        GuildHalls.Choose(guild.Id, 83_003, DateTimeOffset.UtcNow);
        GuildHalls.SetTheme(guild.Id, 83_099);
        var packets = new List<byte[]>();
        var session = new GameSession(Codec, packet => { packets.Add(packet); return Task.CompletedTask; });
        session.State.CharacterId = Member;
        using var wrongContext = SessionContext.Push(GameSession.SinSocket());
        using var turn = await session.EnterTurnAsync();
        await GuildHandler.SendMembershipAtEntryAsync(session).WaitAsync(TimeSpan.FromSeconds(5));
        if (!guilded) { Assert.Empty(packets); return; }
        // The ranks went in the initial state; the membership does not repeat them.
        Assert.Equal(3, packets.Count);
        var membership = Assert.IsType<GuildMembershipEvent>(Codec.Decode(packets[0]).Content);
        Assert.Equal(new GuildMembershipEvent(new GuildInformation(checked((int)guild.Id), "BeforeGuild", 1,
            new GuildSocialInformation(new SocialEmblem(101, 202, 0x123456, 0xabcdef))), custom.Id, 20, 0), membership);
        var header = Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(packets[1]).Content);
        Assert.Equal(83_003, header.HallId);
        Assert.Equal(20, header.GuildKamas);
        Assert.Equal(2, header.MembersCount);
        Assert.Equal(guild.FoundedUtc, header.CreationDate);
        Assert.Equal(0, header.Score);
        Assert.IsType<GuildMembersEvent>(Codec.Decode(packets[2]).Content);
        Assert.All(packets, packet => Assert.Null(Codec.ReadEnvelope(packet).Uid));
    }

    [Fact]
    public async Task Window_keeps_header_on_its_requested_tab_and_reloads_a_changed_hall()
    {
        var guild = Create();
        await using var pipe = await ClientPipe.OpenAsync(8_195_101, Leader, 8_195_201);
        using var context = SessionContext.Push(pipe.Session);
        await GuildHandler.OpenWindowAsync(pipe.Session);
        Assert.NotEqual(nameof(GuildGeneralInformationEvent), GameBindings.StableName(Codec.ReadEnvelope(await Packet(pipe)).Alias));
        await GuildHandler.TabAsync(pipe.Session, new(GuildInformationType.InfoGeneral));
        var first = Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(await Packet(pipe)).Content);
        Assert.Null(first.HallId);
        Assert.Equal(1, first.MembersCount);
        Assert.Equal(new GuildContributionLeftEvent(5), Codec.Decode(await Packet(pipe)).Content);
        GuildHalls.Choose(guild.Id, 83_004, DateTimeOffset.UtcNow);
        GuildHalls.SetTheme(guild.Id, 83_099);
        await GuildHandler.TabAsync(pipe.Session, new(GuildInformationType.InfoGeneral));
        Assert.Equal(83_004, Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(await Packet(pipe)).Content).HallId);
        Assert.Equal(new GuildContributionLeftEvent(5), Codec.Decode(await Packet(pipe)).Content);
        await pipe.Quiet();
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(2, 3)]
    [InlineData(5, 0)]
    public async Task Window_sends_header_then_typed_allowance_through_the_explicit_owners_framed_codec(int done, int left)
    {
        var guild = Create();
        for (int i = 0; i < done; i++) GuildStore.Contribute(Leader, guild.Id);
        var codec = new RecordingCodec();
        await using var pipe = await ClientPipe.OpenAsync(8_195_111, Leader, 8_195_211, codec: codec);
        var wrong = GameSession.SinSocket();
        wrong.State.CharacterId = Member;
        using var context = SessionContext.Push(wrong);
        using var turn = await pipe.Session.EnterTurnAsync();

        await GuildHandler.TabAsync(pipe.Session, new(GuildInformationType.InfoGeneral)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Collection(codec.Frames,
            frame => { Assert.IsType<GuildGeneralInformationEvent>(frame.Content); Assert.Null(frame.Uid); },
            frame => { Assert.Equal(new GuildContributionLeftEvent(left), frame.Content); Assert.Null(frame.Uid); });
        Assert.Equal(RecordingCodec.Token(1), await Packet(pipe));
        Assert.Equal(RecordingCodec.Token(2), await Packet(pipe));
        Assert.False(pipe.FromServer.DataAvailable);
        Assert.Equal(0, codec.Decodes);
        Assert.Same(wrong, SessionContext.Actual);
        Assert.Equal(0, pipe.Session.UnoCadaVez.CurrentCount);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    public async Task Window_codec_or_transport_failure_stops_at_that_event_without_retry(int failAt, bool codecFailure)
    {
        Create();
        var failure = new IOException("guild window delivery failed");
        var codec = new RecordingCodec { Failure = codecFailure ? frame =>
            (frame.Content is GuildContributionLeftEvent ? 1 : 0) == failAt ? failure : null : null };
        var delivered = new List<byte[]>();
        int sends = 0;
        var own = new GameSession(codec, packet =>
        {
            if (sends++ == failAt && !codecFailure) return Task.FromException(failure);
            delivered.Add(packet);
            return Task.CompletedTask;
        });
        own.State.CharacterId = Leader;
        var wrong = GameSession.SinSocket();
        using var context = SessionContext.Push(wrong);
        using var turn = await own.EnterTurnAsync();

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => GuildHandler.TabAsync(own, new(GuildInformationType.InfoGeneral))));

        Assert.Equal(failAt + 1, codec.Frames.Count);
        Assert.Equal(failAt, delivered.Count);
        Assert.Equal(codecFailure ? failAt : failAt + 1, sends);
        Assert.Equal(0, codec.Decodes);
        Assert.Same(wrong, SessionContext.Actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Window_does_not_send_an_allowance_for_a_guildless_owner_or_a_different_tab(bool guilded)
    {
        if (guilded) Create();
        var codec = new RecordingCodec();
        var packets = new List<byte[]>();
        var own = new GameSession(codec, packet => { packets.Add(packet); return Task.CompletedTask; });
        own.State.CharacterId = Leader;
        await GuildHandler.TabAsync(own, new(guilded ? GuildInformationType.InfoMembers : GuildInformationType.InfoGeneral));
        Assert.Empty(codec.Frames);
        Assert.Empty(packets);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Contribution_keeps_result_then_typed_allowance_then_milestone_header_and_stops_after_allowance_failure(bool fail)
    {
        const long account = 8_195_511;
        long who = Character(account, "Typed-Contribution");
        try
        {
            var guild = Create(who);
            var now = DateTimeOffset.UtcNow;
            GuildActivity.Choose(guild.Id, 1, [], now);
            Assert.Equal(0, GuildActivity.Credit(guild, who, 0, 5000 - GuildActivity.ContributionActivityPoints, now).Experience);
            var failure = new IOException("allowance encoding failed");
            var codec = new RecordingCodec { Failure = fail ? frame => frame.Content is GuildContributionLeftEvent ? failure : null : null };
            await using var pipe = await ClientPipe.OpenAsync(account, who, 8_195_221, codec: codec);
            pipe.Session.State.Kamas = GuildStore.ContributionKamas * 2;
            var wrong = GameSession.SinSocket();
            wrong.State.Kamas = 17;
            using var context = SessionContext.Push(wrong);
            using var turn = await pipe.Session.EnterTurnAsync();

            var action = GuildHandler.ContributeAsync(pipe.Session, new GuildContributionRequest(0));
            if (fail) Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => action));
            else await action.WaitAsync(TimeSpan.FromSeconds(5));

            for (int i = 1; i <= (fail ? 8 : 10); i++) Assert.Equal(RecordingCodec.Token(i), await Packet(pipe));
            // The balance, token award, notice and weight precede the contribution result.
            Assert.Equal(new KamasUpdateEvent(GuildStore.ContributionKamas), codec.Frames[0].Content);
            Assert.Equal(who, Assert.IsType<GuildMemberUpdateEvent>(codec.Frames[1].Content).Member!.Id);
            var tokens = Assert.IsType<ObjectAddedEvent>(codec.Frames[2].Content);
            Assert.Equal(GuildMissionWatcher.TokenItem, tokens.Object.Item.Gid);
            var notice = Assert.IsType<TextInformationEvent>(codec.Frames[3].Content);
            Assert.Equal(InfoMessages.ItemGained, notice.MessageId);
            Assert.Equal(new[] { tokens.Object.Item.Quantity.ToString(), GuildMissionWatcher.TokenItem.ToString() }, notice.Parameters);
            Assert.IsType<GuildWeeklyActivityUpdatedEvent>(codec.Frames[4].Content);
            Assert.IsType<GuildKamasUpdatedEvent>(codec.Frames[5].Content);
            Assert.IsType<InventoryWeightEvent>(codec.Frames[6].Content);
            Assert.Equal(new GuildContributionResultEvent(GuildStore.ContributionKamas, 4), codec.Frames[7].Content);
            Assert.Equal(new GuildContributionLeftEvent(4), codec.Frames[8].Content);
            Assert.All(codec.Frames, frame => Assert.Null(frame.Uid));
            if (fail) Assert.Equal(9, codec.Frames.Count);
            else
            {
                Assert.Equal(40, Assert.IsType<GuildGeneralInformationEvent>(codec.Frames[9].Content).Experience);
                Assert.Equal(10, codec.Frames.Count);
            }
            Assert.False(pipe.FromServer.DataAvailable);
            Assert.Equal(GuildStore.ContributionKamas, pipe.Session.State.Kamas);
            Assert.Equal(4, GuildStore.ContributionsLeft(who));
            Assert.Equal(40, GuildStore.ById(guild.Id).Experience);
            Assert.Equal(17, wrong.State.Kamas);
            Assert.Equal(0, codec.Decodes);
            Assert.Same(wrong, SessionContext.Actual);
            Assert.Equal(0, pipe.Session.UnoCadaVez.CurrentCount);
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }

    [Fact]
    public async Task Weekly_claim_credits_the_explicit_owner_and_leaves_the_ambient_players_rewards_alone()
    {
        const long account = 8_195_512, otherAccount = 8_195_513;
        long who = Character(account, "Claim-Owner");
        long other = Character(otherAccount, "Claim-Other");
        try
        {
            GuildActivity.Acknowledge(who, 7);
            GuildActivity.Acknowledge(other, 3);
            await using var owner = await ClientPipe.OpenAsync(account, who, 8_195_222);
            await using var peer = await ClientPipe.OpenAsync(otherAccount, other, 8_195_223);
            using var context = SessionContext.Push(peer.Session);

            await GuildHandler.CollectWeeklyRewardsAsync(owner.Session, -42);

            Assert.Same(peer.Session, SessionContext.Actual);
            Assert.Equal(7, Equipment.HowMany(owner.Session, GuildActivity.AcknowledgmentItem));
            Assert.Equal(0, Equipment.HowMany(peer.Session, GuildActivity.AcknowledgmentItem));
            Assert.Equal(0, GuildActivity.AcknowledgmentsOf(who));
            Assert.Equal(3, GuildActivity.AcknowledgmentsOf(other));
            var item = (await owner.NextEvent<ObjectAddedEvent>()).Object.Item;
            Assert.Equal((GuildActivity.AcknowledgmentItem, 7), (item.Gid, item.Quantity));
            Assert.Equal(InfoMessages.ItemGained, (await owner.NextEvent<TextInformationEvent>()).MessageId);
            await owner.NextEvent<InventoryWeightEvent>();
            Assert.Equal(0, (await owner.NextResponse<GuildWeeklyRewardsResponse>(-42)).Rewards!.WeeklyTokens);
            await peer.Quiet();
        }
        finally
        {
            DatabaseManager.DeleteCharacter(who, account);
            DatabaseManager.DeleteCharacter(other, otherAccount);
        }
    }

    [Fact]
    public async Task Expulsion_redraws_the_departing_member_and_refreshes_the_remaining_members_in_order()
    {
        const long account = 8_195_103;
        long who = Character(account, "Expelled-Member");
        try
        {
            var guild = Create();
            GuildStore.Join(who, guild.Id);
            await using var leader = await ClientPipe.OpenAsync(8_195_102, Leader, 8_195_202);
            await using var member = await ClientPipe.OpenAsync(account, who, 8_195_203);
            using var context = SessionContext.Push(leader.Session);
            Assert.Null(await GuildHandler.KickAsync(Leader, who));
            Assert.Same(leader.Session, SessionContext.Actual);
            Assert.Equal(97, (await member.NextEvent<EmoteRemovedEvent>()).EmoteId);
            await member.NextEvent<GuildLeftEvent>();
            Assert.Equal(who, Assert.Single((await member.NextEvent<GameRolePlayShowActorsEvent>()).Actors).ActorId);
            await leader.NextEvent<GuildMembersEvent>();
            Assert.Equal(1, (await leader.NextEvent<GuildGeneralInformationEvent>()).MembersCount);
            Assert.Null(GuildStore.GuildOf(who));
            await leader.Quiet();
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rename_and_emblem_changes_send_each_members_own_rank_and_total_before_the_same_header(bool emblem)
    {
        if (!File.Exists(Paths.WorldDb)) return;
        long account = emblem ? 8_195_502 : 8_195_501;
        long who = Character(account, emblem ? "State-Emblem" : "State-Rename");
        try
        {
            var guild = Create(who);
            var custom = GuildStore.CreateRank(guild.Id, "Member", 91_001, 2);
            GuildStore.Join(Member, guild.Id, custom.Id);
            GuildStore.Contribute(who, guild.Id);
            GuildStore.Contribute(Member, guild.Id);
            GuildStore.Contribute(Member, guild.Id);
            GuildHalls.Choose(guild.Id, 83_005, DateTimeOffset.UtcNow);
            await using var leader = await ClientPipe.OpenAsync(account, who, 8_195_301);
            await using var member = await ClientPipe.OpenAsync(8_195_503, Member, 8_195_302);
            using var context = SessionContext.Push(leader.Session);
            using var turn = await leader.Session.EnterTurnAsync();
            int template = emblem ? GuildHandler.ReEmblemPotionTemplate : GuildHandler.RenamePotionTemplate;
            Assert.True(await Equipment.GiveAsync(leader.Session, template, 1));
            Assert.True(await GuildHandler.TryUsePotionAsync(leader.Session, Equipment.All(leader.Session).Single(item => item.Template == template)));
            await Until<GuildModificationStartedEvent>(leader);
            if (emblem)
                await GuildHandler.ReEmblemAsync(leader.Session, new(new(303, 404, 0x234567, 0xbcdef0)));
            else await GuildHandler.RenameAsync(leader.Session, new("AfterGuild"));
            await Until<GuildCreationResultEvent>(leader);
            var ownMembership = Assert.IsType<GuildMembershipEvent>(Codec.Decode(await Packet(leader)).Content);
            var ownHeader = Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(await Packet(leader)).Content);
            var otherMembership = Assert.IsType<GuildMembershipEvent>(Codec.Decode(await Packet(member)).Content);
            var otherHeader = Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(await Packet(member)).Content);
            Assert.Equal(GuildStore.RankLeader, ownMembership.RankId);
            Assert.Equal(custom.Id, otherMembership.RankId);
            Assert.Equal(10, ownMembership.GuildTokens);
            Assert.Equal(20, otherMembership.GuildTokens);
            Assert.Equal(ownMembership.GuildInformation, otherMembership.GuildInformation);
            Assert.Equal(emblem ? "BeforeGuild" : "AfterGuild", ownMembership.GuildInformation!.Name);
            Assert.Equal(emblem ? new SocialEmblem(303, 404, 0x234567, 0xbcdef0) : new SocialEmblem(101, 202, 0x123456, 0xabcdef),
                ownMembership.GuildInformation.SocialInformation!.Emblem);
            Assert.Equal(ownHeader, otherHeader);
            Assert.Equal(83_005, ownHeader.HallId);
            Assert.Equal(2, ownHeader.MembersCount);
            Assert.Equal(30, ownHeader.GuildKamas);
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Contribution_and_mission_milestones_send_fresh_experience_after_the_reward_notifications(bool mission)
    {
        if (!File.Exists(Paths.WorldDb) || GuildMissions.All.Count == 0) return;
        long account = mission ? 8_195_505 : 8_195_504;
        long who = Character(account, mission ? "State-Mission" : "State-Contribution");
        try
        {
            var guild = Create(who);
            var now = DateTimeOffset.UtcNow;
            GuildActivity.Choose(guild.Id, 1, [], now);
            var selected = GuildMissions.All.First(candidate => candidate.ActivityPoints > 0 && candidate.ActivityPoints < 5000
                && candidate.Objectives.Count == 1 && GuildMissions.ObjectiveOf(candidate.Objectives[0]).MonsterId > 0);
            int points = mission ? selected.ActivityPoints : GuildActivity.ContributionActivityPoints;
            Assert.Equal(0, GuildActivity.Credit(guild, who, 0, 5000 - points, now).Experience);
            GuildHalls.Choose(guild.Id, 83_006, now);
            if (mission) SeedMission(guild.Id, GuildActivity.Of(guild.Id, now).Name, selected);
            await using var pipe = await ClientPipe.OpenAsync(account, who, 8_195_303);
            using var context = SessionContext.Push(pipe.Session);
            using var turn = await pipe.Session.EnterTurnAsync();
            if (mission)
                await GuildMissionWatcher.CountAsync(pipe.Session, guild,
                    new Dictionary<int, int> { [GuildMissions.ObjectiveOf(selected.Objectives[0]).MonsterId] = 1 }, pipe.Session.MapId, now);
            else
            {
                pipe.Session.State.Kamas = GuildStore.ContributionKamas * 2;
                await pipe.DispatchAsync(new GuildContributionRequest(1), uid: -1);
            }
            var prefix = new List<byte[]>();
            GuildGeneralInformationEvent? header = null;
            for (int i = 0; i < 64 && header == null; i++)
            {
                var packet = await Packet(pipe);
                if (GameBindings.StableName(Codec.ReadEnvelope(packet).Alias) == nameof(GuildGeneralInformationEvent))
                    header = Assert.IsType<GuildGeneralInformationEvent>(Codec.Decode(packet).Content);
                else prefix.Add(packet);
            }
            Assert.NotNull(header);
            Assert.Equal(40, header.Experience);
            Assert.Equal(1, header.Level);
            Assert.Equal(0, header.ExpLevelFloor);
            Assert.Equal(50, header.ExpLevelNextFloor);
            Assert.Equal(83_006, header.HallId);
            Assert.Equal(1, header.MembersCount);
            Assert.Equal(0, header.Score);
            GameEvent rewardNotice = mission ? new GuildMissionNotificationEvent(selected.Id)
                : new GuildContributionResultEvent(GuildStore.ContributionKamas, 4);
            Assert.Contains(prefix, packet => Codec.Decode(packet).Content == rewardNotice);
            Assert.Equal(40, GuildStore.ById(guild.Id).Experience);
            await pipe.Quiet();
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }

    [Fact]
    public void Oversized_persisted_contribution_totals_fail_instead_of_wrapping()
    {
        var guild = Create();
        GuildStore.Contribute(Leader, guild.Id);
        using var connection = new SqliteConnection(GuildStore.ConnectionStringOverride);
        connection.Open();
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE GuildContributions SET Done = 214748365 WHERE CharacterId = $who;";
        update.Parameters.AddWithValue("$who", Leader);
        update.ExecuteNonQuery();
        Assert.Throws<OverflowException>(() => GuildStateService.Live.Membership(guild, 1, Leader));
    }

    [Fact]
    public async Task Connection_warning_uses_the_recipients_codec_after_the_roster_update_and_is_login_opt_in()
    {
        if (!File.Exists(Paths.WorldDb)) return;
        const long account = 8_195_508;
        long who = Character(account, "Presence-Owner");
        try
        {
            var guild = Create(who);
            GuildStore.Join(Member, guild.Id);
            await using var own = await ClientPipe.OpenAsync(account, who, 8_195_218);
            var codec = new PresenceCodec();
            await using var other = await ClientPipe.OpenAsync(8_195_108, Member, 8_195_219, codec: codec);
            using var context = SessionContext.Push(GameSession.SinSocket());
            using var turn = await own.Session.EnterTurnAsync();
            other.Session.State.WarnGuildConnections = true;
            await GuildHandler.TellConnectionAsync(who, online: true).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsType<GuildMemberUpdateEvent>(Codec.Decode(await Packet(other)).Content);
            var frame = Codec.Decode(await Packet(other));
            Assert.Null(frame.Uid);
            Assert.Equal(new GuildMemberOnlineStatusEvent(who, true), frame.Content);
            Assert.Equal(2, codec.Frames.Count);
            other.Session.State.WarnGuildConnections = false;
            await GuildHandler.TellConnectionAsync(who, online: true);
            Assert.IsType<GuildMemberUpdateEvent>(Codec.Decode(await Packet(other)).Content);
            other.Session.State.WarnGuildConnections = true;
            await GuildHandler.TellConnectionAsync(who, online: false);
            Assert.IsType<GuildMemberUpdateEvent>(Codec.Decode(await Packet(other)).Content);
            Assert.Equal(4, codec.Frames.Count);
            await own.Quiet();
            await other.Quiet();
        }
        finally { DatabaseManager.DeleteCharacter(who, account); }
    }

    private sealed class PresenceCodec : IGameCodec
    {
        internal readonly List<GameFrame> Frames = [];
        public byte[] Encode(GameFrame frame) { Frames.Add(frame); return Codec.Encode(frame); }
        public GameFrame Decode(ReadOnlySpan<byte> packet) => Codec.Decode(packet);
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal readonly List<GameFrame> Frames = [];
        internal Func<GameFrame, Exception?>? Failure;
        internal int Decodes;
        internal static byte[] Token(int index) => [0xC7, 0x63, checked((byte)index)];
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (Failure?.Invoke(frame) is { } failure) throw failure;
            return Token(Frames.Count);
        }
        public GameFrame Decode(ReadOnlySpan<byte> packet)
        {
            Decodes++;
            throw new InvalidOperationException("Guild delivery must not decode an intermediate packet.");
        }
    }

    private static long Character(long account, string name) => DatabaseManager.CreateCharacter(account, 1, name, 4, 0, 1,
        new long[] { -1, -1, -1, -1, -1 }, 191105026, 200, 0, 0, Array.Empty<(int, int)>());
    private static Task<byte[]> Packet(ClientPipe pipe) => Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5));
    private static async Task Until<T>(ClientPipe pipe) where T : GameEvent
    {
        for (int i = 0; i < 32; i++) if (Codec.Decode(await Packet(pipe)).Content is T) return;
        throw new Xunit.Sdk.XunitException($"Notification {typeof(T).Name} did not arrive.");
    }

    private static void SeedMission(long guildId, string week, GuildMissions.Mission mission)
    {
        using var connection = new SqliteConnection(GuildStore.ConnectionStringOverride);
        connection.Open();
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO GuildMissionDraws (GuildId, Week, Slot, MissionId, Uuid, ObjectiveId) VALUES ($g, $w, 0, $m, $u, $o);";
        insert.Parameters.AddWithValue("$g", guildId);
        insert.Parameters.AddWithValue("$w", week);
        insert.Parameters.AddWithValue("$m", mission.Id);
        insert.Parameters.AddWithValue("$u", Guid.NewGuid().ToString());
        insert.Parameters.AddWithValue("$o", mission.Objectives[0]);
        insert.ExecuteNonQuery();
    }
}
