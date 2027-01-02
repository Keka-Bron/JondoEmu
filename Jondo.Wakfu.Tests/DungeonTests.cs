using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The dungeons room by room: what is shut, what opens it, and who comes in each.</summary>
public sealed class DungeonTests : IAsyncLifetime
{
    [Fact]
    public void Assisted_hunts_preserve_the_escort_pool_and_fixed_rosters()
    {
        var area = new MonsterArea(1, 0, 0, 2, 1, [3858, 3860]) { Boss = 3865 };
        Assert.Same(area.Monsters, StoryPlayer.HuntPool(area, [3865]));
        var fixedRoom = area with { Together = true, Monsters = [3865, 3858, 3858, 3860] };
        Assert.Same(fixedRoom.Monsters, StoryPlayer.HuntPool(fixedRoom, [3865]));
        var field = area with { Boss = 0 };
        Assert.Equal(new[] { 3858 }, StoryPlayer.HuntPool(field, [3858]));
    }

    private const byte Channel = 2, WorldChannel = 3;
    private const long Larvas = 902, Gobballs = 1086;
    private const int CoarseArchisphere = 32975;

    /// <summary>Those that are one single room by the client's own ground: there the boss comes when the others are beaten.</summary>
    private static readonly HashSet<long> _ofOneRoom = [1460, 549, 448, 301];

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

