using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What goes along the edge of the fights of the dungeons: one of the areas the client has for it, which acts on whoever comes to it.</summary>
public sealed class FightBorderTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const long Pasturizer = 493;
    private const int OldDung = 1339, RoyalDung = 1342, Dung = 1340, Nauseating = 5608, NoBorder = 378, OfTheFamily = 0;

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

    private static string Content => new WakfuSettings().ContentFolder;

    private static Dungeons Load(string folder) => new(folder, new WorldMaps(folder), Monster.All(folder), Content);

    /// <summary>What the client draws and names: the area of the edge, and which cells of the ground are of it.</summary>
    [Theory]
    [InlineData(Pasturizer, -20, 3, OldDung)]
    [InlineData(527, -91, -86, OfTheFamily)]
    public async Task The_client_is_told_what_goes_along_the_edge_and_on_which_cells(long world, int x, int y, int border)
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(200) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using FakeClient own = client;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".goto {world} {x} {y}").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        for (int left = 400; left > 0 && !(_server.Parts.Population.Everybody().SingleOrDefault()?.Character?.Place is { } at && at.World == world && _server.Parts.Population.Monsters!.With(at).Count > 0); left--)
            await Task.Delay(25);
        WakfuConnection me = _server.Parts.Population.Everybody().Single();
        MonsterGroup group = _server.Parts.Population.Monsters!.With(me.Character!.Place).OrderBy(each => Math.Abs(each.Middle.X - x) + Math.Abs(each.Middle.Y - y)).First();
        bool open = border == OfTheFamily;
        if (open)
            border = _server.Parts.Population.Monsters.Dungeons!.EdgeOf(group.Monsters.Select(each => each.Kind)) is > 0 and var known ? known : NoBorder;
        await _server.Parts.Fights.AttackAsync(me, group.Monsters[0].Id);

        WireReader told = await client.WaitForAsync("FightCreation");
        (int fight, _, long same) = (told.Int(), told.Byte(), told.Long());
        Assert.Equal((fight, (long)border), ((int)same, told.Long()));
        told.Long();
        told.Int();                                                       // how long the ground is
        (_, _, int left0, int top, int width, int height) = (told.Short(), told.Short(), told.Int(), told.Int(), told.Int(), told.Int());
        (_, _, int count) = (told.Short(), told.Short(), told.Short());
        ushort[] cells = [.. Enumerable.Range(0, count).Select(_ => (ushort)told.Short())];
        Arena arena = _server.Parts.Fights.Of(me)!.Arena;
        const int mark = 0x80;                                            // the bit the client looks at (QN.O)
        Assert.Equal(width * height, count);
        foreach (Cell cell in arena.All)
        {
            bool marked = (cells[(cell.Y - top) * width + cell.X - left0] & mark) != 0;
            // Where the ground is told cell by cell, its edge is too, and there may be some in the middle of it.
            if (group.Area.Placement is { Ground: not null } placement)
            {
                Assert.Equal(placement.Edge.Contains((cell.X, cell.Y)), marked);
                continue;
            }

            // At the sides of the square everything is edge, but where a wall ends the ground in the open; with ground on its four sides nothing is.
            if (!open && (cell.X == left0 || cell.X == left0 + width - 1 || cell.Y == top || cell.Y == top + height - 1))
                Assert.True(marked);
            Cell[] beside = [.. new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(way => arena.At(cell.X + way.Item1, cell.Y + way.Item2)).OfType<Cell>()];
            if (!open && beside.Length == 4)
                Assert.False(marked);
            // In the open it is what is beside the inside.
            if (open && marked)
                Assert.Contains(beside, next => (cells[(next.Y - top) * width + next.X - left0] & mark) == 0);
        }
        Assert.Contains(arena.All, cell => (cells[(cell.Y - top) * width + cell.X - left0] & mark) != 0);

        await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        await client.WaitForAsync("FightStart");
        Assert.Equal(border != NoBorder, _server.Parts.Fights.Of(me)!.Zones.Any(zone => zone.Row.Id == border));
    }

    /// <summary>A fight of one player in a room of a dungeon, with its turn begun and the player beside the edge.</summary>
    private static (Fight Fight, Fighter Player, Cell Edge, Cell Inside) Enter(string folder, long world, bool boss, FightSpell? border = null, Random? lots = null)
    {
        Challengers challengers = Challengers.From(folder);
        Dungeons dungeons = Load(folder);
        MonsterArea area = dungeons.AreasOf(world).First(each => each.Boss != 0 == boss);
        Arena arena = dungeons.FieldOf(area)!;
        Place At(Cell cell) => new(world, cell.X, cell.Y, cell.Altitude);
        (Cell edge, Cell inside) = arena.All.Where(arena.IsEdge).OrderBy(cell => (cell.X, cell.Y))
            .SelectMany(cell => arena.Around(cell).Where(beside => !arena.IsEdge(beside)).Select(beside => (cell, beside))).First();
        Cell far = arena.All.Where(cell => !arena.IsEdge(cell)).MaxBy(cell => Arena.Distance(cell, edge));
        var player = new Challenger(1, ActorKind.Player, 8, 50, At(inside)) { Health = 1000, ActionPoints = 6, MovementPoints = 4, WakfuPoints = 6, Initiative = 100, Name = "Belnador" };
        var bag = new Challenger(-1, ActorKind.Monster, 0, 1, At(far)) { Health = 1000 };
        var group = new MonsterGroup(5, area, []);
        var fight = new Fight(1, arena, [player], [bag], TimeProvider.System, _ => Task.CompletedTask, startsInPlace: true) { Border = border ?? challengers.BorderOf(group), Lots = lots ?? Random.Shared };
        fight.DrawEdge();
        return (fight, fight.Fighters.Single(each => each.Id == 1), edge, inside);
    }

    [Fact]
    public void In_the_rooms_of_the_Moogrrs_whoever_comes_to_the_edge_stinks()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, player, edge, inside) = Enter(folder, Pasturizer, boss: false);
        Assert.DoesNotContain(player.Lasting, each => each.State?.Id == Nauseating);
        fight.Walk(player, [inside, edge]);
        Assert.Equal(edge, player.Cell);
        Assert.Equal(30, Assert.Single(player.Lasting, each => each.State?.Id == Nauseating).Level);
    }

    /// <summary>Dice by which one of those to be drawn from comes first, by its place among them.</summary>
    private sealed class Chosen(int which) : Random
    {
        private int _thrown;

        public override int Next(int maxValue) => _thrown++ == which ? 0 : _thrown;
    }

    /// <summary>
    /// The heap falls on any cell of the room, drawn by lot, and goes when a player comes to it, who is left stinking and with nothing to walk with (the rows of areas 1342
    /// and 1340 of the client). So the same steps again leave it where it is, unless it has fallen on one of the two cells they go over: one time in a hundred.
    /// </summary>
    /// <param name="which">How near to the player the heap falls: on its very cell, on one beside it or further away.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(60)]
    public void In_the_room_of_the_Royal_Moogrr_a_step_on_the_edge_leaves_a_dungheap_once_a_turn(int which)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, player, edge, inside) = Enter(folder, Pasturizer, boss: true, lots: new Chosen(which));
        Zone[] Heaps() => [.. fight.Zones.Where(zone => zone.Row.Id == Dung)];
        Assert.Empty(Heaps());
        fight.Walk(player, [inside, edge]);
        Cell heap = Assert.Single(Heaps()).Cell;
        Assert.Equal(fight.Arena.Nearest(edge).ElementAt(which), heap);
        fight.Walk(player, [edge, inside]);
        fight.Walk(player, [inside, edge]);
        bool trodden = heap == edge || heap == inside;
        Assert.Equal(trodden ? 0 : 1, Heaps().Length);
        Assert.Equal(trodden, player.Lasting.Exists(each => each.State?.Id == Nauseating));
        Assert.Equal(trodden, player.MovementPoints == 0);
    }

    /// <summary>Those that take points, give a state or kill: what each one does is only in the client.</summary>
    [Theory]
    [InlineData(154, true, 5, 0)]
    [InlineData(1369, false, 6, 4)]
    public void Others_take_wakfu_or_action_points(long world, bool boss, int wakfu, int actions)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, player, edge, inside) = Enter(folder, world, boss);
        (int before, int had) = (player.WakfuPoints, player.ActionPoints);
        Assert.Equal((6, 6), (before, had));
        fight.Walk(player, [inside, edge]);
        Assert.Equal(wakfu, player.WakfuPoints);
        Assert.InRange(had - player.ActionPoints, 0, actions);            // these can be dodged
    }

    /// <summary>The client draws as in the way every row and column that it is told with no cell of the fight in it: no room has one, and all its cells are told.</summary>
    [Fact]
    public void The_client_is_told_no_more_than_the_ground_of_a_room()
    {
        if (MapTests.Client is not { } folder)
            return;
        Dungeons dungeons = Load(folder);
        int rooms = 0;
        foreach (long world in new long[] { 477, 1398, 456, 311, 1087, 1249, Pasturizer })
            foreach (Arena room in dungeons.AreasOf(world).Select(area => dungeons.FieldOf(area)).OfType<Arena>())
            {
                rooms++;
                FightGround told = room.Describe([]);
                bool IsIn(int x, int y) => told.Cells[y * told.Width + x] != FightGround.Outside;
                Assert.Equal(told.Width * told.Height, told.Cells.Count);
                Assert.Equal((told.X, told.Y), (room.Corner.X, room.Corner.Y));
                Assert.All(Enumerable.Range(0, told.Height), y => Assert.Contains(Enumerable.Range(0, told.Width), x => IsIn(x, y)));
                Assert.All(Enumerable.Range(0, told.Width), x => Assert.Contains(Enumerable.Range(0, told.Height), y => IsIn(x, y)));
                Assert.Equal(room.Count, told.Cells.Count(cell => cell != FightGround.Outside));
                Assert.All(room.All, cell => Assert.Equal(room.IsEdge(cell), (told.Cells[room.IndexOf(cell)] & FightGround.Edge) != 0));
            }
        Assert.True(rooms > 12);
    }

    /// <summary>In the open the edge is that of the family of the monsters: every one we know works there, and it acts where one steps on it and nowhere else.</summary>
    [Fact]
    public void In_the_open_the_edge_of_every_family_acts_on_whoever_steps_on_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        Challengers challengers = Challengers.From(folder);
        Dungeons dungeons = Load(folder);
        int[] areas = [.. Monster.All(folder).Values.DistinctBy(kind => kind.Family).Select(kind => dungeons.EdgeOf([kind])).Where(area => area != 0).Distinct()];
        Assert.True(areas.Length > 25);
        foreach (int area in areas)
        {
            Place here = new(1, 0, 0, 0), there = new(1, 3, 0, 0);
            Arena arena = Arena.InTheOpen(here, there, 1, null)!;
            var player = new Challenger(1, ActorKind.Player, 8, 50, here) { Health = 1000, ActionPoints = 6, MovementPoints = 6, WakfuPoints = 6, Initiative = 100, Name = "Belnador" };
            var bag = new Challenger(-1, ActorKind.Monster, 0, 1, there) { Health = 1000 };
            var fight = new Fight(1, arena, [player], [bag], TimeProvider.System, _ => Task.CompletedTask, startsInPlace: true)
                { Border = challengers.BorderOf(new MonsterGroup(5, new MonsterArea(1, 0, 0, 1, 1, [1]), []), area) };
            fight.DrawEdge();
            Zone zone = Assert.Single(fight.Zones, each => each.Row.Id == area);
            Cell edge = arena.All.First(arena.IsEdge), inside = arena.Around(edge).First(cell => !arena.IsEdge(cell));
            Assert.True(zone.Covers(edge));
            Assert.False(zone.Covers(inside));
            Fighter me = fight.Fighters.Single(each => each.Id == 1);
            me.Cell = inside;
            Assert.True(fight.Walk(me, [inside, edge]));                  // some push away or kill whoever comes
        }
    }

    [Fact]
    public void The_edge_is_nobody_and_nothing_takes_it_away_nor_tells_of_it_twice()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, _, _, _) = Enter(folder, Pasturizer, boss: true);
        Zone zone = Assert.Single(fight.Zones, each => each.Row.Id == RoyalDung);
        fight.Clear(zone);
        Assert.Contains(zone, fight.Zones);
        Assert.DoesNotContain(fight.Creation().Things, thing => thing.Uid == zone.Uid);
        Assert.Equal(RoyalDung, fight.Creation().Border);
    }

    /// <summary>What the content says is one of the client's areas of that kind, in a dungeon with those rooms, and what it names is of those who are there.</summary>
    [Fact]
    public void Every_edge_of_the_content_is_one_of_the_client_and_of_a_dungeon()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        Dungeons dungeons = Load(folder);
        using JsonDocument content = JsonDocument.Parse(File.ReadAllText(Path.Combine(Content, "dungeons.json")), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var all = content.RootElement.GetProperty("borders").EnumerateArray().Select(each => (World: each.GetProperty("world").GetInt64(), Rooms: each.GetProperty("rooms").EnumerateArray().Select(room => room.GetInt32()).ToArray())).ToList();
        Assert.True(all.Count > 50);
        Assert.Equal(all.Count, all.Select(each => each.World).Distinct().Count());
        Assert.All(all, each =>
        {
            Assert.NotNull(dungeons.Of(each.World));
            Assert.All(each.Rooms.Where(room => room != 0), room => Assert.Equal("BATTLEGROUND_BORDER", book.Area(room)?.Kind));
            MonsterArea[] areas = [.. dungeons.AreasOf(each.World)];
            Assert.Equal(each.Rooms[^1], areas[^1].Border);
            Assert.True(each.Rooms.Length <= areas.Length, $"{each.World} has {areas.Length} rooms");
        });
        Assert.Equal([423, 46, 423, 46, 423, 0], dungeons.AreasOf(1224).Select(area => area.Border));
    }
}
