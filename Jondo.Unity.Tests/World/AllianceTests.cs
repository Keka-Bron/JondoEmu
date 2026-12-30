using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using static Jondo.Unity.Protocol.Game.SocialGroupOperationResult;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Alliances: the frames against the one capture that has one, "entrar en alianza y salir de
    /// alianza" -- a character joining «E X A M P L E» and leaving it --, and the store underneath.
    /// </summary>
    /// <remarks>
    /// The store points at a temp database for the whole class; its tests share one collection
    /// so no other alliance test moves that pointer under them.
    /// </remarks>
    [Collection("alliances")]
    public class AllianceTests : IDisposable
    {
        private readonly string _file;

        public AllianceTests()
        {
            _file = Path.Combine(Path.GetTempPath(), $"jondo-alianza-{Guid.NewGuid():N}.db");
            AllianceStore.ConnectionStringOverride = $"Data Source={_file}";
        }

        public void Dispose()
        {
            AllianceStore.ConnectionStringOverride = null;
            TestDatabases.ReleasePool(_file);
            try { File.Delete(_file); } catch (IOException) { }
        }

        /// <summary>«E X A M P L E» as the capture shows it.</summary>
        private static readonly AllianceStore.Alliance SampleAlliance = new()
        {
            Uuid = "00000000-0000-4000-8000-000000000004",
            Name = "E X A M P L E",
            Tag = "EXA",
            EmblemSymbol = 408,
            EmblemSymbolColor = 27,
            EmblemBackground = 3116544,
            EmblemSymbolRgb = 15859463,
            CreatedUtcS = 1774821557,
        };

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        internal static byte[] Payload(GameEvent message)
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            return codec.ReadEnvelope(codec.Encode(new(message))).Content.Value.ToByteArray();
        }

        // ─── The frames, byte for byte against the capture ───────────────────────

        /// <summary>Joining (mca) and belonging (mbz) carry the alliance block exactly as the real server does.</summary>
        [Fact]
        public void Joining_and_belonging_match_the_capture()
        {
            const string block = "120f089803101b18809cbe012887fec7071a0d4520582041204d2050204c20452224" +
                                 "30303030303030302d303030302d343030302d383030302d3030303030303030303030342a03455841";
            var identity = MapActorMessages.Alliance(SampleAlliance);
            Assert.Equal(Hex("0804124b" + block), Payload(new AllianceJoinedEvent(4, identity)));
            Assert.Equal(Hex("10041a4b" + block), Payload(new AllianceMembershipEvent(4, identity)));
        }

        /// <summary>The four ranks of «E X A M P L E»; the byte fixture lives in the protocol suite.</summary>
        [Fact]
        public void Rank_snapshots_keep_custom_names_rights_icons_and_order()
        {
            var ranks = new List<AllianceStore.Rank>
            {
                new() { Id = 1, Name = "Rank Number 01", Icon = 116, Order = 0,
                        Rights = new() { 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 21 } },
                new() { Id = 2, Name = "Rank Number 02", Flag = true, Icon = 23, Order = 1,
                        Rights = new() { 1, 2, 3, 4, 6, 7, 8, 9, 10, 12, 13, 15, 16, 17, 18, 21 } },
                new() { Id = 3, Name = "Rank Number 003", Flag = true, Icon = 45, Order = 2,
                        Rights = new() { 18, 9, 10, 12 } },
                new() { Id = 4, Name = "Rank No 4", Icon = 117, Order = 3 },
            };

            var snapshot = AllianceRankMessages.Snapshot(ranks).Ranks;
            Assert.Equal(new[] { 1, 2, 3, 4 }, snapshot.Select(rank => rank.Id));
            Assert.Equal(new[] { "Rank Number 01", "Rank Number 02", "Rank Number 003", "Rank No 4" }, snapshot.Select(rank => rank.Name));
            Assert.Equal(new[] { 116, 23, 45, 117 }, snapshot.Select(rank => rank.OrderAndGfx!.GfxId));
            Assert.Equal(new[] { 0, 1, 2, 3 }, snapshot.Select(rank => rank.OrderAndGfx!.Order));
            Assert.Equal(new[] { false, true, true, false }, snapshot.Select(rank => rank.PrivateInformation!.Modifiable));
            Assert.Equal(new[] { 18, 9, 10, 12 }, snapshot[2].PrivateInformation!.Rights);
            Assert.Empty(snapshot[3].PrivateInformation!.Rights);
        }

        /// <summary>The alliance message and the bulletin on joining: only the alliance's founding date.</summary>
        [Fact]
        public void Joining_notices_keep_the_founding_date_without_an_author()
        {
            var snapshot = Assert.IsType<Jondo.Unity.Protocol.Game.AllianceMotdEvent>(
                AllianceNoticeMessages.Snapshot(AllianceStore.NoticeMessage, new("", 1774821557, "", 0)));
            Assert.Equal(new Jondo.Unity.Protocol.Game.SocialNoticeInformation("", 1774821557, "", 0), snapshot.MotdInfo);
            Assert.Equal(Hex("0862"), Payload(new EmoteAddedEvent(AllianceProtocol.BannerEmote)));
        }

        /// <summary>
        /// The sheet (mcx): the alliance with its card -- the recruitment card, the founding date and
        /// the 46 members --, then a line per member. Check the captured identity and the reviewed member projection.
        /// </summary>
        [Fact]
        public void The_sheet_matches_the_capture()
        {
            var profile = new AllianceStore.Profile
            {
                Recruitment = 1, MinLevel = 200, Description = "EXAMPLE = MOTTO", Title = "EXAMPLE",
                WhenMs = 1774821658515,
                Tags = new() { 4, 5, 7, 8, 9, 10, 11, 17, 19, 20, 21, 22, 23, 24, 25, 26 },
                Languages = new() { 8, 7, 0, 4, 5, 9, 3, 6, 2, 1 },
            };
            var card = AllianceProtocol.CardInformation(SampleAlliance, profile, "Lead-Name", 46, 0, 0);
            var rows = new[]
            {
                new AllianceProtocol.MemberRow(
                    new AllianceStore.Member { CharacterId = 120000000016, Rank = 4, JoinedUtcMs = 1779463581262 },
                    "Member-One", 290, 60000004, 14, 1, false),
                new AllianceProtocol.MemberRow(
                    new AllianceStore.Member { CharacterId = 140000000015, Rank = 4, JoinedUtcMs = 1782776697319 },
                    "Second-Mate", 224, 60000005, 9, 0, false),
            };

            var captured = ProtoMessage.Parse(Hex(
                "1acf01120f089803101b18809cbe012887fec7071a0d4520582041204d2050204c2045222430303030303030302d303030302d343030302d383030302d3030303030303030303030342a034558413281010a770a094c6561642d4e616d65100120c8012a0f4558414d504c45203d204d4f54544f321004050708090a0b11131415161718191a4a074558414d504c4550939ff5dcd3335801622430303030303030302d303030302d343030302d383030302d3030303030303030303030346a0a0807000405090306020110b5c1a6ce06282e" +
                "224910ffffffffffffffffff011a3c0a33120a4d656d6265722d4f6e6518a2022a2208e50e100420cedcad82e53328ffffffffffffffffff01300e4200480150848ece1c1090e0ba84bf03" +
                "224810ffffffffffffffffff011a3b0a32120b5365636f6e642d4d61746518e0012a2008f705100420e7a396aef13328ffffffffffffffffff013009420050858ece1c108ff099c58904"));
            var sheet = ProtoMessage.Parse(Payload(new AllianceInsiderInformationEvent([], [], card,
                rows.Select(AllianceProtocol.MemberInformation).ToArray())));
            Assert.Equal(captured.Fields[0].BytesValue, sheet.Fields[0].BytesValue);
            Assert.Equal(3, sheet.Fields.Count);
            for (int i = 0; i < rows.Length; i++)
            {
                var previous = ProtoMessage.Parse(captured.Fields[i + 1].BytesValue);
                var line = ProtoMessage.Parse(sheet.Fields[i + 1].BytesValue);
                Assert.Equal(previous.Fields[0].VarIntValue, line.Fields[0].VarIntValue);
                Assert.Equal(rows[i].AccountId, Detail(rows[i], 4));
                Assert.Equal(rows[i].Member.JoinedUtcMs, Detail(rows[i], 10));
                Assert.Null(Detail(rows[i], 5));
            }
        }

        /// <summary>The requests are read where the capture writes them: the uuid in mac, the character in mcc.</summary>
        [Fact]
        public void The_opcodes_are_the_captures()
        {
            Assert.Equal("mac", Op.Mac);
            Assert.Equal("mcc", Op.Mcc);
            Assert.Equal("mde", Op.Mde);
            Assert.Equal("mcx", Op.Mcx);
            Assert.Equal("mbt", Op.Mbt);
            Assert.Equal("mcw", Op.Mcw);
            Assert.Equal("mdk", Op.Mdk);
        }

        /// <summary>The temple's blue door is where the capture pressed it: 481519, cell 186 of 115083777.</summary>
        [Fact]
        public void The_temple_door_is_where_the_capture_pressed_it()
        {
            Assert.Equal(184, AllianceHandler.TempleDoorSkill);
            if (!File.Exists(Paths.InteractiveElementsJson)) return;

            using var doc = JsonDocument.Parse(File.ReadAllText(Paths.InteractiveElementsJson));
            var door = doc.RootElement.GetProperty(AllianceHandler.TempleMap.ToString()).EnumerateArray()
                .Single(e => e.GetProperty("e").GetInt32() == AllianceHandler.TempleDoor);
            Assert.Equal(186, door.GetProperty("c").GetInt32());
        }

        // ─── The store ───────────────────────────────────────────────────────────

        /// <summary>
        /// A founded alliance has its founder as leader with every right, and the four ranks of the
        /// client's data in its own words.
        /// </summary>
        [Fact]
        public void Founding_makes_the_founder_its_leader()
        {
            var alliance = AllianceStore.Create(8101, "Jondo Unidos", "JON", 408, 27, 3116544, 0, 15859463);

            Assert.Equal(alliance.Id, AllianceStore.AllianceOf(8101)?.Id);
            Assert.Equal(AllianceStore.RankLeader, AllianceStore.RankOf(8101));
            Assert.True(Guid.TryParse(alliance.Uuid, out _));
            Assert.Equal(alliance.Id, AllianceStore.ByUuid(alliance.Uuid)?.Id);
            Assert.Equal(alliance.Id, AllianceStore.ByName("jondo unidos")?.Id);
            Assert.Equal(alliance.Id, AllianceStore.ByTag("jon")?.Id);
            Assert.Equal(alliance.Id, AllianceStore.ByTag("ЈОN")?.Id);     // two letters of another alphabet

            var council = AllianceStore.Create(8199, "Совет", "СОВ", 408, 27, 3116544, 0, 15859463);
            Assert.Equal(council.Id, AllianceStore.ByName("СОВЕТ")?.Id);
            Assert.Equal(council.Id, AllianceStore.ByTag("сов")?.Id);

            var ranks = AllianceStore.Ranks(alliance.Id);
            Assert.Equal(new[] { 1, 2, 3, 4 }, ranks.Select(r => r.Id));
            Assert.Equal(new[] { 116, 115, 114, 117 }, ranks.Select(r => r.Icon));
            Assert.Equal("alliance.rank.1.name", ranks[0].Name);
            Assert.Equal("alliance.rank.4.name", ranks[3].Name);
            if (AllianceData.Rights.Count > 0)
            {
                Assert.Equal(AllianceData.Rights.Count, ranks[0].Rights.Count);
                Assert.Empty(ranks[3].Rights);
            }
            Assert.True(AllianceStore.HasRight(8101, AllianceData.Expel));
        }

        /// <summary>
        /// Joining comes in as «Bisoño», without rights. A leader who leaves hands the alliance on to
        /// the next in line; the last one out dissolves it.
        /// </summary>
        [Fact]
        public void Leaving_hands_on_the_lead_and_the_last_one_dissolves_it()
        {
            var alliance = AllianceStore.Create(8201, "Los Del Templo", "TEM", 1, 2, 3, 0, 4);
            AllianceStore.Join(8202, alliance.Id);
            Assert.Equal(AllianceStore.RankNewcomer, AllianceStore.RankOf(8202));
            Assert.False(AllianceStore.HasRight(8202, AllianceData.Expel));

            var departure = AllianceStore.Leave(8201);
            Assert.False(departure.Dissolved);
            Assert.Equal(8202, departure.NewLeader);
            Assert.Equal(AllianceStore.RankLeader, AllianceStore.RankOf(8202));

            departure = AllianceStore.Leave(8202);
            Assert.True(departure.Dissolved);
            Assert.Null(AllianceStore.ByUuid(alliance.Uuid));
            Assert.Null(AllianceStore.Leave(8202));
        }

        // ─── Founding's rules ────────────────────────────────────────────────────

        [Theory]
        [InlineData("E X A M P L E", true)]
        [InlineData("Jondo Unidos", true)]
        [InlineData("L'Alliance", true)]
        [InlineData("Ab", false)]
        [InlineData("-Jondo", false)]
        [InlineData("Jon--do", false)]
        [InlineData("Jooondo", false)]
        [InlineData("Jondo2", false)]
        public void The_name_follows_the_editors_rules(string name, bool valid)
            => Assert.Equal(valid, AllianceHandler.IsValidName(name));

        [Theory]
        [InlineData("EXA", true)]
        [InlineData("BLOOD", true)]
        [InlineData("AB", false)]
        [InlineData("SIXSIX", false)]
        [InlineData("AB1", false)]
        public void The_tag_is_three_to_five_letters(string tag, bool valid)
            => Assert.Equal(valid, AllianceHandler.IsValidTag(tag));

        /// <summary>
        /// Founding answers what the editor knows how to say, before it touches the bag: a member
        /// already in an alliance, a bad name or tag, a name or tag already taken.
        /// </summary>
        [Fact]
        public async Task Founding_refuses_what_the_editor_says_it_refuses()
        {
            AllianceStore.Create(8301, "Ya Existe", "YAE", 1, 2, 3, 0, 4);

            var session = GameSession.SinSocket();
            Task<SocialGroupOperationResult> Found(string name, string tag)
                => AllianceHandler.FoundAsync(session, new(new(1, 2, 3, 4), name, tag));
            session.State.CharacterId = 8301;
            Assert.Equal(SocialGroupErrorAlreadyInGroup, await Found("Otra Mas", "OTR"));
            session.State.CharacterId = 8302;
            Assert.Equal(SocialGroupErrorNameInvalid, await Found("X", "OTR"));
            Assert.Equal(SocialGroupErrorTagInvalid, await Found("Otra Mas", "O"));
            Assert.Equal(SocialGroupErrorNameAlreadyExists, await Found("ya existe", "OTR"));
            Assert.Equal(SocialGroupErrorTagAlreadyExists, await Found("Otra Mas", "yae"));
        }

        // ─── The map ─────────────────────────────────────────────────────────────

        /// <summary>
        /// The actor of whoever has an alliance carries it as an option f5 { f5 { f2 alliance } },
        /// as the jsn of the capture redraws the character on joining; one without carries none.
        /// </summary>
        [Fact]
        public void An_allied_actor_carries_its_alliance()
        {
            var alliance = AllianceStore.Create(8401, "Jondo Unidos", "JON", 408, 27, 3116544, 0, 15859463);
            var member = new DbCharacter { Id = 8401, Name = "Member-Three", Level = 200, Breed = 2 };
            var loner = new DbCharacter { Id = 8402, Name = "Solo", Level = 200, Breed = 2 };

            var option = AllianceOption(MapActorMessages.Player(member, 341, 5, 60000001));
            Assert.NotNull(option);
            var identity = option!.AllianceInformation;
            Assert.Equal("Jondo Unidos", identity.Name);
            Assert.Equal("JON", identity.Tag);
            Assert.Equal(alliance.Uuid, identity.Uid);
            // The typed map policy uses reviewed emblem meanings and omits the
            // indeterminate legacy tag 4, rather than reproducing that raw block.
            Assert.Equal(new SocialEmblem(408, 27, 3116544, 15859463), identity.Emblem);
            Assert.Null(identity.CardInformation);
            Assert.Null(AllianceOption(MapActorMessages.Player(loner, 341, 5, 60000001)));
        }

        /// <summary>
        /// A connected member is in the world, the details' f3 = 1, which is what the members tab
        /// counts and lights green; a disconnected one carries none.
        /// </summary>
        [Fact]
        public void A_connected_member_is_in_the_world()
        {
            var member = new AllianceStore.Member { CharacterId = 8411, Rank = 1, JoinedUtcMs = 1791760506416 };
            Assert.Equal(1, Whereabouts(new AllianceProtocol.MemberRow(member, "Online", 200, 1, 9, 1, true)));
            Assert.Null(Whereabouts(new AllianceProtocol.MemberRow(member, "Offline", 200, 1, 9, 1, false)));
        }

        /// <summary>
        /// The line's f2 (AvaRoleId) is the member's conquests' role, the column «Rôle AvA»: -1,
        /// «---», for one who holds none, as all the capture's; it was -1 for everybody, a role
        /// taken or not.
        /// </summary>
        [Fact]
        public void A_member_s_line_carries_his_role()
        {
            var member = new AllianceStore.Member { CharacterId = 8412, Rank = 1, JoinedUtcMs = 1791760506416 };
            Assert.Equal(-1, RoleOf(new AllianceProtocol.MemberRow(member, "None", 200, 1, 9, 1, true)));
            Assert.Equal(KothRoles.Gravedigger,
                         RoleOf(new AllianceProtocol.MemberRow(member, "Gravedigger", 200, 1, 9, 1, true, KothRoles.Gravedigger)));
        }

        /// <summary>A member's line's f2, the role.</summary>
        private static int RoleOf(AllianceProtocol.MemberRow row)
            => (int)MemberLine(row).Fields.Single(f => f.FieldNumber == 2).VarIntValue;

        private static ProtoMessage MemberLine(AllianceProtocol.MemberRow row)
            => ProtoMessage.Parse(ProtoMessage.Parse(Payload(AllianceProtocol.MemberUpdate(row))).Fields.Single().BytesValue);

        /// <summary>The details' f3 of a member's line, or null.</summary>
        private static long? Whereabouts(AllianceProtocol.MemberRow row) => Detail(row, 3);

        /// <summary>One field of the details of a member's line, or null.</summary>
        private static long? Detail(AllianceProtocol.MemberRow row, int field)
        {
            var line = MemberLine(row);
            var person = ProtoMessage.Parse(line.Fields.Single(f => f.FieldNumber == 3).BytesValue);
            var entry = ProtoMessage.Parse(person.Fields.Single(f => f.FieldNumber == 1).BytesValue);
            var details = ProtoMessage.Parse(entry.Fields.Single(f => f.FieldNumber == 5).BytesValue);
            return details.Fields.FirstOrDefault(f => f.FieldNumber == field)?.VarIntValue;
        }

        /// <summary>
        /// The card (mcl) shows each member with his rank, the f6 of the person's oneof, its f4
        /// always there; the details (f5) of the members tab made the client throw.
        /// </summary>
        [Fact]
        public void The_card_shows_each_member_with_his_rank()
        {
            var leader = new AllianceProtocol.MemberRow(
                new AllianceStore.Member { CharacterId = 8412, Rank = 1, JoinedUtcMs = 1 }, "Leader", 200, 1, 9, 1, true);
            var rank = new AllianceStore.Rank { Id = 1, Name = "Jefe", Icon = 3, Order = 0 };

            foreach (var shownRank in new[] { rank, null })
            {
                var mcl = ProtoMessage.Parse(Payload(new AllianceFactsEvent(MapActorMessages.Alliance(SampleAlliance), 0,
                    [AllianceProtocol.CardMember(leader, shownRank)], [])));
                var person = ProtoMessage.Parse(mcl.Fields.Single(f => f.FieldNumber == 1).BytesValue);
                Assert.Equal(8412, person.Fields.Single(f => f.FieldNumber == 2).VarIntValue);
                var entry = ProtoMessage.Parse(person.Fields.Single(f => f.FieldNumber == 1).BytesValue);
                Assert.Equal("Leader", System.Text.Encoding.UTF8.GetString(entry.Fields.Single(f => f.FieldNumber == 2).BytesValue));
                Assert.DoesNotContain(entry.Fields, f => f.FieldNumber == 5);
                var ldt = ProtoMessage.Parse(entry.Fields.Single(f => f.FieldNumber == 6).BytesValue);
                Assert.Single(ldt.Fields, f => f.FieldNumber == 4);
                if (shownRank != null) Assert.Equal("Jefe", System.Text.Encoding.UTF8.GetString(ldt.Fields.Single(f => f.FieldNumber == 2).BytesValue));
            }
        }

        /// <summary>
        /// The card's numbers where the client reads them (Ghidra): in the lel, f3 the territories
        /// (the directory's «Territorios»), f4 the tax collectors and f5 the members; in the mcl, f2
        /// the subareas of its prisms (the card's «Prismas») and f4 its leader.
        /// </summary>
        [Fact]
        public void The_card_counts_where_the_client_reads_them()
        {
            var identity = AllianceProtocol.CardInformation(SampleAlliance, new AllianceStore.Profile(), "L", 3, 2, 1);
            var mcl = ProtoMessage.Parse(Payload(new AllianceFactsEvent(identity, 8412, [], [178, 179])));
            var block = ProtoMessage.Parse(mcl.Fields.Single(f => f.FieldNumber == 5).BytesValue);
            var card = ProtoMessage.Parse(block.Fields.Single(f => f.FieldNumber == 6).BytesValue);
            Assert.Equal(2, card.Fields.Single(f => f.FieldNumber == 3).VarIntValue);
            Assert.Equal(1, card.Fields.Single(f => f.FieldNumber == 4).VarIntValue);
            Assert.Equal(3, card.Fields.Single(f => f.FieldNumber == 5).VarIntValue);

            Assert.Equal(new byte[] { 0xB2, 0x01, 0xB3, 0x01 }, mcl.Fields.Single(f => f.FieldNumber == 2).BytesValue);
            Assert.Equal(8412, mcl.Fields.Single(f => f.FieldNumber == 4).VarIntValue);
        }

        /// <summary>
        /// The card's «Miembros» tab lists every member, by his rank's order: it showed the leader
        /// alone, and nobody when the leader's character was gone -- «Test Perco», whose leader was
        /// deleted, showed an empty tab. A member whose character is gone is left out.
        /// </summary>
        [Fact]
        public void The_card_lists_every_member_by_rank_and_leaves_out_the_gone()
        {
            var alliance = AllianceStore.Create(8420, "Test Perco", "SLEY", 408, 27, 3116544, 0, 15859463);
            AllianceStore.Join(8421, alliance.Id, rank: 4);
            AllianceStore.Join(8422, alliance.Id, rank: 2);

            AllianceProtocol.MemberRow? Row(AllianceStore.Member m)
                => new AllianceProtocol.MemberRow(m, $"Member {m.CharacterId}", 200, 1, 9, 1, false);

            var all = AllianceHandler.CardMembers(alliance.Id, Row);
            Assert.Equal(new long[] { 8420, 8422, 8421 }, all.Select(s => s.Row.Member.CharacterId));
            Assert.All(all, s => Assert.NotNull(s.Rank));

            // The leader's character gone: the others are still shown.
            var withoutLeader = AllianceHandler.CardMembers(alliance.Id, m => m.CharacterId == 8420 ? null : Row(m));
            Assert.Equal(new long[] { 8422, 8421 }, withoutLeader.Select(s => s.Row.Member.CharacterId));

            var mcl = ProtoMessage.Parse(Payload(new AllianceFactsEvent(MapActorMessages.Alliance(alliance), 0,
                withoutLeader.Select(s => AllianceProtocol.CardMember(s.Row, s.Rank)).ToArray(), [])));
            Assert.Equal(2, mcl.Fields.Count(f => f.FieldNumber == 1));
        }

        /// <summary>
        /// A leader leaving hands the alliance to the best rank by the ranks' order, not by the
        /// lowest rank id: a rank created later, put right under the leader, has a higher id than
        /// the newcomers' and went after them.
        /// </summary>
        [Fact]
        public void The_next_leader_is_of_the_best_rank_by_order_not_by_id()
        {
            var alliance = AllianceStore.Create(8430, "Succession", "SUC", 408, 27, 3116544, 0, 15859463);
            AllianceStore.Join(8431, alliance.Id, AllianceStore.RankNewcomer);
            var right = AllianceStore.CreateRank(alliance.Id, "Bras droit", 116, AllianceStore.RankLeader);
            Assert.True(right.Id > AllianceStore.RankNewcomer);
            AllianceStore.Join(8432, alliance.Id, right.Id);

            var departure = AllianceStore.Leave(8430);
            Assert.False(departure.Dissolved);
            Assert.Equal(8432, departure.NewLeader);
            Assert.Equal(AllianceStore.RankLeader, AllianceStore.RankOf(8432));
            Assert.Equal(AllianceStore.RankNewcomer, AllianceStore.RankOf(8431));
        }

        /// <summary>A rank removed cannot send its members to the leader's: that made several leaders.</summary>
        [Fact]
        public void A_removed_ranks_members_never_become_leaders()
        {
            var alliance = AllianceStore.Create(8440, "Un seul chef", "UNC", 408, 27, 3116544, 0, 15859463);
            var extra = AllianceStore.CreateRank(alliance.Id, "Officier", 116, AllianceStore.RankLeader);
            AllianceStore.Join(8441, alliance.Id, extra.Id);

            Assert.False(AllianceStore.RemoveRank(alliance.Id, extra.Id, AllianceStore.RankLeader));
            Assert.Equal(extra.Id, AllianceStore.RankOf(8441));

            Assert.True(AllianceStore.RemoveRank(alliance.Id, extra.Id, AllianceStore.RankNewcomer));
            Assert.Equal(AllianceStore.RankNewcomer, AllianceStore.RankOf(8441));
            Assert.Single(AllianceStore.Members(alliance.Id), m => m.Rank == AllianceStore.RankLeader);
        }

        /// <summary>An alliance is full at 250 members, the «/250» the directory shows.</summary>
        [Fact]
        public void An_alliance_is_full_at_two_hundred_and_fifty()
        {
            var alliance = AllianceStore.Create(8_450_000, "Pleine", "PLE", 408, 27, 3116544, 0, 15859463);
            for (int i = 1; i < AllianceStore.MaxMembers - 1; i++) AllianceStore.Join(8_450_000 + i, alliance.Id);
            Assert.False(AllianceStore.IsFull(alliance.Id));

            AllianceStore.Join(8_450_000 + AllianceStore.MaxMembers - 1, alliance.Id);
            Assert.Equal(AllianceStore.MaxMembers, AllianceStore.Members(alliance.Id).Count);
            Assert.True(AllianceStore.IsFull(alliance.Id));
        }

        /// <summary>
        /// A deleted character's alliance: the leader's rank to the next in line, and with the last
        /// member gone the alliance with him -- what a deletion, keeping the alliances' rows, left
        /// undone.
        /// </summary>
        [Fact]
        public async Task A_deleted_character_leaves_his_alliance_and_its_leadership()
        {
            var alliance = AllianceStore.Create(8460, "Fantôme", "FAN", 408, 27, 3116544, 0, 15859463);
            AllianceStore.Join(8461, alliance.Id);

            await AllianceHandler.CharacterGoneAsync(8460, "");
            Assert.Null(AllianceStore.MemberOf(8460));
            Assert.Equal(AllianceStore.RankLeader, AllianceStore.RankOf(8461));
            Assert.NotNull(AllianceStore.ById(alliance.Id));

            AllianceStore.Leave(8461);
            Assert.Null(AllianceStore.ById(alliance.Id));
        }

        /// <summary>
        /// The «Alliance fight» switch: kept per character, answered with the hon {f5 status}, 4
        /// when on and nothing when off -- its f1 is a prequalification's end, none here --, and
        /// carried by the map's actor (f1 of its alliance option).
        /// </summary>
        [Fact]
        public void The_alliance_fight_switch_is_kept_and_answered()
        {
            AllianceStore.Create(8413, "Jondo Guerreros", "JGU", 408, 27, 3116544, 0, 15859463);
            var member = new DbCharacter { Id = 8413, Name = "Guerrero", Level = 200, Breed = 2 };

            AllianceStore.SetTakesPartInAva(8413, true);
            Assert.Equal(AllianceProtocol.AvaNotAggressable, AllianceProtocol.AggressableStatus(8413));
            Assert.Equal(Hex("2804"), AllianceProtocol.BuildAggressableStatus(AllianceProtocol.AggressableStatus(8413)));
            Assert.Equal(AttackableStatus.AvaEnabledNonAttackable,
                AllianceOption(MapActorMessages.Player(member, 341, 5, 60000001))!.AttackableStatus);

            AllianceStore.SetTakesPartInAva(8413, false);
            Assert.Equal(AllianceProtocol.NotAggressable, AllianceProtocol.AggressableStatus(8413));
            Assert.Empty(AllianceProtocol.BuildAggressableStatus(AllianceProtocol.AggressableStatus(8413)));
            Assert.Equal(AttackableStatus.NonAttackable,
                AllianceOption(MapActorMessages.Player(member, 341, 5, 60000001))!.AttackableStatus);
        }

        private static HumanAllianceOption? AllianceOption(ActorPositionInformation actor)
            => MapActorAssertions.Human(actor).Options.Select(option => option.OptionCase)
                .OfType<HumanOptionCaseAllianceInformation>().SingleOrDefault()?.Value;
    }
}
