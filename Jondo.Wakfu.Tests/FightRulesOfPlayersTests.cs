using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What a player has of a fight besides its blows: its time, where it starts, where it looks, and its dial.</summary>
public sealed class FightRulesOfPlayersTests : IAsyncLifetime
{
    private readonly List<IToClient> _told = [];
    private readonly HandClock _clock = new();
    private TcpListener _door = null!;
    private TcpClient _far = null!;
    private WakfuConnection _player = null!;

    public async Task InitializeAsync()
    {
        _door = new TcpListener(IPAddress.Loopback, 0);
        _door.Start();
        _far = new TcpClient();
        Task<TcpClient> comes = _door.AcceptTcpClientAsync();
        await _far.ConnectAsync((IPEndPoint)_door.LocalEndpoint);
        _player = new WakfuConnection(await comes, ProtocolProfile.For("1.94.3"));
        _ = _far.GetStream().CopyToAsync(Stream.Null);
    }

    public Task DisposeAsync()
    {
        _far.Dispose();
        _door.Stop();
        return Task.CompletedTask;
    }

    private Challenger Me(int breed = 1) => new(1, ActorKind.Player, breed, 50, new Place(1, 0, 0, 0))
    {
        Client = _player, Health = 1000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6, Initiative = 10,
    };

    private static Challenger Bag(int health = 1000) => new(-2, ActorKind.Monster, 1, 50, new Place(1, 3, 0, 0)) { Health = health };

    private Fight Against(Challenger me, Challenger other, MonsterGroup? group = null) =>
        new(1, new Arena(new Place(1, 0, 0, 0), null), [me], [other], _clock, _ => Task.CompletedTask)
            { Lots = new Random(1), Overheard = _told.Add, Against = group, Burying = TimeSpan.Zero };

    private long TurnOf(long who) => _told.OfType<FighterTurnStart>().Last(each => each.FighterId == who).Milliseconds;

    /// <summary>The player ends its turn and its client shows all there is until the next one.</summary>
    private async Task PassAsync(Fight fight)
    {
        await fight.PassAsync(_player);
        for (int turn = 0; turn < 2; turn++)
            await fight.ShownAsync(_player);
    }

    [Fact]
    public async Task A_turn_is_longer_for_who_has_more_points_and_in_the_first_round_and_what_is_left_of_it_is_kept()
    {
        Fight fight = Against(Me(), Bag());
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Assert.Equal(69_000, TurnOf(1));                 // 30, 30 more the first time and half a second for each of 18 points

        _clock.Advance(TimeSpan.FromSeconds(57));
        await PassAsync(fight);
        Assert.Equal((2, 51_000), (fight.Round, TurnOf(1))); // 39 and the 12 that were left

        _clock.Advance(TimeSpan.FromSeconds(51));        // all of it
        await PassAsync(fight);
        Assert.Equal((3, 39_000), (fight.Round, TurnOf(1)));

        for (int round = 0; round < 5; round++)          // nothing used: there is a limit to what is kept
            await PassAsync(fight);
        Assert.Equal(129_000, TurnOf(1));
    }

    [Fact]
    public async Task The_arrows_turn_a_fighter_while_it_takes_place_and_in_its_own_turn_only()
    {
        Fight fight = Against(Me(), Bag());
        await fight.StartAsync();
        Fighter me = fight.Fighters[0], bag = fight.Fighters[1];
        await fight.FaceAsync(_player, me.Id, 3);
        Assert.Equal(3, me.Direction);
        await fight.ReadyAsync(_player, true);
        await fight.FaceAsync(_player, me.Id, 5);
        Assert.Equal(5, me.Direction);
        Assert.Equal([3, 5], _told.OfType<FighterTurned>().Select(each => each.Direction));

        int before = bag.Direction;
        await fight.FaceAsync(_player, bag.Id, 3);       // not its own
        await fight.FaceAsync(_player, me.Id, 2);        // nobody looks along a diagonal in a fight
        me.Who = me.Who with { Properties = [FightProperty.CannotTurnItself] };
        await fight.FaceAsync(_player, me.Id, 1);
        Assert.Equal((5, before, 2), (me.Direction, bag.Direction, _told.OfType<FighterTurned>().Count()));
    }

