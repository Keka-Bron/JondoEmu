using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Fights;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What is left on the ground of a fight.</summary>
public sealed class GroundTests
{
    private const int Row = 5, ComesIn = 10001, GoesOut = 10002, TurnStart = 10000;

    private static FightSpell Leaves(GroundArea row, int turns, SpellEffect does) =>
        Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row) with { Turns = new PerLevel(turns, 0) }) with
        {
            AreaOf = id => id == Row ? row : null, EffectOf = id => id == 9 ? does with { Id = 9 } : null,
        };

    private static GroundArea Glyph(params int[] on) => new(Row, "GLYPH") { Shape = AreaShape.Cross, Size = [1], Times = -1, SetOffBy = on, UndoneBy = [GoesOut], Effects = [9] };

    [Fact]
    public void A_random_free_cell_is_chosen_among_the_eligible_neighbours_of_an_occupied_centre()
    {
        var group = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 2, 0, 1) with
            { Criterion = "IsTargetCellFree()", Area = AreaShape.Cross, AreaSize = [1] };
        var leave = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row);
        var spell = Spell(group) with { AreaOf = _ => Glyph(), Inside = _ => [leave] };
        var (fight, me, _, _) = Met(spell, (1, 0), (-1, 0));
        Assert.True(fight.Cast(me, spell, me.Cell));
        Assert.Equal([new Cell(0, -1, 0), new Cell(0, 1, 0)], fight.Zones.Select(zone => zone.Cell).OrderBy(cell => cell.Y).ToArray());
    }

    [Fact]
    public void A_waiting_group_keeps_its_charge_until_a_cell_becomes_free()
    {
        var group = Does(EffectAction.GroupOnCells, EffectTargets.Caster, 1, 0, 1) with
        {
            Criterion = "IsTargetCellFree()", Area = AreaShape.FreeCells, AreaSize = [1, 0],
            Triggers = [[], [], [], [], [], [FightEvent.TurnStart], []],
            Turns = new PerLevel(-1, 0), Times = new PerLevel(1, 0), Listens = TriggerListener.Target,
            HitsWhenSetOff = TriggerRole.Holder, CastsWhenSetOff = TriggerRole.Same,
        };
        var leave = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row);
        var spell = Spell(group) with { AreaOf = _ => Glyph(), Inside = _ => [leave] };
        var (fight, me, one, _) = Met(spell, (1, 0), (4, 0));
        Assert.True(fight.Cast(me, spell, me.Cell));
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Empty(fight.Zones);
        Assert.Single(me.Lasting);
        one.Cell = new Cell(2, 0, 0);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal(new Cell(1, 0, 0), Assert.Single(fight.Zones).Cell);
        Assert.DoesNotContain(me.Lasting, each => each.Effect == group);
    }

    [Fact]
    public void A_group_over_existing_zones_checks_the_condition_at_each_zone()
    {
        var initial = Leaves(Glyph(), 3, Does(EffectKind.FireDamage, Enemy, 1));
        var (fight, me, one, other) = Met(initial, (2, 0), (4, 0));
        Assert.True(fight.Cast(me, initial, one.Cell));
        Assert.True(fight.Cast(me, initial with { AreaOf = _ => new GroundArea(9, "GLYPH") }, other.Cell));
        var group = Does(EffectAction.GroupOnCells, EffectTargets.EffectArea | EffectTargets.AreasToo, 1, 0, 1) with
            { Criterion = "CellContainsSpecificEffectArea(5)", Area = AreaShape.Nothing };
        var spell = Spell(group) with { Inside = _ => [Does(EffectKind.FireDamage, Enemy, 5)] };
        Assert.True(fight.Cast(me, spell, me.Cell));
        Assert.Equal((95, 100), (one.Health, other.Health));
    }

    [Fact]
    public void A_single_charge_like_milk_slek_waits_until_the_occupant_finishes_the_turn()
    {
        var row = Glyph(10016) with { Times = 1 };
        FightSpell spell = Leaves(row, 3, Does(EffectKind.FireDamage, Enemy, 10));
        var (fight, me, one, other) = Met(spell, (3, 0), (9, 0));
        Assert.True(fight.Cast(me, spell, one.Cell));
        fight.OnTurnGround(one, starting: true);
        fight.OnTurnGround(other, starting: false);
        Assert.Equal(100, one.Health);
        Assert.Single(fight.Zones);
        fight.OnTurnGround(one, starting: false);
        Assert.Equal(90, one.Health);
        Assert.Empty(fight.Zones);
        fight.OnTurnGround(one, starting: false);
        Assert.Equal(90, one.Health);
    }

    [Fact]
    public void It_goes_with_the_turns_of_who_left_it()
    {
        FightSpell spell = Leaves(Glyph(TurnStart), 1, Does(EffectKind.FireDamage, Enemy, 10));
        var (fight, me, one, _) = Met(spell, (3, 0), (9, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Single(fight.Zones);
        Assert.True(fight.Zones[0].Covers(new Cell(3, 1, 0)) && !fight.Zones[0].Covers(new Cell(4, 1, 0)));
        fight.NewRound();
        fight.NewRound();                                // its next turn, by the date it was given
        fight.Age(one, starting: true);
        Assert.Single(fight.Zones);
        fight.Age(me, starting: true);
        Assert.Empty(fight.Zones);
        Assert.Empty(me.Lasting);
    }

    [Fact]
    public void The_pupil_can_jump_onto_the_destination_before_swapping_the_bag_onto_it()
    {
        var row = new GroundArea(1807, "GLYPH") { Shape = AreaShape.Point, SetOffBy = [ComesIn], Times = 1, Effects = [9], Properties = [1] };   // as the client's row, which spares friends
        var spell = Leaves(row, 3, Does(EffectKind.FireDamage, EffectTargets.InArea, 25));
        var (fight, me, bag, _) = Met(spell, (1, 0), (9, 0));
        bag.Lasting.Add(new Lasting(1, Does(EffectAction.PutState, Enemy, 8011), me, bag, -1) { State = new SpellState(8011, 4), Level = 4 });
        var destination = new Cell(0, 2, 0);
        Assert.True(fight.Cast(me, spell, destination));
        Assert.True(fight.Teleport(me, me, destination, Does(EffectAction.TeleportCaster, EffectTargets.Caster)));
        Assert.Single(fight.Zones);
        Assert.Equal(100, me.Health);
        bag.Direction = Fight.Towards(destination, bag.Cell);
        Assert.True(fight.Swap(me, bag, Does(EffectAction.Swap, Enemy)));
        Assert.Empty(fight.Zones);
        Assert.Equal(75, bag.Health);
    }

    [Fact]
    public void Consuming_a_single_use_glyph_keeps_the_next_lesson_state()
    {
        var row = Glyph(ComesIn) with { Times = 1, UndoneBy = [] };
        var state = new SpellState(8011, 4) { Cumulative = true, Turns = new PerLevel(-1, 0) };
        var spell = Leaves(row, 3, Does(EffectAction.PutState, EffectTargets.InArea, 8011, 1, -1)) with { StateOf = _ => state };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        Assert.True(fight.Cast(me, spell, new Cell(4, 0, 0)));
        Assert.True(fight.Cast(me, Spell(Does(EffectAction.Push, Enemy, 2)), one.Cell));
        Assert.Empty(fight.Zones);
        Assert.Equal(1, one.InState(8011)?.Level);
    }

    [Fact]
    public void Coming_in_puts_something_on_and_going_out_takes_it_off()
    {
        FightSpell spell = Leaves(Glyph(ComesIn), 3, Does(80, EffectTargets.InArea, 50) with { Turns = new PerLevel(-1, 0) });
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, new Cell(4, 0, 0));
        Assert.Equal(0, one.Stat(FighterStat.ElementalResistance));
        FightSpell push = Spell(Does(EffectAction.Push, Enemy, 2));
        fight.Cast(me, push, one.Cell);
        Assert.Equal((3, 50), (one.Cell.X, one.Stat(FighterStat.ElementalResistance)));
        fight.Cast(me, Spell(Does(EffectAction.Pull, Enemy, 1)), one.Cell);
        Assert.Equal((2, 0), (one.Cell.X, one.Stat(FighterStat.ElementalResistance)));
    }

    [Fact]
    public void What_a_group_finds_on_the_ground_goes_on_to_those_inside()
    {
        SpellEffect left = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row) with { Turns = new PerLevel(-1, 0) };
        SpellEffect outer = Does(EffectAction.Group, EffectTargets.OwnArea | EffectTargets.AreasToo, 1, 1) with { Id = 20 };
        SpellEffect inner = Does(EffectAction.Group, EffectTargets.InArea, 0) with { Id = 21, Criterion = "GetDistanceBetweenCasterAndTarget() == 4" };
        SpellEffect push = Does(EffectAction.Push, EffectTargets.InArea, 3) with { Area = AreaShape.FreeCells, AreaSize = [1, 0] };
        SpellEffect self = Does(EffectAction.Group, EffectTargets.Caster, 0) with { Id = 22 };
        FightSpell spell = Spell(left, outer, Does(EffectAction.ClearKindOnGround, EffectTargets.OwnArea | EffectTargets.AreasToo, Row)) with
        {
            AreaOf = _ => Glyph(), Inside = effect => effect.Id switch { 20 => [inner], 21 => [self], 22 => [push], _ => [] },
        };
        var (fight, me, one, _) = Met(spell, (1, 0), (0, 5));
        fight.Cast(me, spell, new Cell(4, 0, 0));
        Assert.Equal((4, 0), (one.Cell.X, fight.Zones.Count));
    }

    /// <summary>The lesson on sight: a hit clears every rock, wherever it lies, and the next ones are laid; they stayed and hid the bag for good.</summary>
    [Fact]
    public void What_clears_a_kind_of_area_with_nobody_marked_clears_all_of_them()
    {
        SpellEffect left = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row) with { Turns = new PerLevel(-1, 0) };
        var (fight, me, one, _) = Met(Spell(left) with { AreaOf = _ => Glyph() }, (5, 0), (9, 0));
        me.ActionPoints = 20;
        foreach (int x in new[] { 2, 3 })
            Assert.True(fight.Cast(me, Spell(left) with { AreaOf = _ => Glyph() }, new Cell(x, 0, 0)));
        Assert.Equal(2, fight.Zones.Count);
        SpellEffect clears = Does(EffectAction.ClearGround, EffectTargets.Anybody, -1);
        fight.Cast(me, Spell(clears with { Criterion = "IsSpecificArea(6)" }), one.Cell);
        Assert.Equal(2, fight.Zones.Count);
        fight.Cast(me, Spell(clears with { Criterion = "IsSpecificArea(5)" }), one.Cell);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void A_state_can_be_put_on_the_ground_and_asked_for()
    {
        var state = new SpellState(8, MaxLevel: 50) { Turns = new PerLevel(-1, 0) };
        SpellEffect left = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, Row) with { Turns = new PerLevel(2, 0) };
        SpellEffect marks = Does(EffectAction.PutState, EffectTargets.InArea | EffectTargets.EffectArea, 8, 40, -1) with { Criterion = "IsOwnSpecificArea(5)" };
        FightSpell spell = Spell(left, marks) with { AreaOf = _ => Glyph(), StateOf = _ => state };
        var (fight, me, one, _) = Met(spell, (5, 0), (9, 0));
        me.ActionPoints = 20;
        fight.Cast(me, spell, new Cell(2, 0, 0));
        Assert.Equal(40, fight.Zones[0].Body.InState(8)!.Level);
        SpellEffect other = Does(EffectAction.ClearGround, EffectTargets.InArea | EffectTargets.EffectArea, 6);
        fight.Cast(me, Spell(other), new Cell(2, 0, 0));
        Assert.Single(fight.Zones);
        SpellEffect takes = Does(EffectAction.ClearGround, EffectTargets.InArea, -1) with { Criterion = "CellContainsSpecificEffectArea(5, True)" };
        fight.Cast(me, Spell(takes), new Cell(3, 0, 0));
        Assert.Single(fight.Zones);
        fight.Cast(me, Spell(takes), new Cell(2, 0, 0));
        Assert.Empty(fight.Zones);
        fight.Cast(me, spell, new Cell(2, 0, 0));
        fight.Cast(me, Spell(other with { Values = [new PerLevel(-1, 0)], Criterion = "IsOwnSpecificArea(5) and HasState(8, \"target\")" }), new Cell(2, 0, 0));
        Assert.Empty(fight.Zones);
    }
}
