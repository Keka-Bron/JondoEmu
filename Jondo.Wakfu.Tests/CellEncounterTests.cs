using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class CellEncounterTests
{
    /// <summary>The card of the Ecaflip that calls one cat on the first free cell around somebody.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(0, 4)]
    public void A_group_that_goes_by_cells_does_as_many_as_it_may_in_all_of_them_together(int most, int called)
    {
        var (fight, me, _, _) = Party();
        var group = Does(EffectAction.Group, EffectTargets.InArea, most, 1, 0) with { Area = AreaShape.Ring, AreaSize = [1, 1] };
        var call = Does(EffectAction.Summon, EffectTargets.InArea, 23, -2) with { Id = 2, Criterion = "IsTargetCellFree()" };
        var spell = Spell(group) with
        {
            SummonOf = (id, level) => new Challenger(0, ActorKind.Monster, id, level, default) { Health = 10 },
            Inside = _ => [call],
        };
        new SpellRun(fight, spell).Go(me, me.Cell);
        Assert.Equal(called, fight.Fighters.Count(each => each.Summoner == me));
    }

    [Fact]
    public void A_drawn_cell_group_checks_free_cells_even_when_the_origin_is_occupied()
    {
        var (fight, me, _, _) = Party();
        var draw = Does(EffectAction.GroupSomeByLot, EffectTargets.Caster, 1);
        var cells = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 1, 0) with
        {
            Area = AreaShape.Cross, AreaSize = [1], Criterion = "IsTargetCellFree()",
        };
        var put = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 12);
        var row = new GroundArea(12, "GLYPH") { Shape = AreaShape.Point, Times = -1 };
        var spell = Spell(draw) with { Inside = effect => effect == draw ? [cells] : [put], AreaOf = _ => row };
        new SpellRun(fight, spell).Go(me, me.Cell);
        Assert.Equal(1, Arena.Distance(me.Cell, Assert.Single(fight.Zones).Cell));
    }

    [Fact]
    public void A_bounded_draw_without_a_shape_can_summon_on_distinct_free_cells()
    {
        var (fight, me, _, _) = Party();
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.Anybody, 2, 0) with
        {
            Area = AreaShape.Nothing, Criterion = "GetDistanceBetweenCasterAndTarget() <= 1",
        };
        var call = Does(EffectAction.Summon, EffectTargets.InArea, 23);
        var spell = Spell(draw) with
        {
            Inside = _ => [call],
            SummonOf = (id, level) => new Challenger(0, ActorKind.Monster, id, level, default) { Health = 10 },
        };
        new SpellRun(fight, spell).Go(me, me.Cell);
        var called = fight.Fighters.Where(f => f.Summoner == me).Select(f => f.Cell).ToArray();
        Assert.Equal(2, called.Distinct().Count());
        Assert.All(called, cell => Assert.Equal(1, Arena.Distance(me.Cell, cell)));
    }

    [Fact]
    public void A_global_draw_can_exclude_a_zone_and_pick_the_remaining_free_cells()
    {
        var (fight, me, _, _) = Party();
        var taken = new Cell(1, 0, 0);
        Leave(fight, me, 11, taken);
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.Anybody, 5, 0, 1) with
        {
            Area = AreaShape.Nothing,
            Criterion = "IsTargetCellFree() and not CellContainsSpecificEffectArea(11) and GetDistanceBetweenCasterAndTarget() <= 1",
        };
        var put = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 12);
        var row = new GroundArea(12, "GLYPH") { Shape = AreaShape.Point, Times = -1 };
        new SpellRun(fight, Spell(draw) with { Inside = _ => [put], AreaOf = _ => row }).Go(me, me.Cell);
        var cells = fight.Zones.Where(z => z.Row.Id == 12).Select(z => z.Cell).ToHashSet();
        Assert.True(cells.SetEquals(fight.Arena.Around(me.Cell).Except([taken])));
    }

    [Theory]
    [InlineData(1, EffectTargets.Anybody)]
    [InlineData(2, EffectTargets.InArea)]
    public void A_missing_shape_is_the_whole_arena(int count, EffectTargets targets)
    {
        var (fight, me, _, _) = Party();
        var draw = Does(EffectAction.GroupOnCells, targets, count, 0) with { Area = AreaShape.Nothing };
        var hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 2);
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(me, me.Cell);
        Assert.Equal(100 - 2 * count, me.Health);
    }

    [Fact]
    public void The_border_test_filters_empty_candidates_but_requires_a_real_cell()
    {
        var (fight, me, _, _) = Party();
        var edge = new Cell(9, 0, 0);
        bool At(Cell cell, string role) => Criterion.Holds($"IsOnBorderCell(\"{role}\")",
            new FightQuestions(fight, me, null, cell, Spell(), 1).Answer);
        Assert.True(At(edge, "target"));
        Assert.False(At(edge, "triggeringTarget"));
        Assert.False(At(new Cell(10, 0, 0), "target"));
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 0, 0, 1) with
        {
            Area = AreaShape.Cross, AreaSize = [1], Criterion = "not IsOnBorderCell(\"target\")",
        };
        var hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 3);
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(me, edge);
        Assert.Equal(97, me.Health);
    }

    [Fact]
    public void Area_properties_belong_to_the_selected_ground_object()
    {
        var (fight, me, _, rival) = Party();
        Leave(fight, me, 11, rival.Cell);
        var area = new GroundArea(12, "GLYPH") { Shape = AreaShape.Point, Times = -1, Properties = [42] };
        var put = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, area.Id);
        new SpellRun(fight, Spell(put) with { AreaOf = _ => area }).Go(me, rival.Cell);
        bool Marked(Fighter? target) => Criterion.Holds("HasEffectAreaProperty(42)",
            new FightQuestions(fight, me, target, rival.Cell, Spell(), 1).Answer);
        Assert.True(Marked(fight.Zones[1].Body));
        Assert.False(Marked(fight.Zones[0].Body));
        Assert.False(Marked(rival));
        Assert.False(Marked(null));
    }

    [Fact]
    public void Enemy_sight_depends_on_the_aimed_cell_and_living_opponents()
    {
        var (fight, me, friend, rival) = Party();
        bool Seen(Cell cell) => Criterion.Holds("HasLineOfSightFromEnemy(\"caster\")",
            new FightQuestions(fight, me, null, cell, Spell(), 1).Answer);
        var cell = new Cell(1, 0, 0);
        Assert.True(Seen(cell));
        friend.Cell = new Cell(2, 0, 0);
        Assert.False(Seen(cell));
        Assert.True(Seen(new Cell(3, 2, 0)));
        rival.Gone = true;
        Assert.False(Seen(new Cell(3, 2, 0)));
    }

    [Fact]
    public void The_draw_and_single_cell_checks_agree_when_a_wall_seals_the_last_exit()
    {
        var (fight, me, _, _) = Party();
        var wall = new GroundArea(12, "WALL") { Shape = AreaShape.Point, Times = -1 };
        var block = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, wall.Id);
        foreach (var next in fight.Arena.Around(me.Cell))
            new SpellRun(fight, Spell(block) with { AreaOf = _ => wall }).Go(me, next);
        var steps = FightQuestions.StepsFrom(fight, me.Cell);
        Assert.Single(steps);
        var cell = new Cell(2, 0, 0);
        Assert.True(fight.IsFree(cell));
        var single = new FightQuestions(fight, me, null, cell, Spell(), 1);
        var draw = new FightQuestions(fight, me, null, cell, Spell(), 1, steps: steps);
        Assert.False(Criterion.Holds("HasValidPathToTarget()", single.Answer));
        Assert.False(Criterion.Holds("HasValidPathToTarget()", draw.Answer));
    }

    [Fact]
    public void Path_criteria_measure_steps_around_occupants_without_spending_points()
    {
        var (fight, me, friend, _) = Party();
        var destination = new Cell(2, 0, 0);
        bool Path(Cell cell, string argument) => Criterion.Holds($"HasValidPathToTarget({argument})",
            new FightQuestions(fight, me, fight.StandingAt(cell), cell, Spell(), 1).Answer);
        Assert.True(Path(destination, "2"));
        Assert.False(Path(destination, "1"));
        friend.Cell = new Cell(1, 0, 0);
        Assert.False(Path(destination, "2"));
        Assert.False(Path(destination, "3"));
        Assert.True(Path(destination, "4"));
        Assert.True(Path(destination, ""));
        Assert.False(Path(friend.Cell, "4"));
        Assert.False(Path(new Cell(2, 0, 8), "9"));
        Assert.False(Path(new Cell(40, 0, 0), ""));
        Assert.Equal(3, me.MovementPoints);
    }

    [Fact]
    public void A_cell_draw_checks_the_path_to_each_candidate_and_rechecks_after_movement()
    {
        var (fight, me, friend, _) = Party();
        me.Direction = 1;
        friend.Cell = new Cell(1, 0, 0);
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 0, 0, 1) with
        {
            Area = AreaShape.FreeCells, AreaSize = [1, 0, 2, 0, 0, 1, 0, 3],
            Criterion = "HasValidPathToTarget(2)",
        };
        var hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 4);
        var run = new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] });
        run.Go(me, me.Cell);
        Assert.Equal(96, me.Health);
        friend.Cell = new Cell(0, 2, 0);
        run.Go(me, me.Cell);
        Assert.Equal(84, me.Health);
    }

    private static void Leave(Fight fight, Fighter me, int id, Cell cell, string kind = "GLYPH")
    {
        var row = new GroundArea(id, kind) { Shape = AreaShape.Point, Times = -1 };
        var leave = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, id);
        new SpellRun(fight, Spell(leave) with { AreaOf = _ => row }).Go(me, cell);
    }

    [Fact]
    public void A_global_group_selects_only_the_named_area_even_under_a_fighter()
    {
        var (fight, me, _, rival) = Party();
        Leave(fight, rival, 12, rival.Cell);
        Leave(fight, me, 13, rival.Cell);
        Leave(fight, me, 12, new Cell(1, 0, 0));
        var group = Does(EffectAction.Group, EffectTargets.EffectArea | EffectTargets.AreasToo) with
            { Area = AreaShape.Nothing, Criterion = "IsSpecific(12)" };
        var remove = Does(EffectAction.ClearGround, EffectTargets.EffectArea, -1) with
            { Criterion = "IsSpecific(12)" };
        var hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 3);
        new SpellRun(fight, Spell(group) with { Inside = _ => [hit] }).Go(me, me.Cell);
        Assert.Equal(94, me.Health);
        var ask = new FightQuestions(fight, me, rival, rival.Cell, Spell(), 1);
        Assert.False(Criterion.Holds("IsSpecific(12)", ask.Answer));
        new SpellRun(fight, Spell(remove)).Go(me, me.Cell);
        Assert.Equal(13, Assert.Single(fight.Zones).Row.Id);
    }

    [Fact]
    public void Glyph_and_wall_counts_follow_the_owner_and_update_when_an_area_is_removed()
    {
        var (fight, me, friend, rival) = Party();
        Leave(fight, me, 1, me.Cell);
        Leave(fight, me, 1, friend.Cell);
        Leave(fight, friend, 1, friend.Cell);
        Leave(fight, rival, 2, rival.Cell);
        Leave(fight, me, 3, new Cell(1, 0, 0), "WALL");
        Leave(fight, rival, 4, new Cell(2, 0, 0), "WALL");
        var ask = new FightQuestions(fight, me, rival, rival.Cell, Spell(), 1);
        Assert.True(Criterion.Holds("NbGlyphs(\"caster\") == 2 and NbGlyphs(\"target\") == 1", ask.Answer));
        Assert.True(Criterion.Holds("NbWalls() == 2", ask.Answer));
        fight.Clear(fight.Zones[0]);
        Assert.True(Criterion.Holds("NbGlyphs(\"caster\") == 1", ask.Answer));
        Assert.False(Criterion.Holds("NbGlyphs(\"triggeringTarget\") > 0", ask.Answer));
    }

    [Fact]
    public void A_beacon_condition_is_evaluated_at_each_candidate_cell()
    {
        var (fight, me, friend, _) = Party();
        Leave(fight, friend, 4, new Cell(1, 0, 0), "BEACON");
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 0, 0, 1) with
        {
            Area = AreaShape.Cross, AreaSize = [1],
            Criterion = "GetDistanceBetweenTargetAndNearestAllyBeacon() == 0",
        };
        var hit = Does(EffectKind.FireDamage, EffectTargets.Caster, 3);
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(me, me.Cell);
        Assert.Equal(97, me.Health);
    }

    [Fact]
    public void Beacon_distance_uses_the_casters_side_and_the_aimed_cell()
    {
        var (fight, me, friend, rival) = Party();
        var cell = new Cell(2, 0, 0);
        var ask = new FightQuestions(fight, me, null, cell, Spell(), 1);
        const string distance = "GetDistanceBetweenTargetAndNearestAllyBeacon()";
        Leave(fight, rival, 1, cell, "BEACON");
        Leave(fight, me, 2, cell);
        Assert.True(Criterion.Holds(distance + " == -1", ask.Answer));
        Leave(fight, me, 3, me.Cell, "BEACON");
        Leave(fight, friend, 4, new Cell(2, 1, 0), "BEACON");
        Assert.True(Criterion.Holds(distance + " == 1", ask.Answer));
        fight.Clear(fight.Zones[^1]);
        Assert.True(Criterion.Holds(distance + " == 2", ask.Answer));
    }


    [Theory]
    [InlineData("GetEnnemyCountInRange(1, 2, \"target\")", 1)]
    [InlineData("GetEnemiesHumanCountInRange(1, 2, \"target\", True)", 1)]
    [InlineData("GetEnemiesHumanCountInRange(2, 4, \"target\", True)", 0)]
    [InlineData("GetAlliesCountInRange(1, 2, \"target\")", 1)]
    [InlineData("GetEnnemyCountInRange(1, 2, \"triggeringTarget\")", 0)]
    public void Empty_ground_has_a_position_but_an_absent_trigger_does_not(string question, int count)
    {
        var (fight, me, _, _) = Party();
        var ask = new FightQuestions(fight, me, null, new Cell(2, 0, 0), Spell(), 1);
        Assert.True(Criterion.Holds($"{question} == {count}", ask.Answer));
    }

    [Fact]
    public void Ownership_belongs_to_the_individual_area_even_when_its_cell_is_occupied()
    {
        var (fight, me, _, rival) = Party();
        Leave(fight, rival, 12, rival.Cell);
        Leave(fight, me, 13, rival.Cell);
        bool Own(Fighter? target) => Criterion.Holds("IsOwnArea()",
            new FightQuestions(fight, me, target, rival.Cell, Spell(), 1).Answer);
        Assert.False(Own(rival));
        Assert.True(Own(null));                          // for a cell with nobody on it, any that reaches it
        Assert.False(Own(fight.Zones.Single(z => z.Caster == rival).Body));
        Assert.True(Own(fight.Zones.Single(z => z.Caster == me).Body));
    }

    [Fact]
    public void An_empty_cell_is_a_centre_for_breed_and_state_counts_but_a_missing_trigger_is_not()
    {
        var (fight, me, ally, rival) = Party();
        var effect = Does(EffectAction.PutState, Enemy, 7);
        ally.Lasting.Add(new Lasting(1, effect, me, ally, 1) { State = new SpellState(7, 5), Level = 3 });
        rival.Lasting.Add(new Lasting(2, effect, rival, rival, 1) { State = new SpellState(7, 5), Level = 5 });
        var ask = new FightQuestions(fight, me, null, new Cell(2, 0, 0), Spell(), 1);
        foreach (var test in new[] {
            "GetFightersWithBreedInRange(1, \"target\", 1) == 1",
            "GetStateCountInRange(1, \"target\", 7) == 1",
            "GetStateCountInRange(4, \"target\", 7) == 2",
            "GetStateCountInRange(-1, \"caster\", 7, 3) == 1",
            "GetStateCountInRange(-1, \"caster\", 7, 2) == 0",
            "GetStateCountInRange(4, \"target\", 7, \"caster\") == 1",
            "GetOwnTeamStateCountInRange(4, \"target\", 7) == 1",
            "GetStateMaxLevelCountInRange(2, 4, 7, \"target\") == 3",
            "GetStateCountInRange(4, \"triggeringTarget\", 7) == 0" })
            Assert.True(Criterion.Holds(test, ask.Answer), test);
        rival.Gone = true;
        Assert.False(Criterion.Holds("GetFightersWithBreedInRange(1, \"target\", 1) == 1", ask.Answer));
        Assert.True(Criterion.Holds("GetStateCountInRange(1, \"target\", 7) == 0", ask.Answer));
    }

    [Theory]
    [InlineData("target")]
    [InlineData("targetController")]
    [InlineData("triggeringTarget")]
    [InlineData("triggeringCaster")]
    public void A_missing_deck_does_not_borrow_the_casters_spells(string role)
    {
        var spell = Spell() with { Id = 120, Level = 4 };
        var (fight, me, _, _) = Party(spell);
        var ask = new FightQuestions(fight, me, null, new Cell(2, 0, 0), spell, 1);
        Assert.False(Criterion.Holds("IsSpellInDeck(120)", ask.Answer));    // monsters have no deck
        me.Who = me.Who with { Kind = ActorKind.Player };
        Assert.True(Criterion.Holds("IsSpellInDeck(120)", ask.Answer));
        Assert.True(Criterion.Holds("GetSpellLevel(120, \"caster\") == 4", ask.Answer));
        Assert.False(Criterion.Holds($"IsSpellInDeck(120, \"{role}\")", ask.Answer));
        Assert.True(Criterion.Holds($"GetSpellLevel(120, \"{role}\") == 0", ask.Answer));
    }

    [Fact]
    public void Range_and_ownership_of_areas_can_be_checked_from_an_empty_cell()
    {
        var (fight, me, _, other) = Party();
        Leave(fight, me, 12, new Cell(1, 0, 0));
        Leave(fight, other, 12, other.Cell);
        var ask = new FightQuestions(fight, me, null, new Cell(2, 0, 0), Spell(), 1);
        foreach (var test in new[] {
            "GetSpecificEffectAreaCountInRange(\"target\", 12, 1, 1) == 2",
            "GetSpecificEffectAreaCountInRange(\"target\", 12, 1, 1, 1) == 1",
            "GetDistanceToClosestSpecificArea(\"target\", 12, False) == -1",      // there is nobody to be far from it
            "GetDistanceToClosestSpecificArea(\"caster\", 12, False) == 1",
            "GetTeamEffectAreaCountInRange(\"target\", 0, 1, 1) == 1",
            "GetEffectAreaCountInRange(\"target\", 0, 1, 1) == 2" })
            Assert.True(Criterion.Holds(test, ask.Answer), test);
    }

    [Fact]
    public void A_blocker_between_the_caster_and_an_empty_cell_matters_to_a_sight_condition()
    {
        var (fight, me, friend, _) = Party();
        var ask = new FightQuestions(fight, me, null, new Cell(2, 0, 0), Spell(), 1);
        Assert.True(Criterion.Holds("HasLineOfSight()", ask.Answer));
        friend.Cell = new Cell(1, 0, 0);
        Assert.False(Criterion.Holds("HasLineOfSight()", ask.Answer));
    }

    [Fact]
    public void A_draw_can_find_a_matching_zone_under_an_unrelated_one_and_only_hits_once()
    {
        var (fight, me, _, rival) = Party();
        foreach (int id in new[] { 11, 12, 12 })
            Leave(fight, me, id, rival.Cell);
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.EffectArea, 0, 0, 1) with
            { Area = AreaShape.Nothing, Criterion = "IsSpecificArea(12)" };
        var hit = Does(EffectKind.FireDamage, Enemy, 4);
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(me, me.Cell);
        Assert.Equal(96, rival.Health);
    }

    [Fact]
    public void A_group_checks_each_candidate_for_area_type_before_placing_marks()
    {
        var (fight, me, _, rival) = Party();
        Leave(fight, me, 12, rival.Cell);
        var draw = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 0, 0, 1) with
            { Area = AreaShape.Cross, AreaSize = [1], Criterion = "CellContainsEffectAreaType(0)" };
        var hit = Does(EffectKind.FireDamage, Enemy, 4);
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(me, new Cell(2, 0, 0));
        Assert.Equal(96, rival.Health);
    }
}
