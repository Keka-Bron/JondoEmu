using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class CellEncounterTests
{
    private static void Leave(Fight fight, Fighter me, int id, Cell cell)
    {
        var row = new GroundArea(id, "GLYPH") { Shape = AreaShape.Point, Times = -1 };
        var leave = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, id);
        new SpellRun(fight, Spell(leave) with { AreaOf = _ => row }).Go(me, cell);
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
        Assert.False(Own(null));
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
            "GetDistanceToClosestSpecificArea(\"target\", 12) == 1",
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