    [Fact]
    public void A_turn_of_the_body_is_read_and_told_as_the_client_does()
    {
        var asked = FightDirectionRequest.Read(new WireReader(new WireWriter().Long(7).Byte(5).ToArray()));
        Assert.Equal((7L, 5), (asked.FighterId, asked.Direction));
        var writer = new WireWriter();
        new FighterTurned(1, 2, 7, 5).Write(writer);
        Assert.Equal(new WireWriter().Int(1).Int(2).Int(-1).Long(7).Byte(5).ToArray(), writer.ToArray());
    }

    [Fact]
    public async Task A_Xelor_goes_from_one_hour_of_its_dial_to_another_for_a_wakfu_point()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int xelor = 5, dial = 5345;
        var book = new SpellBook(folder);
        FightSpell places = new FightSpells(book, Monster.All(folder)).Of(book.Spell(dial)!, 200);
        Fight fight = Against(Me(xelor) with { Level = 200, Spells = [places] }, Bag());
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Fighter me = fight.Fighters[0];
        (me.Cell, fight.Fighters[1].Cell) = (new Cell(-3, 0, 0), new Cell(8, 8, 0));
        Assert.True(fight.Cast(me, places, new Cell(0, 0, 0)));
        me.Cell = new Cell(-4, 0, 0);
        Cell[] hours = [.. fight.Zones.Where(zone => zone.Row.Kind == "HOUR" && fight.IsFree(zone.Cell)).Select(zone => zone.Cell).Distinct()];
        Assert.True(hours.Length >= 8);

        (int wakfu, int movement) = (me.WakfuPoints, me.MovementPoints);
        await fight.WalkAsync(_player, [hours[^1]]);     // from outside the dial it is only a cell too far
        Assert.Equal(new Cell(-4, 0, 0), me.Cell);

        me.Cell = hours[0];
        await fight.WalkAsync(_player, [hours[^1]]);     // its client says where to, and nothing of the way
        Assert.Equal((hours[^1], wakfu - 1, movement), (me.Cell, me.WakfuPoints, me.MovementPoints));
        Assert.Equal(FighterMove.OnDial, _told.OfType<FighterMove>().Last().Way);

