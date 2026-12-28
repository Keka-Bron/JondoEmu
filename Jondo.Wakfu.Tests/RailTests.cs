using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The rails between the microbots of a Foggernaut: where they are, what a way over them costs, and what its spells do with them.</summary>
public sealed class RailTests
{
    private const int Foggernaut = 16, Level = 200, Microbot = 7008, MicrobotArea = 978, Rail = 385;
    private const int Gunner = 6924, Machinery = 6919, Transition = 6921, Turret = 7700, TurretBreed = 2011, WindingRoads = 6926, LightAlloy = 6934, HotWheels = 6940, GunnerState = 7648;

    private sealed record Board(Fight Fight, Fighter Me, Fighter Friend, Fighter Foe, List<IToClient> Told, FightSpells Book)
    {
        /// <summary>Leaves its microbots, or takes away those that are already there, whatever the turn allows.</summary>
        public void Places(Fighter who, params (int X, int Y)[] cells)
        {
            foreach (var (x, y) in cells)
            {
                (who.ActionPoints, who.WakfuPoints) = (20, 20);
                who.StartTurn();
                Assert.True(Casts(who, Microbot, x, y), $"{x},{y}");
            }
        }

        /// <summary>One of its spells, or of those its class is lent as the fight begins, however far.</summary>
        public bool Casts(Fighter who, int id, int x, int y) =>
            Fight.Cast(who, who.Castable.Single(spell => spell.Id == id) with { MinRange = 0, MaxRange = 30, NeedsSight = false }, new Cell(x, y, 0));

        public (int X, int Y)[] Rails(Fighter who) => [.. Fight.Zones.Where(zone => zone.Row.Id == Rail && zone.Caster == who).Select(zone => (zone.Cell.X, zone.Cell.Y)).Order()];

        public int Microbots => Fight.Zones.Count(zone => zone.Row.Id == MicrobotArea);

        /// <summary>Goes cell by cell in line and says what it has cost.</summary>
        public int Walks(Fighter who, params (int X, int Y)[] corners)
        {
            List<Cell> way = [who.Cell];
            foreach (var (x, y) in corners)
                while (way[^1].X != x || way[^1].Y != y)
                    way.Add(new Cell(way[^1].X + Math.Sign(x - way[^1].X), way[^1].Y + Math.Sign(y - way[^1].Y), 0));
            int before = who.MovementPoints;
            Fight.Walk(who, way);
            return before - who.MovementPoints;
        }
    }