    [Fact]
    public void Bovis_waits_beyond_three_gates_and_Mimi_joins_at_the_rescue()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        Assert.Null(dungeons.Of(1002));
        DungeonPlan plan = dungeons.PlanOf(1002)!;
        Assert.Same(Assert.Single(plan.GatesOf(25596)), Assert.Single(plan.GatesOf(25581)));
        var rooms = dungeons.AreasOf(1002).OrderBy(area => area.Room).ToArray();
        Assert.Equal(4, rooms.Length);
        HashSet<int> beaten = [];
        foreach (var room in rooms)
        {
            Assert.True(room.Together);
            Assert.Equal(beaten.Count, room.Room);
            Assert.Equal(room.Room < 2 ? 0 : 3854, room.Ally);
            Assert.Equal(room.Room == 3, room.Monsters.Contains(3845));
            Assert.Equal(room.Room == 2, room.Monsters.Contains(3840));
            Assert.True(plan.Open(beaten).Rooms.SetEquals(beaten.Append(room.Room)));
            beaten.Add(room.Room);
        }
    }

    [Fact]
    public void Excavation_requires_three_Bwork_groups_before_the_temple()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        Assert.Null(dungeons.Of(717));
        DungeonPlan plan = dungeons.PlanOf(717)!;
        var groups = dungeons.AreasOf(717);
        Assert.Equal(3, groups.Count);
        HashSet<int> beaten = [];
        int[] doors = [20563, 20566, 20567, 20568];
        foreach (var group in groups)
        {
            Assert.Equal(beaten.Count, group.Room);
            Assert.True(group.Together);
            Assert.Equal(0, group.Boss);
            Assert.Equal(Enumerable.Repeat(2802, 4 + group.Room), group.Monsters);
            var open = plan.Open(beaten).Gates;
            foreach (var door in doors)
            {
                var gate = Assert.Single(plan.GatesOf(door));
                Assert.Equal(beaten.Contains(gate.From), open.Contains(gate.Id));
            }
            beaten.Add(group.Room);
        }
        Assert.All(doors, door => Assert.Contains(Assert.Single(plan.GatesOf(door)).Id, plan.Open(beaten).Gates));
    }

    private static Dungeons Load(string folder) => new(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);

    /// <summary>Beats the rooms of every dungeon in every order there is: nobody gets to the boss before its time, nor is left inside.</summary>
    [Fact]
    public void Every_dungeon_goes_room_by_room_from_its_door_to_its_boss_and_out()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        string[] wrong = [.. dungeons.All.AsParallel().SelectMany(dungeon => FaultsOf(dungeons, dungeon).Select(fault => $"{dungeon.World}: {fault}")).Order()];
        Assert.True(wrong.Length == 0, string.Join("\n", wrong));
    }

    private static IEnumerable<string> FaultsOf(Dungeons dungeons, Dungeon dungeon)
    {
        if (dungeons.PlanOf(dungeon.World) is not { Door: not null, Last: >= 0 } plan)
            return ["nobody can go in"];
        HashSet<string> faults = [], seen = [];
        int wanted = dungeon.Rooms is >= 0 and <= 4 ? Math.Max(1, dungeon.Rooms) : 3;
        int[] fights = [.. plan.Rooms.Where(room => room.Groups > 0).Select(room => room.Id)];
        if (plan.Rooms.Any(room => room.Groups > 1) != _ofOneRoom.Contains(dungeon.World))
            faults.Add("a room has more than one group");
        if (plan.Rooms.FirstOrDefault(room => room.Groups > 0 && room.Cells.Count < 60) is { } small)
            faults.Add($"room {small.Id} has only {small.Cells.Count} cells for a fight");
        int fewest = int.MaxValue;
        Stack<HashSet<int>> left = new([[]]);
        while (left.TryPop(out HashSet<int>? beaten))
        {
            if (!seen.Add(string.Join(",", beaten.Order())))
                continue;
            (HashSet<int> rooms, HashSet<int> gates) = plan.Open(beaten);
            int[] next = [.. fights.Where(room => rooms.Contains(room) && !beaten.Contains(room))];
            if (rooms.Contains(plan.Last))
                fewest = Math.Min(fewest, beaten.Count(room => room != plan.Last) + plan.Rooms[plan.Last].Groups);
            if (beaten.Contains(plan.Last))
            {
                HashSet<int> from = [plan.Last];
                while (plan.Gates.Where(gate => gates.Contains(gate.Id) && gate.To >= 0).Any(gate => from.Contains(gate.From) && from.Add(gate.To) || gate.BothWays && from.Contains(gate.To) && from.Add(gate.From)))
                {
                }

                if (!plan.Gates.Any(gate => gate.To == -1 && gates.Contains(gate.Id) && from.Contains(gate.From)))
                    faults.Add("whoever beats the boss is shut in");
            }
            else if (next.Length == 0)
                faults.Add($"nothing opens after {string.Join(",", beaten)}");
            foreach (int room in next)
                left.Push([.. beaten, room]);
        }

        if (fewest != wanted)
            faults.Add($"the boss can be beaten after {fewest} fights and not {wanted}");
        return faults;
    }

    [Fact]
    public async Task Every_group_of_a_dungeon_comes_and_stands_in_its_own_room_with_ground_to_fight_on()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        const int leastGround = 40;
        var maps = new WorldMaps(folder);
        await using var groups = new MonsterGroups(maps, Monster.All(folder), []) { Dungeons = dungeons };
        long copy = 0;
        List<string> wrong = [];
        foreach (Dungeon dungeon in dungeons.All)
        {
            copy++;
            DungeonPlan plan = dungeons.PlanOf(dungeon.World)!;
            foreach (MonsterArea area in dungeons.AreasOf(dungeon.World))
            {
                IReadOnlyList<MonsterGroup> come = await groups.BringAsync(area, copy);
                if (come.Count != 1 || come[0].Monsters.Any(monster => plan.RoomOf(monster.Place) != area.Room))
                    wrong.Add($"{dungeon.World}, room {area.Room} at {area.X},{area.Y}: {come.Count} groups");
                else if (come[0].Monsters.Max(monster => new Arena(monster.Place, maps, shut: (x, y) => plan.GatesAt(x, y).Any()).Count) is < leastGround and var few)
                    wrong.Add($"{dungeon.World}, room {area.Room} at {area.X},{area.Y}: only {few} cells to fight on");
            }
        }

        // And so do those that the stories put there; no boss of one waits by the door of a dungeon that has its own.
        foreach (MonsterArea put in MonsterArea.Load(new WakfuSettings().ContentFolder).Where(area => dungeons.Of(area.World) is not null))
        {
            DungeonPlan plan = dungeons.PlanOf(put.World)!;
            MonsterArea area = dungeons.InItsRoom(put);
            if (area.Ground!.Select(plan.RoomOf).Distinct().ToList() is not [>= 0 and var room])
                wrong.Add($"{put.Name}: in several rooms");
            else if (room != plan.Last && area.Monsters.Any(kind => Monster.All(folder)[kind].Rank == MonsterRank.Boss))
                wrong.Add($"{put.Name}: a boss out of the last room");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    /// <summary>Who waits in each room, as the players of the game count them; the client says which kinds each dungeon has.</summary>
    [Fact]
    public async Task The_rooms_between_levels_20_and_50_have_the_groups_of_the_game()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        await using var groups = new MonsterGroups(new WorldMaps(folder), kinds, []) { Dungeons = dungeons };
        List<string> wrong = [];
        long copy = 0;
        foreach (Dungeon dungeon in dungeons.All.Where(each => each.Level is >= 12 and <= 50 && each.World != Larvas))
            foreach (MonsterArea area in dungeons.AreasOf(dungeon.World))
            {
                MonsterGroup group = Assert.Single(await groups.BringAsync(area, ++copy));
                int[] come = [.. group.Monsters.Select(monster => monster.Kind.Id)];
                if (come.Length is < 4 or > 8 || dungeon.Rooms != 1 && area.Boss != 0 && come.Length < 6 || (area.Boss != 0) != come.Contains(dungeons.BossOf(dungeon)) || come.Any(kind => !dungeon.Monsters.Contains(kind)))
                    wrong.Add($"{area.Name}: {string.Join(",", come)}");
                if (area.Together && !come.Order().SequenceEqual(area.Monsters.Order()))
                    wrong.Add($"{area.Name}: not all of them");
            }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        int Count(long world, int room, int kind) => dungeons.AreasOf(world)[room].Monsters.Count(each => each == kind);
        Assert.Equal((1, 3, 2), (Count(493, 0, 4755), Count(493, 0, 4756), Count(493, 0, 4757)));       // the moogrrs
        Assert.Equal((2, 2, 2, 1), (Count(493, 2, 4755), Count(493, 2, 4756), Count(493, 2, 4757), Count(493, 2, 4758)));
        Assert.Equal([7, 7, 8], dungeons.AreasOf(910).Select(area => area.Together ? area.Monsters.Count : 0));     // always the same in the Sureberry Fields, as in the rest
    }

    /// <summary>The ground is that of the room and not that around whoever attacks, so it is the same in every fight there.</summary>
    [Fact]
    public void Every_room_has_one_ground_for_all_its_fights()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        string[] wrong = [.. dungeons.All.AsParallel().SelectMany(dungeon => dungeons.AreasOf(dungeon.World)).Select(area =>
        {
            DungeonPlan plan = dungeons.PlanOf(area.World)!;
            Arena? field = dungeons.FieldOf(area);
            return field is null ? $"{area.Name}: none"
                : field.All.Any(cell => plan.RoomOf(new Place(area.World, cell.X, cell.Y, cell.Altitude)) is var room && room >= 0 && room != area.Room) ? $"{area.Name}: goes into another room"
                : 2 * area.Ground!.Count(cell => field.At(cell.X, cell.Y) is not null) < area.Ground!.Count ? $"{area.Name}: not under its own monsters"
                : field.Count < 40 ? $"{area.Name}: only {field.Count} cells" : "";
        }).Where(fault => fault.Length > 0).Order()];
        Assert.True(wrong.Length == 0, string.Join("\n", wrong));
    }

    [Theory]
    [InlineData(-3)]
    [InlineData(4)]
    public async Task A_fight_in_the_room_of_the_moogrrs_is_on_its_ground_wherever_it_begins(int aside)
    {
        const long moogrrs = 493;
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, moogrrs, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        DungeonPlan plan = monsters.Dungeons!.PlanOf(moogrrs)!;
        MonsterGroup group = monsters.With(side.Character!.Place).First(each => each.Area.Room == plan.Entrances[0]);
        WorldMonster target = group.Monsters[0];
        Place from = new WorldMaps(folder).Nearest(moogrrs, target.Place.X, target.Place.Y + aside, 3, cell => plan.RoomOf(cell) == group.Area.Room)!.Value;
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {moogrrs} {from.X} {from.Y}").ToArray());
        await Until(() => (side.Character!.Place.X, side.Character.Place.Y) == (from.X, from.Y));
        await client.SayAsync("FightAttackRequest", WorldChannel, new WireWriter().Long(target.Id).Int(target.Place.X).Int(target.Place.Y).Short(target.Place.Altitude).ToArray());
        await Until(() => _server.Parts.Fights.Of(side) is not null);
        Assert.Equal(monsters.Dungeons.FieldOf(group.Area)!.All.Order(CellOrder), _server.Parts.Fights.Of(side)!.Arena.All.Order(CellOrder));
    }

    private static readonly Comparer<Cell> CellOrder = Comparer<Cell>.Create((one, other) => (one.X, one.Y, one.Altitude).CompareTo((other.X, other.Y, other.Altitude)));

    /// <summary>As the hunts of the client name them: neither the character of a story who comes along nor who is not in the list of the dungeon.</summary>
    [Theory]
    [InlineData(1369, 5376)]
    [InlineData(1372, 5382)]
    [InlineData(1371, 5388)]
    [InlineData(1270, 5131)]
    [InlineData(1418, 5650)]
    [InlineData(311, 1187)]
    public void The_boss_of_a_dungeon_is_in_its_last_room(long world, int boss)
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        MonsterArea area = Assert.Single(dungeons.AreasOf(world), each => each.Boss != 0);
        Assert.Equal((boss, dungeons.PlanOf(world)!.Last), (area.Boss, area.Room));
    }

    [Fact]
    public void Every_altar_has_the_archmonster_of_its_family()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        var elements = new WorldElements(folder);
        Dungeon[] with = [.. dungeons.All.Where(dungeon => elements.Of(dungeon.World).Values.Any(element => element is { Kind: ElementKind.Activable, Parameter: DungeonPlan.Altar }))];
        Assert.True(with.Length > 80);
        Assert.All(with, dungeon => Assert.NotNull(dungeons.ArchmonsterOf(dungeon)));
        Assert.Equal(4097, dungeons.ArchmonsterOf(dungeons.Of(Larvas)!)!.Id);
        Assert.Equal(4086, dungeons.ArchmonsterOf(dungeons.Of(Gobballs)!)!.Id);
    }

    [Fact]
    public async Task A_door_of_the_larvas_stays_shut_until_its_room_is_done()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, Larvas, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        DungeonPlan plan = _server.Parts.Population.Monsters!.Dungeons!.PlanOf(Larvas)!;
        Place start = side.Character!.Place;
        Assert.NotEqual(0, start.Copy);

        // The first door is at -21, 0: one is stopped before it, and the server takes back whoever walks through all the same.
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {Larvas} -19 0").ToArray());
        await Until(() => side.Character!.Place.X == -19);
        Place before = side.Character!.Place;
        await WalkAsync(client, before, 4);
        await client.WaitForAsync("ActorTeleport");
        await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
        await client.WaitForAsync("PingResult");
        Assert.Equal(before, side.Character.Place);

        MonsterGroup[] first = [.. _server.Parts.Population.Monsters.With(before).Where(group => plan.RoomOf(group.Middle) == plan.Entrances[0])];
        Assert.Single(first);
        await _server.Parts.Population.Monsters.BeatenAsync(first[0]);
        Assert.Equal((23896L, (short)0), ChangeOf(await client.WaitForAsync("ElementChanges")));
        Assert.False(_server.Doors.StateOf(before, new WorldElements(folder).Of(Larvas)[23896])!.Visible);   // the client has no picture of it open
        // One is taken to the other side of it at once, and can go back and through it on foot.
        Assert.Equal(1, plan.RoomOf(side.Character.Place));
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {Larvas} -19 0").ToArray());
        await Until(() => side.Character.Place == before);
        await WalkAsync(client, before, 4);
        await Until(() => side.Character.Place.X == -23);

        // The next one is still shut, whatever is open behind.
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {Larvas} -37 -11").ToArray());
        await Until(() => side.Character.Place.Y == -11);
        Assert.False(_server.Doors.Lets(side, [side.Character.Place, side.Character.Place with { Y = -12 }, side.Character.Place with { Y = -13 }]));
    }

    /// <summary>The curse of the Soft Oak goes from its trunk to its arms and back: without them it could not be lifted. The other rooms have others.</summary>
    [Theory]
    [InlineData(202, 4874)]
    [InlineData(1454, 5800)]
    public void The_Soft_Oak_has_its_two_arms_and_nobody_else(long world, int trunk)
    {
        if (MapTests.Client is not { } folder)
            return;
        var areas = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder).AreasOf(world);
        Assert.Equal([trunk, trunk + 1, trunk + 2], areas[^1].Monsters);
        Assert.True(areas[^1].Together);
        Assert.All(areas.SkipLast(1), area => Assert.True(area.Monsters.Count > 1 && !area.Monsters.Contains(trunk)));
    }

    /// <summary>"To gain access to the next room, all players must stay alive": whoever does not manage it finds the room as it was.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_room_of_the_castle_of_Wagnar_only_lets_go_on_whoever_keeps_everybody_alive(bool alive)
    {
        const long castle = 330;
        const int scene = 1349, kept = 10184, broken = 10181;
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, castle, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        Place place = side.Character!.Place;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        DungeonPlan plan = monsters.Dungeons!.PlanOf(castle)!;
        MonsterGroup Of(bool first) => monsters.With(place).First(group => group.Area.Room == plan.Entrances[0] == first);
        MonsterGroup met = Of(first: true), next = Of(first: false);
        client.Heard.Clear();
        await _server.Parts.Fights.AttackAsync(side, next.Monsters[0].Id);
        await client.WaitForAsync("VicinityChat");       // it is told why nothing happens
        met.SomebodyFell = !alive;
        await monsters.BeatenAsync(met);
        WireReader told = await client.WaitForAsync("SceneMoment");
        told.Bool();
        Assert.Equal((alive ? kept : broken, scene), (told.Int(), told.Int()));
        Assert.Equal(alive, _server.Doors.CanFight(next));
        Assert.Equal(alive ? 0 : 1, monsters.With(place).Count(group => group.Area.Room == plan.Entrances[0]));
    }

    /// <summary>Those that are only scored cannot be attacked by a click: their client has "Fight" among what can be done to them, and sends only that.</summary>
    [Theory]
    [InlineData(1156, 4378, 908)]
    [InlineData(1332, 5306, 1181)]
    [InlineData(1435, 5664, 1399)]
    public async Task A_boss_that_is_scored_is_fought_by_what_its_client_has_to_do_to_it(long world, int kind, int action)
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, world, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        Assert.Equal((Stasis.Normal, true), (side.Run!.Level, side.Run.Competitive));
        WorldMonster boss = Assert.Single(Assert.Single(_server.Parts.Population.Monsters!.With(side.Character!.Place)).Monsters);
        Assert.Equal((kind, false), (boss.Kind.Id, boss.Kind.CanBeAttacked));
        Place near = side.Character.Place;
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {boss.Place.X + 4} {boss.Place.Y}").ToArray());
        await Until(() => side.Character.Place != near);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(boss.Id).Long(action).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        Assert.Equal(kind, _server.Parts.Fights.Of(side)!.Scored!.Who.Breed);
    }

    /// <summary>
    /// The end of a fight for a score: with enough of it the client is given the scene of the victory, asks for what comes after it, and gets its score and the place where that
    /// scene leaves it. With less the fight is lost, whoever is standing, and it is told how much it takes.
    /// </summary>
    [Theory]
    [InlineData(1332, 3_000_000, 2479, 21700, 21698, -40, 7)]
    [InlineData(1332, 2_999_999, 2479, 21699, 0, 0, 0)]
    [InlineData(1435, 3_000_000, 2666, 23513, 23514, 1, -12)]
    [InlineData(1435, 2_999_999, 2666, 23512, 0, 0, 0)]
    public async Task A_fight_for_a_score_ends_as_its_client_has_it(long world, int score, int scene, int moment, int after, int x, int y)
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, world, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        MonsterGroup group = Assert.Single(_server.Parts.Population.Monsters!.With(side.Character!.Place));
        Place door = side.Character.Place;
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {group.Monsters[0].Place.X + 4} {group.Monsters[0].Place.Y}").ToArray());
        await Until(() => side.Character.Place != door);
        await _server.Parts.Fights.AttackAsync(side, group.Monsters[0].Id);
        await client.WaitForAsync("FightCreationEnd");
        async Task Says(int number)
        {
            while (!string.Concat(System.Text.Encoding.UTF8.GetString((await client.WaitForAsync("VicinityChat")).Rest()).Where(char.IsAsciiDigit)).Contains($"{number}"))
            {
            }
        }

        await Says(3_000_000);
        Fight fight = _server.Parts.Fights.Of(side)!;
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var does = typeof(Fight).GetMethod("DoAsync", inside, [typeof(Action)])!;
        var ends = typeof(Fight).GetMethod("End", inside)!;
        await (Task)does.Invoke(fight, [() =>
        {
            fight.Hurt(fight.Fighters[0], fight.Scored!, SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.Enemies, 1), score, new Happening(new HashSet<int>(), fight.Fighters[0], fight.Scored!));
            ends.Invoke(fight, [score >= fight.LeastScore ? 0 : 1]);
        }])!;
        await client.WaitForAsync("FightReport");
        await client.SayAsync("FightLeft", WorldChannel, []);
        async Task<(int Moment, int Scene, long[] Given)> Scene()
        {
            WireReader told = await client.WaitForAsync("SceneMoment");
            told.Bool();
            return (told.Int(), told.Int(), [.. Enumerable.Range(0, told.Byte()).Select(_ => told.Long())]);
        }

        var (first, of, given) = await Scene();
        while (first != moment)                          // those that show how it goes come before
            (first, of, given) = await Scene();
        Assert.Equal(scene, of);
        if (after == 0)
        {
            Assert.Equal([score], given);
            await Says(3_000_000);
            return;
        }

        Assert.Empty(given);
        await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(moment).ToArray());
        (first, of, given) = await Scene();
        Assert.Equal((after, scene, (long)score), (first, of, given[0]));
        await Until(() => (side.Character!.Place.X, side.Character.Place.Y) == (x, y));
        await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(moment).ToArray());       // once is all
        await Task.Delay(200);
        Assert.Single(client.Heard, each => each.Name == FakeClient.HeardAs("SceneMoment") && new WireReader(each.Body[1..]).Int() == after);
    }

    /// <summary>Some gates have a picture of being open, and others nothing but the bars down in all their states.</summary>
    [Fact]
    public void Open_gates_are_seen_open_when_the_client_can_draw_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        var elements = new WorldElements(folder);
        var looks = new ElementLooks(folder);
        bool HasOpen(long world, long id) => looks.HasItsOwn(elements.Of(world)[id], 0);
        Assert.True(HasOpen(295, 13340));
        Assert.True(HasOpen(911, 24178));
        Assert.True(HasOpen(854, 22571));
        Assert.False(HasOpen(1087, 26874));              // three states, all with the same picture
        Assert.False(HasOpen(515, 18072));               // only one state
        Assert.False(HasOpen(909, 24171));               // nothing at all
    }

    /// <summary>
    /// After a room is won, those who are in the dungeon go on to the next one by themselves, each when its client is out of the fight and on a cell of its own, and nobody while
    /// another one is in a fight. From the room of the boss nobody goes anywhere.
    /// </summary>
    [Fact]
    public async Task Once_a_room_is_won_everybody_goes_on_to_the_next_one()
    {
        const long treechnee = 1091;
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, treechnee, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        long id = _store.Add(new WakfuCharacter(0, "other".Length, "Selmaris", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(15) })!.Id;
        (FakeClient another, _) = await FakeClient.ArriveAsync(_server.Port, "other");
        using FakeClient second = another;
        await second.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Selmaris").ToArray());
        await second.WaitForAsync("EnterWorld");
        await second.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await Until(() => _server.Parts.Population.Everybody().Count() == 2);
        WakfuConnection friend = _server.Parts.Population.Everybody().Single(each => each != side);
        await Until(() => !friend.AwaitingWorldLoad);
        friend.Character = friend.Character! with { Place = side.Character!.Place };

        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        DungeonPlan plan = monsters.Dungeons!.PlanOf(treechnee)!;
        int RoomOf(WakfuConnection who) => plan.RoomOf(who.Character!.Place);
        MonsterGroup In(int room) => monsters.With(side.Character!.Place).Single(group => group.Area.Room == room);
        Assert.Equal((0, 0), (RoomOf(side), RoomOf(friend)));

        // One of them fights, and is not taken anywhere until its client has closed the fight.
        await _server.Parts.Fights.AttackAsync(side, In(0).Monsters[0].Id);
        await client.WaitForAsync("FightCreationEnd");
        Fight fight = _server.Parts.Fights.Of(side)!;
        const System.Reflection.BindingFlags inside = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var does = typeof(Fight).GetMethod("DoAsync", inside, [typeof(Action)])!;
        await (Task)does.Invoke(fight, [(Action)(() => typeof(Fight).GetMethod("End", inside)!.Invoke(fight, [0]))])!;
        await client.WaitForAsync("FightReport");
        await Until(() => RoomOf(friend) == 1);
        Assert.Equal(0, RoomOf(side));
        await client.SayAsync("FightLeft", WorldChannel, []);
        await Until(() => RoomOf(side) == 1);
        Assert.NotEqual(side.Character!.Place, friend.Character!.Place);
        Assert.DoesNotContain(side.Character.Place, In(1).Monsters.Select(each => each.Place));

        // While somebody is in a fight, nobody goes; once it is over, all of them.
        var really = _server.Doors.IsFighting;
        _server.Doors.IsFighting = who => who == friend;
        await monsters.BeatenAsync(In(1));
        Assert.Equal((1, 1), (RoomOf(side), RoomOf(friend)));
        _server.Doors.IsFighting = really;
        await _server.Doors.GoOnAsync(friend);
        Assert.Equal((2, 2), (RoomOf(side), RoomOf(friend)));

        // Whoever walks back is left where it wants to be, and so are all when the boss is beaten.
        friend.Character = friend.Character with { Place = plan.Door!.Value with { Copy = side.Character.Place.Copy } };
        await _server.Doors.GoOnAsync(friend);
        Assert.Equal(0, RoomOf(friend));
        Place there = side.Character.Place;
        await monsters.BeatenAsync(In(plan.Last));
        Assert.Equal((there, 0), (side.Character.Place, RoomOf(friend)));
    }

    /// <summary>
    /// From the first room to that of the boss one goes on without walking in every dungeon, but for two: in that of the Foggernauts the rooms are done in any order (and it is one of
    /// the few whose scene has not the moment for it), and after the first one of the Elite Riktus there are two doors, and it is the player who chooses.
    /// </summary>
    [Fact]
    public void From_each_room_there_is_one_to_go_on_to()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        List<long> stuck = [];
        int gone = 0;
        foreach (Dungeon dungeon in dungeons.All.Where(each => dungeons.AreasOf(each.World).Select(area => area.Room).Distinct().Count() > 1))
        {
            DungeonPlan plan = dungeons.PlanOf(dungeon.World)!;
            HashSet<int> beaten = [];
            int room = dungeons.AreasOf(dungeon.World)[0].Room;
            while (beaten.Add(room) && room != plan.Last && plan.After(room, beaten) is var (next, gate))
            {
                Place[] stand = [.. plan.Beyond(gate, next).Take(6)];
                Assert.Equal(6, stand.Distinct().Count());
                Assert.All(stand, cell => Assert.Equal(next.Id, plan.RoomOf(cell)));
                room = next.Id;
                gone++;
            }

            if (room != plan.Last)
                stuck.Add(dungeon.World);
        }

        Assert.Equal([301, 1373], stuck.Order());
        Assert.Equal(168, gone);
    }

    [Theory]
    [InlineData(1087, 26874, 26875, 26872)]
    [InlineData(311, 13824, 13823, 27066)]
    public async Task Three_room_barns_open_in_order_and_only_the_boss_releases_the_exit(int world, int firstDoor, int secondDoor, int wayOut)
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, world, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        Place place = side.Character!.Place;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        DungeonPlan plan = monsters.Dungeons!.PlanOf(place.World)!;
        var elements = new WorldElements(folder).Of(place.World);
        void Check(bool first, bool second, bool exit)
        {
            void Gate(long id, bool open)
            {
                ElementState state = Assert.IsType<ElementState>(_server.Doors.StateOf(place, elements[id]));
                Assert.Equal(!open, state.Blocks);
                // These have the bars down in every picture the client has of them.
                Assert.Equal(!open, state.Visible);
                Assert.False(state.Usable);
            }
            foreach (MonsterGroup group in monsters.With(place))
            {
                bool reachable = group.Area.Room == plan.Last ? second : group.Area.Room == plan.Entrances.Single() || first;
                Assert.Equal(reachable, _server.Parts.Fights.MayHunt(side, group));
            }
            Gate(firstDoor, first);
            Gate(secondDoor, second);
            Assert.Equal(exit, _server.Doors.Lets(side, elements[wayOut]));
        }
        Task ClearAsync(int room) => monsters.BeatenAsync(monsters.With(place).Single(group => plan.RoomOf(group.Middle) == room));

        Assert.Equal(3, plan.Rooms.Count(room => room.Groups == 1));
        Assert.NotEqual(plan.Entrances.Single(), plan.Last);
        Check(false, false, false);
        await ClearAsync(plan.Entrances.Single());
        Check(true, false, false);
        await ClearAsync(plan.GatesOf(secondDoor).First().From);
        Check(true, true, false);
        await ClearAsync(plan.Last);
        Check(true, true, true);
    }

    [Fact]
    public async Task Who_leaves_a_dungeon_by_its_door_finds_it_new_and_who_was_cut_off_finds_it_as_it_was()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, Larvas, competitive: false);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        Place first = side.Character!.Place;
        int all = monsters.With(first).Count;
        await monsters.BeatenAsync(monsters.With(first)[0]);
        Assert.Equal(all - 1, monsters.With(first).Count);
        Place Into(Place? leaving) => _server.World.Copies.Into(side, side.Character.Id, first with { Copy = 0 }, leaving);
        Assert.Equal(first.Copy, Into(null).Copy);
        Assert.Equal(first.Copy, Into(new Place(9, 0, 0, 0) { Copy = -1 }).Copy);                    // from its own bag

        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 546 -49 18").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {Larvas} 0 0").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await Until(() => side.Character.Place.World == Larvas && monsters.With(side.Character.Place).Count > 0);
        Assert.NotEqual(first.Copy, side.Character.Place.Copy);
        Assert.Equal(all, monsters.With(side.Character.Place).Count);
        Assert.Equal((short)1, _server.Doors.StateOf(side.Character.Place, new WorldElements(folder).Of(Larvas)[23896])!.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_altar_is_there_for_the_competition_once_the_boss_is_beaten(bool competitive)
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync(folder, Larvas, competitive);
        WakfuConnection side = _server.Parts.Population.Everybody().Single();
        side.Run = DungeonRun.Into(_server.Parts.Population.Monsters!.Dungeons!.Of(Larvas), Stasis.Normal, competitive);
        MonsterGroups monsters = _server.Parts.Population.Monsters;
        WorldElement altar = new WorldElements(folder).Of(Larvas).Values.Single(element => element.Parameter == DungeonPlan.Altar);
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {Larvas} {altar.X + 1} {altar.Y}").ToArray());
        await Until(() => side.Character!.Place.X != 0);
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {CoarseArchisphere} 2").ToArray());
        await client.WaitForItemAsync();
        Task UseAsync() => client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(altar.Id).Short(2009).ToArray());
        async Task<int> LeftAsync()
        {
            await client.SayAsync("ServerPingRequest", WorldChannel, new WireWriter().Byte(1).Int(1).Long(0).ToArray());
            await client.WaitForAsync("PingResult");
            return side.Belongings!.Count(CoarseArchisphere);
        }

        await UseAsync();
        Assert.Equal(2, await LeftAsync());
        while (monsters.With(side.Character!.Place) is { Count: > 0 } alive)
            await monsters.BeatenAsync(alive[0]);
        Assert.Equal(competitive, _server.Doors.StateOf(side.Character.Place, altar)!.Visible);
        await UseAsync();
        if (!competitive)
        {
            Assert.Equal(2, await LeftAsync());
            return;
        }

        await Until(() => monsters.With(side.Character.Place).Count == 1);
        Assert.Equal(1, await LeftAsync());
        Assert.Equal(4097, monsters.With(side.Character.Place)[0].Monsters[0].Kind.Id);
        await UseAsync();                                                                         // once in each dungeon
        Assert.Equal(1, await LeftAsync());
    }

    private async Task<FakeClient> EnterAsync(string folder, long world, bool competitive)
    {
        Place start = Load(folder).PlanOf(world)!.Door!.Value;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(15) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {start.X} {start.Y}").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await Until(() => _server.Parts.Population.Everybody().Any(each => each.Character?.Place.World == world && _server.Parts.Population.Monsters!.With(each.Character.Place).Count > 0));
        return client;
    }

    private static Task WalkAsync(FakeClient client, Place from, int west)
    {
        var walk = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [.. Enumerable.Repeat(new Step(West, 0), west)]).Write(walk);
        return client.SayAsync("WalkRequest", WorldChannel, walk.ToArray());
    }

    private const byte West = 5;

    /// <summary>The number of something and the state it is in, which comes first of its parts.</summary>
    private static (long Id, short State) ChangeOf(WireReader body)
    {
        long id = body.Long();
        Assert.True(SerialParts.Unpack(body.Raw(body.Short())).TryGetValue(2, out byte[]? state));
        return (id, new WireReader(state!).Short());
    }

    private static async Task Until(Func<bool> holds)
    {
        for (int left = 400; left > 0 && !holds(); left--)
            await Task.Delay(25);
        Assert.True(holds());
    }
}
