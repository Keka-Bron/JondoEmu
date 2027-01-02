using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The cells of the game for the sides of a fight, checked one by one against the client's map.</summary>
public sealed class PlacementTests
{
    private static readonly ILookup<long, Placement> _all = Placement.Load(new WakfuSettings().ContentFolder);

    private static Dungeons Load(string folder) => new(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);

    [Theory]
    [InlineData(1369, 5376)]
    [InlineData(1394, 5471)]
    public async Task A_large_boss_uses_a_red_centre_leaving_enough_red_starts_for_its_group(long world, int kind)
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var area = dungeons.AreasOf(world).Single(a => a.Boss == kind);
        var placement = Assert.IsType<Placement>(area.Placement);
        var challengers = Challengers.From(folder);
        var clock = new HandClock();
        await using var groups = new MonsterGroups(new WorldMaps(folder), Monster.All(folder), [], clock, new Random(7));
        var pack = Assert.Single(await groups.BringAsync(area));
        var enemies = challengers.Of(pack);
        Challenger[] players = [.. Enumerable.Range(1, 6).Select(i =>
            new Challenger(i, ActorKind.Player, 1, 36, placement.Start) { Health = 100 })];
        var fight = new Fight(1, dungeons.FieldOf(area)!, players, enemies, clock, _ => Task.CompletedTask, placement: placement);
        var boss = Assert.Single(fight.Fighters, f => f.Team == 1 && f.Who.Breed == kind);
        Assert.Equal(1, boss.Radius);
        Assert.All(fight.Fighters, f => Assert.Contains((f.Cell.X, f.Cell.Y),
            f.Team == 0 ? placement.Players : placement.Monsters));
        Assert.All(boss.Body(boss.Cell), xy => Assert.NotNull(fight.Arena.At(xy.X, xy.Y)));
        var cells = fight.Fighters.SelectMany(f => f.Body(f.Cell)).ToArray();
        Assert.Equal(cells.Length, cells.Distinct().Count());
    }

    [Fact]
    public void Slek_groups_deploy_inside_the_room_away_from_the_dark_fringe()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var areas = dungeons.AreasOf(1126);
        Assert.Equal(2, areas.Count);
        foreach (var area in areas)
        {
            var arena = Assert.IsType<Arena>(dungeons.FieldOf(area));
            Assert.NotNull(arena.Share(area.Placement!));
            var starts = arena.All.Where(c => arena.SideOf(c) != null).ToArray();
            Assert.Equal((area.Placement!.Players.Count, area.Placement.Monsters.Count), (starts.Count(c => arena.SideOf(c) == 0), starts.Count(c => arena.SideOf(c) == 1)));
            Assert.DoesNotContain(starts, arena.IsEdge);
            Assert.DoesNotContain(starts, c => (c.X, c.Y) is (-38, -50) or (-35, -48));
        }
    }

    [Fact]
    public void Tofu_rooms_keep_their_packs_and_scale_the_whole_fight_on_stasis_three()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var run = DungeonRun.Into(dungeons.PlanOf(1087)!.Dungeon, 3, competitive: false)!;
        var challengers = Challengers.From(folder);

        // Replay the levels observed in one three-character run, independent of the spawn roll.
        (int Breed, int Level, int Health)[][] packs =
        [
            [(4, 11, 89), (5, 11, 106), (6, 8, 50), (6, 7, 46), (704, 17, 187)],
            [(4, 10, 81), (5, 13, 123), (6, 5, 37), (6, 4, 33), (704, 16, 176), (704, 16, 176)],
            [(1259, 26, 1083), (4, 10, 81), (5, 12, 114), (5, 13, 123), (704, 15, 165), (704, 17, 187)],
        ];
        for (int room = 0; room < packs.Length; room++)
        {
            var pack = packs[room];
            var area = dungeons.AreasOf(1087).Single(a => a.Room == room);
            var placement = Assert.IsType<Placement>(area.Placement);
            Assert.Equal(pack.Select(m => m.Breed).Order(), area.Monsters.Order());
            WorldMonster[] monsters = [.. pack.Select((m, i) =>
                new WorldMonster(-1 - i, challengers.KindOf(m.Breed)!, m.Level, placement.Start))];
            var enemies = challengers.Of(new MonsterGroup(1, area, monsters), run);

            Challenger[] players = [.. Enumerable.Range(1, 3).Select(i =>
                new Challenger(i, ActorKind.Player, 1, 245, placement.Start) { Health = 2500 })];
            var fight = new Fight(1, dungeons.FieldOf(area)!, players, enemies, new HandClock(),
                _ => Task.CompletedTask, placement: placement);
            // What they have of the stasis comes with the state of the client that they are in.
            foreach (var enemy in fight.Fighters.Where(f => f.Team == 1))
                new SpellRun(fight, enemy.Who.Passives.Single(passive => passive.Id == -Stasis.StateOf(run.Dungeon.StasisProfile))).Stand(enemy);
            // The client cuts what is not whole and adds one by lot, as often as the part that it has cut (UU.bt): 89.6 is 89 or 90.
            Assert.All(pack.Zip(fight.Fighters.Where(f => f.Team == 1)), each => Assert.InRange(each.Second.Health, each.First.Health, each.First.Health + 1));
            Assert.Equal(players.Length + pack.Length, fight.Fighters.Select(f => f.Cell).Distinct().Count());
            Assert.All(fight.Fighters, f => Assert.Contains((f.Cell.X, f.Cell.Y),
                f.Team == 0 ? placement.Players : placement.Monsters));
        }
    }

    [Fact]
    public void Caveau_has_room_for_both_full_teams_in_each_room()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var plan = dungeons.PlanOf(901)!;
        var rooms = dungeons.AreasOf(901);
        Assert.Equal(3, rooms.Count);
        foreach (var area in rooms)
        {
            var placement = Assert.IsType<Placement>(area.Placement);
            var field = Assert.IsType<Arena>(dungeons.FieldOf(area, (_, _) => false));
            Challenger[] players = [.. Enumerable.Range(1, 6).Select(i =>
                new Challenger(i, ActorKind.Player, 1, 25, placement.Start) { Health = 100 })];
            Challenger[] monsters = [.. area.Monsters.Select((breed, i) =>
                new Challenger(-1 - i, ActorKind.Monster, breed, 25, placement.Start) { Health = 100 })];
            var fight = new Fight(1, field, players, monsters, new HandClock(),
                _ => Task.CompletedTask, placement: placement);
            Assert.Equal(players.Length + area.Monsters.Count, fight.Fighters.Select(f => f.Cell).Distinct().Count());
            Assert.All(fight.Fighters, f => Assert.Contains((f.Cell.X, f.Cell.Y),
                f.Team == 0 ? placement.Players : placement.Monsters));
            Assert.All(placement.Players.Concat(placement.Monsters), pos =>
                Assert.NotNull(field.At(pos.X, pos.Y)));
            Assert.All(field.All.Where(cell => !field.IsApart(cell)), c => Assert.Equal(placement.Room, plan.RoomOf(new Place(901, c.X, c.Y, c.Altitude))));
            Assert.InRange(field.All.Count(field.IsApart), 0, 1);        // one of the edge of the last room, on top of a stone
        }
    }

    /// <summary>The four rooms of Larventura, cell by cell as the tactical view of the game shows them: how many of each, and that the map has floor under all.</summary>
    [Fact]
    public void Larventura_is_fought_on_the_ground_of_the_game()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var rooms = dungeons.AreasOf(902);
        Assert.Equal(4, rooms.Count);
        (int, int, int, int)[] told = [(143, 37, 8, 8), (163, 38, 8, 9), (162, 41, 8, 9), (266, 56, 7, 15)];
        foreach (var (area, those) in rooms.OrderBy(area => area.Placement!.Room).Zip(told))
        {
            Placement placement = area.Placement!;
            Arena arena = dungeons.FieldOf(area)!;
            Assert.NotNull(arena.Share(placement));
            Assert.Equal(those, (arena.Count, arena.All.Count(arena.IsEdge), arena.All.Count(cell => arena.SideOf(cell) == 0), arena.All.Count(cell => arena.SideOf(cell) == 1)));
            FightGround ground = arena.Describe([]);
            Assert.Empty(arena.Hurdles);
            Assert.Equal(area.Order == 0 && placement.Room == 0 ? -2 : -1, ground.LowestAltitude);  // one under its lowest floor; the first one has a cell lower than the rest
            Assert.True(placement.Ground!.SetEquals(arena.All.Select(cell => (cell.X, cell.Y))));
            ushort Told((int X, int Y) cell) => ground.Cells[(cell.Y - ground.Y) * ground.Width + cell.X - ground.X];
            // Neither what is in the way nor the corners are told: the client draws the first by itself.
            Assert.All(new[] { (0, 0), (ground.Width - 1, 0), (0, ground.Height - 1), (ground.Width - 1, ground.Height - 1) },
                corner => Assert.Equal(FightGround.Outside, Told((ground.X + corner.Item1, ground.Y + corner.Item2))));
            Assert.Equal(arena.Count, ground.Cells.Count(cell => cell != FightGround.Outside));
            Assert.All(arena.All, cell => Assert.Equal(arena.IsEdge(cell), (Told((cell.X, cell.Y)) & FightGround.Edge) != 0));
        }
    }

    /// <summary>
    /// The three rooms of the Raised Vault, each read from two pictures of the game: how many cells, how many of its edge (the glyph that takes Putrefaction away, with five
    /// cells inside the last room), where each side starts, and Morfor in the same cell whoever is with it.
    /// </summary>
    [Fact]
    public void The_Raised_Vault_is_fought_on_the_ground_of_the_game()
    {
        if (MapTests.Client is not { } folder) return;
        const int morfor = 3216;
        var rooms = Load(folder).AreasOf(901).OrderBy(area => area.Placement!.Room).ToArray();
        var dungeons = Load(folder);
        (int, int, int, int)[] told = [(114, 31, 8, 6), (113, 27, 8, 7), (130, 34, 7, 7)];
        foreach (var (area, those) in rooms.Zip(told))
        {
            Arena arena = dungeons.FieldOf(area)!;
            Assert.NotNull(arena.Share(area.Placement!));
            Assert.Equal(those, (arena.Count, arena.All.Count(arena.IsEdge), arena.All.Count(cell => arena.SideOf(cell) == 0), arena.All.Count(cell => arena.SideOf(cell) == 1)));
        }

        Arena last = dungeons.FieldOf(rooms[2])!;
        Assert.All(new[] { (-43, -33), (-45, -32), (-45, -28), (-44, -28), (-43, -27) }, cell => Assert.True(last.IsEdge(last.At(cell.Item1, cell.Item2)!.Value)));
        for (int seed = 0; seed < 20; seed++)
        {
            Placement placement = rooms[2].Placement!;
            var fight = new Fight(1, dungeons.FieldOf(rooms[2])!, [new Challenger(1, ActorKind.Player, 1, 25, placement.Start) { Health = 100 }],
                [.. rooms[2].Monsters.Select((breed, i) => new Challenger(-1 - i, ActorKind.Monster, breed, 25, placement.Start) { Health = 100 })], new HandClock(),
                _ => Task.CompletedTask, placement: placement);
            Cell its = fight.Fighters.Single(each => each.Who.Breed == morfor).Cell;
            Assert.Equal((-48, -30), (its.X, its.Y));
        }
    }

    /// <summary>
    /// The rooms of the Treechnee Dungeon and of Hoola Hoopiwi that are read from pictures of the game: how many cells, how many of the edge (Mud), and where each side starts. Treechnell is on
    /// the same cell in both pictures of its room; the Royal Piwi is not, and begins on any of its side.
    /// </summary>
    [Fact]
    public void Treechnee_and_Hoola_Hoopiwi_are_fought_on_the_ground_of_the_game()
    {
        if (MapTests.Client is not { } folder) return;
        const int treechnell = 4107, royal = 1187;
        var dungeons = Load(folder);
        foreach (var (world, room, all, edge, players, monsters) in Told)
        {
            MonsterArea area = dungeons.AreasOf(world).Single(each => each.Placement!.Room == room);
            Arena arena = dungeons.FieldOf(area)!;
            Assert.NotNull(arena.Share(area.Placement!));
            Assert.Equal((world, room, all, edge, players, monsters),
                (world, room, arena.Count, arena.All.Count(arena.IsEdge), arena.All.Count(cell => arena.SideOf(cell) == 0), arena.All.Count(cell => arena.SideOf(cell) == 1)));
        }

        HashSet<(int X, int Y)> Seen(long world, int boss)
        {
            MonsterArea area = dungeons.AreasOf(world).Single(each => each.Boss == boss);
            Placement placement = area.Placement!;
            return [.. Enumerable.Range(0, 60).Select(seed => new Fight(1, dungeons.FieldOf(area)!, [new Challenger(1, ActorKind.Player, 1, 25, placement.Start) { Health = 100 }],
                [.. area.Monsters.Select((breed, i) => new Challenger(-1 - i, ActorKind.Monster, breed, 25, placement.Start) { Health = 100 })], new HandClock(), _ => Task.CompletedTask,
                placement: placement).Fighters.Single(each => each.Who.Breed == boss).Cell).Select(cell => (cell.X, cell.Y))];
        }

        // The five of the first room of the Treechnee begin in any of its fifteen cells.
        MonsterArea first = dungeons.AreasOf(1091).Single(each => each.Placement!.Room == 0);
        HashSet<(int X, int Y)> taken = [.. Enumerable.Range(0, 60).SelectMany(_ => new Fight(1, dungeons.FieldOf(first)!, [new Challenger(1, ActorKind.Player, 1, 25, first.Placement!.Start) { Health = 100 }],
            [.. first.Monsters.Select((breed, i) => new Challenger(-1 - i, ActorKind.Monster, breed, 25, first.Placement!.Start) { Health = 100 })], new HandClock(), _ => Task.CompletedTask,
            placement: first.Placement).Fighters.Where(each => each.Team == 1)).Select(each => (each.Cell.X, each.Cell.Y))];
        Assert.Equal(first.Placement!.Monsters.Order(), taken.Order());
        Assert.Equal((28, 7), Assert.Single(Seen(1091, treechnell)));
        Assert.Superset(new HashSet<(int X, int Y)> { (13, 14), (12, 6) }, Seen(311, royal));
    }

    private static readonly (long World, int Room, int All, int Edge, int Players, int Monsters)[] Told =
    [
        (1091, 0, 177, 34, 14, 15),
        (1091, 1, 157, 22, 13, 12),
        (1091, 2, 163, 29, 15, 12),
        (311, 0, 146, 37, 9, 6),
        (311, 2, 224, 49, 10, 7),
    ];

    /// <summary>Each ground that is told cell by cell is that of its room and is had whole, however long, with what no step gets to; and there each one stands in a cell of its side, the boss in its own.</summary>
    [Fact]
    public void Every_ground_told_is_had_whole()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var kinds = Monster.All(folder);
        var challengers = Challengers.From(folder);
        List<string> wrong = [];
        foreach (var ((world, room), told) in ToldRoom.Load(new WakfuSettings().ContentFolder).Where(each => each.Value.Cells is not null).OrderBy(each => each.Key))
        {
            void Check(bool right, string what) { if (!right) wrong.Add($"world {world}, room {room}: {what}"); }
            MonsterArea area = dungeons.AreasOf(world)[room - 1];
            if (area.Placement is not { Ground: { } ground } placement)
            {
                Check(false, "its cells are not those told");
                continue;
            }

            Arena arena = dungeons.FieldOf(area, (x, y) => dungeons.PlanOf(world)!.GatesAt(x, y).Any())!;        // with all its doors shut
            (int X, int Y)[] has = [.. arena.All.Select(cell => (cell.X, cell.Y))];
            Check(ground.SetEquals(has), $"lacks {string.Join(" ", ground.Except(has))}, has {string.Join(" ", has.Except(ground))}");
            Challenger[] monsters = [.. area.Monsters.Select((kind, at) => challengers.Of(new WorldMonster(-1 - at, kinds[kind], 25, placement.Start)))];
            var fight = new Fight(1, arena, [.. Enumerable.Range(1, 6).Select(id => new Challenger(id, ActorKind.Player, 8, 25, placement.Start) { Health = 100 })], monsters, new HandClock(), _ => Task.CompletedTask, placement: placement);
            Check(fight.Fighters.SelectMany(each => each.Body(each.Cell)).GroupBy(cell => cell).All(same => same.Count() == 1), "two in a cell");
            Check(fight.Fighters.All(each => !arena.IsApart(each.Cell) || placement.Own.Contains((each.Who.Breed, each.Cell.X, each.Cell.Y))), "somebody begins where no step gets to");
            bool enough = placement.Monsters.Count(cell => !arena.IsApart(arena.At(cell.X, cell.Y)!.Value)) >= monsters.Length;
            foreach (Fighter each in fight.Fighters.Where(each => enough || each.Team == 0))
                Check((each.Team == 0 ? placement.Players : placement.Monsters).Contains((each.Cell.X, each.Cell.Y)), $"{each.Who.Breed} of side {each.Team} in {each.Cell.X},{each.Cell.Y}");
            if (area.Boss != 0 && told.Cells!.IsTold)
                Check(fight.Fighters.Single(each => each.Who.Breed == area.Boss && each.Team == 1).Cell is var its && (its.X, its.Y) == told.Cells.Monsters[0], "the boss is not in its cell");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>A ground that is told goes as far as it is told, over the 19 cells that any other has each way; what is not told of it is out of it.</summary>
    [Fact]
    public void A_told_ground_is_as_long_as_it_is_told()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        foreach (var (world, room, width, height) in new[] { (495L, 1, 11, 26), (165L, 3, 13, 24), (1266L, 1, 14, 14) })
        {
            MonsterArea area = dungeons.AreasOf(world)[room - 1];
            FightGround ground = dungeons.FieldOf(area)!.Describe([]);
            Assert.Equal((width, height), (ground.Width, ground.Height));
            Assert.Equal(area.Placement!.Ground!.Count, ground.Cells.Count(cell => cell != FightGround.Outside));
        }
    }

    /// <summary>
    /// In the second room of Wagnar's Castle four cells stand apart: the Beefy Borbats begin there, and nobody else, as the area 317 that lies on each slays whoever is not
    /// one (effect 64881). From there they spit, and when the last Ghourmand is gone they fly down.
    /// </summary>
    [Fact]
    public void The_Beefy_Borbats_begin_on_their_perches_and_come_down_in_the_end()
    {
        const int borbat = 1825, ghourmand = 1828, perch = 317;
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var kinds = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        MonsterArea area = dungeons.AreasOf(330)[1];
        (int X, int Y)[] perches = [(74, -83), (78, -83), (86, -95), (86, -91)];
        Assert.Equal(perches.Order(), dungeons.FieldOf(area)!.All.Where(cell => dungeons.FieldOf(area)!.IsApart(cell)).Select(cell => (cell.X, cell.Y)).Order());
        Assert.Equal(perches.Select(cell => (perch, cell.X, cell.Y)).Order(), area.Laid.Order());
        for (int time = 0; time < 10; time++)
        {
            var fight = new Fight(1, dungeons.FieldOf(area)!, [.. Enumerable.Range(1, 6).Select(id => new Challenger(id, ActorKind.Player, 8, 85, area.Placement!.Start) { Health = 50_000 })],
                [.. area.Monsters.Select((kind, at) => spells.Of(kinds[kind], 85, -1 - at, area.Placement!.Start))], new HandClock(), _ => Task.CompletedTask, placement: area.Placement)
                { Laid = [.. area.Laid.Select(thing => (spells.Ground(thing.Area)!, thing.X, thing.Y))], Lots = new Random(time) };
            Fighter[] all = [.. fight.Fighters], borbats = [.. all.Where(each => each.Who.Breed == borbat)];
            Assert.Equal(14, all.Select(each => each.Cell).Distinct().Count());
            Assert.Equal(perches.Order(), borbats.Select(each => (each.Cell.X, each.Cell.Y)).Order());
            Assert.All(all.Except(borbats), each => Assert.False(fight.Arena.IsApart(each.Cell)));
            fight.LayWhatWasThere();
            Assert.All(all, each => Assert.True(each.Alive));

            void Turn(Fighter who)
            {
                who.StartTurn();
                fight.Raise(FightEvent.TurnStart, who);
                MonsterMind.Play(fight, who);
                who.Rest();
            }

            int before = all.Where(each => each.Team == 0).Sum(each => each.Health);
            foreach (Fighter each in borbats)
                Turn(each);
            Assert.Equal(perches.Order(), borbats.Select(each => (each.Cell.X, each.Cell.Y)).Order());       // nobody comes down while there is a Ghourmand
            Assert.True(all.Where(each => each.Team == 0).Sum(each => each.Health) < before, "nobody has been spat at");
            foreach (Fighter gone in all.Where(each => each.Who.Breed == ghourmand))
                gone.Fall();
            foreach (Fighter each in borbats)
                Turn(each);
            Assert.All(borbats, each => Assert.True(each.Alive && !fight.Arena.IsApart(each.Cell), $"{each.Cell.X},{each.Cell.Y}"));
        }
    }

    /// <summary>The Shin Larva takes nine cells: it is where the game has it, and none of those with it is under it.</summary>
    [Fact]
    public void The_Shin_Larva_stands_in_its_place_and_nobody_under_it()
    {
        if (MapTests.Client is not { } folder) return;
        const int shin = 2157;
        var dungeons = Load(folder);
        var kinds = Monster.All(folder);
        var challengers = Challengers.From(folder);
        MonsterArea area = dungeons.AreasOf(902).Single(each => each.Boss == shin);
        Placement placement = area.Placement!;
        int[] company = [.. area.Monsters.Where(kind => kind != shin).Take(6), shin];
        for (int time = 0; time < 20; time++)
        {
            Challenger[] monsters = [.. company.Select((kind, at) => challengers.Of(new WorldMonster(-1 - at, kinds[kind], 25, placement.Start)))];
            var fight = new Fight(1, dungeons.FieldOf(area)!, [new Challenger(1, ActorKind.Player, 1, 25, placement.Start) { Health = 100 }], monsters, new HandClock(), _ => Task.CompletedTask, placement: placement);
            Fighter boss = fight.Fighters.Single(each => each.Who.Breed == shin);
            Assert.Equal((1, -64, -26), (boss.Radius, boss.Cell.X, boss.Cell.Y));
            HashSet<(int, int)> body = [.. boss.Body(boss.Cell)];
            Assert.Equal(15, fight.Arena.All.Count(cell => fight.Arena.SideOf(cell) == 1));      // those under it stay
            Assert.All(fight.Fighters.Where(each => each != boss), each => Assert.DoesNotContain((each.Cell.X, each.Cell.Y), body));
            Assert.Equal(fight.Fighters.Count, fight.Fighters.Select(each => each.Cell).Distinct().Count());
        }
    }

    [Fact]
    public void Both_Ratacombes_groups_fit_their_rooms_with_six_players()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var areas = dungeons.AreasOf(477);
        Assert.Equal(new[] { 9, 8 }, areas.Select(a => a.Monsters.Count));
        Assert.Equal(2313, areas[1].Boss);
        Assert.Single(areas.SelectMany(a => a.Monsters), id => id == 2313);
        foreach (var area in areas)
        {
            Assert.True(area.Together);
            var field = Assert.IsType<Arena>(dungeons.FieldOf(area));
            Assert.NotNull(field.Share(Assert.IsType<Placement>(area.Placement)));
            Assert.True(field.All.Count(c => field.SideOf(c) == 0) >= 6);
            Assert.Equal(area.Monsters.Count, field.All.Count(c => field.SideOf(c) == 1));
        }
    }

    [Fact]
    public void Piou_rooms_fit_a_full_party_without_spilling_through_an_open_gate()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var plan = dungeons.PlanOf(311)!;
        var rooms = dungeons.AreasOf(311);
        Assert.Equal(3, rooms.Count);
        foreach (var area in rooms.Reverse())
        {
            var placement = Assert.IsType<Placement>(area.Placement);
            var field = Assert.IsType<Arena>(dungeons.FieldOf(area, (_, _) => false));
            Assert.NotNull(field.Share(placement));
            Assert.DoesNotContain(field.All, c => plan.GatesAt(c.X, c.Y).Any() && placement.Ground?.Contains((c.X, c.Y)) != true);     // under a door, only what the game itself has
            Assert.All(field.All.Where(c => !plan.GatesAt(c.X, c.Y).Any()), c => Assert.Equal(placement.Room, plan.RoomOf(new Place(311, c.X, c.Y, c.Altitude))));
            Assert.True(field.All.Count(c => field.SideOf(c) == 0 && !field.IsEdge(c)) >= 6);
        }
    }

    [Theory]
    [InlineData(1087)]
    [InlineData(1086)]
    [InlineData(311)]
    [InlineData(1091)]
    [InlineData(901)]
    public void Early_dungeon_borders_do_not_cover_authored_deployment_tiles(long world)
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var placements = dungeons.AreasOf(world).Select(area => area.Placement).OfType<Placement>().ToArray();
        Assert.Equal(3, placements.Length);
        foreach (var placement in placements)
        {
            var arena = dungeons.FieldOf(dungeons.AreasOf(world).Single(area => area.Placement == placement))!;
            if (world == 1087 && placement.Room == 1)
            {
                Assert.All(arena.All, cell => Assert.True(cell.X >= 33));
                Assert.All(placement.Players.Concat(placement.Monsters), pos => Assert.NotNull(arena.At(pos.X, pos.Y)));
            }
            Assert.NotNull(arena.Share(placement));
            Assert.Contains(arena.All, arena.IsEdge);
            Assert.DoesNotContain(arena.All, cell => arena.SideOf(cell) is not null && arena.IsEdge(cell));
        }
    }

    [Fact]
    public void The_Tofu_altar_reverses_the_sides_and_places_Claud_Sharpe_below_the_nest()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeons = Load(folder);
        var plan = dungeons.PlanOf(1087)!;
        int leader = dungeons.ArchmonsterOf(plan.Dungeon)!.Id;
        var source = new MonsterArea(1087, 38, -12, 3, 1, [4, 5]) { Leader = leader, Passing = true };
        var area = Dungeons.AltarGroup(plan, source);
        Assert.True(area.Together);
        Assert.Equal(8, area.Monsters.Count);
        Assert.Equal(4101, area.Monsters[0]);
        Assert.Single(area.Monsters, id => id == leader);
        var placement = Assert.IsType<Placement>(area.Placement);
        var arena = Arena.Of(placement, new WorldMaps(folder));
        Assert.NotNull(arena.Share(placement));
        Assert.Equal(6, arena.All.Count(c => arena.SideOf(c) == 0));
        Assert.Equal(8, arena.All.Count(c => arena.SideOf(c) == 1));
        Assert.Equal(-20, arena.All.Min(c => c.Y));                  // and it does not go on into the passage
        Assert.All(placement.Players, c => Assert.Equal(-8, arena.At(c.X, c.Y)!.Value.Altitude));
        var player = new Challenger(1, ActorKind.Player, 1, 20, placement.Start);
        Challenger[] enemies = [.. area.Monsters.Select((id, i) =>
            new Challenger(-1 - i, ActorKind.Monster, id, 23, placement.Start))];
        var fight = new Fight(1, arena, [player], enemies, new HandClock(), _ => Task.CompletedTask, placement: placement);
        var boss = fight.Fighters.Single(f => f.Who.Breed == 4101);
        Assert.Equal((41, -11), (boss.Cell.X, boss.Cell.Y));
        Assert.Equal(1259, dungeons.AreasOf(1087).Single(a => a.Boss != 0).Placement!.FirstMonster);
        var outdoor = source with { World = 527 };
        Assert.Same(outdoor, Dungeons.AltarGroup(plan, outdoor));
    }

    [Theory]
    [InlineData(1086, 4, 6, 6)]
    [InlineData(1459, 4, 6, 6)]
    [InlineData(1087, 5, 6, 6)]
    [InlineData(1091, 5, 6, 7)]
    [InlineData(311, 5, 6, 7)]
    [InlineData(901, 5, 6, 6)]
    public void Early_dungeon_companies_fit_their_authored_starts(long world, int first, int second, int last)
    {
        if (MapTests.Client is not { } folder) return;
        var areas = Load(folder).AreasOf(world);
        Assert.Equal(new[] { first, second, last }, areas.Select(a => a.Monsters.Count));
        Assert.All(areas, a =>
        {
            Assert.True(a.Together);
            Assert.True(Assert.IsType<Placement>(a.Placement).Monsters.Distinct().Count() >= a.Monsters.Count);
        });
        Assert.NotEqual(0, areas[^1].Boss);
        Assert.Equal(areas[^1].Boss, areas[^1].Monsters[0]);
        Assert.Single(areas.SelectMany(a => a.Monsters), id => id == areas[^1].Boss);
    }

    [Fact]
    public void Royal_Tofu_keeps_the_raised_cell_even_when_listed_last()
    {
        if (MapTests.Client is not { } folder) return;
        var area = Load(folder).AreasOf(1087).Single(a => a.Boss == 1259);
        var placement = Assert.IsType<Placement>(area.Placement);
        var maps = new WorldMaps(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 20, placement.Start);
        foreach (int count in new[] { 4, 7 })
        {
            Challenger[] enemies = [.. Enumerable.Range(1, count).Select(i =>
                new Challenger(-i, ActorKind.Monster, i == count ? 1259 : 4, 23, placement.Start))];
            var fight = new Fight(1, Arena.Of(placement, maps), [player], enemies, new HandClock(),
                _ => Task.CompletedTask, placement: placement);
            var boss = fight.Fighters.Single(f => f.Who.Breed == 1259);
            Assert.Equal((33, -13), (boss.Cell.X, boss.Cell.Y));
            Assert.Equal(count + 1, fight.Fighters.Select(f => f.Cell).Distinct().Count());
            Assert.All(fight.Fighters.Where(f => f.Team == 1), f => Assert.Contains((f.Cell.X, f.Cell.Y), placement.Monsters));
        }
    }

    [Fact]
    public void Every_cell_is_walkable_in_its_room_and_on_the_ground_of_the_fight()
    {
        Assert.NotEmpty(_all.SelectMany(each => each));
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        var maps = new WorldMaps(folder);
        List<string> wrong = [];
        foreach (Placement placement in _all.SelectMany(each => each))
        {
            string name = $"{placement.World}, room {placement.Room}, {placement.Players[0]}";
            if (dungeons.PlanOf(placement.World) is not { } plan || placement.Room >= plan.Rooms.Count || plan.Rooms[placement.Room].Groups == 0)
            {
                wrong.Add($"{name}: no such room with monsters");
                continue;
            }

            MonsterArea? area = dungeons.AreasOf(placement.World).FirstOrDefault(each => each.Placement is { } own && own.Players.SequenceEqual(placement.Players));
            if (area?.Placement is not { } placed)
            {
                wrong.Add($"{name}: no group of the dungeon stands on it");
                continue;
            }

            (int X, int Y)[] cells = [.. placement.Players, .. placement.Monsters];
            if (cells.Distinct().Count() != cells.Length)
                wrong.Add($"{name}: a cell twice");
            if (placement.Players.Count < 5 || placement.Monsters.Count < 4 && area.Monsters.Count > 1)
                wrong.Add($"{name}: too few cells");
            ILookup<(int, int), short> room = plan.Rooms[placement.Room].Cells.Keys.ToLookup(cell => (cell.X, cell.Y), cell => cell.Altitude);
            var arena = Arena.Of(placed, maps, (x, y) => plan.GatesAt(x, y).Any());
            wrong.AddRange(cells.Where(cell => !room[cell].Any()).Select(cell => $"{name}: {cell} is not ground of the room"));
            // What is in the room and yet not on the ground of the fight is beyond a ledge, or too far.
            wrong.AddRange(cells.Where(cell => room[cell].Any() && (arena.At(cell.X, cell.Y) is not { } at || !room[cell].Contains(at.Altitude))).Select(cell => $"{name}: {cell} is not reached"));
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Each_side_is_given_the_cells_of_the_game_and_no_others()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        var maps = new WorldMaps(folder);
        foreach (MonsterArea area in _all.Select(each => each.Key).SelectMany(dungeons.AreasOf).Where(area => area.Placement is not null))
        {
            Placement placement = area.Placement!;
            var arena = Arena.Of(placement, maps);
            Assert.NotNull(arena.Share(placement));
            Assert.Equal(placement.Players.Order(), arena.All.Where(cell => arena.SideOf(cell) == 0).Select(cell => (cell.X, cell.Y)).Order());
            Assert.Equal(placement.Monsters.Order(), arena.All.Where(cell => arena.SideOf(cell) == 1).Select(cell => (cell.X, cell.Y)).Order());
        }
    }

    /// <summary>The first room of the Gobballs, as a player saw it was not: whoever comes in by (4, -11) is near its own cells.</summary>
    [Fact]
    public void In_the_first_room_of_the_gobballs_the_players_are_by_the_way_in_and_the_monsters_across()
    {
        Placement first = _all[1086].First(placement => placement.Room == 0);
        Assert.All(first.Players, cell => Assert.InRange(cell.Y, -16, -12));
        Assert.All(first.Monsters, cell => Assert.InRange(cell.Y, -24, -20));
        if (MapTests.Client is not { } folder)
            return;
        MonsterArea area = Load(folder).AreasOf(1086).First(each => each.Room == 0);
        Assert.InRange(area.Y, -24, -20);
    }
}
