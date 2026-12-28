using System;
using Game = Jondo.Unity.Protocol.Game;
using static Jondo.Unity.Tests.World.GuildRequestTests;
using System.IO;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The guild, against the capture of creating «Jondo»: the three frames the real server sends
    /// on founding -the guild you belong to, its ranks and its header- byte for byte, and the
    /// store that feeds them.
    /// </summary>
    /// <remarks>
    /// In the same collection as the raids: both classes point the store at a pass-through base
    /// with the SAME static switch, so running at once they step on each other and one finds
    /// the other's base. A shared collection is what tells xUnit not to overlap them.
    /// </remarks>
    [Collection("guild raids")]
    public class GuildTests
    {
        /// <summary>The capture's guild: emblem 165/8/16744448/9476018, id 42043, «Jondo», level 1.</summary>
        private static GuildStore.Guild Jondo() => new()
        {
            Id = 42043,
            Name = "Jondo",
            Level = 1,
            EmblemSymbol = 165,
            EmblemSymbolColor = 8,
            EmblemBackground = 16744448,
            EmblemSymbolRgb = 9476018,
            FoundedUtc = "2026-08-12T20:53:02.187515342Z",
        };

        private static string Hex(byte[] bytes) => string.Concat(bytes.Select(b => b.ToString("x2")));

        [Theory]
        [InlineData("Jondo")]
        [InlineData("Les BG")]
        [InlineData("L'été-2")]
        [InlineData("ABC")]
        public void Guild_names_accepted_by_the_command_are_valid(string name)
        {
            Assert.True(GuildHandler.IsValidGuildName(name));
            Assert.Equal(1575, GuildHandler.GuildalogemTemplate);
        }

        [Theory]
        [InlineData("")]
        [InlineData("AB")]
        [InlineData("Nom!")]
        [InlineData("1234567890123456789012345678901")]
        public void Guild_names_rejected_by_the_command_are_invalid(string name)
        {
            Assert.False(GuildHandler.IsValidGuildName(name));
        }

        /// <summary>
        /// «You belong to this guild» (jgw) just as it came out on creating «Jondo»: position 1 and the
        /// guild block with its emblem.
        /// </summary>
        [Fact]
        public void The_guild_you_belong_to_is_the_capture()
        {
            Assert.Equal("10011a200a111a0f08a5011008188080fe0728b2afc20410bbc8021a054a6f6e646f2001",
                         Hex(Payload(new Game.GuildJoinedEvent(1, GuildStateMessages.Information(Jondo())))));
        }

        /// <summary>
        /// The window header (jhh) of a freshly created guild: the founding date, the level 1, the
        /// 50 experience level 2 starts at and the only member there is.
        /// </summary>
        [Fact]
        public void The_guild_header_uses_the_founding_date_level_and_member_count()
        {
            var header = GuildStateMessages.Header(Jondo(), memberCount: 1, hallId: null);
            Assert.Equal("2026-08-12T20:53:02.187515342Z", header.CreationDate);
            Assert.Equal(1, header.Level);
            Assert.Equal(1, header.MembersCount);
            Assert.Equal(50, header.ExpLevelNextFloor);
            Assert.Null(header.HallId);
        }

        /// <summary>
        /// And with guild kamas: the capture's header after a contribution, "f3 1, f7 10, f9 50, f10 2".
        /// </summary>
        [Fact]
        public void The_guild_header_carries_the_guild_kamas()
        {
            var guild = Jondo();
            guild.GuildKamas = 10;
            var header = GuildStateMessages.Header(guild, memberCount: 2, hallId: null);
            Assert.Equal(10, header.GuildKamas);
            Assert.Equal(2, header.MembersCount);
        }

        /// <summary>
        /// A level 4 guild's experience bar, as the capture of leaving a guild shows it: the level
        /// starting at 150, 181 gathered, the next level at 210.
        /// </summary>
        [Fact]
        public void The_guild_header_carries_the_experience_bar()
        {
            var guild = Jondo();
            guild.Level = 4;
            guild.Experience = 181;
            var header = GuildStateMessages.Header(guild, memberCount: 16, hallId: null);
            Assert.Equal(150, header.ExpLevelFloor);
            Assert.Equal(181, header.Experience);
            Assert.Equal(210, header.ExpLevelNextFloor);
            Assert.Equal(0, header.GuildKamas);
        }

        /// <summary>The guild levels' curve, where the captures meet it and at its ends.</summary>
        [Fact]
        public void The_guild_levels_follow_the_curve()
        {
            Assert.Equal(0, GuildLevels.FloorOf(1));
            Assert.Equal(50, GuildLevels.NextFloorOf(1));
            Assert.Equal(340, GuildLevels.FloorOf(7));
            Assert.Equal(410, GuildLevels.NextFloorOf(7));
            Assert.Equal(4, GuildLevels.LevelFor(181));
            Assert.Equal(1, GuildLevels.LevelFor(49));
            Assert.Equal(2, GuildLevels.LevelFor(50));
            Assert.Equal(20, GuildLevels.LevelFor(5000));
            Assert.Equal(1890, GuildLevels.NextFloorOf(20));
        }

        /// <summary>The four default ranks, the server's founding policy.</summary>
        [Fact]
        public void The_default_ranks_keep_the_founding_policy()
        {
            var ranks = GuildRankMessages.Snapshot(GuildStore.DefaultRanks(0)).Ranks;
            Assert.Equal(new[] { 1, 2, 3, 4 }, ranks.Select(rank => rank.Id));
            Assert.Equal(new[] { 116, 115, 114, 117 }, ranks.Select(rank => rank.OrderAndGfx!.GfxId));
            Assert.Equal(new[] { 0, 1, 2, 3 }, ranks.Select(rank => rank.OrderAndGfx!.Order));
            Assert.Equal(new[] { false, true, true, false }, ranks.Select(rank => rank.PrivateInformation!.Modifiable));
            Assert.Equal(new[] { "guild.rank.1.name", "guild.rank.2.name", "guild.rank.3.name", "guild.rank.4.name" },
                ranks.Select(rank => rank.Name));
            Assert.Empty(ranks[2].PrivateInformation!.Rights);
            Assert.Empty(ranks[3].PrivateInformation!.Rights);
        }

        /// <summary>
        /// The guild seen from the map (jhe) carries the same block as the jgw, the position and the
        /// constant ending that appears in all the «Jondo» captures.
        /// </summary>
        [Fact]
        public void The_guild_of_an_actor_carries_the_same_block()
        {
            byte[] jhe = Payload(new Game.GuildMembershipEvent(GuildStateMessages.Information(Jondo()), 1, 10, 1791));
            byte[] jgw = Payload(new Game.GuildJoinedEvent(1, GuildStateMessages.Information(Jondo())));

            // The jgw's guild block goes in its f3 and the jhe's in its f1: the same bytes.
            string bloque = "0a111a0f08a5011008188080fe0728b2afc20410bbc8021a054a6f6e646f2001";
            Assert.Contains(bloque, Hex(jhe));
            Assert.Contains(bloque, Hex(jgw));
            Assert.Equal("0a200a111a0f08a5011008188080fe0728b2afc20410bbc8021a054a6f6e646f2001" +
                         "1001180a20ff0d", Hex(jhe));
        }

        /// <summary>
        /// «You are invited to a guild» (jiq), byte for byte against the capture of receiving an
        /// invitation to the guild «Guild-A» from «Leader».
        /// </summary>
        [Fact]
        public void The_invitation_is_the_capture()
        {
            var invitingGuild = new GuildStore.Guild
            {
                Id = 6846, Name = "Guild-A", Level = 5,
                EmblemSymbol = 334, EmblemSymbolColor = 34,
                EmblemBackground = 16511237, EmblemSymbolRgb = 2140438,
            };

            Assert.Equal("0a210a111a0f08ce0210221885e2ef072896d2820110be351a074775696c642d41200512064c6561646572",
                         Hex(Payload(new Game.GuildInvitedEvent(GuildStateMessages.Information(invitingGuild), "Leader"))));
        }

        /// <summary>
        /// The shop (jkh) of a four-account guild: the five oracles at 80, 80, 800, 200
        /// and 80, which is each one's price times the four. Byte for byte.
        /// </summary>
        [Fact]
        public void The_shop_is_the_capture()
        {
            Assert.Equal("12400804120a08011206085012021a00120a08021206085012021a00120b0803120708a00612021a00" +
                         "120b0804120708c80112021a00120a08051206085012021a00",
                         Hex(Payload(GuildShopMessages.List(accounts: 4))));
        }

        /// <summary>
        /// And that of the single-account guild, which is where the bare prices are read: 20, 20,
        /// 200, 50 and 20.
        /// </summary>
        [Fact]
        public void The_shop_of_a_one_account_guild_carries_the_bare_prices()
        {
            Assert.Equal("123f0801120a08011206081412021a00120a08021206081412021a00120b0803120708c8011" +
                         "2021a00120a08041206083212021a00120a08051206081412021a00",
                         Hex(Payload(GuildShopMessages.List(accounts: 1))));
            Assert.Equal(20, GuildOracles.PriceFor(1, 1));
            Assert.Equal(200, GuildOracles.PriceFor(3, 1));
            Assert.Equal(50, GuildOracles.PriceFor(4, 1));
            Assert.Equal(800, GuildOracles.PriceFor(3, 4));
        }

        /// <summary>
        /// What is left to activate (jkv) and the purchase acknowledgement: the purchase of oracle 1 with its
        /// one-day deadline, byte for byte against the capture.
        /// </summary>
        [Fact]
        public void The_pending_oracle_is_the_capture()
        {
            Assert.Equal("0a24122208051a1e323032362d30392d30325432333a31333a30372e3437393237363538335a1001",
                         Hex(Payload(GuildShopMessages.Pending(1, "2026-09-02T23:13:07.479276583Z"))));
#if !JONDO_MODERN_PROTOCOL
            Assert.Equal("0801", Hex(Payload(new Game.GuildShopBuyBoostEvent(true))));
            Assert.Empty(Payload(new Game.GuildShopBuyBoostEvent(false)));
#endif
            Assert.Equal("089204", Hex(Payload(new Game.GuildKamasUpdatedEvent(530))));
        }

        /// <summary>
        /// The oracle's alteration and how long it has: the whole lzs, against the capture, is in
        /// AlterationTests.The_oracle_is_set_as_captured.
        /// </summary>
        [Fact]
        public void The_oracle_puts_its_alteration_for_two_hours()
        {
            Assert.Equal(859, GuildOracles.Of(1).Alteration);
            Assert.Equal(2, GuildOracles.HoursActive);
            Assert.Equal(24, GuildOracles.HoursToActivate);

            // Its two hours are its own data's: 2833, 120 minutes.
            var oracle = AlterationCatalogue.Of(859);
            if (oracle != null)
                Assert.Equal(GuildOracles.HoursActive * 60L, oracle.Effects.Single(e => e.Effect == AlterationCatalogue.Expiry).Value);
        }

        /// <summary>The contribution (jle): ten thousand kamas and the three left, from the capture.</summary>
        [Fact]
        public void The_contribution_is_the_capture()
        {
            Assert.Equal("08904e1003", Hex(Payload(new Game.GuildContributionResultEvent(10000, 3))));
            Assert.Equal(10000, GuildStore.ContributionKamas);
            Assert.Equal(10, GuildStore.ContributionGuildKamas);
        }

        /// <summary>
        /// Contributions are counted per week and the week starts at the weekly reset the
        /// captures measure, Tuesday 05:00 UTC.
        /// </summary>
        [Fact]
        public void The_week_starts_on_tuesday()
        {
            Assert.Equal("2026-09-15", GuildStore.WeekOf(new DateTimeOffset(2026, 9, 17, 10, 0, 0, TimeSpan.Zero)));
            Assert.Equal("2026-09-15", GuildStore.WeekOf(new DateTimeOffset(2026, 9, 15, 5, 0, 0, TimeSpan.Zero)));
            Assert.Equal("2026-09-08", GuildStore.WeekOf(new DateTimeOffset(2026, 9, 15, 4, 59, 0, TimeSpan.Zero)));
            Assert.Equal("2026-09-08", GuildStore.WeekOf(new DateTimeOffset(2026, 9, 14, 23, 0, 0, TimeSpan.Zero)));
        }

        /// <summary>A guild is full at 350 members, the «/350» the directory and the card show.</summary>
        [Fact]
        public async System.Threading.Tasks.Task A_guild_is_full_at_three_hundred_and_fifty_and_refuses_in_the_recruiters_language()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                var guild = GuildStore.Create(7_400_000, "Pleine", 165, 8, 16744448, 9476018);
                for (int i = 1; i < GuildStore.MaxMembers - 1; i++) GuildStore.Join(7_400_000 + i, guild.Id);
                Assert.False(GuildStore.IsFull(guild.Id));

                GuildStore.Join(7_400_000 + GuildStore.MaxMembers - 1, guild.Id);
                Assert.Equal(GuildStore.MaxMembers, GuildStore.Members(guild.Id).Count);
                Assert.True(GuildStore.IsFull(guild.Id));

                await using var recruiter = await ClientPipe.OpenAsync(7_400_000, 7_400_000, 91700008);
                await using var target = await ClientPipe.OpenAsync(7_401_000, 7_401_000, 91700009);
                recruiter.Session.State.Language = "en";
                target.Session.State.Language = "fr";
                using var context = SessionContext.Push(target.Session);
                await GuildHandler.InviteFromClientAsync(recruiter.Session, new(target.Session.CharacterId));
                Assert.Same(target.Session, SessionContext.Actual);
                var refusal = await recruiter.NextEvent<Game.TextInformationEvent>();
                Assert.Equal("<color=#FF0000><b>Your guild is full, you cannot accept new members.</b></color>",
                    Assert.Single(refusal.Parameters));
                await target.Quiet();
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// The store, over a pass-through base: creating leaves the founder inside with rank 1, the
        /// guild is read by his character and leaving takes him out.
        /// </summary>
        [Fact]
        public void A_guild_survives_being_written_and_read_back()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                Assert.Null(GuildStore.GuildOf(7001));

                var guild = GuildStore.Create(7001, "Jondo", 165, 8, 16744448, 9476018);
                Assert.True(guild.Id > 0);
                Assert.Equal(1, guild.Level);

                var read = GuildStore.GuildOf(7001);
                Assert.NotNull(read);
                Assert.Equal("Jondo", read.Name);
                Assert.Equal(165, read.EmblemSymbol);
                Assert.Equal(9476018, read.EmblemSymbolRgb);
                Assert.Equal(1, GuildStore.RankOf(7001));

                var member = Assert.Single(GuildStore.Members(guild.Id));
                Assert.Equal(7001, member.CharacterId);
                Assert.Equal(1, member.Rank);

                var departure = GuildStore.Leave(7001);
                Assert.Equal(guild.Id, departure.Guild.Id);
                Assert.Null(GuildStore.GuildOf(7001));
                Assert.Equal(0, GuildStore.RankOf(7001));
                Assert.Empty(GuildStore.Members(guild.Id));
                // The last one out takes the guild with him.
                Assert.True(departure.Dissolved);
                Assert.Null(GuildStore.ById(guild.Id));
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// A leader leaving hands the guild to the best rank by the ranks' order, then the longest
        /// there: nobody took it, and a guild lost its leader for good.
        /// </summary>
        [Fact]
        public void A_leaving_leader_hands_the_guild_on()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                var guild = GuildStore.Create(7201, "Relève", 165, 8, 16744448, 9476018);
                GuildStore.Join(7202, guild.Id, GuildStore.RankNewcomer);
                GuildStore.Join(7203, guild.Id, 2);
                GuildStore.Join(7204, guild.Id, 2);

                var departure = GuildStore.Leave(7201);
                Assert.False(departure.Dissolved);
                Assert.Equal(7203, departure.NewLeader);
                Assert.Equal(GuildStore.RankLeader, GuildStore.RankOf(7203));
                Assert.Single(GuildStore.Members(guild.Id), m => m.Rank == GuildStore.RankLeader);
                Assert.NotNull(GuildStore.ById(guild.Id));

                // Somebody else than the leader leaving changes nobody's rank.
                Assert.Equal(0, GuildStore.Leave(7202).NewLeader);
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// A guild dissolved goes with everything that is its -- ranks, applications, chest -- and
        /// its applicants are named; another guild's chest and shared houses are left alone, and so
        /// are the houses' rows. An empty guild found at startup is dissolved.
        /// </summary>
        [Fact]
        public void A_dissolved_guild_takes_what_is_its_and_nothing_else()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                var gone = GuildStore.Create(7301, "Partie", 165, 8, 16744448, 9476018);
                var kept = GuildStore.Create(7302, "Restée", 165, 8, 16744448, 9476018);
                GuildStore.Apply(7303, gone.Id, "hello");
                using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file}"))
                {
                    conexion.Open();
                    var setup = conexion.CreateCommand();
                    setup.CommandText = $@"
                        CREATE TABLE {StorageStacks.SharedTable} (Storage TEXT, Uid INTEGER, Gid INTEGER, Quantity INTEGER, Effects TEXT);
                        INSERT INTO {StorageStacks.SharedTable} VALUES ('guild:{gone.Id}:1', 1, 289, 3, ''), ('guild:{kept.Id}:1', 2, 289, 5, '');
                        CREATE TABLE Houses (MapId INTEGER, AccountId INTEGER, GuildId INTEGER, GuildRights INTEGER);
                        INSERT INTO Houses VALUES (1, 10, {gone.Id}, 7), (2, 11, {kept.Id}, 7);";
                    setup.ExecuteNonQuery();
                }

                var departure = GuildStore.Leave(7301);
                Assert.True(departure.Dissolved);
                Assert.Equal(new long[] { 7303 }, departure.Applicants);
                Assert.Null(GuildStore.ById(gone.Id));
                Assert.Empty(GuildStore.Applications(gone.Id));
                Assert.NotNull(GuildStore.ById(kept.Id));

                using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file}"))
                {
                    conexion.Open();
                    long Scalar(string sql) { var c = conexion.CreateCommand(); c.CommandText = sql; return (long)c.ExecuteScalar(); }
                    Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM {StorageStacks.SharedTable} WHERE Storage = 'guild:{gone.Id}:1';"));
                    Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM {StorageStacks.SharedTable} WHERE Storage = 'guild:{kept.Id}:1';"));
                    Assert.Equal(2, Scalar("SELECT COUNT(*) FROM Houses;"));
                    Assert.Equal(0, Scalar($"SELECT COUNT(*) FROM Houses WHERE GuildId = {gone.Id};"));
                    Assert.Equal(1, Scalar($"SELECT COUNT(*) FROM Houses WHERE GuildId = {kept.Id};"));

                    // An empty guild left from before: dissolved at startup.
                    var empty = conexion.CreateCommand();
                    empty.CommandText = $"DELETE FROM GuildMembers WHERE GuildId = {kept.Id};";
                    empty.ExecuteNonQuery();
                }
                Assert.Equal(1, GuildStore.DissolveEmpty());
                Assert.Null(GuildStore.ById(kept.Id));
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// An accepted application puts the candidate in at rank 4 -the one carried in the capture by whoever
        /// joined that way- and takes the application away with it.
        /// </summary>
        [Fact]
        public void An_application_accepted_puts_the_newcomer_in_at_the_bottom_rank()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                var guild = GuildStore.Create(7001, "Jondo", 165, 8, 16744448, 9476018);

                GuildStore.Apply(7002, guild.Id, "Hello, may I join the guild");
                var application = Assert.Single(GuildStore.Applications(guild.Id));
                Assert.Equal(7002, application.CharacterId);
                Assert.Equal("Hello, may I join the guild", application.Message);
                Assert.NotNull(GuildStore.ApplicationOf(guild.Id, 7002));

                GuildStore.Join(7002, guild.Id);
                Assert.Equal(GuildStore.RankNewcomer, GuildStore.RankOf(7002));
                Assert.Equal(4, GuildStore.RankNewcomer);
                Assert.Equal(2, GuildStore.Members(guild.Id).Count);
                Assert.Empty(GuildStore.Applications(guild.Id));
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Contributing raises the guild's kamas ten at a time and runs out at five per
        /// week; with them an oracle is bought, which deducts them and leaves a deadline to
        /// activate it.
        /// </summary>
        [Fact]
        public void Contributions_feed_the_guild_kamas_and_the_shop_spends_them()
        {
            string file = Path.Combine(Path.GetTempPath(), $"jondo-guild-{Guid.NewGuid():N}.db");
            GuildStore.ConnectionStringOverride = $"Data Source={file}";
            try
            {
                var guild = GuildStore.Create(7001, "Jondo", 165, 8, 16744448, 9476018);
                Assert.Equal(0, GuildStore.GuildOf(7001).GuildKamas);
                Assert.Equal(5, GuildStore.ContributionsLeft(7001));

                Assert.Equal(4, GuildStore.Contribute(7001, guild.Id));
                Assert.Equal(10, GuildStore.GuildOf(7001).GuildKamas);
                for (int i = 0; i < 4; i++) GuildStore.Contribute(7001, guild.Id);
                Assert.Equal(50, GuildStore.GuildOf(7001).GuildKamas);
                Assert.Equal(0, GuildStore.ContributionsLeft(7001));
                Assert.Equal(-1, GuildStore.Contribute(7001, guild.Id));   // the sixth does not go in
                Assert.Equal(50, GuildStore.GuildOf(7001).GuildKamas);

                // The divine one costs 200 per account: with 50 it does not reach and nothing is touched.
                Assert.False(GuildStore.SpendGuildKamas(guild.Id, GuildOracles.PriceFor(3, 1)));
                Assert.Equal(50, GuildStore.GuildOf(7001).GuildKamas);

                // The knowledge one does: 20, and 30 are left.
                Assert.True(GuildStore.SpendGuildKamas(guild.Id, GuildOracles.PriceFor(1, 1)));
                Assert.Equal(30, GuildStore.GuildOf(7001).GuildKamas);

                var deadline = DateTimeOffset.UtcNow.AddHours(GuildOracles.HoursToActivate);
                GuildStore.BuyOracle(guild.Id, 1, deadline);
                Assert.NotNull(GuildStore.OracleDeadline(guild.Id, 1));
                Assert.Null(GuildStore.OracleDeadline(guild.Id, 2));
            }
            finally
            {
                GuildStore.ConnectionStringOverride = null;
                TestDatabases.ReleasePool(file);
                try { File.Delete(file); } catch (IOException) { }
            }
        }
    }
}