    /// <summary>A Foggernaut and a friend against one, with some passives, on flat ground and with the turn for the first.</summary>
    private static Board? Set(params int[] passives)
    {
        if (MapTests.Client is not { } client)
            return null;
        var book = new SpellBook(client);
        var spells = new FightSpells(book, Monster.All(client));
        FightSpell Of(int id) => spells.Of(book.Spell(id)!, Level)!;
        List<IToClient> told = [];
        Challenger Who(long id, int x) => new(id, ActorKind.Player, Foggernaut, Level, new Place(1, x, 0, 0))
        {
            Health = 10_000, ActionPoints = 20, MovementPoints = 5, WakfuPoints = 20,
            Spells = [Of(Machinery), Of(Transition)], Passives = [.. passives.Select(Of)],
        };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(3, 5)], new HandClock(), _ => Task.CompletedTask)
        {
            Lots = new Random(1), Overheard = told.Add,
        };
        (Fighter me, Fighter friend, Fighter foe) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        (me.Cell, friend.Cell, foe.Cell) = (new Cell(0, 0, 0), new Cell(0, -8, 0), new Cell(8, 8, 0));
        foreach (Fighter each in fight.Fighters)
            foreach (var (state, level) in Breed.All(client)[Foggernaut].States)
                new SpellRun(fight, spells.Being(state, level)).Stand(each);
        foreach (Fighter each in fight.Fighters)
            foreach (FightSpell passive in each.Who.Passives)
                new SpellRun(fight, passive).Stand(each);
        fight.Raise(FightEvent.FightStart, me);
        told.Clear();
        return new Board(fight, me, friend, foe, told, spells);
    }

    [Fact]
    public void Two_microbots_in_line_have_rails_between_them_up_to_six_cells_away()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (1, 0));
        Assert.Empty(board.Rails(board.Me));
        board.Places(board.Me, (7, 0));
        Assert.Equal([(2, 0), (3, 0), (4, 0), (5, 0), (6, 0)], board.Rails(board.Me));
        board.Places(board.Me, (1, 7));                                      // seven away
        Assert.Equal(5, board.Rails(board.Me).Length);
        board.Places(board.Me, (1, 3));                                      // three from one and four from the other
        Assert.Equal(5 + 2 + 3, board.Rails(board.Me).Length);
        // Each is told as something left on the ground, by its number and looking along the line.
        var left = board.Told.OfType<EffectExecution>().Where(each => each.Kind == EffectAction.LeaveThing && each.Value == Rail).ToList();
        Assert.Equal(10, left.Count);
        Assert.Equal(5, left.Count(each => each.Ground!.Value.Facing == 1));
        Assert.Equal(5, left.Count(each => each.Ground!.Value.Facing == 3));
    }

    /// <summary>The client works out where one can ride by how long its rails can be, and what it can cast by its stasis points.</summary>
    [Fact]
    public void The_client_is_told_which_characteristic_it_is_that_changes()
    {
        const int which = 12, howMuch = 25;
        if (Set() is not { } board)
            return;
        SpellEffect longer = SpellRunTests.Does(EffectAction.AnyGain, EffectTargets.Caster, 6, 0, (int)FighterStat.RailLength) with { Turns = new PerLevel(-1, 0) };
        SpellEffect more = SpellRunTests.Does(EffectAction.AnyGain, EffectTargets.Caster, 2, 0, (int)FighterStat.StasisPoints);
        new SpellRun(board.Fight, SpellRunTests.Spell(longer, more)).Go(board.Me, board.Me.Cell);
        Assert.Equal([(which, 93L), (howMuch, 6L)], board.Told.OfType<EffectApplication>().Single().Effect.Detail);
        Assert.Equal([(which, 123L), (howMuch, 2L)], board.Told.OfType<EffectExecution>().Last(each => each.Kind == EffectAction.AnyGain).Detail);
    }

    /// <summary>A client that is given no list of properties, though it is empty, takes none of those that come in the fight.</summary>
    [Fact]
    public void A_sheet_has_a_list_of_properties_though_there_are_none()
    {
        if (Set() is not { } board)
            return;
        FighterSheet none = board.Me.Sheet(1, 1) with { Properties = [] };
        Assert.Equal(none.Pack().Length + 2, (none with { Properties = [FightProperty.RidesForOne] }).Pack().Length);
    }

    [Fact]
    public void The_rails_go_with_the_microbot_and_only_those_of_its_owner()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (1, 0), (4, 0), (7, 0));
        board.Places(board.Friend, (2, 1), (2, 3));
        Assert.Equal([(2, 2)], board.Rails(board.Friend));
        board.Told.Clear();
        board.Places(board.Me, (4, 0));                                      // it takes back its own; the other two are six away
        Assert.Equal([(2, 0), (3, 0), (4, 0), (5, 0), (6, 0)], board.Rails(board.Me));
        board.Places(board.Me, (7, 0));
        Assert.Empty(board.Rails(board.Me));
        Assert.Equal([(2, 2)], board.Rails(board.Friend));
        Assert.Equal(1 + 1 + 5, board.Told.OfType<GroundCleared>().Count());
    }

    [Fact]
    public void Three_cells_on_rails_cost_one_movement_point()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (0, 0), (6, 0), (6, 5));
        Assert.Equal(2, board.Walks(board.Me, (6, 0)));                      // six cells
        FighterMove ride = board.Told.OfType<FighterMove>().Single();
        Assert.Equal((FighterMove.OnRails, 7), (ride.Way, ride.Path.Count));
        Assert.Equal(2, board.Walks(board.Me, (6, 4)));                      // four, and it is rounded up
        Assert.Equal(1, board.Me.MovementPoints);
        Assert.Equal(1, board.Walks(board.Me, (6, 0)));                      // as far as one point takes
        Assert.Equal(new Cell(6, 1, 0), board.Me.Cell);
    }

    /// <summary>Something on the way that acts cuts the walk in two for the client; the way is still rounded whole.</summary>
    [Fact]
    public void A_ride_over_a_glyph_costs_the_same()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (0, 0), (6, 0));
        const int comesIn = 10001;
        var glyph = new GroundArea(1, "GLYPH") { Shape = AreaShape.Point, Times = -1, SetOffBy = [comesIn] };
        foreach (int x in new[] { 1, 2 })
            board.Fight.Leave(new SpellRun(board.Fight, SpellRunTests.Spell()), SpellRunTests.Does(EffectAction.LeaveOnGround, EffectTargets.InArea), glyph,
                board.Foe, new Cell(x, 0, 0), 1, 0, null, null);
        Assert.Equal(2, board.Walks(board.Me, (6, 0)));
        Assert.Equal(new Cell(6, 0, 0), board.Me.Cell);
        Assert.All(board.Told.OfType<FighterMove>(), move => Assert.Equal(FighterMove.OnRails, move.Way));
        Assert.True(board.Told.OfType<FighterMove>().Count() > 1);
    }

    [Theory]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(false, true, false, true, false)]
    [InlineData(false, false, true, true, true)]
    public void A_spell_goes_in_line_on_the_diagonal_or_both(bool line, bool diagonal, bool ahead, bool aslant, bool elsewhere)
    {
        FightSpell spell = SpellRunTests.Spell() with { InLineOnly = line, Diagonally = diagonal };
        var from = new Cell(0, 0, 0);
        Assert.Equal((ahead, aslant, elsewhere), (spell.IsAligned(from, new Cell(3, 0, 0)), spell.IsAligned(from, new Cell(2, -2, 0)), spell.IsAligned(from, new Cell(2, 1, 0))));
    }

    [Fact]
    public void Transition_takes_somebody_to_the_nearest_microbot_and_the_turret_onto_one()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (0, 3), (0, 6));
        board.Foe.Cell = new Cell(2, 2, 0);
        Assert.True(board.Casts(board.Me, Transition, 2, 2));
        Assert.Equal(new Cell(0, 3, 0), board.Foe.Cell);
        board.Me.StartTurn();
        (board.Me.ActionPoints, board.Me.WakfuPoints) = (20, 20);
        Assert.True(board.Casts(board.Me, Turret, 0, 2));
        Assert.True(board.Casts(board.Me, Transition, 0, 6));
        Assert.Equal(new Cell(0, 6, 0), board.Fight.Fighters.Single(each => each.Who.Breed == TurretBreed).Cell);
    }

    [Fact]
    public void Its_side_rides_on_them_and_the_others_walk()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (0, 2), (5, 2));
        (board.Friend.Cell, board.Foe.Cell) = (new Cell(0, 2, 0), new Cell(5, 3, 0));
        Assert.Equal(1, board.Walks(board.Friend, (3, 2)));
        Assert.Equal(1, board.Walks(board.Friend, (3, 3)));                  // a way that leaves them is a walk
        board.Foe.Cell = new Cell(5, 2, 0);
        Assert.Equal(1, board.Walks(board.Foe, (4, 2)));
        Assert.Equal(3, board.Told.OfType<FighterMove>().Count());
        Assert.Single(board.Told.OfType<FighterMove>(), move => move.Way == FighterMove.OnRails);
    }

    [Fact]
    public void Machinery_makes_any_way_on_rails_cost_one()
    {
        if (Set() is not { } board)
            return;
        board.Places(board.Me, (0, 0), (6, 0), (6, 6));
        Assert.True(board.Casts(board.Me, Machinery, 0, 0));
        // The client finds the way and its price, so it is told of it.
        Assert.Contains(board.Told.OfType<EffectApplication>(), each => each.Effect is { Kind: EffectAction.Property, Value: FightProperty.RidesForOne });
        Assert.Equal(1, board.Walks(board.Me, (6, 0), (6, 6)));
        Assert.Equal(new Cell(6, 6, 0), board.Me.Cell);
    }

    [Fact]
    public void Winding_Roads_makes_them_shorter_and_leaves_more_microbots()
    {
        if (Set(WindingRoads) is not { } board)
            return;
        Assert.Equal(4, board.Me.Stat(FighterStat.RailLength));
        board.Places(board.Me, (1, 0), (6, 0));
        Assert.Empty(board.Rails(board.Me));
        board.Places(board.Me, (1, 4));
        Assert.Equal(3, board.Rails(board.Me).Length);
        board.Places(board.Me, (1, 0), (6, 0), (1, 4));                      // all taken back
        board.Me.StartTurn();
        (board.Me.ActionPoints, board.Me.WakfuPoints) = (20, 20);
        Assert.All(new[] { 1, 2, 3, 4 }, x => Assert.True(board.Casts(board.Me, Microbot, x, 2)));   // four in a turn, and not two
        Assert.False(board.Casts(board.Me, Microbot, 5, 2));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8, LightAlloy)]
    public void There_are_so_many_microbots_and_no_more(int most, params int[] passives)
    {
        if (Set(passives) is not { } board)
            return;
        board.Places(board.Me, [.. Enumerable.Range(0, most).Select(each => (each - 4, 2 + 2 * (each % 3)))]);
        Assert.Equal(most, board.Microbots);
        board.Me.StartTurn();
        Assert.False(board.Casts(board.Me, Microbot, 5, 5));
        board.Places(board.Me, (-4, 2));                                     // but one can always be taken back
        Assert.Equal(most - 1, board.Microbots);
    }

    [Fact]
    public void A_gunner_needs_rails_and_does_not_leave_them()
    {
        if (Set() is not { } board)
            return;
        Assert.False(board.Casts(board.Me, Gunner, 0, 0));
        board.Places(board.Me, (-1, 0), (5, 0));
        board.Me.StartTurn();
        Assert.True(board.Casts(board.Me, Gunner, 0, 0));
        Assert.NotNull(board.Me.InState(GunnerState));
        Assert.Contains(board.Told.OfType<EffectApplication>(), each => each.Effect is { Kind: EffectAction.Property, Value: FightProperty.OnlyOnRails });
        Assert.Equal(0, board.Walks(board.Me, (0, 1)));
        Assert.Equal(new Cell(0, 0, 0), board.Me.Cell);
        Assert.Equal(1, board.Walks(board.Me, (3, 0)));
        Assert.NotNull(board.Me.InState(GunnerState));
        board.Told.Clear();
        board.Places(board.Me, (5, 0));                                      // without rails it goes at the end of the turn
        board.Fight.Raise(FightEvent.TurnEnding, board.Me);
        Assert.Null(board.Me.InState(GunnerState));
        Assert.Contains(board.Told.OfType<EffectRemoval>(), each => each.Effect is { Kind: EffectAction.Property, Value: FightProperty.OnlyOnRails });
    }

    [Fact]
    public void Hot_wheels_burn_an_enemy_that_starts_or_ends_its_turn_on_them()
    {
        if (Set(HotWheels) is not { } board)
            return;
        int stasis = board.Me.Stat(FighterStat.StasisPoints);
        board.Places(board.Me, (0, 2), (5, 2));
        Assert.Equal(stasis - 2, board.Me.Stat(FighterStat.StasisPoints));    // one each
        Assert.Equal(2, board.Told.OfType<EffectExecution>().Count(each => each is { Kind: EffectKind.SpendingStasis, Value: 1 }));
        int before = board.Foe.Health;
        board.Fight.Raise(FightEvent.AnyTurnStart, board.Foe);
        Assert.Equal(before, board.Foe.Health);
        board.Foe.Cell = new Cell(3, 2, 0);
        board.Fight.Raise(FightEvent.AnyTurnStart, board.Foe);
        Assert.True(board.Foe.Health < before);
        before = board.Foe.Health;
        board.Fight.Raise(FightEvent.TurnEnding, board.Foe);
        Assert.True(board.Foe.Health < before);
        board.Friend.Cell = new Cell(4, 2, 0);
        before = board.Friend.Health;
        board.Fight.Raise(FightEvent.AnyTurnStart, board.Friend);
        Assert.Equal(before, board.Friend.Health);
    }
}
