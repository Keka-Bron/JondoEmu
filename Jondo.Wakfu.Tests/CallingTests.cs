using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The archmonsters that only come to their dungeon when they are called, each in its own way.</summary>
public sealed class CallingTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Farmer = 64, Fisherman = 75;
    private const long Fields = 910, Kokokos = 295, Chafers = 296, Snappers = 912;

    private static readonly int Account = FakeAccounts.Staff.Length;
    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private WakfuConnection Me => _server.Parts.Population.Everybody().Single();
    private MonsterGroups Monsters => _server.Parts.Population.Monsters!;

    [Fact]
    public async Task The_seed_of_the_plants_calls_Dandel_from_its_own_patch_and_from_nowhere_else()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int seed = 11387, dandel = 1636;
        const long treasure = 26490;
        Item kind = new ItemBook(folder).Items[seed];
        using FakeClient client = await EnterAsync(folder, Fields, 21, 48);
        await BeatAsync(0);
        Assert.Equal(true, StateOf(Fields, treasure)?.Blocks);            // its room is done, and what is behind waits for the archmonster
        await _server.Items.GiveAsync(Me, seed, 1);
        long uid = Me.Belongings!.Bags.ToList().SelectMany(bag => Me.Belongings.In(bag.Uid)).First(item => item.Kind == seed).Uid;
        Task UseAsync(int x, int y) => client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(Assert.Single(kind.Actions).Id).Long(uid).Int(x).Int(y).ToArray());

        await UseAsync(21, 51);                                           // whoever is no farmer cannot
        await UseAsync(22, 48);
        await SettleAsync(client);
        _store.Storage.Crafts.Add(Account, Farmer, CraftExperience.Of(36));
        await UseAsync(22, 48);
        Assert.False((await client.WaitForAsync("DigEnds")).Bool());
        Assert.False(client.HasHeard("DigStarts", 0));

        await UseAsync(21, 51);
        WireReader begins = await client.WaitForAsync("DigStarts");
        Assert.Equal((Occupation.Begins, Occupation.Digging, Me.Character!.Id, 5000, 5, 21, 51), (begins.Byte(), begins.Short(), begins.Long(), begins.Int(), begins.Int(), begins.Int(), begins.Int()));
        Assert.Empty(Called(dandel));
        _clock.Ahead += TimeSpan.FromSeconds(5);
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Digging).ToArray());
        Assert.True((await client.WaitForAsync("DigEnds")).Bool());
        await Until(() => Called(dandel).Length == 1);
        MonsterGroup group = Called(dandel)[0];
        Assert.Equal([94, 95, 135, 1274, 1275, dandel], group.Monsters.Select(monster => monster.Kind.Id).Order());
        Assert.Equal((dandel, 25), (group.Monsters[0].Kind.Id, group.Area.Dungeon));
        Assert.Equal(0, Me.Belongings.Count(seed));                       // one seed, one archmonster
        Assert.False(_server.Callings.MaySow(Me, seed, group.Middle with { X = 21, Y = 51 }));

        await Monsters.BeatenAsync(group);
        Assert.NotEqual(true, StateOf(Fields, treasure)?.Blocks);
    }

    [Fact]
    public async Task A_seed_stays_in_the_dungeon_when_its_owner_goes()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, Fields, 21, 48);
        await _server.Items.GiveAsync(Me, 11387, 1);
        await GoAsync(client, 527, -9, -44);
        await Until(() => _server.Parts.Population.Everybody().SingleOrDefault()?.Character?.Place.World == 527);
        Assert.Equal(0, Me.Belongings!.Count(11387));
    }

    [Fact]
    public async Task Three_votes_for_which_the_wakfu_points_have_to_be_kept_open_the_room_of_Old_Binson()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int binson = 1751, paper = 11423, voted = 11424, forCall = 1105, forTreasure = 1106;
        const long urn = 13349, door = 13348, treasure = 13347;
        long[] chests = [13564, 13565, 13566];
        using FakeClient client = await EnterAsync(folder, Kokokos, 0, 5);

        // In the first room somebody ends a turn with too few of them, and its chest never comes.
        MonsterGroup first = Assert.Single(In(0));
        await _server.Parts.Fights.AttackAsync(Me, first.Monsters[0].Id);
        await client.WaitForAsync("FightCreationEnd");
        await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        await MomentAsync(client, 1284, 20337);
        Fight fight = _server.Parts.Fights.Of(Me)!;
        Fighter self = fight.Fighters.Single(each => each.Who.IsPlayer);
        for (int left = 400; left > 0 && fight.Current != self; left--)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(25);
        }

        Assert.Equal(self, fight.Current);
        self.WakfuPoints = 3;                             // four, by the client in French and Spanish; only its English says six
        await client.SayAsync("FighterTurnEndRequest", WorldChannel, []);
        await MomentAsync(client, 1284, 20338);
        await Monsters.BeatenAsync(first);
        Assert.False(StateOf(Kokokos, chests[0])!.Visible);

        await BeatAsync(1);
        await BeatAsync(2);
        Assert.Equal((true, true), (StateOf(Kokokos, chests[1])!.Visible, StateOf(Kokokos, chests[1])!.Usable));
        await UseAsync(Kokokos, chests[0], 1705);
        await UseAsync(Kokokos, chests[1], 1705);
        await UseAsync(Kokokos, chests[1], 1705);                         // it has one, and only once
        await UseAsync(Kokokos, chests[2], 1705);
        Assert.Equal(2, Me.Belongings!.Count(paper));

        await UseAsync(Kokokos, urn, forCall);
        await UseAsync(Kokokos, urn, forCall);
        Assert.Equal((0, 2), (Me.Belongings.Count(paper), Me.Belongings.Count(voted)));
        await _server.Items.GiveAsync(Me, paper, 1);
        await UseAsync(Kokokos, urn, forTreasure);                        // whoever has voted for the one cannot want the other
        Assert.Equal(1, Me.Belongings.Count(paper));
        Assert.Equal((true, true), (StateOf(Kokokos, door)!.Blocks, StateOf(Kokokos, treasure)!.Blocks));
        Assert.Empty(Called(binson));
        await UseAsync(Kokokos, urn, forCall);
        Assert.Equal((false, true), (StateOf(Kokokos, door)!.Blocks, StateOf(Kokokos, treasure)!.Blocks));
        Assert.Equal([1751, 1753, 4728, 4728], Assert.Single(Called(binson)).Monsters.Select(monster => monster.Kind.Id));
    }

    /// <summary>The client does not say the number of an action but its place among those of the element: 0 is the first and 31 the second.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(31, 0)]
    public async Task The_two_ways_of_the_urn_are_told_by_their_place(int asked, int voted)
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, Kokokos, -16, -91);
        await _server.Items.GiveAsync(Me, 11423, 1);
        await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(13349).Short(asked).ToArray());
        await SettleAsync(client);
        await Until(() => Me.Belongings!.Count(11423) == 0);
        Assert.Equal(voted, Me.Belongings!.Count(11424));
    }

    /// <summary>The client's English says six; its French, which is what it was written in, its Spanish and the players say four.</summary>
    [Fact]
    public void Four_wakfu_points_are_enough_for_the_ballot_papers()
    {
        if (MapTests.Client is null)
            return;
        CallingOrdeal ordeal = Calling.Load(new WakfuSettings().ContentFolder)[Kokokos].Ordeal!;
        bool With(int points) => CallingHandler.Keeps(ordeal, new Fighter(new Challenger(1, ActorKind.Player, 1, 50, new Place(1, 0, 0, 0)) { Health = 100, WakfuPoints = 6 }, 0, new Cell(0, 0, 0)) { WakfuPoints = points });
        Assert.True(With(4));
        Assert.False(With(3));
    }

    [Fact]
    public void Half_the_health_is_enough_and_less_is_not()
    {
        var ordeal = new CallingOrdeal(CallingOrdeal.Health, 50, [0], [1], 2, 3, [4], [5], [6]);
        static Fighter Of(int health)
        {
            var one = new Fighter(new Challenger(1, ActorKind.Player, 1, 50, new Place(1, 0, 0, 0)) { Health = 100 }, 0, new Cell(0, 0, 0));
            one.Hurt(100 - health);
            return one;
        }

        Assert.True(CallingHandler.Keeps(ordeal, Of(50)));
        Assert.False(CallingHandler.Keeps(ordeal, Of(49)));
    }

    [Fact]
    public async Task The_three_bones_of_the_chests_call_Chafaldrag_once_the_king_is_beaten()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int drag = 1750;
        const long bowl = 13330;
        Assert.Equal([11417, 11418, 11419], Offering.All(folder)[151].Wants.Keys.Order());
        Assert.All(Offering.All(folder)[151].Wants.Values, quantity => Assert.Equal(1, quantity));
        using FakeClient client = await EnterAsync(folder, Chafers, 76, -10);
        Task GiveAsync(params int[] bones) => client.SayAsync("ReceptacleFillRequest", WorldChannel,
            bones.Aggregate(new WireWriter().Long(0), (writer, bone) => writer.Int(bone).Int(1)).ToArray());
        foreach (int room in new[] { 0, 2, 4 })
            await BeatAsync(room);
        foreach (long chest in new[] { 13561L, 13562L, 13563L })
            await UseAsync(Chafers, chest, 1104);
        Assert.Equal((1, 1, 1), (Me.Belongings!.Count(11417), Me.Belongings.Count(11418), Me.Belongings.Count(11419)));
        await GiveAsync(11417, 11418, 11419);
        await SettleAsync(client);
        Assert.Equal(1, Me.Belongings.Count(11417));                      // the king is still there

        await BeatAsync(5);
        await _server.Callings.LookAsync(Me, opens: true);
        await client.WaitForAsync("ReceptacleContent");
        await GiveAsync(11417, 11418);
        WireReader content = await client.WaitForAsync("ReceptacleContent");
        Assert.Equal((bowl, 0L, (short)2), (content.Long(), content.Long(), content.Short()));
        Assert.Equal([(11417, 1), (11418, 1)], new[] { (content.Int(), content.Int()), (content.Int(), content.Int()) }.Order());
        Assert.Empty(Called(drag));
        await GiveAsync(11418, 11419);                                    // it has that one already
        await Until(() => Called(drag).Length == 1);
        Assert.Equal((0, 0, 0), (Me.Belongings.Count(11417), Me.Belongings.Count(11418), Me.Belongings.Count(11419)));
        Assert.Equal(drag, Called(drag)[0].Monsters[0].Kind.Id);
        Assert.False(StateOf(Chafers, bowl)!.Usable);
        WireReader away = await client.WaitForAsync("LooksAway");         // or its client stays busy with the bowl
        Assert.Equal((2, 17, Me.Character!.Id), (away.Byte(), away.Short(), away.Long()));
    }

    [Fact]
    public async Task The_levers_in_their_order_open_the_way_to_the_shoal_where_Leviatun_is_fished()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int leviatun = 4889;
        const long door = 24202;
        long[] levers = [24204, 24206, 24207];
        _server.Callings.Shuffle = order => Array.Reverse(order);
        using FakeClient client = await EnterAsync(folder, Snappers, 61, -13);
        await PullAsync(levers[2], levers[1], levers[0]);                 // those of the room are still there
        await BeatAsync(0);
        await BeatAsync(1);
        await BeatAsync(2);
        Assert.True(StateOf(Snappers, door)!.Blocks);
        await PullAsync(levers);
        Assert.True(StateOf(Snappers, door)!.Blocks);                     // that was not the order, and they are up again
        Assert.All(levers, lever => Assert.Equal((1, true), (StateOf(Snappers, lever)!.State, StateOf(Snappers, lever)!.Usable)));
        await PullAsync(levers[2]);
        Assert.Equal((2, false), (StateOf(Snappers, levers[2])!.State, StateOf(Snappers, levers[2])!.Usable));
        await PullAsync(levers[1], levers[0]);
        Assert.False(StateOf(Snappers, door)!.Blocks);
        await MomentAsync(client, 1796, 14736);

        ResourceFields fields = _server.Crafts.Fields!;
        Place here = Me.Character!.Place;
        GrowingResource shoal = Assert.Single(fields.In(here));
        Assert.Empty(fields.In(here with { Copy = here.Copy + 1 }));      // each copy has its own
        Assert.Empty(Called(leviatun));
        Collect fish = Assert.Single(shoal.Kind.Steps[shoal.Step]);
        Assert.Equal((Fisherman, 36), (fish.Craft, fish.Level));
        Task FishAsync() => client.SayAsync("CollectRequest", WorldChannel, new ProtoWriter().Number(1, fish.Id).Number(2, shoal.Place.X).Number(3, shoal.Place.Y).ToArray());
        await FishAsync();
        await SettleAsync(client);
        _store.Storage.Crafts.Add(Account, Fisherman, CraftExperience.Of(36));
        await FishAsync();
        await client.WaitForAsync("CollectStarts");
        _clock.Ahead += TimeSpan.FromMilliseconds(fish.Milliseconds);
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting).ToArray());
        await Until(() => Called(leviatun).Length == 1);
        MonsterGroup group = Called(leviatun)[0];
        Assert.Equal([4889, 4723, 4724, 4725, 4726], group.Monsters.Select(monster => monster.Kind.Id));
        Assert.Equal(group.Monsters.Select(monster => monster.Id), await MomentAsync(client, 1796, 14737));
        Assert.DoesNotContain(shoal.Kind.Steps.GetValueOrDefault(shoal.Step) ?? [], collect => collect.Craft == Fisherman && collect.Id == fish.Id);

        async Task PullAsync(params long[] order)
        {
            foreach (long lever in order)
                await UseAsync(Snappers, lever, 1094);
        }
    }

    /// <summary>An archmonster that is called is fought on the ground of its room, the same from wherever it is attacked.</summary>
    [Fact]
    public void Whoever_is_called_to_a_room_is_fought_on_the_ground_of_that_room()
    {
        if (MapTests.Client is not { } folder)
            return;
        var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
        Calling[] callings = [.. Calling.Load(new WakfuSettings().ContentFolder).Values];
        Assert.Equal(4, callings.Length);
        foreach (Calling calling in callings)
        {
            DungeonPlan plan = dungeons.PlanOf(calling.World)!;
            Place at = plan.Rooms.SelectMany(room => room.Cells.Keys).MinBy(cell => (Math.Abs(cell.X - calling.At[0]) + Math.Abs(cell.Y - calling.At[1]), cell.X, cell.Y));
            var bare = new MonsterArea(calling.World, at.X, at.Y, 2, 1, [calling.Leader]);
            Assert.Null(dungeons.FieldOf(bare));
            Arena field = dungeons.FieldOf(dungeons.InRoom(bare, plan, at))!;
            Assert.True(field.Count >= Arena.Least + 1 + calling.With.Count, $"{calling.World}: {field.Count} cells");
            Assert.Contains(field.All, cell => Math.Abs(cell.X - at.X) + Math.Abs(cell.Y - at.Y) <= 2);
            if (dungeons.AreasOf(calling.World).LastOrDefault(area => area.Room == plan.RoomOf(at)) is { } own)
                Assert.Equal(dungeons.FieldOf(own)!.All.ToHashSet(), field.All.ToHashSet());
        }
    }

    /// <summary>What is said of the callings has to be in the client: their things, their rooms and their kinds.</summary>
    [Fact]
    public void All_that_the_callings_name_is_in_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        var elements = new WorldElements(folder);
        IReadOnlyDictionary<int, Item> items = new ItemBook(folder).Items;
        IReadOnlyDictionary<long, Calling> all = Calling.Load(new WakfuSettings().ContentFolder);
        Assert.Equal([Kokokos, Chafers, Fields, Snappers], all.Keys.Order());
        foreach (Calling calling in all.Values)
        {
            DungeonPlan plan = dungeons.PlanOf(calling.World)!;
            Assert.Equal(MonsterRank.Archmonster, kinds[calling.Leader].Rank);
            Assert.All(calling.With, kind => Assert.Equal(kinds[calling.Leader].Family, kinds[kind].Family));
            Assert.All(calling.Things, item => Assert.Contains(item, items.Keys));
            Assert.All(calling.Opens.Concat(calling.Behind), id => Assert.NotEmpty(plan.GatesOf(id)));
            Assert.Contains(plan.Rooms, room => room.Cells.Keys.Any(cell => (cell.X, cell.Y) == (calling.At[0], calling.At[1])));
            Assert.All([.. calling.Ordeal?.Chests ?? [], .. calling.Levers?.Elements ?? []], id => Assert.Equal(ElementKind.Activable, elements.Of(calling.World)[id].Kind));
            Assert.All(calling.Ordeal?.Rooms ?? [], room => Assert.Equal(1, plan.Rooms[room].Groups));
            // Nobody has to call it to get to the boss.
            HashSet<int> beaten = [];
            foreach (DungeonRoom room in plan.Rooms.Where(room => room.Groups > 0).OrderBy(room => room.Id == plan.Last).ThenBy(room => room.Id))
            {
                Assert.Contains(room.Id, plan.Open(beaten, gate => !gate.Elements.Any(each => calling.Opens.Contains(each.Id) || calling.Behind.Contains(each.Id) || calling.Urn?.Treasure.Contains(each.Id) == true) ? null : true).Rooms);
                beaten.Add(room.Id);
            }
        }
    }

    /// <summary>A seed of monsters goes in the ground like the others, and in a moment they are out.</summary>
    [Fact]
    public async Task A_seed_of_monsters_grows_into_one_or_two_of_its_family()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int tofus = 7358, family = 81;
        ItemAction action = Assert.Single(new ItemBook(folder).Items[tofus].Actions);
        using FakeClient client = await EnterAsync(folder, 527, -91, -86, copies: false);
        ResourceFields fields = _server.Crafts.Fields!;
        Place here = Me.Character!.Place;
        int sprout = int.Parse(action.Values[3]);
        Place soil = (from x in Enumerable.Range(-4, 9) from y in Enumerable.Range(-4, 9) select here with { X = here.X + x, Y = here.Y + y }).First(cell => fields.FloorAt(cell) is { } floor && fields.WouldGrow(sprout, floor));
        await _server.Items.GiveAsync(Me, tofus, 1);
        _store.Storage.Crafts.Add(Account, 74, CraftExperience.Of(10));
        _server.Crafts.PlantRoll = () => 0;
        HashSet<long> before = [.. Monsters.With(here).Select(group => group.Id)];
        long uid = Me.Belongings!.Bags.ToList().SelectMany(bag => Me.Belongings.In(bag.Uid)).First(item => item.Kind == tofus).Uid;
        await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(action.Id).Long(uid).Int(soil.X).Int(soil.Y).ToArray());
        await client.WaitForAsync("PlantStarts");
        _clock.Ahead += TimeSpan.FromSeconds(3);
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Planting).ToArray());
        await client.WaitForAsync("PlantEnds");
        await Until(() => fields.At(soil) is { Planted: true });
        MonsterGroup[] Out() => [.. Monsters.With(here).Where(group => !before.Contains(group.Id) && group.Area is { Passing: true, Leader: 0 } area && (area.X, area.Y) == (soil.X, soil.Y))];   // a horde may come meanwhile
        for (int looks = 300; looks > 0 && Out().Length == 0; looks--)
        {
            _clock.Ahead += TimeSpan.FromSeconds(1);
            _clock.Advance(TimeSpan.FromSeconds(5));      // when what grows is looked at
            await Task.Delay(50);
        }

        MonsterGroup group = Assert.Single(Out());
        Assert.InRange(group.Monsters.Count, 1, 2);
        Assert.All(group.Monsters, monster => Assert.Equal((family, MonsterRank.Common), (monster.Kind.Family, monster.Kind.Rank)));
        Assert.Null(fields.At(soil));
    }

    private MonsterGroup[] Called(int leader) => [.. Monsters.With(Me.Character!.Place).Where(group => group.Monsters[0].Kind.Id == leader)];

    private MonsterGroup[] In(int room) => [.. Monsters.With(Me.Character!.Place, fighting: true).Where(group => group.Area is { Passing: false } area && area.Room == room)];

    /// <summary>What waits in a room is beaten, and the player comes back to where it was: it is taken on to the next room, and what these tests use is in this one.</summary>
    private async Task BeatAsync(int room)
    {
        Place was = Me.Character!.Place;
        foreach (MonsterGroup group in In(room))
            await Monsters.BeatenAsync(group);
        Me.Character = Me.Character with { Place = was };
    }

    private ElementState? StateOf(long world, long id)
    {
        WorldElement element = new WorldElements(MapTests.Client!).Of(world)[id];
        return _server.Callings.StateOf(Me.Character!.Place, element) ?? _server.Doors.StateOf(Me.Character.Place, element);
    }

    private Task UseAsync(long world, long id, int action) => _server.Callings.UseAsync(Me, new WorldElements(MapTests.Client!).Of(world)[id], action);

    /// <summary>Waits until the server has done all that it has been asked for.</summary>
    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await client.WaitForAsync("PingResult");
    }

    /// <summary>Waits for a moment of a scene, whatever others there are.</summary>
    /// <returns>What it is told.</returns>
    private static async Task<long[]> MomentAsync(FakeClient client, int scene, int moment)
    {
        while (true)
        {
            WireReader body = await client.WaitForAsync("SceneMoment");
            body.Bool();
            if ((body.Int(), body.Int()) == (moment, scene))
                return [.. Enumerable.Range(0, body.Byte()).Select(_ => body.Long())];
        }
    }

    private async Task<FakeClient> EnterAsync(string folder, long world, int x, int y, bool copies = true)
    {
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(200) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await GoAsync(client, world, x, y);
        await Until(() => _server.Parts.Population.Everybody().SingleOrDefault()?.Character is { } one && one.Place.World == world && one.Place.Copy != 0 == copies && Monsters.With(one.Place).Count > 0);
        return client;
    }

    private static async Task GoAsync(FakeClient client, long world, int x, int y)
    {
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {x} {y}").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
    }

    private static async Task Until(Func<bool> holds)
    {
        for (int left = 400; left > 0 && !holds(); left--)
            await Task.Delay(25);
        Assert.True(holds());
    }
}
