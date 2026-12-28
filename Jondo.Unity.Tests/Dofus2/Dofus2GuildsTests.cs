using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;
using Rules = Jondo.Unity.Server.Dofus2.Dofus2GuildRules;
using Store = Jondo.Unity.Server.Dofus2.Dofus2GuildStore;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The 2.07 guilds, their collectors and the prisms: the rules, what is kept, and what the client is sent. The guilds
/// are kept in a base of the test's own.
/// </summary>
public sealed class Dofus2GuildsTests : IDisposable
{
    /// <summary>1,-9: open country where a collector, a prism and an assault are allowed.</summary>
    private const int OpenCountry = 777;

    private readonly string _base = Path.Combine(Path.GetTempPath(), $"guilds207-{Guid.NewGuid():N}.db");
    private readonly List<Seat> _seats = [];
    private readonly bool _client;
    private readonly (TimeSpan Help, TimeSpan Entry) _times = (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime);

    public Dofus2GuildsTests()
    {
        Store.ConnectionStringOverride = $"Data Source={_base};Pooling=False";
        Dofus2Log.WarningSink = null; // Another test may have left the output of its own, already closed.
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        Dofus2Items.Open(client);
        Dofus2Interactives.Open(client);
        Dofus2Guilds.Prepare();
        _client = true;
    }

    public void Dispose()
    {
        foreach (var seat in _seats) seat.Dispose();
        (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime) = _times;
        Store.ConnectionStringOverride = null;
        File.Delete(_base);
    }

    /// <summary>A connected character: the server's side of the connection and what the client would read of it.</summary>
    private sealed class Seat : IDisposable
    {
        private readonly TcpClient _far = new();
        private readonly List<byte> _pending = [];
        private readonly Queue<NetworkMessage> _inbox = new();
        public Dofus2Player Player { get; }

        public Seat(string name, int level)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _far.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var connection = new Dofus2Connection(listener.AcceptTcpClient(), "test");
            Player = Dofus2World.Load(connection, new DbCharacter
            {
                Id = Random.Shared.NextInt64(7_000_000_000, 8_000_000_000), AccountId = 0, ServerId = Dofus2Settings.CharacterServerId,
                Name = name, Breed = 8, Level = level, LastConnection = "",
            });
            connection.Player = Player;
        }

        public Task Send(NetworkMessage message) => Dofus2World.HandleAsync(Player.Connection, message);

        public async Task StandOn(long map)
        {
            Player.MapId = map;
            Player.CellId = Dofus2Maps.NearestWalkable(map, 300);
            await Send(new MapInformationsRequestMessage { MapId = (uint)map });
        }

        public Dofus2Item Give(int gid, int quantity = 1) => Dofus2Items.Give(Player.Character.Id, Player.Inventory, gid, quantity)!.Value.Item;

        /// <summary>The next message of a kind that fits, whatever comes before it.</summary>
        public async Task<T> Expect<T>(Func<T, bool>? fits = null) where T : NetworkMessage
        {
            using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var buffer = new byte[16384];
            while (true)
            {
                while (_inbox.TryDequeue(out var next))
                    if (next is T wanted && (fits is null || fits(wanted))) return wanted;
                int read;
                try { read = await _far.GetStream().ReadAsync(buffer, patience.Token); }
                catch (OperationCanceledException) { throw new TimeoutException($"{typeof(T).Name} never came"); }
                if (read == 0) throw new IOException($"closed while waiting for {typeof(T).Name}");
                _pending.AddRange(buffer.AsSpan(0, read).ToArray());
                var frames = new List<(ushort Id, byte[] Body)>();
                _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
                foreach (var (id, body) in frames)
                    if (MessageFraming.Read(id, body) is { } message) _inbox.Enqueue(message);
            }
        }

        /// <summary>The client is taken into the fight context, says it is ready and is let in.</summary>
        public async Task EnterFight()
        {
            await Expect<GameContextCreateMessage>(m => m.Context == GameContextEnum.FIGHT);
            await Send(new GameContextReadyMessage { MapId = (uint)Player.MapId });
            await Expect<GameFightJoinMessage>();
        }

        public Task<TextInformationMessage> Line(int id) => Expect<TextInformationMessage>(m => m.MsgId == id);