        me.WakfuPoints = 0;
        await fight.WalkAsync(_player, [hours[0]]);
        Assert.Equal(hours[^1], me.Cell);
    }

    /// <summary>
    /// The first lesson of the dojo, with the state of the client the bag is in (7884): nothing from in front of it, five from the side and all it has
    /// from behind, whatever the blow is; the client paints the ground by itself when it is told of its effects, and the player keeps its own spells.
    /// </summary>
    [Fact]
    public async Task In_the_lesson_of_positions_a_blow_is_worth_nothing_five_or_a_hundred()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int paints = 353145, cleans = 353151;
        Deed deed = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds[13322];
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        FightSpell hit = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 40));
        var group = new MonsterGroup(-2, new MonsterArea(1, 0, 0, 0, 0, [1]), []) { Ordeal = new Ordeal { Says = deed.Says } };
        Fight fight = Against(Me() with { ActionPoints = 40, Spells = [hit] }, Bag(100) with { Passives = [.. deed.States.Select(state => spells.Being(state[0], state[1]))] }, group);
        Assert.Empty(deed.OwnStates);
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        (Fighter me, Fighter bag) = (fight.Fighters[0], fight.Fighters[1]);
        for (int shown = 0; fight.Current != me && shown < 4; shown++)
            await fight.ShownAsync(_player);
        Assert.Contains(_told.OfType<EffectExecution>(), each => each.EffectUid == paints);
        Assert.Equal((bag.Id, 24170), (Assert.Single(_told.OfType<FighterSays>()).FighterId, _told.OfType<FighterSays>().First().Text));
        await PassAsync(fight);                          // it is painted once, and again for whoever lost the connection
        Assert.Equal((2, 1), (fight.Round, _told.OfType<EffectExecution>().Count(each => each.EffectUid == paints)));
        await fight.DropAsync(_player);
        await fight.ReturnAsync(_player);
        Assert.Equal(2, _told.OfType<EffectExecution>().Count(each => each.EffectUid == paints));

        (me.Cell, bag.Cell, bag.Direction) = (new Cell(2, 0, 0), new Cell(3, 0, 0), 5);
        foreach (var (from, left) in new[] { (new Cell(2, 0, 0), 100), (new Cell(3, 1, 0), 95), (new Cell(4, 0, 0), 0) })
        {
            me.Cell = from;
            Assert.True(fight.Cast(me, hit, bag.Cell));
            Assert.Equal(left, bag.Health);
        }

        Assert.Contains(_told.OfType<EffectExecution>(), each => each.EffectUid == cleans);

        _told.Clear();                                   // the same when it is given up, which the state does not see
        Fight other = Against(Me() with { Spells = [hit] }, Bag(100) with { Passives = [.. deed.States.Select(state => spells.Being(state[0], state[1]))] }, group);
        await other.StartAsync();
        await other.ReadyAsync(_player, true);
        await other.LeaveAsync(_player);
        Assert.True(_told.FindIndex(each => each is EffectExecution { EffectUid: cleans }) is > 0 and var at && at < _told.FindIndex(each => each is FightEnd));
        var writer = new WireWriter();
        new FighterSays(1, 2, 7, 24170, false).Write(writer);
        Assert.Equal(25, writer.ToArray().Length);      // the three numbers of every action, and then who, what and whether it waits
    }

    /// <summary>From an exact diagonal the client looks along x or y by the quarter (aBO.bp), and what is laid at -1,-1 of the target comes back on the line.</summary>
    [Theory]
    [InlineData(3, 3, 1)]
    [InlineData(3, -3, 7)]
    [InlineData(-3, -3, 5)]
    [InlineData(-3, 3, 3)]
    public void What_is_laid_behind_on_a_diagonal_falls_on_the_line(int x, int y, int looks)
    {
        Cell from = new(0, 0, 0), to = new(x, y, 0);
        Assert.Equal(looks, Fight.Towards(from, to));
        Assert.Equal((x - Math.Sign(x), y - Math.Sign(y)), Assert.Single(EffectArea.Cells(AreaShape.FreeCells, [-1, -1], to, Fight.Towards(from, to))));
    }

    /// <summary>
    /// The lessons of the dojo as content/ sets them, on their own ground and each one played as its guide says. The spells and the
    /// points of the player are those that the client's own states give.
    /// </summary>
    [Theory]
    [InlineData(13323)]
    [InlineData(13324)]
    [InlineData(13325)]
    [InlineData(13326)]
    [InlineData(13327)]
    [InlineData(13328)]
    public async Task Each_lesson_of_the_dojo_can_be_won_as_its_guide_says(int reply)
    {
        if (MapTests.Client is not { } folder)
            return;
        Deed deed = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds[reply];
        var kinds = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        var maps = new WorldMaps(folder);
        Place At(int which) => new(1388, deed.Starts[which][0], deed.Starts[which][1], 0);
        IReadOnlyList<FightSpell> Being(IReadOnlyList<IReadOnlyList<int>> states) => [.. states.Select(state => spells.Being(state[0], state[1]))];
        Challenger me = Me() with { Level = 200, Place = At(0), Passives = Being(deed.OwnStates) };
        Challenger[] bags = [.. Enumerable.Range(1, deed.Starts.Count - 1).Select(which => spells.Of(kinds[5466], 1, -1 - which, At(which)) with { Passives = Being(deed.States) })];
        var over = new TaskCompletionSource<FightResult>();
        var fight = new Fight(1, new Arena(At(0), maps, centre: (deed.Ground[0], deed.Ground[1]), reach: deed.Ground[2]), [me], bags, _clock, result => { over.TrySetResult(result); return Task.CompletedTask; }, startsInPlace: true)
            { Lots = new Random(3), Overheard = _told.Add, Burying = TimeSpan.Zero };
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Fighter self = fight.Fighters[0], bag = fight.Fighters[1];
        Assert.Equal(deed.Starts.Select(each => (each[0], each[1])), fight.Fighters.Take(deed.Starts.Count).Select(each => (each.Cell.X, each.Cell.Y)));

        int right = 0;
        for (int turn = 0; turn < 40 && !fight.Over; turn++)
        {
            for (int shown = 0; fight.Current != self && shown < 4; shown++)
                await fight.ShownAsync(_player);
            int before = bag.Health;
            FightSpell[] mine = [.. self.Castable];
            Cell[] free = [.. fight.Arena.All.Where(cell => cell == self.Cell || fight.IsFree(cell))];
            int Far(Cell cell) => Arena.Distance(cell, bag.Cell);
            bool Reaches(Cell from) => fight.InReach(self, mine[0], from, bag.Cell);
            void Hit(FightSpell with, Cell at) => right += fight.Cast(self, with, at) && bag.Health < before ? 1 : 0;
            switch (reply)
            {
                case 13323:                              // each element, for one of them is right in this turn
                    foreach (FightSpell element in mine.Where(_ => !fight.Over && bag.Health == before))
                        Hit(element, bag.Cell);
                    break;
                case 13324:                              // from near and from afar by turns
                    self.Cell = free.First(cell => (right % 2 == 0 ? Far(cell) == 1 : Far(cell) >= 3) && Reaches(cell));
                    Hit(mine[0], bag.Cell);
                    break;
                case 13325:                              // from where it is seen, which changes with each blow; it heals when its turn comes
                    for (; !fight.Over && right < 8; before = bag.Health)
                    {
                        Assert.False(Reaches(self.Cell));
                        self.Cell = fight.Arena.All.Where(fight.IsFree).First(Reaches);
                        Hit(mine[0], bag.Cell);
                    }
                    break;
                case 13326:                              // all of them at once: the right shape on the right cell
                    foreach (FightSpell shape in mine)
                        foreach (Cell cell in fight.Arena.All.Where(cell => fight.InReach(self, shape, self.Cell, cell)))
                            if (!fight.Over && bag.Health == before)
                                Hit(shape, cell);
                    break;
                case 13327:                              // the bag has to be put on the green glyph, with the tool of each stage
                    FightSpell Tool(int id) => mine.First(spell => spell.Id == id);
                    const int pull = 7972, push = 7973, jump = 7974, swap = 7975;
                    for (int step = 0; !fight.Over && step < 40 && bag.Health == before; step++)
                    {
                        Cell glyph = fight.Zones.First(zone => zone.Row.Id == 1807).Cell;
                        if (bag.InState(8011)!.Level == 4)
                        {
                            if (!fight.InReach(self, Tool(jump), self.Cell, glyph))
                                Assert.True(fight.Cast(self, Tool(jump), free.First(cell => cell != glyph && fight.IsFree(cell)
                                    && fight.InReach(self, Tool(jump), self.Cell, cell) && fight.InReach(self, Tool(jump), cell, glyph))));
                            Assert.True(fight.Cast(self, Tool(jump), glyph));
                            Hit(Tool(swap), bag.Cell);
                            continue;
                        }

                        int Left(Cell cell) => Arena.Distance(cell, glyph);
                        bool Works(Cell from, int tool, out int left)
                        {
                            int way = tool == push ? 1 : -1;
                            Cell to = new(bag.Cell.X + way * Math.Sign(bag.Cell.X - from.X), bag.Cell.Y + way * Math.Sign(bag.Cell.Y - from.Y), 0);
                            left = Left(to);
                            return to != from && (from.X == bag.Cell.X || from.Y == bag.Cell.Y) && fight.InReach(self, Tool(tool), from, bag.Cell) && left < Left(bag.Cell);
                        }

                        int[] tools = bag.InState(8011)!.Level switch { 1 => [push], 2 => [pull], _ => [push, pull] };
                        // The glyph of the third stage is never in line with the one before: it takes both tools, and perhaps a jump or two to go round.
                        Cell[] jumps = [.. free.Where(cell => tools.Length == 2 && fight.IsFree(cell) && fight.InReach(self, Tool(jump), self.Cell, cell))];
                        var good = free.Where(cell => cell == self.Cell || tools.Length == 2 && fight.IsFree(cell)).SelectMany(cell => tools.Select(tool => (Cell: cell, Tool: tool)))
                            .Where(each => Works(each.Cell, each.Tool, out _)).ToList();
                        if (good.OrderBy(each => each.Cell != self.Cell).Where(each => each.Cell == self.Cell || jumps.Contains(each.Cell)).Take(1).ToList() is not [var (from, with)])
                        {
                            if (jumps.Length == 0 || good.Count == 0 || !fight.Cast(self, Tool(jump), jumps.MinBy(cell => good.Min(each => Arena.Distance(cell, each.Cell)))))
                                break;
                            continue;
                        }

                        if (from != self.Cell)
                            Assert.True(fight.Cast(self, Tool(jump), from));
                        Hit(Tool(with), bag.Cell);
                    }
                    break;
                case 13328:                              // what its state says: where to end the turn, or the colour to strike from
                    bool Has(int state) => bag.InState(state) is not null;
                    if (Has(8013) || Has(8014))
                    {
                        self.Cell = free.First(cell => Has(8013) ? Far(cell) == 1 : Far(cell) >= 6);
                        await PassAsync(fight);
                        right += bag.Health < before ? 1 : 0;
                        continue;
                    }

                    self.Cell = free.First(cell => Reaches(cell) && fight.Zones.Any(zone => zone.Row.Id == (Has(8015) ? 1103 : 1102) && zone.Covers(cell)));
                    Hit(mine[0], bag.Cell);
                    break;
            }

            if (!fight.Over)
                await PassAsync(fight);
        }

        for (int shown = 0; !over.Task.IsCompleted && shown < 4; shown++)
            await fight.ShownAsync(_player);
        Assert.True(over.Task.IsCompleted, $"lesson {reply}: the bag still has {bag.Health} of health after {right} good turns");
        Assert.Equal(me.Id, Assert.Single((await over.Task).Winners).Id);
        Assert.Equal(4, right);                          // a hundred of health, and twenty-five in each good blow
    }

    /// <summary>The client counts the uses of a spell by a message of its own, and not by the one that draws it.</summary>
    [Fact]
    public async Task Each_cast_is_told_twice_to_be_drawn_and_to_be_counted_and_whoever_comes_back_is_told_them_all()
    {
        SpellEffect blow = SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 5);
        FightSpell hit = SpellRunTests.Spell(blow) with { PerTurn = 1, Cooldown = 1 }, item = hit with { Uid = 77, IsItem = true };   // only what has a limit is kept
        Fight fight = Against(Me() with { Spells = [hit], Weapons = [item] }, Bag());
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Fighter me = fight.Fighters[0], bag = fight.Fighters[1];
        me.Cell = new Cell(bag.Cell.X - 2, bag.Cell.Y, 0);
        _told.Clear();
        Assert.True(fight.Cast(me, hit, bag.Cell));
        Assert.False(fight.Cast(me, hit, bag.Cell));
        Assert.True(fight.Cast(me, item, bag.Cell));     // the number of an item is no number of a spell
        int drawn = _told.FindIndex(each => each is SpellCast), counted = _told.FindIndex(each => each is SpellCastNotice);
        Assert.Equal(drawn + 1, counted);                // before anything of it is done: who is on the cell is who it counts for
        SpellCastNotice notice = Assert.Single(_told.OfType<SpellCastNotice>());
        Assert.Equal((me.Id, hit.Uid, hit.Id, hit.Level, bag.Cell), (notice.CasterId, notice.SpellUid, notice.SpellId, notice.Level, notice.Target));
        var (last, now) = me.CastsBy(3);
        Assert.Equal((new KeyValuePair<int, int>(hit.Id, 3), new KeyValuePair<int, int>(hit.Id, 1)), (Assert.Single(last), Assert.Single(now)));
        me.StartTurn();
        (last, now) = me.CastsBy(4);
        Assert.Equal(new KeyValuePair<int, int>(hit.Id, 3), Assert.Single(last));
        Assert.Empty(now);

        var writer = new WireWriter();
        (notice with { FightId = 1, Number = 2 }).Write(writer);
        Assert.Equal(new WireWriter().Int(1).Int(2).Int(-1).Long(me.Id).Int(hit.Id).Bool(false).Bool(false).Long(hit.Uid).Int(hit.Id).Short(hit.Level)
            .Int(bag.Cell.X).Int(bag.Cell.Y).Short(0).ToArray(), writer.ToArray());
        writer = new WireWriter();
        new SpellHistory(1, me.Id, last, last).Write(writer);
        Assert.Equal(new WireWriter().Int(1).Long(me.Id).Int(20).Byte(1).Int(hit.Id).Int(3).Byte(1).Int(hit.Id).Int(3).Byte(0).Byte(0).ToArray(), writer.ToArray());
    }

    /// <summary>
    /// Ledges of real worlds: a step may be of up to four of altitude, as in the client (eKt.bvd), and a walk that is refused is
    /// always answered with where the fighter is, for until then its client takes no other walk (dbZ.ffP).
    /// </summary>
    [Fact]
    public async Task A_step_over_a_ledge_is_walked_and_a_refused_walk_is_answered()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int astrub = 527;
        var maps = new WorldMaps(folder);
        (Arena Arena, Cell Low, Cell High)? found = null;
        for (int x = -200; x < 200 && found is null; x += 15)
            for (int y = -200; y < 200 && found is null; y += 15)
                if (maps.Nearest(astrub, x, y, 3) is { } middle && new Arena(middle, maps) is { Count: > 150 } arena)
                    foreach (Cell low in arena.All)
                        if (arena.Around(low).Cast<Cell?>().FirstOrDefault(next => next!.Value.Altitude - low.Altitude is 3 or 4) is { } high)
                            found = (arena, low, high);
        Assert.NotNull(found);
        var (ground, from, to) = found.Value;
        var fight = new Fight(1, ground, [Me() with { Place = new Place(astrub, from.X, from.Y, from.Altitude) }],
            [Bag() with { Place = new Place(astrub, to.X, to.Y, to.Altitude) }], _clock, _ => Task.CompletedTask)
            { Lots = new Random(1), Overheard = _told.Add, Burying = TimeSpan.Zero };
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        Fighter me = fight.Fighters[0], bag = fight.Fighters[1];
        bag.Cell = ground.Nearest(from).Last();
        me.Cell = from;
        int points = me.MovementPoints;
        await fight.WalkAsync(_player, [to]);
        Assert.Equal((to, points - 1), (me.Cell, me.MovementPoints));
        await fight.WalkAsync(_player, [from]);          // and down again
        Assert.Equal((from, points - 2), (me.Cell, me.MovementPoints));

        _told.Clear();
        await fight.WalkAsync(_player, [bag.Cell]);
        FighterPlaced stays = Assert.IsType<FighterPlaced>(Assert.Single(_told));
        Assert.Equal((me.Id, from), (stays.FighterId, stays.Cell));
    }

    /// <summary>What its text says: a copy of the caster with 40 % of its health, 6 AP and 6 WP, played by it, and whose wounds it feels.</summary>
    [Fact]
    public async Task The_Masked_Spirit_is_a_copy_of_its_Masqueraider()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int masqueraider = 14, maskedSpirit = 8559, spiritKind = 2382;
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        const int ofBreed = 3769;                        // the state that every Masqueraider has says what goes to its spirit
        FightSpell mask = spells.Of(new SpellBook(folder).Spell(maskedSpirit)!, 200);
        Fight fight = Against(Me(masqueraider) with { Level = 200, Name = "Belnador", Health = 5000, Spells = [mask], Passives = [spells.Being(ofBreed, 1)] }, Bag(90_000));
        await fight.StartAsync();
        await fight.ReadyAsync(_player, true);
        (Fighter me, Fighter foe) = (fight.Fighters[0], fight.Fighters[1]);
        (me.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(3, 0, 0));
        _told.Clear();
        Assert.True(fight.Cast(me, mask, new Cell(1, 0, 0)));
        Fighter spirit = Assert.Single(fight.Fighters, each => each.Who.Breed == spiritKind);
        Assert.Equal((me, me.Team, new Cell(1, 0, 0), me.Who.Level), (spirit.Summoner, spirit.Team, spirit.Cell, spirit.Who.Level));
        Assert.Equal((me.MostHealth * 40 / 100, 6, 6), (spirit.MostHealth, spirit.ActionPoints, spirit.WakfuPoints));
        Assert.Equal(spirit.MostHealth, spirit.Health);
        Assert.False(spirit.ActsAlone);                  // so its player plays it
        Assert.Equal(me.Who.Spells.Select(each => each.Id), spirit.Who.Spells.Select(each => each.Id));
        int mine = me.Health, its = spirit.Health;
        SpellEffect blow = SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 10);
        new SpellRun(fight, SpellRunTests.Spell(blow)).Go(foe, spirit.Cell);
        Assert.True(spirit.Health < its);
        Assert.Equal(its - spirit.Health, mine - me.Health);

        await PassAsync(fight);
        Assert.Equal(spirit, fight.Current);             // its turn comes after that of its caster
        Assert.Equal([maskedSpirit, 7081, 7082, 7083], spirit.Castable.Select(each => each.Id)); // and it has the masks in it

        // What it copies waits for the call, so the client has to be told that it is time for it: it would keep the health of its caster.
        EffectExecution health = Assert.Single(_told.OfType<EffectExecution>(), each => each.Kind == 1001 && each.Detail.Contains((12, 1)));
        Assert.True(health.SetOff);
        Assert.Equal((spirit.Id, spirit.MostHealth), (health.TargetId, health.Value));

        EffectExecution steps = Assert.Single(_told.OfType<EffectExecution>(), each => each.Kind == 1001 && each.Detail.Contains((12, (int)FighterStat.MovementPoints)));
        Assert.Contains((10, me.MostMovementPoints), steps.Detail); // the client fills it up to that in each turn

        // On the wire (vL and ur of the client): what a summon has, and in the middle all that it has copied.
        EffectExecution call = Assert.Single(_told.OfType<EffectExecution>(), each => each.Summon is not null);
        Assert.Equal(1002, call.Kind);
        var sheet = new WireReader(call.Summon!.Pack());
        Assert.Equal(((short)spiritKind, me.Who.Name), (sheet.Short(), sheet.Text()));
        sheet.Int();
        Assert.Equal((spirit.Id, (short)me.Who.Level, (byte)2), (sheet.Long(), sheet.Short(), sheet.Byte()));
        Assert.True(sheet.Bool());
        Assert.Equal((100, 0, 0, 1), (sheet.Int(), sheet.Int(), sheet.Raw(sheet.Short()).Length, sheet.Byte()));
        Assert.Equal(1, sheet.Short());
        Assert.Equal((me.Who.Spells[0].Uid, maskedSpirit, (short)me.Who.Spells[0].Level), (sheet.Long(), sheet.Int(), sheet.Short()));
        for (int gauges = sheet.Short(); gauges > 0; gauges--)
            sheet.Raw(1 + 4 * sizeof(int));
        Assert.Equal((0, false), (sheet.Short(), sheet.Bool()));
        sheet.Raw(sizeof(int) + sizeof(long) + 1);
        Assert.Equal(0, sheet.Left);
    }

    /// <summary>The other two doubles are of their target, with a few of those of its spells that hit, and never one that calls more.</summary>
    [Theory]
    [InlineData(839, 1549, 2, 3)]                        // of the bulb of a Bellaphone, where the bulb is
    [InlineData(994, 2349, 3, 4)]                        // of ice, as near its target as there is room
    public void A_double_of_somebody_else_has_what_its_target_has(int action, int kind, int wire, int most)
    {
        if (MapTests.Client is not { } folder)
            return;
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        const int summons = 4603, count = 6;
        SpellEffect blow = SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 10), help = SpellRunTests.Does(EffectAction.ActionPointsGain, SpellRunTests.Enemy, 1);
        FightSpell Of(int uid, Element element, SpellEffect does) => SpellRunTests.Spell(does) with { Uid = uid, Id = 1000 + uid, Level = 50, Element = element };
        FightSpell calls = spells.Of(new SpellBook(folder).Spell(summons)!, 200) with { Element = Element.Fire };
        FightSpell[] known = [calls, Of(1, Element.Support, help), .. Enumerable.Range(2, count).Select(uid => Of(uid, Element.Fire, blow))];
        Fight fight = Against(Me(1) with { Level = 200 }, Bag(3000) with { Level = 120, Name = "Bag", Spells = known, ActionPoints = 9 });
        (Fighter me, Fighter foe) = (fight.Fighters[0], fight.Fighters[1]);
        (me.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(2, 0, 0));
        FightSpell cast = SpellRunTests.Spell(SpellRunTests.Does(action, SpellRunTests.Enemy)) with { SummonOf = calls.SummonOf };
        new SpellRun(fight, cast).Go(me, foe.Cell);

        Fighter copy = Assert.Single(fight.Fighters, each => each.Who.Breed == kind);
        Assert.Equal((me, me.Team, "Bag", 120), (copy.Summoner, copy.Team, copy.Who.Name, copy.Who.Level));
        Assert.Equal((foe.MostHealth, 9), (copy.MostHealth, copy.ActionPoints));
        Assert.Equal(Enumerable.Range(1002, most), copy.Who.Spells.Select(each => each.Id));
        DoubleSheet sheet = copy.Called!.Copy!;
        Assert.Equal((wire, 100, most, true), (sheet.Kind, sheet.Percent, sheet.Spells.Count, sheet.TellsLevels));
        Assert.Contains(sheet.Gauges, each => each.What == Characteristic.ActionPoints && each.Now == 9);
        Assert.True(copy.Cell == me.Cell || fight.Arena.Nearest(foe.Cell).Contains(copy.Cell));
    }
}
