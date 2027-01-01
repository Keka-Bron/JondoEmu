using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The haven places: fences, buildings and the creatures that live in them.</summary>
public sealed class RanchTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>The key of the first ranch, a fence, a feeder and a creature, and the items that give them.</summary>
    private const int KeyOfTheFirst = 32864, Fence = 6, FenceItem = 33111, CreatureItem = 33032, Feeder = 58, Trough = 63;

    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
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

    [Fact]
    public void Fences_close_what_cannot_be_left()
    {
        (int, int)[] island = [.. Enumerable.Range(0, 100).Select(cell => (cell % 10, cell / 10))];
        HashSet<(int, int)> ring = [.. island.Where(cell => cell is (>= 2 and <= 5, 2 or 5) or (2 or 5, >= 2 and <= 5))];
        PaddockSheet paddock = Assert.Single(Paddocks.Of(1, island, ring));
        Assert.Equal([(3, 3), (3, 4), (4, 3), (4, 4)], paddock.Inside.Order());
        Assert.Equal(ring.Count, paddock.Border.Count);
        Assert.Equal(paddock.Uid, Paddocks.Of(1, island, ring).Single().Uid);
        ring.Remove((2, 3));
        Assert.Empty(Paddocks.Of(1, island, ring));
        Assert.Equal(0b00100010, Paddocks.Joints(3, 2, cell => cell is (2 or 4, 2)));
    }

    [Fact]
    public void The_client_says_what_there_is_to_breed_and_to_build()
    {
        if (MapTests.Client is not { } client)
            return;
        IReadOnlyDictionary<int, BuildingShape> shapes = BuildingShape.All(client);
        IReadOnlyDictionary<int, RanchBuilding> buildings = RanchBuilding.All(client);
        Assert.Equal(594, shapes.Count);
        Assert.All(buildings.Values.SelectMany(building => building.Versions).SelectMany(version => version.Turned.Values.Concat(version.Joined.Values)), shape => Assert.True(shapes.ContainsKey(shape)));
        Assert.Equal(6, RanchKind.All(client).Count);
        IReadOnlyDictionary<int, LootList> loot = LootList.All(client);
        Assert.All(RanchCreature.All(client).Values, creature => Assert.True(loot.ContainsKey(creature.LootList) && creature.Cycle > 0));
        RanchBuildingVersion fence = buildings[Fence].VersionFor();
        Assert.Equal((85, 119, 255), (fence.JointFor(0), fence.JointFor(0b00100010), fence.JointFor(255)));
    }

    [Fact]
    public void A_creature_that_lacks_nothing_gives_more()
    {
        Assert.Equal(0, WellBeing.Of(null, false, false, false));
        Assert.Equal(1, WellBeing.Of(null, true, true, true));
        Assert.Equal(1, WellBeing.Of(0, false, false, false));
        Assert.Equal(WellBeing.Best, WellBeing.Of(2, true, true, true));
        if (MapTests.Client is not { } client)
            return;
        LootList list = LootList.All(client)[4126];
        Assert.Empty(WellBeing.Gifts(list, 0, 1, new Random(1)));
        foreach (var (day, least, most) in new[] { (1, 25, 50), (8, 25, 50), (9, 50, 75), (14, 50, 75), (15, 75, 100), (40, 75, 100) })
            Assert.InRange(WellBeing.Remains(list, day, new Random(1)).Single().Quantity, least, most);
    }

    /// <summary>
    /// As players tell: 28 a day on average of one that is well looked after, by how it feels, and some 18 of a Bow Meow. Its sort goes by the level of the creature, which the client says.
    /// </summary>
    [Fact]
    public void Powder_comes_by_how_a_creature_feels()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int powder = 33044, superior = 33045, premium = 33046, gobball = 3, whiteBowMeow = 10, days = 5_000;
        var creatures = RanchCreature.All(folder);
        var lists = LootList.All(folder);
        double Mean(int kind, int mood)
        {
            var luck = new Random(7);
            RanchCreature creature = creatures[kind];
            return Enumerable.Range(0, days).Average(_ => WellBeing.Gifts(lists[creature.LootList], mood, 1, luck).Single(gift => gift.Item == powder).Quantity);
        }

        double[] means = [.. Enumerable.Range(1, WellBeing.Best).Select(mood => Mean(gobball, mood))];
        Assert.Equal(means.Order(), means);
        Assert.InRange(means[^1], 26, 29);
        Assert.InRange(means[0] / means[^1], 0.4, 0.6);
        double best = Mean(whiteBowMeow, WellBeing.Best);                 // its list has smaller ones
        Assert.InRange(best, 17, 20);
        Assert.InRange(Mean(whiteBowMeow, 1) / best, 0.4, 0.6);
        var monsters = Monster.All(folder);
        Assert.All(creatures.Values, creature =>
        {
            int sort = Assert.Single(WellBeing.Gifts(lists[creature.LootList], 1, 1, new Random(1)), gift => gift.Item is powder or superior or premium).Item;
            Assert.Equal(monsters[creature.Breed].MinLevel switch { < 65 => powder, < 125 => superior, _ => premium }, sort);
        });
    }

    /// <summary>What is rare comes the more often and the more at a time the better a creature feels: three or four of the best one at times, and seldom any of a poor one.</summary>
    [Fact]
    public void The_best_creatures_leave_several_of_what_is_rare()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int whiteBowMeow = 10, tooth = 20600, days = 20_000;
        LootList list = LootList.All(folder)[RanchCreature.All(folder)[whiteBowMeow].LootList];
        int[] Of(int mood)
        {
            var luck = new Random(11);
            return [.. Enumerable.Range(0, days).Select(_ => WellBeing.Gifts(list, mood, 1, luck).SingleOrDefault(gift => gift.Item == tooth).Quantity)];
        }

        int[][] all = [.. Enumerable.Range(0, WellBeing.Best + 1).Select(Of)];
        Assert.All(all, each => Assert.InRange(each.Max(), 0, 4));
        Assert.Equal(0, all[0].Max());
        Assert.Equal(4, all[^1].Max());
        double[] means = [.. all.Select(each => each.Average())], several = [.. all.Select(each => each.Count(many => many >= 3) / (double)days)];
        Assert.Equal(means.Order(), means);
        Assert.InRange(means[1], 0.2, 0.25);
        Assert.InRange(means[^1], 1.5, 1.75);
        Assert.InRange(several[1], 0.03, 0.06);
        Assert.InRange(several[^1], 0.37, 0.43);
    }

    /// <summary>They live 12 days on average, each its own, and the chance that a day is the last grows with the age.</summary>
    [Fact]
    public void Creatures_live_twelve_days_on_average()
    {
        const int many = 20_000;
        int LifeOf(long account, long uid, int age = 0) => Enumerable.Range(age + 1, 1_000).First(day => WellBeing.IsTheLast(account, uid, day));
        int[] lives = [.. Enumerable.Range(1, many).Select(uid => LifeOf(7, uid)).Order()];
        Assert.InRange(lives.Average(), 11.8, 12.4);
        Assert.InRange(lives[many / 4], 6, 8);
        Assert.InRange(lives[many * 3 / 4], 14, 16);
        Assert.All(Enumerable.Range(1, 60), day => Assert.True(WellBeing.ChanceOfDying(day) >= WellBeing.ChanceOfDying(day - 1)));
        Assert.Equal(LifeOf(7, 503), LifeOf(7, 503));
        Assert.NotEqual(Enumerable.Range(1, 30).Select(uid => LifeOf(7, uid)), Enumerable.Range(1, 30).Select(uid => LifeOf(8, uid)));
        // Those that were already old when all lived 30 days do not go at once.
        int[] old = [.. Enumerable.Range(1, many).Select(uid => LifeOf(7, uid, 29) - 29)];
        Assert.InRange(old.Count(days => days == 1) / (double)many, 0.13, 0.17);
        Assert.True(old.Average() > 5);
    }

    /// <summary>
    /// Each day powder, what a trapper takes from it alive and what it often drops, and at times what it seldom does; the part that only a dead monster gives, at its end.
    /// </summary>
    [Fact]
    public void The_carcass_of_a_creature_is_for_its_end_and_not_for_each_day()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int whiteBowMeow = 10, carcass = 20599, hairs = 6254, humus = 6363, tooth = 20600, powder = 33044, charm = 33038, days = 5_000;
        var creatures = RanchCreature.All(folder);
        var lists = LootList.All(folder);
        LootList list = lists[creatures[whiteBowMeow].LootList];
        var luck = new Random(5);
        foreach (int mood in Enumerable.Range(1, WellBeing.Best))
        {
            var all = Enumerable.Range(0, days).Select(_ => WellBeing.Gifts(list, mood, 1, luck)).ToList();
            Assert.All(all, day =>
            {
                Assert.DoesNotContain(day, gift => gift.Item is carcass or charm);
                Assert.InRange(Assert.Single(day, gift => gift.Item == hairs).Quantity, 5, 25);
                Assert.InRange(Assert.Single(day, gift => gift.Item == humus).Quantity, 5, 25);
                Assert.InRange(Assert.Single(day, gift => gift.Item == powder).Quantity, 7, 39);
            });
            Assert.InRange(all.Count(day => day.Any(gift => gift.Item == tooth)) / (double)days, mood / 10.0 - 0.03, mood / 10.0 + 0.03);
            Assert.Equal(carcass, Assert.Single(WellBeing.Remains(list, mood, luck)).Item);
        }

        // By the harvests of the monsters: what is left at the end is never only for a live one, nor is what is left each day only for a dead one.
        var monsters = Monster.All(folder);
        int parts = 0;
        foreach (RanchCreature creature in creatures.Values)
        {
            var harvests = monsters[creature.Breed].Collects.Where(each => lists.ContainsKey(each.LootList)).ToLookup(each => each.Dead, each => lists[each.LootList]);
            bool From(bool dead, int item) => harvests[dead].Any(each => each.Entries.Any(entry => entry.Item == item));
            foreach (int item in WellBeing.Remains(lists[creature.LootList], 3, luck).Select(gift => gift.Item))
            {
                parts += From(dead: true, item) ? 1 : 0;
                Assert.False(From(dead: false, item) && !From(dead: true, item));
            }
            Assert.All(WellBeing.Gifts(lists[creature.LootList], 1, 1, luck), gift => Assert.False(From(dead: true, gift.Item) && !From(dead: false, gift.Item)));
        }
        Assert.Equal(127, parts);
    }

    /// <summary>The lucky charm of a creature comes from its fourth day on, the more the better it feels, and its chest is not one.</summary>
    [Fact]
    public void Lucky_charms_come_from_the_fourth_day_on()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int gobball = 3, charm = 33039, days = 20_000;
        var creatures = RanchCreature.All(folder);
        var lists = LootList.All(folder);
        LootList list = lists[creatures[gobball].LootList];
        double Share(int mood, int day)
        {
            var luck = new Random(3);
            return Enumerable.Range(0, days).Count(_ => WellBeing.Gifts(list, mood, day, luck).Any(gift => gift.Item == charm)) / (double)days;
        }

        Assert.Equal(0, Share(WellBeing.Best, 1));
        Assert.Equal(0, Share(WellBeing.Best, 3));
        Assert.Equal(0, Share(0, 10));
        Assert.InRange(Share(1, 4), 0.04, 0.06);
        Assert.InRange(Share(WellBeing.Best, 4), 0.23, 0.27);
        Assert.InRange(Share(WellBeing.Best, 30), 0.23, 0.27);
        // All of them have one in the client.
        Assert.All(creatures.Values, creature => Assert.Single(lists[creature.LootList].Entries, entry => entry.List is { } own && own.Entries.All(each => !each.Always)));
    }

    [Fact]
    public void A_creature_is_in_the_reserve_only_when_it_is_nowhere_else()
    {
        (bool InReserve, int Ranch, bool Alive) Told(CreatureSheet sheet)
        {
            var writer = new WireWriter();
            sheet.Write(writer);
            return StateOf(new WireReader(writer.ToArray()));
        }

        var kept = new CreatureSheet(3, 1, 0, "Kalrimir") { Traits = new Dictionary<int, int> { [4] = 1 } };
        Assert.Equal((true, -1, true), Told(kept));
        Assert.Equal((false, 2, true), Told(kept with { Home = (2, 77) }));
        Assert.Equal((false, 2, false), Told(kept with { Home = (2, 77), Alive = false }));
    }

    [Fact]
    public void A_creature_shows_how_it_takes_what_is_done_with_it()
    {
        RanchCreature Of(int family, params int[] traits) => new(1, 1, 1, 1, family, [], [], traits);
        int[] things = [WellBeing.Stroke, WellBeing.Play, WellBeing.Brush, WellBeing.Wash, WellBeing.Story, WellBeing.Lullaby];
        Reaction[] Tastes(RanchCreature creature) => [.. things.Select(thing => WellBeing.To(thing, creature, []))];
        for (int family = 1; family <= 54; family++)
        {
            RanchCreature creature = Of(family, WellBeing.Fur), bare = Of(family, 86);
            Assert.Equal(Tastes(creature), Tastes(creature with { Id = 2, Breed = 7 }));                     // all of a family have the same
            foreach (var (how, many) in new[] { (Reaction.Amused, 1), (Reaction.Happy, 3), (Reaction.Indifferent, 1), (Reaction.Unhappy, 1) })
                Assert.Equal(many, Tastes(creature).Count(each => each == how));
            Assert.Equal(WellBeing.Brush, things[Array.IndexOf(Tastes(bare), Reaction.Unhappy)]);
            Assert.Single(Tastes(bare), Reaction.Amused);
            // The second time in a cycle leaves it as it was, and so does all else before the treat that it is after.
            Assert.All(things, thing => Assert.Equal(Reaction.Indifferent, WellBeing.To(thing, creature, [thing])));
            Assert.All(things, thing => Assert.Equal(Reaction.Indifferent, WellBeing.To(thing, creature, [], wantsTreat: true)));
            Assert.Equal(Reaction.Amused, WellBeing.To(WellBeing.Treat, creature, [], wantsTreat: true));
            Assert.Equal(Tastes(creature), things.Select(thing => WellBeing.To(thing, creature, [WellBeing.Treat], wantsTreat: true)));
        }

        Assert.True(Enumerable.Range(1, 54).Select(family => string.Join(',', Tastes(Of(family, WellBeing.Fur)))).Distinct().Count() > 20);
        var hungry = new Creature(8, 1, default, "Kalrimir");
        Assert.True(WellBeing.WantsTreat(hungry));
        Assert.False(WellBeing.WantsTreat(hungry with { Done = [WellBeing.Treat] }));
        Assert.False(WellBeing.WantsTreat(hungry with { Cycles = 1 }));
        if (MapTests.Client is not { } client)
            return;
        // Those that cannot stand each other are families that can be bred, and have what the client calls a fight.
        const int fights = 7;
        RanchCreature[] all = [.. RanchCreature.All(client).Values];
        int[] families = [.. all.Select(each => each.Family).Distinct()];
        (int, int)[] rivals = [.. from one in families from other in families where WellBeing.AreRivals(one, other) select (one, other)];
        Assert.Equal(10, rivals.Length);
        Assert.All(rivals, pair => Assert.True(pair.Item1 != pair.Item2 && WellBeing.AreRivals(pair.Item2, pair.Item1)));
        Assert.All(all, each => Assert.Contains(each.Behaviours, behaviour => behaviour.Sort == fights));
        using System.IO.Compression.ZipArchive particles = System.IO.Compression.ZipFile.OpenRead(Path.Combine(client, "contents", "particles", "particles.jar"));
        Assert.All(Enum.GetValues<Reaction>(), each => Assert.NotNull(particles.GetEntry($"{(int)each}.xps")));
    }

    /// <summary>What the client reads of a creature: whether it is in the reserve, which ranch it is in and whether it lives.</summary>
    private static (bool InReserve, int Ranch, bool Alive) StateOf(WireReader sheet)
    {
        sheet.Raw(4 + 8 + 8);
        sheet.Raw(sheet.Short() * 8);
        sheet.ShortText();
        sheet.Float();
        bool inReserve = sheet.Bool();
        int ranch = sheet.Int();
        sheet.Raw(8 + 4 + 4 + 2 + 8);
        return (inReserve, ranch, sheet.Bool());
    }

    [Fact]
    public async Task One_fences_a_paddock_breeds_in_it_and_collects()
    {
        if (MapTests.Client is not { } folder)
            return;
        long account = FakeAccounts.Staff.Length;
        var outside = new Place(527, 8, 53, 0);
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], outside) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            Assert.False((await client.WaitForAsync("RanchOpened")).Bool());
            foreach (int item in new[] { KeyOfTheFirst, FenceItem, CreatureItem })
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 1").ToArray());
                await client.WaitForItemAsync();
            }

            async Task UseAsync(int item) => await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(new ItemBook(folder).Items[item].Actions[0].Id).Long(_store.Storage.Items.Of(id).Single(each => each.Kind == item).Uid).ToArray());
            await UseAsync(FenceItem);
            WireReader learnt = await client.WaitForAsync("BuildingsLearnt");
            Assert.Equal((1, Fence), (learnt.Int(), learnt.Int()));
            await UseAsync(CreatureItem);
            Assert.True((await client.WaitForAsync("CreaturesChange")).Bool());
            Creature creature = Assert.Single(_store.Storage.Ranches.Of(account).Creatures);
            Assert.True(CharacterNames.IsValid(creature.Name));
            Assert.All(new[] { "fr", "en", "es", "pt" }, language => Assert.NotEqual(new ItemNames(folder, ItemNames.Monsters).Of(RanchCreature.All(folder)[creature.Kind].Breed, language), creature.Name));

            Assert.InRange(_server.Ranches.AtFirst, 324 / 5, 324 / 2);                    // plenty of what gives powder; here, with room to build
            _server.Ranches.AtFirst = 40;
            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            // Of its own ranch the client is told all it knows again, and to take it from there.
            WireReader known = await client.WaitForAsync("KnownRanches");
            Assert.Equal((1, 18), (known.Int(), known.Int()));
            WireReader creatures = new(known.Block()), ranches = new(known.Block());
            Assert.Equal((1, creature.Kind, creature.Uid), (creatures.Int(), creatures.Int(), creatures.Long()));
            Assert.Equal(((short)1, 1, 4), (ranches.Short(), ranches.Int(), ranches.Int()));
            WireReader coming = await client.WaitForAsync("RanchComing");
            Assert.Equal((account, 1440L, false, 0), (coming.Long(), coming.Long(), coming.Bool(), coming.Left));
            await client.WaitForAsync("EnterWorld");
            Assert.True((await client.WaitForAsync("RanchOpened")).Bool());
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            var maps = new WorldMaps(folder);
            HashSet<(int, int)> litter = [.. _store.Storage.Ranches.Of(account).Ranches[1].Growing.Select(each => (each.X, each.Y))];
            Assert.Equal(4 * 40, litter.Count);
            bool IsFree(int x, int y) => maps.At(1440, x, y).Any(ground => ground.Walkable) && !litter.Contains((x, y));
            RanchSector island = RanchKind.All(folder)[1].Sectors.First(sector => sector.Cells.Any(cell => Square(cell).All(each => sector.Has(each.X, each.Y) && IsFree(each.X, each.Y) && each != (28, 6))));
            (int X, int Y) corner = island.Cells.First(cell => Square(cell).All(each => island.Has(each.X, each.Y) && IsFree(each.X, each.Y) && each != (28, 6)));
            (int X, int Y)[] ring = [.. Square(corner).Where(cell => cell.X == corner.X || cell.Y == corner.Y || cell.X == corner.X + 4 || cell.Y == corner.Y + 4)];
            WireWriter build = new WireWriter().Int(Fence).Byte(1).Int(0).Short(ring.Length);
            foreach (var (x, y) in ring)
                build.Int(x).Int(y);
            await client.SayAsync("RanchBuildRequest", WorldChannel, build.ToArray());
            WireReader built = await client.WaitForAsync("RanchBuilt");
            Assert.Equal((1440L, island.Id, (short)ring.Length), (built.Long(), built.Int(), built.Short()));
            WireReader paddocks = await client.WaitForAsync("PaddocksChange");
            Assert.Equal((1440L, island.Id, 1, (short)1), (paddocks.Long(), paddocks.Int(), paddocks.Int(), paddocks.Short()));

            await client.SayAsync("CreaturePutRequest", WorldChannel, new WireWriter().Long(creature.Uid).Int(corner.X + 2).Int(corner.Y + 2).ToArray());
            WireReader put = await client.WaitForAsync("CreaturePut");
            Assert.Equal((1440L, true), (put.Long(), put.Bool()));
            var (inReserve, ranchOfIt, alive) = StateOf(put);
            Assert.Equal((false, 1, true), (inReserve, ranchOfIt, alive));
            await client.SayAsync("RanchDestroyRequest", WorldChannel, new WireWriter().Long(_store.Storage.Ranches.Of(account).Ranches[1].Buildings[0].Uid).ToArray());
            WireReader refused = await client.WaitForAsync("RanchBuildingGone");
            refused.Long();
            Assert.False(refused.Bool());

            // Something that it likes; one that is after a treat would care for nothing else.
            RanchCreature sort = RanchCreature.All(folder)[creature.Kind];
            Assert.False(WellBeing.WantsTreat(creature));
            RanchCare brush = sort.Cares.First(care => care.Label is >= WellBeing.Stroke and <= WellBeing.Lullaby and not WellBeing.Treat && WellBeing.To(care.Label, sort, []) == Reaction.Happy);
            await client.SayAsync("CreatureCareRequest", WorldChannel, new WireWriter().Long(creature.Uid).Int(brush.Id).ToArray());
            WireReader busy = await client.WaitForAsync("CreatureBusy");
            Assert.Equal((1440L, creature.Uid, true), (busy.Long(), busy.Long(), busy.Bool()));
            // Its character turns to the creature before it does anything.
            Place own = _server.Parts.Population.Everybody().Single().Character!.Place;
            WireReader turns = await client.WaitForAsync("ActorTurns");
            Assert.Equal((id, Step.Towards(corner.X + 2 - own.X, corner.Y + 2 - own.Y)), (turns.Long(), (int?)turns.Byte()));
            await client.WaitForAsync("CreatureCare");
            WireReader ends = await client.WaitForAsync("GestureEnds");
            Assert.Equal((id, brush.Label, true), (ends.Long(), ends.Int(), ends.Bool()));
            WireReader reacts = await client.WaitForAsync("CreatureReacts");
            Assert.Equal((1440L, creature.Uid, "", true), (reacts.Long(), reacts.Long(), reacts.Text(), reacts.Bool()));
            Assert.Equal(WellBeing.To(brush.Label, RanchCreature.All(folder)[creature.Kind], []), (Reaction)reacts.Int());
            // It says how it takes a call too.
            RanchCare call = sort.Cares.First(care => care.Label == 459);
            Creature called = _store.Storage.Ranches.Of(account).Creatures.Single();
            for (int tries = 0; tries < 1000 && _server.Ranches.IsBusy(creature.Uid); tries++)
                await Task.Delay(20);
            await client.SayAsync("CreatureCareRequest", WorldChannel, new WireWriter().Long(creature.Uid).Int(call.Id).ToArray());
            reacts = await client.WaitForAsync("CreatureReacts");
            Assert.Equal((1440L, creature.Uid, "", true, WellBeing.ToCall(called)), (reacts.Long(), reacts.Long(), reacts.Text(), reacts.Bool(), (Reaction)reacts.Int()));
            creature = _store.Storage.Ranches.Of(account).Creatures.Single();
            Assert.True(creature.Cared);
            Assert.Equal([brush.Label], creature.Done);

            // Somebody fills a feeder in its paddock with what it eats.
            RanchBuilding feeder = RanchBuilding.All(folder)[Feeder];
            RanchSupply food = feeder.Supplies.First(supply => RanchCreature.All(folder)[creature.Kind].Traits.Contains(supply.Diet));
            RanchBook book = _store.Storage.Ranches.Of(account);
            book.Ranches[1].Buildings.Add(new PlacedBuilding(1, Feeder, island.Id, false, feeder.VersionFor().Turned.Keys.First(), corner.X + 1, corner.Y + 1) { Supply = food.Slot, Quantity = 9 });
            _store.Storage.Ranches.Save(book);

            await client.SayAsync("RanchLeaveRequest", WorldChannel, new WireWriter().Bool(false).ToArray());
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(outside, _store.Of(account).Single().Place);
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            // Ten days alone: it lives the cycles of the first two, the first of them with somebody's care, and is then in the reserve.
            _clock.Later = TimeSpan.FromDays(10);
            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            await client.WaitForAsync("RanchComing");
            await client.WaitForAsync("EnterWorld");
            creature = _store.Storage.Ranches.Of(account).Creatures.Single();
            Assert.Equal((2, WellBeing.Of(food.Quality, false, false, false), true, null), (creature.Cycles, creature.Mood, creature.Alive, creature.Ranch));
            Assert.Equal(Enumerable.Range(0, 2).Any(cycle => WellBeing.GetsDirty(creature with { Cycles = cycle })), creature.Dirty);
            Assert.Empty(creature.Done);
            Ranch ranch = _store.Storage.Ranches.Of(account).Ranches[1];
            Assert.All(ranch.Rewards, reward => Assert.Equal(creature.Uid, reward.Creature));
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("RanchCollectRequest", WorldChannel, new WireWriter().Bool(false).Long(0).ToArray());
            await client.WaitForAsync("RanchRewards");
            Assert.Empty(_store.Storage.Ranches.Of(account).Ranches[1].Rewards);

            // It goes into the paddock, back to the reserve, into the paddock again, and from there it is let go.
            byte[] spot = new WireWriter().Long(creature.Uid).Int(corner.X + 2).Int(corner.Y + 2).ToArray();
            await client.SayAsync("CreaturePutRequest", WorldChannel, spot);
            await client.WaitForAsync("CreaturePut");
            await client.SayAsync("CreatureTakeRequest", WorldChannel, new WireWriter().Long(creature.Uid).ToArray());
            WireReader back = await client.WaitForAsync("CreatureTaken");
            Assert.Equal((1440L, (short)1, creature.Uid), (back.Long(), back.Short(), back.Long()));
            Assert.Null(_store.Storage.Ranches.Of(account).Creatures.Single().Ranch);
            await client.SayAsync("CreaturePutRequest", WorldChannel, spot);
            await client.WaitForAsync("CreaturePut");
            await client.SayAsync("CreatureFreeRequest", WorldChannel, new WireWriter().Long(creature.Uid).ToArray());
            Assert.Equal(creature.Uid, (await client.WaitForAsync("CreatureMemory")).Long());
            WireReader gone = await client.WaitForAsync("CreaturesChange");
            Assert.Equal((false, 1), (gone.Bool(), gone.Int()));
            Assert.False(StateOf(gone).InReserve);
            Assert.Empty(_store.Storage.Ranches.Of(account).Creatures);
            Assert.Equal(CreatureEnd.Freed, _store.Storage.Ranches.Of(account).Gone.Single().How);
        }
    }

    private async Task BeginAgainAsync(TimeSpan later)
    {
        await _server.DisposeAsync();
        _clock.Later += later;
        await InitializeAsync();
    }

    /// <summary>A creature as the client reads it: how old it is, how much of its cycle has gone by, and which ranch it is in; -1 for the reserve.</summary>
    private static async Task<(int Age, TimeSpan Elapsed, int Ranch)> CreatureAsync(FakeClient client)
    {
        const int ranches = 18;
        WireReader known;
        do
            (known = await client.WaitForAsync("KnownRanches")).Int();
        while (known.Int() != ranches);                      // the other things of an account come in the same way
        WireReader sheet = new(known.Block());
        Assert.Equal(1, sheet.Int());
        sheet.Raw(4 + 8 + 8);
        int age = 0;
        for (int left = sheet.Short(); left > 0; left--)
            if ((sheet.Int(), sheet.Int()) is (WellBeing.Age, var years))
                age = years;
        sheet.ShortText();
        sheet.Float();
        sheet.Bool();
        int ranch = sheet.Int();
        sheet.Raw(8 + 4 + 4 + 2);
        return (age, TimeSpan.FromMilliseconds(sheet.Long()), ranch);
    }

    /// <summary>A server that is only on when its owner plays: the creatures live by the clock, and not by how long it has been on.</summary>
    [Fact]
    public async Task A_creature_gets_older_with_the_server_off_and_goes_back_to_the_reserve_after_two_days_alone()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long cat = 503;
        long account = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        RanchCreature sort = RanchCreature.All(folder)[8];
        Assert.Equal(24 * 60 * 60, sort.Cycle);
        RanchBook book = _store.Storage.Ranches.Of(account);
        Ranch ranch = book.Ranches[1] = new Ranch { Littered = _clock.GetUtcNow() };
        foreach (var (cell, at) in Square((8, 8)).Where(cell => cell.X is 8 or 12 || cell.Y is 8 or 12).Select((cell, at) => (cell, at)))
            ranch.Buildings.Add(new PlacedBuilding(at + 1, Fence, 1, true, 0, cell.X, cell.Y));
        book.Creatures.Add(new Creature(cat, sort.Id, _clock.GetUtcNow(), "Minou"));
        _store.Storage.Ranches.Save(book);
        Creature Cat() => _store.Storage.Ranches.Of(account).Creatures.Single();

        // It comes in, sees its creature as the server tells it at once, and goes into the ranch to do something there.
        async Task<(int Age, double Hours, int Ranch)> VisitAsync(params (string What, byte[] Body, string Then)[] deeds)
        {
            using (FakeClient client = await FakeClient.EnterAsync(_server.Port, FakeAccounts.Staff))
            {
                var (age, elapsed, where) = await CreatureAsync(client);
                await client.WaitForAsync("CharacterList");
                await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
                await client.WaitForAsync("EnterWorld");
                await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await client.WaitForAsync("ActorSpawnPhase");
                if (deeds.Length > 0)
                {
                    await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {KeyOfTheFirst} 1").ToArray());
                    await client.WaitForItemAsync();
                    await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
                    await client.WaitForAsync("EnterWorld");
                    await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                    await client.WaitForAsync("ActorSpawnPhase");
                    foreach (var (what, body, then) in deeds)
                    {
                        await client.SayAsync(what, WorldChannel, body);
                        await client.WaitForAsync(then);
                    }
                }

                return (age, Math.Round(elapsed.TotalHours, 1), where);
            }
        }

        var put = ("CreaturePutRequest", new WireWriter().Long(cat).Int(10).Int(11).ToArray(), "CreaturePut");
        var take = ("CreatureTakeRequest", new WireWriter().Long(cat).ToArray(), "CreatureTaken");
        var leave = ("RanchLeaveRequest", new WireWriter().Bool(false).ToArray(), "EnterWorld");
        Assert.Equal((0, 0.0, -1), await VisitAsync(put, leave));

        await BeginAgainAsync(TimeSpan.FromHours(46));                          // two nights with the server off
        Assert.Equal((1, 22.0, 1), await VisitAsync());
        await BeginAgainAsync(TimeSpan.FromHours(1));
        Assert.Equal((1, 23.0, 1), await VisitAsync(leave));                      // from here on it waits for its owner again

        await BeginAgainAsync(TimeSpan.FromHours(47));                          // it is 94 hours old, and it is 47 since anybody came
        Assert.Equal((3, 22.0, 1), await VisitAsync());
        await BeginAgainAsync(TimeSpan.FromHours(100));                         // and with nobody for two days, it gets no older
        Assert.Equal((3, 23.0, -1), await VisitAsync());
        await BeginAgainAsync(TimeSpan.FromHours(100));
        Assert.Equal((3, 23.0, -1), await VisitAsync(put, leave));                // back in its paddock it goes on from there

        await BeginAgainAsync(TimeSpan.FromHours(2));
        Assert.Equal((4, 1.0, 1), await VisitAsync(take, put, leave));            // moving it takes nothing from it either
        await BeginAgainAsync(TimeSpan.FromHours(24));
        Assert.Equal((5, 1.0, 1), await VisitAsync());
        Assert.Equal(5, Cat().Cycles);
    }

    /// <summary>What was kept before the visits were: how many cycles a creature had been alone.</summary>
    [Fact]
    public async Task A_ranch_of_before_goes_on_from_the_last_visit_that_is_known()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long cat = 503;
        long account = FakeAccounts.Staff.Length;
        DateTimeOffset now = _clock.GetUtcNow();
        RanchBook book = _store.Storage.Ranches.Of(account);
        book.Ranches[1] = new Ranch { Littered = now - TimeSpan.FromHours(40) };
        book.Creatures.Add(new Creature(cat, RanchCreature.All(folder)[8].Id, now - TimeSpan.FromDays(9), "Minou") { Ranch = 1, X = 10, Y = 11, Since = now - TimeSpan.FromHours(47), Cycles = 4, Alone = 1 });
        _store.Storage.Ranches.Save(book);
        using (FakeClient client = await FakeClient.EnterAsync(_server.Port, FakeAccounts.Staff))
        {
            var (age, elapsed, where) = await CreatureAsync(client);
            Assert.Equal((5, 23.0, 1), (age, Math.Round(elapsed.TotalHours, 1), where));
        }

        Assert.Equal(now - TimeSpan.FromHours(40), _store.Storage.Ranches.Of(account).Ranches[1].Visited);
    }

    /// <summary>The last days of a creature: what it leaves on the one before is what it has left on all, and its carcass comes with its end.</summary>
    [Fact]
    public async Task A_creature_leaves_its_carcass_when_its_life_ends()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int whiteBowMeow = 10, carcass = 20599, hairs = 6254;
        long account = FakeAccounts.Staff.Length;
        long cat = Enumerable.Range(503, 10_000).First(uid => !WellBeing.IsTheLast(account, uid, 29) && WellBeing.IsTheLast(account, uid, 30));
        RanchBuilding feeder = RanchBuilding.All(folder)[Feeder];
        RanchSupply food = feeder.Supplies.First(supply => RanchCreature.All(folder)[whiteBowMeow].Traits.Contains(supply.Diet));
        DateTimeOffset now = _clock.GetUtcNow();
        RanchBook book = _store.Storage.Ranches.Of(account);
        Ranch ranch = book.Ranches[1] = new Ranch { Visited = now - TimeSpan.FromHours(25) };
        foreach (var (cell, at) in Square((8, 8)).Where(cell => cell.X is 8 or 12 || cell.Y is 8 or 12).Select((cell, at) => (cell, at)))
            ranch.Buildings.Add(new PlacedBuilding(at + 1, Fence, 1, true, 0, cell.X, cell.Y));
        ranch.Buildings.Add(new PlacedBuilding(501, Feeder, 1, false, 1, 9, 9) { Supply = food.Slot, Quantity = 9 });
        book.Creatures.Add(new Creature(cat, whiteBowMeow, now - TimeSpan.FromDays(29), "Minou") { Ranch = 1, X = 10, Y = 11, Since = now - TimeSpan.FromHours(25), Cycles = 28 });
        _store.Storage.Ranches.Save(book);

        async Task<(int Cycles, bool Alive, List<int> Left)> LookAsync()
        {
            using (FakeClient client = await FakeClient.EnterAsync(_server.Port, FakeAccounts.Staff))
                await CreatureAsync(client);
            RanchBook kept = _store.Storage.Ranches.Of(account);
            Creature it = kept.Creatures.Single();
            return (it.Cycles, it.Alive, [.. kept.Ranches[1].Rewards.Select(reward => reward.Item)]);
        }

        var (age, alive, left) = await LookAsync();
        Assert.Equal((29, true), (age, alive));
        Assert.Contains(hairs, left);
        Assert.DoesNotContain(carcass, left);
        await BeginAgainAsync(TimeSpan.FromHours(23));
        (age, alive, left) = await LookAsync();
        Assert.Equal((30, false), (age, alive));
        Assert.Equal((2, 1), (left.Count(item => item == hairs), left.Count(item => item == carcass)));
    }

    [Fact]
    public void Each_food_is_for_a_diet_and_shows_in_the_feeder()
    {
        if (MapTests.Client is not { } folder)
            return;
        RanchBuilding feeder = RanchBuilding.All(folder)[Feeder];
        Assert.Equal([3, 4, 5, 6, 7, 8], feeder.Supplies.Select(supply => supply.Diet).Distinct().Order());
        Assert.Equal([0, 1, 2], feeder.Supplies.Select(supply => supply.Quality).Distinct().Order());
        Assert.All(feeder.Supplies, supply => Assert.NotEmpty(feeder.VersionFor(supply.Slot).Parts));
        Assert.Equal(feeder.First, feeder.VersionFor().Id);
    }

    [Fact]
    public async Task A_feeder_and_a_trough_say_what_is_in_them_as_they_look()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long food = 501, water = 502, cat = 503;
        const int ranchWorld = 1440;
        long account = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, account, "Belnador", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        IReadOnlyDictionary<int, RanchBuilding> kinds = RanchBuilding.All(folder);
        RanchCreature sort = RanchCreature.All(folder)[8];
        RanchSupply feed = kinds[Feeder].Supplies.First(supply => sort.Traits.Contains(supply.Diet)), drink = kinds[Trough].Supplies.Single();

        // A paddock with a creature, and in it a feeder and a trough where there has never been anything. The island is full of weeds around it.
        _server.Ranches.AtFirst = 200;
        RanchBook book = _store.Storage.Ranches.Of(account);
        Ranch ranch = book.Ranches[1] = new Ranch();
        foreach (var (cell, at) in Square((8, 8)).Where(cell => cell.X is 8 or 12 || cell.Y is 8 or 12).Select((cell, at) => (cell, at)))
            ranch.Buildings.Add(new PlacedBuilding(at + 1, Fence, 1, true, 0, cell.X, cell.Y));
        ranch.Buildings.Add(new PlacedBuilding(food, Feeder, 1, false, 1, 9, 9));
        ranch.Buildings.Add(new PlacedBuilding(water, Trough, 1, false, 1, 11, 9));
        book.Creatures.Add(new Creature(cat, sort.Id, _clock.GetUtcNow(), "Minou") { Ranch = 1, X = 10, Y = 11, Since = _clock.GetUtcNow() });
        _store.Storage.Ranches.Save(book);

        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            foreach (int item in new[] { KeyOfTheFirst, feed.Item, drink.Item })
            {
                await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 5").ToArray());
                await client.WaitForItemAsync();
            }

            await client.SayAsync("RanchEnterRequest", WorldChannel, new WireWriter().Int(1).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");

            List<RanchGrowth> weeds = _store.Storage.Ranches.Of(account).Ranches[1].Growing;
            Assert.True(weeds.Count > 200);
            Assert.DoesNotContain(weeds, each => each is { X: > 8 and < 12, Y: > 8 and < 12 });

            // The client looks for what a building holds among the items it takes: with anything else, it draws it full and says that it is empty.
            async Task<(long Uid, int Look, int Item, int Quantity, long Model, short State)> ChangedAsync()
            {
                WireReader sheet = await client.WaitForAsync("RanchBuildingMoved");
                Assert.Equal((ranchWorld, true), (sheet.Long(), sheet.Bool()));
                long uid = sheet.Long();
                sheet.Int();
                int look = sheet.Int();
                Turn.Read(sheet);
                sheet.Raw(4 + 4);
                int item = sheet.Int(), quantity = sheet.Int();
                await client.WaitForAsync("ElementsGone");
                WireReader piece = await client.WaitForAsync("ElementsPut");
                Assert.Equal(1, piece.Short());
                piece.Long();
                long model = piece.Long();
                return (uid, look, item, quantity, model, new WireReader(SerialParts.Unpack(piece.Raw(piece.Short()))[2]).Short());
            }

            (long, int, int, int, long, short) Holding(long uid, int kind, RanchSupply? held, int quantity)
            {
                RanchBuildingVersion look = kinds[kind].VersionFor(held?.Slot ?? -1);
                return (uid, look.Id, held?.Item ?? -1, quantity, look.Parts[(false, 1)][0].Model, (short)(held is null ? 1 : 2));
            }

            Task FillAsync(long uid, RanchSupply with, int quantity) => client.SayAsync("RanchFillRequest", WorldChannel, new WireWriter().Long(uid).Int(with.Item).Int(quantity).ToArray());

            await FillAsync(food, feed, 3);
            Assert.Equal(Holding(food, Feeder, feed, 3), await ChangedAsync());
            await client.SayAsync("RanchEmptyRequest", WorldChannel, new WireWriter().Long(food).ToArray());
            Assert.Equal(Holding(food, Feeder, null, 0), await ChangedAsync());
            await FillAsync(food, feed, 1);
            Assert.Equal(Holding(food, Feeder, feed, 1), await ChangedAsync());
            await FillAsync(water, drink, 1);
            Assert.Equal(Holding(water, Trough, drink, 1), await ChangedAsync());

            // The creature eats and drinks all there is at the end of its cycle.
            _clock.Later = TimeSpan.FromSeconds(sort.Cycle + 60);
            Assert.Equal(Holding(food, Feeder, null, 0), await ChangedAsync());
            Assert.Equal(Holding(water, Trough, null, 0), await ChangedAsync());
        }
    }

    private static IEnumerable<(int X, int Y)> Square((int X, int Y) corner) => Enumerable.Range(0, 25).Select(cell => (corner.X + cell % 5, corner.Y + cell / 5));
}
