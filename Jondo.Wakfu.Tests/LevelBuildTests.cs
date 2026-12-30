using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Tests;

/// <summary>The builds of other levels: those that a player makes, and those that a character has by itself for each bracket.</summary>
public sealed class LevelBuildTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Accessory = (int)WornAt.Accessory;

    /// <summary>A breastplate of level 50 that anybody can wear.</summary>
    private const int Breastplate = 15290;
    private const long Tofus = 1087;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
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

    private async Task<(FakeClient Client, WakfuConnection Side)> EnterAsync(int level, Build? own = null)
    {
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(level) })!.Id;
        if (own is not null)
            _store.Storage.Builds.Save(id, own);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await LoadedAsync(client);
        return (client, _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id));
    }

    private static async Task LoadedAsync(FakeClient client)
    {
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        while (new WireReader((await client.WaitForAsync("ActorSpawnPhase")).Rest()).Bool())
        {
        }
    }

    private static async Task<BuildSaved> SaveAsync(FakeClient client, WakfuConnection side, int index, int level, Dictionary<int, long>? worn = null)
    {
        var sheet = new ProtoWriter().Number(1, index).Text(2, "Mine").Number(3, level).Number(7, 5);
        byte[] gear = [];
        if (worn is not null)
        {
            var all = new ProtoWriter();
            foreach (var (position, uid) in worn)
                all.Message(1, new ProtoWriter().Number(1, uid).Number(2, position));
            gear = all.Number(53, level).ToArray();
        }

        await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(side.Character!.Id).Block(sheet.ToArray()).Block(gear).Block([]).Block([]).ToArray());
        WireReader reply = await client.WaitForAsync("BuildNow");
        reply.Long();
        reply.Int();
        return (BuildSaved)reply.Byte();
    }

    private static byte[] Which(WakfuConnection side, int index) => new WireWriter().Long(side.Character!.Id).Byte(index).ToArray();

    [Fact]
    public void Brackets_go_as_the_client_has_them()
    {
        Assert.Equal((20, 20, 35, 200, 215), (LevelBracket.Holding(1)!.Level, LevelBracket.Holding(20)!.Level, LevelBracket.Holding(21)!.Level, LevelBracket.Holding(200)!.Level, LevelBracket.Holding(201)!.Level));
        Assert.Null(LevelBracket.Holding(231));
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Assert.All(LevelBracket.All, bracket =>
        {
            Item emblem = book.Items[bracket.Emblem];
            Assert.True(emblem.Level <= bracket.Level && emblem.Effects.Count > 5);
            Assert.Contains(WornAt.Accessory, book.Types[emblem.Type].Positions);
        });
        Assert.All(Dungeon.All(folder).Values.Where(dungeon => dungeon.HasStasis), dungeon =>
            Assert.True(dungeon.HighestLevel >= dungeon.Level && (LevelBracket.Of(dungeon.HighestLevel) is not null || dungeon.HighestLevel == WakfuRules.MostLevel)));
        var abilities = new AbilityBook(folder);
        Assert.All(LevelBracket.All, bracket =>
        {
            IReadOnlyDictionary<int, int> points = BuildHandler.Spread(abilities, bracket.Level);
            Assert.True(abilities.Allows(points, bracket.Level));
            Assert.Equal(abilities.Categories.Sum(category => category.PointsAt(bracket.Level)), points.Values.Sum());
        });
    }

    [Fact]
    public async Task A_character_has_a_build_for_each_bracket_and_makes_its_own_besides()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(200);
        using (client)
        {
            CharacterBuilds builds = side.Builds!;
            Build[] brackets = [.. builds.All.Where(build => build.IsFixed)];
            Assert.Equal([20, 35, 50, 65, 80, 95, 110, 125, 140, 155, 170, 185, 200], brackets.Select(build => build.Level));
            Assert.All(brackets, build => Assert.Equal((0, 0), (build.Worn.Count, build.Points.Count)));     // its own one has none either
            Assert.Empty(side.Belongings!.Equipment);
            Assert.Equal(brackets.Select(build => build.Level), _store.Storage.Builds.Of(side.Character!.Id).Builds.Where(build => build.IsFixed).Select(build => build.Level));

            int mine = builds.NextIndex, fifty = brackets.Single(build => build.Level == 50).Index;
            Assert.Equal(BuildSaved.WrongLevel, await SaveAsync(client, side, mine, 37));
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, mine, 50));
            Assert.Equal((50, false, 1), (builds.Find(mine)!.Level, builds.Find(mine)!.IsFixed, builds.Made));
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, mine, 65));
            Assert.Equal(BuildSaved.FixedLevel, await SaveAsync(client, side, fifty, 65));
            Assert.Equal(BuildSaved.FixedLevel, await SaveAsync(client, side, 0, 50));

            await client.SayAsync("BuildUseRequest", WorldChannel, Which(side, fifty));
            await client.WaitForAsync("BuildInUse");
            await _server.Parts.Fights.HealAsync(side);
            Assert.Equal(50, builds.Current.LevelAt(200));

            await client.SayAsync("BuildDeleteRequest", WorldChannel, Which(side, brackets[0].Index));
            WireReader kept = await client.WaitForAsync("BuildGone");
            Assert.Equal((side.Character!.Id, brackets[0].Index, true), (kept.Long(), kept.Byte(), kept.Bool()));
            await client.SayAsync("BuildDeleteRequest", WorldChannel, Which(side, mine));
            WireReader gone = await client.WaitForAsync("BuildGone");
            Assert.Equal((side.Character!.Id, mine, false), (gone.Long(), gone.Byte(), gone.Bool()));
        }
    }

    [Fact]
    public async Task A_level_build_copies_the_points_of_the_own_one_as_far_as_they_go()
    {
        if (MapTests.Client is not { } folder)
            return;
        var abilities = new AbilityBook(folder);
        AbilityCategory kind = abilities.Categories[0];
        int first = kind.Abilities[0], third = kind.Abilities[2];
        var own = new Dictionary<int, int> { [first] = 3, [third] = kind.PointsAt(200) - 3 };
        (FakeClient client, WakfuConnection side) = await EnterAsync(200, new Build(0, "Mine") { Points = own });
        using (client)
            Assert.All(side.Builds!.All.Where(build => build.IsFixed), build =>
            {
                Assert.True(abilities.Allows(build.Points, build.Level));
                int most = abilities.Abilities[third].Max is > 0 and var max ? max : int.MaxValue;
                int kept = Math.Min(most, kind.PointsAt(build.Level)), rest = Math.Min(3, kind.PointsAt(build.Level) - kept);
                Assert.Equal((kept, rest), (build.Points[third], build.Points.GetValueOrDefault(first)));   // the one with most goes first
                Assert.Equal(rest > 0 ? 2 : 1, build.Points.Count);
            });
    }

    [Fact]
    public async Task Level_builds_that_were_spread_evenly_become_copies_once()
    {
        if (MapTests.Client is not { } folder)
            return;
        var abilities = new AbilityBook(folder);
        int first = abilities.Categories[0].Abilities[0];
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(80) })!.Id;
        var builds = _store.Storage.Builds;
        var mine = new Dictionary<int, int> { [first] = 1 };
        builds.Save(id, new Build(0, "Mine") { Points = new Dictionary<int, int> { [first] = 9 } });
        builds.Save(id, new Build(1, "") { Level = 20, IsFixed = true, Points = BuildHandler.Spread(abilities, 20) });
        builds.Save(id, new Build(2, "") { Level = 35, IsFixed = true, Points = mine });
        for (int times = 0; times < 2; times++)
        {
            (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
            using (client)
            {
                await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
                await client.WaitForAsync("EnterWorld");
            }

            var kept = builds.Of(id).Builds;
            Assert.Equal(times == 0 ? abilities.Categories[0].PointsAt(20) : 1, kept.Single(build => build.Level == 20).Points[first]);
            Assert.Equal(mine, kept.Single(build => build.Level == 35).Points);
            if (times == 0)
                builds.Save(id, kept.Single(build => build.Level == 20) with { Points = BuildHandler.Spread(abilities, 20) });
        }
    }

    /// <summary>For its client pets and mounts are of no level; what goes at the neck and in the place of the emblem has one like the rest.</summary>
    [Fact]
    public async Task A_level_build_keeps_a_mount_and_a_pet_of_any_level_with_its_equipment()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Item Of(WornAt place, Func<Item, bool> which) => book.Items.Values.First(item => item.MostSockets == 0 && item.Set == 0 && which(item)
            && book.Types.GetValueOrDefault(item.Type)?.Positions.Contains(place) == true);
        Item mount = Of(WornAt.Mount, item => item.Level > 20 && book.Pets.ContainsKey(item.Id)), pet = Of(WornAt.Pet, item => book.Pets.ContainsKey(item.Id)),
            low = Of(WornAt.Accessory, item => item.Level is > 0 and <= 20 && !LevelBracket.IsEmblem(item.Id)), high = Of(WornAt.Accessory, item => item.Level is > 20 and < 200 && !LevelBracket.IsEmblem(item.Id));
        (FakeClient client, WakfuConnection side) = await EnterAsync(200);
        using (client)
        {
            long Get(Item kind)
            {
                side.Belongings!.Add(kind.Id, 1, out _);
                return side.Belongings.Bags.SelectMany(bag => side.Belongings.In(bag.Uid)).First(item => item.Kind == kind.Id).Uid;
            }

            int twenty = side.Builds!.All.Single(build => build is { IsFixed: true, Level: 20 }).Index;
            Dictionary<int, long> all = new() { [(int)WornAt.Mount] = Get(mount), [(int)WornAt.Pet] = Get(pet), [Accessory] = Get(low) };
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, twenty, 20, all));
            Assert.Equal(all.OrderBy(each => each.Key), side.Builds.Find(twenty)!.Worn.OrderBy(each => each.Key));
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, twenty, 20));                   // what is worn is not sent when it is the same

            Assert.Equal(BuildSaved.SomeItemsLeftOut, await SaveAsync(client, side, twenty, 20, new(all) { [Accessory] = Get(high) }));
            Assert.DoesNotContain(side.Builds.Find(twenty)!.Worn.Values, uid => side.Belongings!.Find(uid)!.Kind == high.Id);
        }
    }

    /// <summary>
    /// The builds of up to v1.1.9 wore an emblem when they could not wear what their character has. On coming in they get what a new one would; what a
    /// player had put in one is left alone, and so is an emblem in a build of its own.
    /// </summary>
    [Fact]
    public async Task Level_builds_lose_the_emblem_they_had_by_themselves()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Experience = Experience.Of(80) })!.Id;
        var (items, saved) = (_store.Storage.Items, _store.Storage.Builds);
        const int chest = (int)WornAt.Chest;
        long Worn(int kind)
        {
            long uid = items.NextUid();
            items.Save([new OwnedItem(uid, id, kind) { Bag = OwnedItem.Worn, Quantity = 1 }], []);
            return uid;
        }

        long plate = Worn(Breastplate), other = Worn(Breastplate), ofTwenty = Worn(LevelBracket.Of(20)!.Emblem), ofFifty = Worn(LevelBracket.Of(50)!.Emblem), its = Worn(LevelBracket.Of(35)!.Emblem);
        saved.Save(id, new Build(0, "Mine") { Worn = new Dictionary<int, long> { [chest] = plate } });
        saved.Save(id, new Build(1, "") { Level = 20, IsFixed = true, Worn = new Dictionary<int, long> { [Accessory] = ofTwenty } });
        saved.Save(id, new Build(2, "") { Level = 50, IsFixed = true, Worn = new Dictionary<int, long> { [Accessory] = ofFifty } });
        saved.Save(id, new Build(3, "") { Level = 65, IsFixed = true, Worn = new Dictionary<int, long> { [chest] = other } });
        saved.Save(id, new Build(4, "Own") { Level = 35, Worn = new Dictionary<int, long> { [Accessory] = its } });
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await LoadedAsync(client);
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            CharacterBuilds builds = side.Builds!;
            Dictionary<int, long[]> worn = builds.All.Where(build => build.IsFixed).ToDictionary(build => build.Level, build => build.Worn.Values.ToArray());
            Assert.Equal([20, 35, 50, 65, 80], worn.Keys.Order());
            Assert.Empty(worn[20]);
            Assert.Empty(worn[35]);
            Assert.Equal([plate], worn[50]);
            Assert.Equal([other], worn[65]);
            Assert.Equal([plate], worn[80]);
            Assert.Equal((Accessory, its), builds.Find(4)!.Worn.Select(each => (each.Key, each.Value)).Single());
            Assert.Equal([its], side.Belongings!.Equipment.Where(item => LevelBracket.IsEmblem(item.Kind)).Select(item => item.Uid));

            // An emblem stands for everything, and goes with nothing else.
            int mine = builds.NextIndex;
            Assert.Equal(BuildSaved.SomeItemsLeftOut, await SaveAsync(client, side, mine, 50, new() { [chest] = plate, [Accessory] = its }));
            Assert.Equal(plate, Assert.Single(builds.Find(mine)!.Worn).Value);
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, builds.All.Single(build => build is { IsFixed: true, Level: 50 }).Index, 50, []));
            Assert.Empty(builds.All.Single(build => build is { IsFixed: true, Level: 50 }).Worn);
        }
    }

    [Fact]
    public async Task Getting_to_a_bracket_gives_its_build_with_what_one_has()
    {
        if (MapTests.Client is not { } folder)
            return;
        int health = new AbilityBook(folder).Categories[0].Abilities[0];
        (FakeClient client, WakfuConnection side) = await EnterAsync(49, new Build(0, "Mine") { Points = new Dictionary<int, int> { [health] = 7 } });
        using (client)
        {
            CharacterBuilds builds = side.Builds!;
            Assert.Single(builds.All);
            Assert.Equal(BuildSaved.TooSoon, await SaveAsync(client, side, 1, 35));
            client.Heard.Clear();

            await _server.Parts.Quests.EarnAsync(side, Experience.Of(50) - Experience.Of(49));
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
            Assert.Equal([20, 35, 50], client.Heard.Where(each => each.Name == "LevelBuildOpened").Select(each =>
            {
                var body = new WireReader(each.Body);
                Assert.Equal(side.Character!.Id, body.Long());
                body.Byte();
                return (int)body.Short();
            }));
            // Its client only shows them above level 50, and so it is told one more.
            var levels = new WireReader(client.Heard.Single(each => each.Name == FakeClient.HeardAs("Company")).Body);
            Assert.Equal((2, 0, 1, side.Character!.Id, 51), (levels.Int(), levels.Int(), levels.Int(), levels.Long(), levels.Short()));
            Assert.Equal(7, builds.All.Single(build => build.Level == 50).Points[health]);
            Assert.Equal(BuildSaved.Ok, await SaveAsync(client, side, builds.NextIndex, 35));
        }
    }

    [Fact]
    public async Task A_competitive_dungeon_is_played_with_the_build_of_its_bracket()
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(200);
        using (client)
        {
            var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
            Place outside = side.Character!.Place;
            client.Heard.Clear();
            await _server.World.TravelAsync(side, dungeons.PlanOf(Tofus)!.Door!.Value, Stasis.Normal, competitive: true);
            await client.WaitForAsync("EnterWorld");
            Assert.Contains(client.Heard, each => each.Name == "BuildInUse");    // its client takes no other level once inside
            Assert.Equal((20, true), (side.Builds!.Current.Level, side.Builds.Current.IsFixed));
            await LoadedAsync(client);
            Assert.Equal(20, side.Builds.Current.Level);
            Assert.NotNull(_store.Storage.Builds.Before(side.Character.Id));

            await _server.World.TravelAsync(side, outside);
            await client.WaitForAsync("EnterWorld");
            await LoadedAsync(client);
            Assert.Equal(0, side.Builds.InUse);
            Assert.Null(_store.Storage.Builds.Before(side.Character.Id));
        }
    }

    /// <summary>A hero that was cut off with its player in a dungeon of level 20 came with that build to one of level 50, and stayed so in it.</summary>
    [Fact]
    public async Task Whoever_is_still_lowered_by_another_dungeon_gets_the_level_of_this_one()
    {
        const long cracklers = 1224;
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, WakfuConnection side) = await EnterAsync(200);
        using (client)
        {
            var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
            foreach ((long world, int level) in new[] { (Tofus, 20), (cracklers, 50) })
            {
                await _server.World.TravelAsync(side, dungeons.PlanOf(world)!.Door!.Value, Stasis.Normal, competitive: true);
                await client.WaitForAsync("EnterWorld");
                await LoadedAsync(client);
                Assert.Equal(level, side.Builds!.Current.Level);
                Assert.Equal(0, _store.Storage.Builds.Before(side.Character!.Id));
            }
        }
    }

    [Theory]
    [InlineData(200, 20, 20, 100_000)]
    [InlineData(200, 20, 50, 16_000)]                    // somebody of level 50 is with it
    [InlineData(200, 20, 200, 1_000)]
    [InlineData(200, 200, 200, 1_000)]
    [InlineData(30, 30, 200, 1_000)]
    public void Fighting_below_the_own_level_teaches_more(int own, int played, int highest, long learnt) =>
        Assert.Equal(learnt, ModulatedExperience.Of(1_000, own, played, highest));

    [Fact]
    public void Builds_of_before_the_brackets_are_read()
    {
        using var alive = new SqliteConnection($"Data Source=old-{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        alive.Open();
        using (SqliteCommand command = alive.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE WakfuBuilds (Owner INTEGER NOT NULL, Build INTEGER NOT NULL, Name TEXT NOT NULL, Level INTEGER NOT NULL, Icon INTEGER NOT NULL, Worn TEXT NOT NULL,
                    Active TEXT, Passive TEXT, Mechanic INTEGER NOT NULL, Points TEXT NOT NULL, InUse INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (Owner, Build));
                INSERT INTO WakfuBuilds VALUES (7, 0, 'Mine', -1, 3, '', NULL, NULL, 0, '', 1);
                """;
            command.ExecuteNonQuery();
        }

        var store = new SqliteBuilds(alive.ConnectionString);
        Assert.False(Assert.Single(store.Of(7).Builds).IsFixed);
        store.Save(7, new Build(1, "") { Level = 20, IsFixed = true });
        store.Remember(7, 0);
        store = new SqliteBuilds(alive.ConnectionString);
        Assert.True(store.Of(7).Builds[1].IsFixed);
        Assert.Equal(0, store.Before(7));
        store.Remember(7, null);
        Assert.Null(store.Before(7));
    }
}