        public void Dispose()
        {
            Dofus2World.Leave(Player.Connection);
            foreach (var item in Player.Inventory)
            {
                item.Quantity = 0;
                Dofus2Items.Update(item);
            }
            _far.Dispose();
            using var connection = new SqliteConnection(Dofus2Ledger.ConnectionString);
            connection.Open();
            foreach (var table in new[] { "Dofus2Progress", "Dofus2Characters", "CharacterAlignments" })
            {
                using var exists = connection.CreateCommand();
                exists.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = 'CharacterId';";
                if ((long)exists.ExecuteScalar()! == 0) continue;
                using var forget = connection.CreateCommand();
                forget.CommandText = $"DELETE FROM {table} WHERE CharacterId = $c;";
                forget.Parameters.AddWithValue("$c", Player.Character.Id);
                forget.ExecuteNonQuery();
            }
        }
    }

    private Seat Sit(string name, int level = 50)
    {
        var seat = new Seat(name, level);
        _seats.Add(seat);
        return seat;
    }

    private static GuildEmblem Shield(int color = 0x123456) => new() { SymbolShape = 1, SymbolColor = color, BackgroundShape = 1, BackgroundColor = 0xFFFFFF };

    private static Dofus2Guild Found(Seat leader, string name = "Test Guild") => Store.Create(name, Shield(), leader.Player.Character.Id)!;

    private static void Swear(Seat seat, int side)
    {
        long id = seat.Player.Character.Id;
        Dofus2Alignment.Oaths.Set(id, side, 0);
        Dofus2Alignment.Oaths.AddHonour(id, Honour.Most);
        Dofus2Alignment.Oaths.SetPvp(id, true);
    }

    // ----- rules ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_guild_grows_ten_times_slower_than_a_character_and_gets_five_points_a_level()
    {
        Assert.Equal(1, Rules.LevelFor(0));
        Assert.Equal(1, Rules.LevelFor(Rules.Floor(2) - 1));
        Assert.Equal(Dofus2Experience.Floor(30) * 10, Rules.Floor(30));
        var guild = new Dofus2Guild();
        Assert.Equal(9, Rules.Gain(guild, Rules.Floor(10)));
        Assert.Equal((10, 45, 50), (guild.Level, guild.BoostPoints, Rules.MaxMembers(guild.Level)));
        Rules.Gain(guild, long.MaxValue / 2);
        Assert.Equal(Dofus2Experience.MaxLevel, guild.Level);
    }

    [Theory]
    [InlineData(10, 1, 100)] // Up to ten levels above, a tenth of what is given arrives.
    [InlineData(12, 1, 80)]
    [InlineData(200, 1, 10)]
    [InlineData(1, 200, 100)]
    public void Less_of_the_experience_given_arrives_the_higher_its_giver(int giver, int guild, long arrives) =>
        Assert.Equal(arrives, Rules.Reaches(1000, giver, guild));

    [Fact]
    public void Points_buy_characteristics_and_spells_and_the_potions_give_them_back()
    {
        var guild = new Dofus2Guild { BoostPoints = 17 };
        Assert.True(Rules.Upgrade(guild, 0));
        Assert.True(Rules.Upgrade(guild, 1));
        Assert.True(Rules.Upgrade(guild, 3));
        Assert.Equal((1020, 101, 2, 5), (guild.Pods, guild.Prospecting, guild.MaxCollectors, guild.BoostPoints));
        Assert.False(Rules.Upgrade(guild, 3));
        Assert.True(Rules.UpgradeSpell(guild, 451));
        Assert.False(Rules.UpgradeSpell(guild, 451));
        Assert.False(Rules.Upgrade(guild, 9));

        Assert.True(Rules.Forget(guild, 7314));
        Assert.True(Rules.Forget(guild, 7326));
        Assert.True(Rules.Forget(guild, 7327));
        Assert.True(Rules.Forget(guild, 7328));
        Assert.False(Rules.Forget(guild, 7329));
        Assert.Equal((17, 1000, 100, 1, 0), (guild.BoostPoints, guild.Pods, guild.Prospecting, guild.MaxCollectors, guild.Spells.Count));
    }

    [Fact]
    public void Rights_change_only_what_the_asker_may_change()
    {
        if (!_client) return;
        var leader = new Dofus2GuildMember { CharacterId = 1, Rank = Rules.LeaderRank, Rights = Rules.Boss };
        var novice = new Dofus2GuildMember { CharacterId = 2 };
        var officer = new Dofus2GuildMember { CharacterId = 3, Rights = Rules.ManageLightRights | Rules.Invite };

        Assert.Equal((2, Rules.Invite | Rules.Ban, 90, false), Rules.Change(leader, novice, 2, Rules.Invite | Rules.Ban | Rules.Boss, 100));
        Assert.Equal((Rules.LeaderRank, Rules.Boss, 0, true), Rules.Change(leader, novice, Rules.LeaderRank, 0, 0));
        // The light rights: only those the officer has, and neither rank nor share.
        Assert.Equal((0, Rules.Invite, 0, false), Rules.Change(officer, novice, 2, Rules.Invite | Rules.Ban, 50));
        Assert.Equal((0, 0u, 0, false), Rules.Change(novice, novice, 2, Rules.Invite, 50));
        Assert.Equal((Rules.LeaderRank, Rules.Boss, 0, false), Rules.Change(officer, leader, 0, 0, 0));
        Assert.True(leader.May(Rules.Collect));
        Assert.False(officer.May(Rules.Collect));
    }

    [Fact]
    public void Names_and_shields_are_checked_and_never_repeated()
    {
        if (!_client) return;
        Assert.Equal(Rules.Ok, Rules.Check("Test Guild", Shield()));
        Assert.Equal(Rules.NameInvalid, Rules.Check("", Shield()));
        Assert.Equal(Rules.NameInvalid, Rules.Check(" Spaces ", Shield()));
        Assert.Equal(Rules.EmblemInvalid, Rules.Check("Test Guild", new GuildEmblem { SymbolShape = 99999, BackgroundShape = 1 }));
        var guild = Store.Create("Test Guild", Shield(), 1)!;
        Assert.Equal(Rules.NameTaken, Rules.Check("test guild", Shield(1)));
        Assert.Equal(Rules.EmblemTaken, Rules.Check("Another", Shield()));
        Assert.Equal(Rules.Ok, Rules.Check("Test Guild", null, guild.Id));
    }

    [Fact]
    public async Task A_guild_never_takes_more_than_it_has_room_for()
    {
        if (!_client) return;
        const int most = 5;
        var guild = Store.Create("Test Guild", Shield(), 1)!;
        var joined = await Task.WhenAll(Enumerable.Range(2, 20).Select(id => Task.Run(() => Store.Join(guild.Id, id, 0, 0, most))));
        Assert.Equal(most - 1, joined.Count(m => m is not null));
        Assert.Null(Store.Join(guild.Id, 1, 0, 0)); // One guild at a time.
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(35, "z")]
    [InlineData(36, "10")]
    public void The_summary_of_a_collection_names_the_collector_in_base_36(int id, string text) => Assert.Equal(text, Dofus2Guilds.Base36(id));

    [Fact]
    public void The_conquest_bonus_follows_the_balance_and_the_grade_and_a_prism_ages_by_days()
    {
        Assert.Equal((5, 1.0), Dofus2Guilds.BonusOf(57, 1));
        Assert.Equal((10, 1.5), Dofus2Guilds.BonusOf(100, 6));
        Dofus2Prism Aged(double days) => new(1, 1, 1, 1, DateTime.UtcNow.AddDays(-days), 1);
        Assert.Equal((1, 3, 5), (Dofus2Guilds.GradeOf(Aged(0)), Dofus2Guilds.GradeOf(Aged(2.5)), Dofus2Guilds.GradeOf(Aged(400))));
    }

    // ----- what is kept ---------------------------------------------------------------------------------------

    [Fact]
    public void Guilds_collectors_and_prisms_are_read_back()
    {
        var guild = Store.Create("Test Guild", Shield(), 1)!;
        guild.Experience = Rules.Floor(7);
        guild.Spells[455] = 3;
        Store.Save(guild);
        var second = Store.Join(guild.Id, 2, Rules.NoviceRank, Rules.Invite)!;
        second.ExperiencePercent = 15;
        Store.Save(second);
        var collector = Store.Hire(guild.Id, OpenCountry, 300, 12, 4, 5, 1, "Somebody", DateTime.UtcNow);
        Assert.True(Store.Place(new Dofus2Prism(12, OpenCountry, 300, 2, DateTime.UtcNow, 1)));
        Assert.False(Store.Place(new Dofus2Prism(12, OpenCountry, 301, 1, DateTime.UtcNow, 1)));

        Store.ConnectionStringOverride = Store.ConnectionStringOverride;
        var again = Store.GuildOf(2)!;
        Assert.NotSame(guild, again);
        Assert.Equal((7, 3, "Test Guild"), (again.Level, again.Spells[455], again.Name));
        Assert.Equal((Rules.Invite, 15), (Store.Member(2)!.Rights, Store.Member(2)!.ExperiencePercent));
        Assert.Equal((4, 5), (Store.CollectorOn(OpenCountry)!.FirstName, Store.CollectorOn(OpenCountry)!.LastName));
        Assert.Equal(2, Store.PrismIn(12)!.Side);
        Assert.NotNull(Store.LastHire(guild.Id, 12));

        Assert.True(Store.Remove(Store.Collector(collector.Id)!));
        Assert.Null(Store.CollectorOn(OpenCountry));
        // The leader gone, the other one leads; both gone, there is no guild and its name is free.
        Assert.Equal(2, Store.Leave(1)!.CharacterId);
        Assert.Equal(Rules.LeaderRank, Store.Member(2)!.Rank);
        Store.Leave(2);
        Assert.Null(Store.Guild(guild.Id));
        Assert.False(Store.NameTaken("Test Guild"));
    }

    // ----- territories ----------------------------------------------------------------------------------------

    [Fact]
    public void Territories_are_the_open_country_and_the_villages_rooms_and_not_the_cities()
    {
        if (!_client) return;
        Assert.All(Dofus2Territories.Villages, v =>
        {
            Assert.Contains(v.Value, Dofus2Territories.Conquerable);
            Assert.Equal(v.Key, Dofus2Territories.AreaOf(v.Value));
        });
        Assert.DoesNotContain(Dofus2Territories.Conquerable, s => Dofus2Territories.AreaOf(s) is Dofus2Territories.BontaArea or Dofus2Territories.BrakmarArea);
        Assert.True(Dofus2Territories.TakesPrism(OpenCountry));
        Assert.True(Dofus2Territories.TakesCollector(OpenCountry));
        Assert.False(Dofus2Territories.TakesPrism(Dofus2Guilds.AltarMap));
    }

    [Fact]
    public void A_village_opens_its_heart_to_the_side_that_holds_what_is_around()
    {
        if (!_client) return;
        var (area, room) = Dofus2Territories.Villages.First(v => Dofus2Territories.Conquerable.Count(s => Dofus2Territories.AreaOf(s) == v.Key) > 2);
        var around = Dofus2Territories.Conquerable.Where(s => Dofus2Territories.AreaOf(s) == area && s != room).ToList();
        Assert.False(Dofus2Territories.HeartOpensTo(Dofus2Alignment.Bonta, room));
        Assert.True(Dofus2Territories.HeartOpensTo(Dofus2Alignment.Bonta, around[0]));
        foreach (int territory in around) Store.Place(new Dofus2Prism(territory, 1, 1, Dofus2Alignment.Bonta, DateTime.UtcNow, 1));
        Assert.True(Dofus2Territories.HeartOpensTo(Dofus2Alignment.Bonta, room));
        Assert.False(Dofus2Territories.HeartOpensTo(Dofus2Alignment.Brakmar, room));
        Assert.Equal(100 * around.Count / (around.Count + 1), Dofus2Territories.BalanceOf(Dofus2Alignment.Bonta, area));
        Assert.Equal(0, Dofus2Territories.BalanceOf(Dofus2Alignment.Brakmar, area));
    }

    /// <summary>The guild temple's rooms lead to each other and back, on cells one can stand on.</summary>
    [Fact]
    public void The_guild_temple_can_be_walked_in_and_out()
    {
        if (!_client) return;
        var root = Environment.GetEnvironmentVariable("JONDO_CONTENT_ROOT");
        if (root is null) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "dofus2", "teleporters.json")));
        var ways = doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array)
            .SelectMany(p => p.Value.EnumerateArray()).Where(e => e.TryGetProperty("toMap", out _) && e.TryGetProperty("toCell", out _))
            .Select(e => (From: e.GetProperty("map").GetInt64(), To: e.GetProperty("toMap").GetInt64(), Cell: e.GetProperty("toCell").GetInt32())).ToList();
        foreach (var (from, to) in new[] { (264L, 7077888L), (7077888L, 264L), (7077888L, Dofus2Guilds.AltarMap), (Dofus2Guilds.AltarMap, 7077888L) })
        {
            var way = ways.First(w => w.From == from && w.To == to);
            Assert.True(Dofus2Maps.IsWalkable(to, way.Cell), $"{from} -> {to}:{way.Cell}");
        }
    }

    // ----- what is sent: the guild ----------------------------------------------------------------------------

    [Fact]
    public async Task The_altar_founds_a_guild_with_a_guildalogem()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        await leader.StandOn(Dofus2Guilds.AltarMap);
        var map = await leader.Expect<MapComplementaryInformationsDataMessage>();
        var altar = Assert.Single(map.InteractiveElements, e => e.ElementId == Dofus2Guilds.AltarElement);
        var use = new InteractiveUseRequestMessage { ElemId = Dofus2Guilds.AltarElement, SkillInstanceUid = altar.EnabledSkills[0].SkillInstanceUid };
        await leader.Send(use);
        Assert.Equal(Rules.Unmet, (await leader.Expect<GuildCreationResultMessage>()).Result);

        leader.Give(Dofus2Guilds.Guildalogem);
        await leader.Send(use);
        await leader.Expect<GuildCreationStartedMessage>();
        await leader.Send(new GuildCreationValidMessage { GuildName = "!", GuildEmblem = Shield() });
        Assert.Equal(Rules.NameInvalid, (await leader.Expect<GuildCreationResultMessage>()).Result);
        await leader.Send(new GuildCreationValidMessage { GuildName = "Test Guild", GuildEmblem = Shield() });
        Assert.Equal(Rules.Ok, (await leader.Expect<GuildCreationResultMessage>()).Result);
        var joined = await leader.Expect<GuildJoinedMessage>();
        Assert.Equal(("Test Guild", 0x123456, Rules.Boss), (joined.GuildInfo.GuildName, joined.GuildInfo.GuildEmblem.SymbolColor, joined.MemberRights & Rules.Boss));
        var shown = await leader.Expect<GameRolePlayShowActorMessage>();
        var human = Assert.IsType<HumanWithGuildInformations>(((GameRolePlayCharacterInformations)shown.Informations).HumanoidInfo);
        Assert.Equal("Test Guild", human.GuildInformations.GuildName);
        Assert.DoesNotContain(leader.Player.Inventory, i => i.Gid == Dofus2Guilds.Guildalogem);
        await leader.Send(use);
        Assert.Equal(Rules.AlreadyInGuild, (await leader.Expect<GuildCreationResultMessage>()).Result);
    }

    [Fact]
    public async Task The_potions_rename_the_guild_and_change_its_shield()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        var guild = Found(leader);
        await leader.StandOn(OpenCountry);
        var potion = leader.Give(Dofus2Guilds.NamePotion);
        await leader.Send(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
        var started = await leader.Expect<GuildModificationStartedMessage>();
        Assert.Equal((true, false), (started.CanChangeName, started.CanChangeEmblem));
        await leader.Send(new GuildModificationNameValidMessage { GuildName = "Renamed" });
        Assert.Equal(Rules.Ok, (await leader.Expect<GuildCreationResultMessage>()).Result);
        Assert.Equal("Renamed", (await leader.Expect<GuildMembershipMessage>()).GuildInfo.GuildName);
        potion = leader.Give(Dofus2Guilds.EmblemPotion);
        await leader.Send(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
        Assert.True((await leader.Expect<GuildModificationStartedMessage>()).CanChangeEmblem);
        await leader.Send(new GuildModificationEmblemValidMessage { GuildEmblem = Shield(7) });
        Assert.Equal(7, (await leader.Expect<GuildMembershipMessage>()).GuildInfo.GuildEmblem.SymbolColor);
        Assert.Equal(("Renamed", 7), (guild.Name, guild.SymbolColor));
    }

    [Fact]
    public async Task Members_come_in_change_talk_and_go()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        var guest = Sit("Guest", 20);
        var guild = Found(leader);
        await leader.StandOn(OpenCountry);
        await guest.StandOn(OpenCountry);

        await leader.Send(new GuildInvitationByNameMessage { Name = "Nobody at all" });
        await leader.Line(208);
        await leader.Send(new GuildInvitationByNameMessage { Name = "guest" });
        Assert.Equal(1u, (await leader.Expect<GuildInvitationStateRecruterMessage>()).InvitationState);
        Assert.Equal("Test Guild", (await guest.Expect<GuildInvitedMessage>()).GuildInfo.GuildName);
        await guest.Send(new GuildInvitationAnswerMessage { Accept = false });
        Assert.Equal(2u, (await leader.Expect<GuildInvitationStateRecruterMessage>()).InvitationState);
        await leader.Send(new GuildInvitationMessage { TargetId = (uint)guest.Player.ActorId });
        await guest.Expect<GuildInvitedMessage>();
        await guest.Send(new GuildInvitationAnswerMessage { Accept = true });
        await guest.Expect<GuildJoinedMessage>();
        Assert.Equal(["Founder", "Guest"], (await leader.Expect<GuildInformationsMembersMessage>()).Members.Select(m => m.Name).Order());

        await guest.Send(new ChatClientMultiMessage { Channel = 2, Content = "hello" });
        var said = await leader.Expect<ChatServerMessage>();
        Assert.Equal((2, "hello", "Guest"), ((int)said.Channel, said.Content, said.SenderName));

        uint id = (uint)guest.Player.ActorId;
        await guest.Send(new GuildChangeMemberParametersMessage { MemberId = id, Rank = 2, Rights = Rules.Invite, ExperienceGivenPercent = 50 });
        await guest.Line(101);
        await leader.Send(new GuildChangeMemberParametersMessage { MemberId = id, Rank = 2, Rights = Rules.Invite, ExperienceGivenPercent = 50 });
        var card = (await guest.Expect<GuildInformationsMemberUpdateMessage>()).Member;
        Assert.Equal((2u, Rules.Invite, 50u), (card.Rank, card.Rights, card.ExperienceGivenPercent));

        // Half of the experience is given, and 8 % of it arrives from a member nineteen levels above the guild.
        var (kept, given) = await Dofus2Guilds.ShareAsync(guest.Player, 1000);
        Assert.Equal((500, 40), (kept, given));
        Assert.Equal(40, guild.Experience);

        await guest.Send(new GuildMemberSetWarnOnConnectionMessage { Enable = false });
        Assert.False((await guest.Expect<GuildMemberWarnOnConnectionStateMessage>(m => !m.Enable)).Enable);
        await new Dofus2Guilds().EnterAsync(guest.Player);
        Assert.Equal("Test Guild", (await guest.Expect<GuildMembershipMessage>()).GuildInfo.GuildName);
        Assert.True((await leader.Expect<GuildMemberOnlineStatusMessage>()).Online);
        Assert.Equal("Guest", (await leader.Line(224)).Parameters[0]);

        await leader.Send(new GuildKickRequestMessage { KickedId = (uint)leader.Player.ActorId });
        await leader.Line(101);
        await leader.Send(new GuildKickRequestMessage { KickedId = id });
        await guest.Expect<GuildLeftMessage>();
        Assert.True((await leader.Expect<GuildMemberLeavingMessage>()).Kicked);
        Assert.Null(Store.GuildOf(guest.Player.Character.Id));
    }

    [Fact]
    public async Task Every_tab_of_the_window_is_answered_and_the_points_are_spent()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        var guild = Found(leader);
        guild.BoostPoints = 6;
        await leader.StandOn(OpenCountry);
        Task Ask(uint tab) => leader.Send(new GuildGetInformationsMessage { InfoType = tab });
        await Ask(1);
        Assert.Equal(Rules.NextFloor(1), (await leader.Expect<GuildInformationsGeneralMessage>()).ExpNextLevelFloor);
        await Ask(2);
        Assert.Equal(1u, Assert.Single((await leader.Expect<GuildInformationsMembersMessage>()).Members).Connected);
        await Ask(3);
        Assert.Equal((6u, 1000u, 12), (await leader.Expect<GuildInfosUpgradeMessage>()) is var b ? (b.BoostPoints, b.TaxCollectorPods, b.SpellId.Count) : default);
        await Ask(4);
        Assert.Equal(0u, (await leader.Expect<GuildInformationsPaddocksMessage>()).NbPaddockMax);
        await Ask(5);
        Assert.Empty((await leader.Expect<GuildHousesInformationMessage>()).HousesInformations);
        await Ask(6);
        Assert.Equal((1u, 1100u), (await leader.Expect<TaxCollectorListMessage>()) is var l ? (l.NbcollectorMax, l.TaxCollectorHireCost) : default);

        await leader.Send(new GuildCharacsUpgradeRequestMessage { CharaTypeTarget = 2 });
        Assert.Equal((1u, 5u), (await leader.Expect<GuildInfosUpgradeMessage>()) is var w ? (w.TaxCollectorWisdom, w.BoostPoints) : default);
        await leader.Send(new GuildSpellUpgradeRequestMessage { SpellId = 452 });
        var spells = await leader.Expect<GuildInfosUpgradeMessage>();
        Assert.Equal((1u, 0u), (spells.SpellLevel[spells.SpellId.IndexOf(452)], spells.BoostPoints));
    }

    // ----- what is sent: the collectors -----------------------------------------------------------------------

    private static async Task<Dofus2Collector> Hire(Seat leader)
    {
        await leader.StandOn(OpenCountry);
        leader.Player.Progress.Kamas = 5000;
        await leader.Send(new TaxCollectorHireRequestMessage());
        await leader.Expect<TaxCollectorMovementAddMessage>();
        return Store.CollectorOn(OpenCountry)!;
    }

    [Fact]
    public async Task A_collector_is_hired_gathers_and_is_collected()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        var guild = Found(leader);
        await leader.StandOn(OpenCountry);
        leader.Player.Progress.Kamas = 0;
        await leader.Send(new TaxCollectorHireRequestMessage());
        Assert.Equal(8, (await leader.Expect<TaxCollectorErrorMessage>()).Reason);
        leader.Player.Progress.Kamas = 5000;
        await leader.Send(new TaxCollectorHireRequestMessage());
        var actor = (GameRolePlayTaxCollectorInformations)(await leader.Expect<GameRolePlayShowActorMessage>(
            m => m.Informations is GameRolePlayTaxCollectorInformations)).Informations;
        Assert.Equal("Test Guild", actor.GuildIdentity.GuildName);
        Assert.True((await leader.Expect<TaxCollectorMovementMessage>()).HireOrFire);
        Assert.Equal(3900, leader.Player.Progress.Kamas);
        await leader.Send(new TaxCollectorHireRequestMessage());
        Assert.Equal(4, (await leader.Expect<TaxCollectorErrorMessage>()).Reason);

        await leader.Send(new NpcGenericActionRequestMessage { NpcId = actor.ContextualId, NpcActionId = 3, NpcMapId = OpenCountry });
        Assert.Equal(1000u, (await leader.Expect<TaxCollectorDialogQuestionExtendedMessage>()).MaxPods);
        await leader.Send(new LeaveDialogRequestMessage());

        var collector = Store.CollectorOn(OpenCountry)!;
        var line = Assert.IsType<FightResultTaxCollectorListEntry>(await Dofus2Guilds.GatherAsync(OpenCountry, [], 5000));
        Assert.Equal(500, line.ExperienceForGuild);
        Dofus2Items.Give(collector.Bag, collector.Items, 289, 10);
        await leader.Send(new ExchangeRequestOnTaxCollectorMessage { TaxCollectorId = actor.ContextualId });
        var bag = await leader.Expect<ExchangeStartOkTaxCollectorMessage>();
        var held = Assert.Single(bag.ObjectsInfos);
        await leader.Send(new ExchangeObjectMoveMessage { ObjectUID = held.ObjectUID, Quantity = -4 });
        Assert.Equal(6u, (await leader.Expect<StorageObjectUpdateMessage>()).Object.Quantity);
        await leader.Send(new ExchangeObjectTransfertAllToInvMessage());
        await leader.Expect<StorageObjectRemoveMessage>();
        Assert.Equal(10, leader.Player.Inventory.Where(i => i.Gid == 289).Sum(i => i.Quantity));
        await leader.Send(new LeaveDialogRequestMessage());
        await leader.Expect<ExchangeLeaveMessage>();
        var summary = await leader.Expect<ExchangeGuildTaxCollectorGetMessage>();
        Assert.Equal((289u, 10u, 500.0), (summary.ObjectsInfos[0].ObjectUID, summary.ObjectsInfos[0].Quantity, summary.Experience));
        await leader.Expect<TaxCollectorMovementRemoveMessage>();
        Assert.Equal(500, guild.Experience);
        Assert.Null(Store.CollectorOn(OpenCountry));
        // The guild waits before it has another one there.
        await leader.Send(new TaxCollectorHireRequestMessage());
        await leader.Line(167);
    }

    [Fact]
    public async Task Members_that_hire_at_the_same_time_get_no_more_collectors_than_the_guild_may_have()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        var guild = Found(leader);
        var members = new List<Seat> { leader };
        for (int i = 0; i < 5; i++)
        {
            members.Add(Sit("Member" + (char)('a' + i)));
            Assert.NotNull(Store.Join(guild.Id, members[^1].Player.Character.Id, 0, Rules.HireCollector));
        }
        foreach (var member in members)
        {
            await member.StandOn(OpenCountry);
            member.Player.Progress.Kamas = 5000;
        }
        using var go = new ManualResetEventSlim();
        var hiring = members.Select(m => Task.Run(() => { go.Wait(); return m.Send(new TaxCollectorHireRequestMessage()); })).ToList();
        go.Set();
        await Task.WhenAll(hiring).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(1, guild.MaxCollectors);
        Assert.Single(Store.CollectorsOf(guild.Id));
        Assert.Single(members, m => m.Player.Progress.Kamas < 5000);
    }

    [Fact]
    public async Task A_guild_that_cannot_be_paid_for_is_not_founded()
    {
        if (!_client) return;
        var leader = Sit("Founder");
        await leader.StandOn(Dofus2Guilds.AltarMap);
        var map = await leader.Expect<MapComplementaryInformationsDataMessage>();
        var altar = Assert.Single(map.InteractiveElements, e => e.ElementId == Dofus2Guilds.AltarElement);
        leader.Give(Dofus2Guilds.Guildalogem);
        await leader.Send(new InteractiveUseRequestMessage { ElemId = Dofus2Guilds.AltarElement, SkillInstanceUid = altar.EnabledSkills[0].SkillInstanceUid });
        await leader.Expect<GuildCreationStartedMessage>();
        var founding = new GuildCreationValidMessage { GuildName = "Test Guild", GuildEmblem = Shield() };
        // The guild is made by the time the gem cannot be taken.
        Dofus2CommerceStore.Run("CREATE TRIGGER GemKept BEFORE DELETE ON Dofus2Items " +
            $"WHEN OLD.CharacterId = {leader.Player.Character.Id} BEGIN SELECT RAISE(ABORT, 'refused by the test'); END;");
        try { await Assert.ThrowsAsync<SqliteException>(() => leader.Send(founding)); }
        finally { Dofus2CommerceStore.Run("DROP TRIGGER GemKept;"); }
        Assert.Null(Store.GuildOf(leader.Player.Character.Id));
        Assert.False(Store.NameTaken("Test Guild"));
        Assert.Equal(1, Assert.Single(leader.Player.Inventory, i => i.Gid == Dofus2Guilds.Guildalogem).Quantity);
    }

    /// <summary>What an assault is made against, without a collector or a prism of its own.</summary>
    private sealed class Dummy(bool fails) : Dofus2Guilds.Watched
    {
        public override int FightType => 5;

        protected override Dofus2Fighter Stand(int cell) => fails
            ? throw new InvalidOperationException("no fighter")
            : Dofus2Guilds.CollectorFighter(new Dofus2Collector { Id = 1, FirstName = 3, LastName = 9 }, new Dofus2Guild { Id = 1, Name = "Test Guild" }, cell);

        public override Task<IReadOnlyList<Dofus2Player>> CloseListAsync() => Task.FromResult<IReadOnlyList<Dofus2Player>>([]);

        public override Task OverAsync(bool defended) => Task.CompletedTask;
    }

    [Fact]
    public async Task An_assault_that_does_not_begin_is_undone()
    {
        if (!_client) return;
        (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime) = (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        var thief = Sit("Thief");
        await thief.StandOn(OpenCountry);
        int undone = 0;
        Task Undo() { undone++; return Task.CompletedTask; }

        Assert.False(await Dofus2Guilds.StartAsync(thief.Player, new Dummy(fails: true), Undo));
        Assert.Equal((1, true), (undone, thief.Player.Fight is null));
        Assert.True(await Dofus2Guilds.StartAsync(thief.Player, new Dummy(fails: false), Undo));
        Assert.Equal((1, false), (undone, thief.Player.Fight is null));
        // Taken into a fight already: the second one never begins.
        Assert.False(await Dofus2Guilds.StartAsync(thief.Player, new Dummy(fails: false), Undo));
        Assert.Equal(2, undone);
        await thief.Send(new GameContextQuitMessage());
    }

    [Fact]
    public void A_collector_fights_with_its_guilds_level_and_spells()
    {
        if (!_client) return;
        var guild = new Dofus2Guild { Id = 1, Name = "Test Guild", Experience = Rules.Floor(20) };
        guild.Spells[453] = 2;
        var fighter = Dofus2Guilds.CollectorFighter(new Dofus2Collector { Id = 1, FirstName = 3, LastName = 9 }, guild, 300);
        Assert.Equal((2000, 6, 5, 20), (fighter.MaxLife, fighter.MaxAp, fighter.MaxMp, fighter.Level));
        Assert.Equal(20, Assert.Single(fighter.Buffs).Delta);
        var shown = Assert.IsType<GameFightTaxCollectorInformations>(fighter.Informations());
        Assert.Equal((3u, 9u, 20u), (shown.FirstNameId, shown.LastNameId, shown.Level));
    }

    [Fact]
    public async Task A_member_defends_the_collector_which_then_has_a_truce()
    {
        if (!_client) return;
        (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime) = (TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(1));
        var leader = Sit("Founder");
        var thief = Sit("Thief");
        Found(leader);
        var collector = await Hire(leader);
        await leader.StandOn(Dofus2Guilds.AltarMap);
        await thief.StandOn(OpenCountry);
        var actor = (await thief.Expect<MapComplementaryInformationsDataMessage>()).Actors.OfType<GameRolePlayTaxCollectorInformations>().Single();
        await thief.Send(new GameRolePlayTaxCollectorFightRequestMessage { TaxCollectorId = actor.ContextualId });
        await thief.EnterFight();
        await leader.Expect<TaxCollectorAttackedMessage>();
        Assert.IsType<TaxCollectorInformationsInWaitForHelpState>((await leader.Expect<TaxCollectorMovementAddMessage>()).Informations);
        Assert.Equal("Thief", (await leader.Expect<GuildFightPlayersEnemiesListMessage>()).PlayerInfo[0].Name);

        await leader.Send(new GuildFightJoinRequestMessage { TaxCollectorId = (int)collector.Id });
        await leader.Expect<GuildFightPlayersHelpersJoinMessage>();
        await leader.Send(new GuildFightLeaveRequestMessage { TaxCollectorId = (int)collector.Id, CharacterId = (uint)leader.Player.ActorId });
        await leader.Expect<GuildFightPlayersHelpersLeaveMessage>();
        await leader.Send(new GuildFightJoinRequestMessage { TaxCollectorId = (int)collector.Id });

        await leader.EnterFight();
        await thief.Expect<GameFightShowFighterMessage>(m => m.Informations.ContextualId == leader.Player.ActorId);
        Assert.Same(thief.Player.Fight, leader.Player.Fight);
        await thief.Send(new GameContextQuitMessage());
        Assert.False((await leader.Expect<TaxCollectorAttackedResultMessage>()).DeadOrAlive);
        Assert.NotNull(Store.CollectorOn(OpenCountry));
        Assert.Null(leader.Player.Fight);

        await thief.StandOn(OpenCountry);
        await thief.Send(new GameRolePlayTaxCollectorFightRequestMessage { TaxCollectorId = actor.ContextualId });
        await thief.Line(290);
    }

    [Fact]
    public async Task A_beaten_collector_leaves_what_it_held()
    {
        if (!_client) return;
        (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime) = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300));
        var leader = Sit("Founder");
        var thief = Sit("Thief");
        Found(leader);
        var collector = await Hire(leader);
        Dofus2Items.Give(collector.Bag, collector.Items, 289, 10);
        collector.Kamas = 70;
        await leader.StandOn(Dofus2Guilds.AltarMap);
        await thief.StandOn(OpenCountry);
        long before = thief.Player.Progress.Kamas;
        var actor = (await thief.Expect<MapComplementaryInformationsDataMessage>()).Actors.OfType<GameRolePlayTaxCollectorInformations>().Single();
        await thief.Send(new GameRolePlayTaxCollectorFightRequestMessage { TaxCollectorId = actor.ContextualId });
        await thief.EnterFight();
        await thief.Expect<GameFightTurnStartMessage>();
        await thief.Player.Fight!.WinAsync(thief.Player);
        var end = await thief.Expect<GameFightEndMessage>();
        Assert.Contains(end.Results, r => r is FightResultTaxCollectorListEntry);
        Assert.True((await leader.Expect<TaxCollectorAttackedResultMessage>()).DeadOrAlive);
        Assert.Equal(10, thief.Player.Inventory.Where(i => i.Gid == 289).Sum(i => i.Quantity));
        Assert.Equal(before + 70, thief.Player.Progress.Kamas);
        Assert.Null(Store.CollectorOn(OpenCountry));
    }

    // ----- what is sent: the prisms ---------------------------------------------------------------------------

    [Fact]
    public async Task A_prism_is_placed_defended_and_lost()
    {
        if (!_client) return;
        (Dofus2Fight.HelpTime, Dofus2Fight.EntryTime) = (TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(300));
        var angel = Sit("Angel", 100);
        var demon = Sit("Demon", 100);
        int subArea = Dofus2Maps.SubAreaOf(OpenCountry);
        var item = angel.Give(8990);
        await angel.StandOn(OpenCountry);
        await angel.Send(new ObjectUseMessage { ObjectUID = (uint)item.Uid });
        await angel.Line(148);
        Swear(angel, Alignments.Bonta);
        Swear(demon, Alignments.Brakmar);
        await angel.Send(new ObjectUseMessage { ObjectUID = (uint)item.Uid });
        var shown = (GameRolePlayPrismInformations)(await angel.Expect<GameRolePlayShowActorMessage>(m => m.Informations is GameRolePlayPrismInformations)).Informations;
        Assert.Equal(Dofus2Alignment.Bonta, shown.AlignInfos.AlignmentSide);
        var news = await demon.Expect<AlignmentSubAreaUpdateExtendedMessage>();
        Assert.Equal(((uint)subArea, Dofus2Alignment.Bonta), (news.SubAreaId, (int)news.Side));
        Assert.DoesNotContain(angel.Player.Inventory, i => i.Gid == 8990);

        await angel.Send(new PrismWorldInformationRequestMessage { Join = true });
        var world = await angel.Expect<PrismWorldInformationMessage>();
        Assert.Equal((1u, 7u, false), (world.NbSubOwned, world.ConqsTotal, world.SubAreasInformation.Single(s => s.SubAreaId == subArea).IsFightable));
        await angel.Send(new PrismUseRequestMessage());
        Assert.Empty((await angel.Expect<TeleportDestinationsListMessage>()).MapIds);
        await angel.Send(new LeaveDialogRequestMessage());

        await demon.StandOn(OpenCountry);
        Assert.Equal(Dofus2Alignment.Bonta, (await demon.Expect<MapComplementaryInformationsDataMessage>()).SubareaAlignmentSide);
        await demon.Send(new PrismAttackRequestMessage());
        await demon.Line(154);
        var prism = Store.PrismIn(subArea)!;
        Store.Remove(prism);
        Store.Place(prism with { PlacedAt = DateTime.UtcNow.AddDays(-1.5) });
        await demon.Send(new PrismAttackRequestMessage());
        await demon.EnterFight();
        await angel.Expect<PrismFightAttackedMessage>();
        await angel.Send(new PrismInfoJoinLeaveRequestMessage { Join = true });
        await angel.Expect<PrismInfoValidMessage>();
        Assert.Equal("Demon", (await angel.Expect<PrismFightAttackerAddMessage>()).CharactersDescription[0].Name);
        await angel.Send(new PrismFightJoinLeaveRequestMessage { Join = true });
        Assert.True((await angel.Expect<PrismFightDefenderAddMessage>()).InMain);
        await angel.EnterFight();
        await demon.Expect<GameFightTurnStartMessage>();
        int honour = Dofus2Alignment.Oaths.Of(angel.Player.Character.Id).Honour;
        await demon.Player.Fight!.WinAsync(demon.Player);
        await demon.Expect<GameFightEndMessage>();
        news = await demon.Expect<AlignmentSubAreaUpdateExtendedMessage>();
        Assert.Equal(Dofus2Alignment.Neutral, (int)news.Side);
        Assert.Null(Store.PrismIn(subArea));
        Assert.True(Dofus2Alignment.Oaths.Of(angel.Player.Character.Id).Honour < honour);
    }
}
