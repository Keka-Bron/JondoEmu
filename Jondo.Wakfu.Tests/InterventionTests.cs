using System.IO.Compression;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The stones that bring one boss more to the fight of a dungeon.</summary>
public sealed class InterventionTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Phytomorphs = 1308, Bubourg = 1271, Octopus = 1369, Foggernauts = 1373;
    private const int Anathar = 5305, Harebourg = 5155;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, new HandClock());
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

    private static Interventions All => Interventions.Load(new WakfuSettings().ContentFolder);
    private WakfuConnection Me => _server.Parts.Population.Everybody().Single();
    private MonsterGroups Monsters => _server.Parts.Population.Monsters!;
    private MonsterGroup Group => Monsters.OfBoss(Me.Character!.Place)!;

    [Fact]
    public void All_that_the_stones_name_is_in_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        var elements = new WorldElements(folder);
        IReadOnlyDictionary<int, Activable> things = Activable.All(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        using ZipArchive scripts = ZipFile.OpenRead(Path.Combine(folder, "contents", "scripts", "scripts.jar"));
        List<string> wrong = [];
        foreach (InterventionStone stone in All.Stones)
        {
            void Say(bool holds, string what)
            {
                if (!holds)
                    wrong.Add($"stone {stone.Element} of world {stone.World}: {what}");
            }

            WorldElement? element = elements.Of(stone.World).GetValueOrDefault(stone.Element);
            Say(element is { Kind: ElementKind.Activable }, "is not in the map");
            Say(element is not null && things[int.Parse(element.Parameter)].Actions is [_, { Item: not 0, TakesItem: true }], "has no way of using it for a key");
            Say(kinds[stone.Boss].Rank is MonsterRank.Intervention or MonsterRank.Archmonster, "the one that comes is a common monster");
            Say(stone.Prizes.SelectMany(each => each).Except(kinds[stone.Boss].Drops.Select(drop => drop.Item)).ToArray() is { Length: 0 }, "a prize its boss does not leave");
            Say(stone.State == 0 || kinds[stone.Boss].States.Contains((short)stone.State), "a state its boss is not in");
            Say(dungeons.AreasOf(stone.World).Count(area => area.Boss != 0) == 1, "no boss to go with");
            using var reader = new StreamReader(scripts.GetEntry($"scenario/{stone.Scene}.lua")!.Open());
            string scene = reader.ReadToEnd();
            foreach (int moment in new[] { stone.Look, stone.Use, stone.StasisChanged, stone.MusicOff }.Where(each => each != 0))
                Say(scene.Contains($"function event_{stone.Scene}_{moment}("), $"moment {moment} is not in its scene");
            int asked = stone.Levels > 1 ? 1 : stone.Tells.Count;
            int at = scene.IndexOf($"function event_{stone.Scene}_{stone.Use}(", StringComparison.Ordinal);
            string given = scene[(scene.IndexOf('(', at) + 1)..scene.IndexOf(')', at)];
            Say(asked == (given.Length == 0 ? 0 : given.Split(',').Length), $"its use is told ({given})");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal(24, All.Stones.Count);
    }

    [Fact]
    public async Task For_a_key_Anathar_comes_to_a_group_that_is_not_full_as_one_more()
    {
        if (MapTests.Client is null)
            return;
        const int key = 29411, scene = 2473, use = 21619, look = 21620;
        const long stone = 33224;
        using FakeClient client = await EnterAsync(Phytomorphs, stasis: 2, competitive: false);
        await _server.Items.GiveAsync(Me, key, 2);
        int[] before = Kinds();
        await ActAsync(stone, look: true);
        Assert.Empty(await MomentAsync(client, scene, look));
        await ActAsync(stone);                                            // only in the competition
        Assert.Equal(2, Me.Belongings!.Count(key));
        Assert.Equal(before, Kinds());
        Me.Run = Me.Run! with { Competitive = true, Level = 1 };
        await ActAsync(stone);                                            // and from the second stasis on
        Assert.Equal(2, Me.Belongings.Count(key));
        Assert.Equal(before, Kinds());

        Me.Run = Me.Run with { Level = 2 };
        Assert.True(StateOf(stone).Usable);
        MonsterGroup was = Group;
        await ActAsync(stone);
        Assert.Empty(await MomentAsync(client, scene, use));
        Assert.Equal((1, false), (Me.Belongings.Count(key), StateOf(stone).Usable));
        Assert.Equal([.. before, Anathar], Kinds());                      // the boss is the first
        Assert.Equal(was.Monsters.Select(each => each.Place), Group.Monsters.SkipLast(1).Select(each => each.Place));
        Assert.DoesNotContain(Group.Monsters[^1].Place, was.Monsters.Select(each => each.Place));
        await ActAsync(stone);                                            // it has one level alone
        Assert.Equal(1, Me.Belongings.Count(key));

        // Lost: he stays, with the stone as it was, and nobody is asked for another key.
        MonsterGroup with = Group;
        Assert.True(Monsters.Take(with));
        await ActAsync(stone);
        await Monsters.FreeAsync(with);
        Assert.Same(with, Group);
        Assert.Equal([.. before, Anathar], Kinds());
        await ActAsync(stone);
        Assert.Equal((1, false), (Me.Belongings.Count(key), StateOf(stone).Usable));
        Assert.True(Monsters.Take(with));

        // Won: there is nobody else to bring.
        await Monsters.BeatenAsync(Group);
        Assert.False(StateOf(stone).Usable);
        await ActAsync(stone);
        Assert.Equal(1, Me.Belongings.Count(key));
    }

    [Fact]
    public async Task Each_key_makes_Count_Harebourg_harder_and_his_prizes_better_until_the_stasis_changes()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int key = 27558, scene = 2409, use = 20770, state = 6203;
        const long stone = 32301;
        using FakeClient client = await EnterAsync(Bubourg, stasis: 4);
        await _server.Items.GiveAsync(Me, key, 5);
        int[] before = Kinds();
        Monster harebourg = Monster.All(folder)[Harebourg];
        for (int level = 1; level <= 3; level++)
        {
            await ActAsync(stone);
            Assert.Equal(level, Assert.Single(await MomentAsync(client, scene, use)));
            Assert.Equal([.. before, Harebourg], Kinds());
            FightSpell own = Assert.Single(Challengers.From(folder).Of(Group, Me.Run).Single(each => each.Breed == Harebourg).Passives, each => each.Id == -state);
            Assert.Equal(level, own.Level);
            // 27553 is a prize of the first level, 27551 of the second, 27554 of the third; 27433 is of the other factory, and 27558 is no prize of any.
            int[] falls = [.. Loot.As(harebourg, Group.Guests).Drops.Select(drop => drop.Item)];
            Assert.Equal((true, level > 1, level > 2, false), (falls.Contains(27553), falls.Contains(27551), falls.Contains(27554), falls.Contains(27433)));
            MonsterGroup with = Group;                                    // lost: he waits there as hard as he was, and the next key goes on from it
            Assert.True(Monsters.Take(with));
            await Monsters.FreeAsync(with);
            Assert.Equal((Harebourg, level), (Assert.Single(Group.Guests).Kind, Group.Guests[0].Level));
        }

        await ActAsync(stone);
        Assert.Equal((2, false), (Me.Belongings!.Count(key), StateOf(stone).Usable));
        Assert.Equal(harebourg.Drops, Loot.As(harebourg, []).Drops);      // who is not brought by a stone leaves all that it has

        await client.SayAsync("DungeonDifficultyRequest", WorldChannel, new WireWriter().Long(Me.Character!.Id).Int(3).Long(0).ToArray());
        Assert.Empty(await MomentAsync(client, scene, 20813));
        Assert.Equal((3, true), (Me.Run!.Level, StateOf(stone).Usable));
        Assert.Equal(before, Kinds());
        await ActAsync(stone);
        Assert.Equal(1, Assert.Single(await MomentAsync(client, scene, use)));
    }

    [Fact]
    public async Task Cire_Momore_takes_the_place_that_the_scene_of_the_client_says()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync(Octopus, stasis: 2);
        await _server.Items.GiveAsync(Me, 30722, 1);
        int[] before = Kinds();
        await ActAsync(33742);
        Assert.Equal([before[0], before[1], 5416, .. before[3..]], Kinds());
        Assert.Equal(Group.Monsters[2].Id, Assert.Single(await MomentAsync(client, 2509, 22169)));
        await _server.Interventions.BegunAsync(Group);
        Assert.Empty(await MomentAsync(client, 2509, 22319));
    }

    [Fact]
    public async Task The_four_stones_of_the_Foggernauts_bring_four_to_the_same_fight()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync(Foggernauts, stasis: 2);
        foreach (var (item, count) in new[] { (30776, 1), (30222, 8), (30351, 8), (30391, 8) })
            await _server.Items.GiveAsync(Me, item, count);
        int boss = Group.Area.Boss, size = Kinds().Length;
        foreach (long stone in new long[] { 33804, 33805, 33806, 33753 })
            await ActAsync(stone);
        Assert.Equal((boss, size), (Kinds()[0], Kinds().Length));
        Assert.Equal([5378, 5384, 5390, 5418], Group.Guests.Select(guest => guest.Kind).Order());
        Assert.Equal([5378, 5384, 5390, 5418], Kinds().Intersect([5378, 5384, 5390, 5418]).Order());
        Assert.Equal(0, Me.Belongings!.Count(30222));
        MonsterGroup with = Group;
        Monsters.Take(with);
        await Monsters.FreeAsync(with);
        Assert.Equal([5378, 5384, 5390, 5418], Kinds().Intersect([5378, 5384, 5390, 5418]).Order());
        Assert.Equal(size, Kinds().Length);
    }

    /// <summary>"Defeat Cire Momore in the Octopus Crew Dungeon": neither the dungeon without him nor him in another dungeon.</summary>
    [Fact]
    public async Task The_quests_that_name_him_and_the_dungeon_ask_for_both()
    {
        if (MapTests.Client is null)
            return;
        const int inTheOctopus = 10541;
        using FakeClient client = await EnterAsync(Octopus, stasis: 2);
        await _server.Items.GiveAsync(Me, 30722, 1);
        await ActAsync(33742);
        var quests = _server.Parts.Quests;
        int[] Goals() => [.. quests.LogOf(Me.Character!.Id).Goals];
        Guest[] with = [.. Group.Guests];
        await quests.BeatenAsync(Me, Kinds(), new FightFacts { Guests = with });
        await quests.ClearedAsync(Me, 184, false, true, new FightFacts());
        await quests.ClearedAsync(Me, 185, false, true, new FightFacts { Guests = [with[0] with { Kind = 5417 }] });
        Assert.DoesNotContain(inTheOctopus, Goals());
        await quests.ClearedAsync(Me, 184, false, true, new FightFacts { Guests = with });
        Assert.Contains(inTheOctopus, Goals());
    }

    [Fact]
    public void Each_goal_with_a_guest_has_a_stone_that_brings_it_to_its_dungeon()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Dungeon> dungeons = Dungeon.All(folder);
        var goals = QuestContent.Load(new WakfuSettings().ContentFolder).Goals.Where(goal => goal.Value.Guest.Count > 0).ToList();
        Assert.Equal(11, goals.Count);
        Assert.All(goals, goal => Assert.Contains(All.Stones, stone => goal.Value.Guest.Contains(stone.Boss) && (goal.Value.Dungeon == GoalContent.AnyDungeon || dungeons[goal.Value.Dungeon].World == stone.World)));
    }

    /// <summary>The "I" of a room that somebody has told: it is the cell of whoever comes, and nobody starts from it when nobody does.</summary>
    [Fact]
    public void A_cell_told_for_the_one_that_comes_is_its_own()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = new(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
        MonsterArea area = dungeons.AreasOf(Phytomorphs).Single(each => each.Boss != 0);
        Arena Field() => dungeons.FieldOf(area)!;
        (int X, int Y)[] free = [.. Field().All.Select(cell => (cell.X, cell.Y)).Order()];
        var told = new Placement(Phytomorphs, 2, true, free[..6], free[^6..]) { Meddler = free[free.Length / 2] };
        for (int run = 0; run < 12; run++)
            foreach (bool called in new[] { true, false })
            {
                Challenger[] side = [.. new[] { area.Boss, 5274, 5275, Anathar }.Select((kind, at) => new Challenger(-1 - at, ActorKind.Monster, kind, 50, new Place(Phytomorphs, area.X, area.Y, 0)) { Health = 100 })];
                var fight = new Fight(1, Field(), [new Challenger(1, ActorKind.Player, 8, 50, new Place(Phytomorphs, free[0].X, free[0].Y, 0)) { Health = 100 }], side, new HandClock(), _ => Task.CompletedTask,
                    placement: called ? told.WithGuest(Anathar) : told);
                Cell his = fight.Fighters.Single(each => each.Who.Breed == Anathar).Cell;
                Assert.Equal(called, (his.X, his.Y) == told.Meddler);
                Assert.Equal(5, fight.Fighters.Select(each => each.Cell).Distinct().Count());
            }
    }

    [Theory]
    [InlineData(null, 8, 7)]
    [InlineData(null, 7, InterventionStone.OneMore)]       // it is not full: one more
    [InlineData(null, 4, InterventionStone.OneMore)]
    [InlineData(InterventionStone.First, 8, 1)]
    [InlineData(InterventionStone.Second, 8, 2)]
    [InlineData(InterventionStone.Second, 4, 2)]           // the scene of the client names one: the group of the game is a full one
    public void The_boss_never_gives_its_place_and_nobody_does_while_there_is_room(string? who, int size, int goes)
    {
        var stone = new InterventionStone(1, 1, 9, 1, 1, 1, [[1]]) { GivesWay = who };
        int[] kinds = [7, .. Enumerable.Repeat(5, size - 2), 6];
        var area = new MonsterArea(1, 0, 0, 1, 1, kinds) { Boss = 7 };
        WorldMonster Of(int kind, int at) => new(-1 - at, new Monster(kind, 1, 1, 1), 1, default);
        var group = new MonsterGroup(-9, area, [.. kinds.Select(Of)]);
        Assert.Equal(goes, new Interventions([stone]).WhoGoes(stone, group));
        Assert.Equal(-1, new Interventions([stone]).WhoGoes(stone, new MonsterGroup(-9, area, [Of(7, 0)])));
    }

    private int[] Kinds() => [.. Group.Monsters.Select(monster => monster.Kind.Id)];

    private ElementState StateOf(long stone) => _server.Interventions.StateOf(Me.Character!.Place, Element(stone))!;

    private WorldElement Element(long stone) => new WorldElements(MapTests.Client!).Of(Me.Character!.Place.World)[stone];

    /// <summary>Cire Momore takes nine cells in the Deathburn Dungeon: two pictures of the game have him on the same ones, with the others around him and the boss on its own.</summary>
    [Fact]
    public void Cire_Momore_stands_where_the_game_has_him_in_the_Deathburn_Dungeon()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int momore = 5416, saniss = 5382;
        var kinds = Monster.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder);
        MonsterArea area = dungeons.AreasOf(1372)[^1];
        Placement told = area.Placement!.WithGuest(momore);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        for (int turn = 0; turn < area.Monsters.Count; turn++)
        {
            int[] side = [.. area.Monsters.Skip(1).Take(turn), momore, .. area.Monsters.Skip(1 + turn).SkipLast(1)];
            side = [saniss, .. side];
            var fight = new Fight(1, dungeons.FieldOf(area)!, [new Challenger(1, ActorKind.Player, 1, 50, told.Start) { Health = 100 }],
                [.. side.Select((kind, at) => spells.Of(kinds[kind], 50, -1 - at, told.Start))], new HandClock(), _ => Task.CompletedTask, placement: told);
            Fighter[] theirs = [.. fight.Fighters.Skip(1)];
            Assert.Equal(side, theirs.Select(each => each.Who.Breed));
            Assert.Equal((25, -22), theirs.Where(each => each.Who.Breed == momore).Select(each => (each.Cell.X, each.Cell.Y)).Single());
            Assert.Equal((30, -22), theirs.Where(each => each.Who.Breed == saniss).Select(each => (each.Cell.X, each.Cell.Y)).Single());
            var bodies = theirs.SelectMany(each => each.Body(each.Cell)).ToArray();
            Assert.Equal(bodies.Length, bodies.Distinct().Count());
        }
    }

    private async Task ActAsync(long stone, bool look = false) => Assert.True(await _server.Interventions.UseAsync(Me, Element(stone),
        Activable.All(MapTests.Client!)[int.Parse(Element(stone).Parameter)].Actions[look ? 0 : 1].Id));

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

    private async Task<FakeClient> EnterAsync(long world, int stasis, bool competitive = true)
    {
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(200) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        MonsterArea boss = Monsters.Dungeons!.AreasOf(world).Single(area => area.Boss != 0);
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {boss.X} {boss.Y}").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        for (int left = 400; left > 0 && (_server.Parts.Population.Everybody().SingleOrDefault()?.Character?.Place is not { Copy: not 0 } place || place.World != world || Monsters.OfBoss(place) is null); left--)
            await Task.Delay(25);
        Me.Run = new DungeonRun(Monsters.Dungeons.Of(world)!, stasis, competitive);
        return client;
    }
}
