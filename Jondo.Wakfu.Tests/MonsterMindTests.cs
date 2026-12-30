using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

public sealed class MonsterMindTests
{
    private static SpellEffect Order(int action, int kind) => Does(action, EffectTargets.Caster, kind) with { Turns = new PerLevel(-1, 0) };

    /// <summary>Vines, barrels and ghosts are told to go to a cell: they do it before anything else, and as far as they can.</summary>
    [Theory]
    [InlineData(6, -4)]
    [InlineData(2, -2)]
    public void Who_is_told_to_go_to_a_cell_goes_to_it(int points, int gets)
    {
        var (fight, me, _, _) = TacticsTests.Party();
        me.MovementPoints = points;
        SpellEffect aims = Does(EffectAction.GroupOnCells, EffectTargets.InArea, 1, 0, 1) with { Id = 50 };
        new SpellRun(fight, Spell(aims) with { Inside = each => each.Id == 50 ? [Order(EffectAction.OrderAboutCell, EffectAction.GoThere) with { Id = 51 }] : [] }).Go(me, new Cell(-4, 0, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(gets, 0, 0), me.Cell);
    }

    /// <summary>The Badskins of Magik Hat and Ashdragon ask whether they fight in a dungeon: no player is behind the question.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(138, true)]
    public void A_monster_knows_whether_it_is_in_a_dungeon(int dungeon, bool goes)
    {
        var (_, me, _, enemy) = TacticsTests.Party();
        var fight = new Fight(1, new Arena(me.Who.Place, null), [me.Who], [enemy.Who], new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, new MonsterArea(1, 0, 0, 1, 1, [17]) { Dungeon = dungeon }, []) };
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, EffectTargets.InArea, 5) with { Criterion = "IsDungeon()" })).Go(fight.Fighters[0], fight.Fighters[1].Cell);
        Assert.Equal(goes, fight.Fighters[1].Health < 100);
    }

    /// <summary>What the client says of an area for "the AI": 2, it avoids it; 3, it is not negative for the monsters; the edges are, but for those who love them.</summary>
    [Theory]
    [InlineData("GLYPH", 2, 0, false)]
    [InlineData("GLYPH", 1, 0, false)]
    [InlineData("GLYPH", 3, 0, true)]
    [InlineData("BATTLEGROUND_BORDER", 1, 0, false)]
    [InlineData("BATTLEGROUND_BORDER", 3, 0, true)]
    [InlineData("BATTLEGROUND_BORDER", 1, FightProperty.LovesBorder, true)]
    [InlineData("TRAP", 1, 0, true)]
    [InlineData("TRAP", 1, FightProperty.SeesTraps, false)]
    public void Monsters_go_around_what_is_bad_for_them(string kind, int says, int property, bool straight)
    {
        var (fight, enemy, ally, me) = TacticsTests.Party();      // the side that is not the first one is that of the monsters, for the client
        (me.MovementPoints, me.Cell, enemy.Cell, ally.Cell) = (6, new Cell(0, 0, 0), new Cell(4, 0, 0), new Cell(4, 6, 0));
        me.Who = me.Who with { Properties = [property] };
        var row = new GroundArea(9, kind) { Shape = AreaShape.Point, Times = -1, Properties = [says], SetOffBy = [10001], Effects = [70] };
        SpellEffect mark = Does(EffectAction.PutState, EffectTargets.InArea, 700, 1, -1) with { Id = 70 };
        FightSpell leaves = Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 9)) with { AreaOf = _ => row, EffectOf = _ => mark, StateOf = _ => new SpellState(700, 1) { Turns = new PerLevel(-1, 0) } };
        new SpellRun(fight, leaves).Go(enemy, new Cell(2, 0, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(1, Arena.Distance(me.Cell, enemy.Cell));
        Assert.Equal(straight, me.InState(700) is not null);
    }

    /// <summary>"The AI tries to end its turn on this area": the shadows and the crescents of the moon.</summary>
    [Fact]
    public void Monsters_end_their_turn_on_what_is_made_for_it()
    {
        var (fight, me, _, enemy) = TacticsTests.Party();
        me.MovementPoints = 6;
        var row = new GroundArea(9, "GLYPH") { Shape = AreaShape.Point, Times = -1, Properties = [3, 6] };
        new SpellRun(fight, Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 9)) with { AreaOf = _ => row }).Go(me, new Cell(2, 2, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(2, 2, 0), me.Cell);
    }

    /// <summary>"Scared": it goes away from its enemies and not after them.</summary>
    [Fact]
    public void Who_is_told_to_keep_away_does()
    {
        var (fight, me, _, enemy) = TacticsTests.Party();
        me.MovementPoints = 3;
        int before = Arena.Distance(me.Cell, enemy.Cell);
        new SpellRun(fight, Spell(Order(EffectAction.OrderAboutSomebody, EffectAction.KeepAway))).Go(me, me.Cell);
        MonsterMind.Play(fight, me);
        Assert.Equal(before + 3, Arena.Distance(me.Cell, enemy.Cell));
    }

    private static readonly FightSpell Shot = Spell(Does(EffectKind.FireDamage, Enemy, 5)) with
    {
        Power = 5, MinRange = 1, MaxRange = 4, Cost = 3,
    };

    [Fact]
    public void One_weighted_draw_always_selects_one_eligible_blow_and_estimates_its_mean()
    {
        var draw = Does(EffectAction.Group, Enemy, 1, 1, 1, 1);
        var light = Does(EffectKind.FireDamage, Enemy, 1) with { Chance = new(25, 0) };
        var heavy = Does(EffectKind.FireDamage, Enemy, 5) with { Chance = new(75, 0) };
        var impossible = Does(EffectKind.FireDamage, Enemy, 50) with { Chance = new(0, 0) };
        var excluded = heavy with { Criterion = "GetLevel() < 1" };
        IEnumerable<SpellEffect> Pool(SpellEffect _) => [light, impossible, heavy, excluded];
        var spell = Spell(draw) with { Inside = Pool };
        var (fight, me, near, _) = Met(spell, (1, 0), (3, 0));
        var run = new SpellRun(fight, spell);
        HashSet<int> hits = [];
        for (int i = 0; i < 16; i++)
        {
            int before = near.Health;
            run.Go(me, near.Cell);
            hits.Add(before - near.Health);
        }
        Assert.Equal([1, 5], hits.Order());
        Assert.Equal(4, FightSpells.PowerOf(draw, 10, Pool));
        Assert.Equal(0, FightSpells.PowerOf(draw, 10, _ => [impossible]));
    }

    [Theory]
    [InlineData(true, 97)]
    [InlineData(false, 100)]
    public void A_weighted_draw_retries_a_missed_target_only_when_counting_successes(bool retry, int health)
    {
        var draw = Does(EffectAction.Group, Enemy, 1, retry ? 1 : 0, 1, 1);
        var miss = Does(EffectKind.FireDamage, EffectTargets.InArea | EffectTargets.OtherAllies, 5);
        var hit = Does(EffectKind.FireDamage, Enemy, 3) with { Chance = new(1, 0) };
        var spell = Spell(draw) with { Inside = _ => [miss, hit] };
        var (fight, me, near, _) = Met(spell, (1, 0), (3, 0));
        new SpellRun(fight, spell).Go(me, near.Cell);
        Assert.Equal(health, near.Health);
    }

    [Fact]
    public void Drawing_one_blow_does_not_count_every_blow_in_the_pool()
    {
        var draw = Does(EffectAction.GroupSomeByLot, Enemy, 1);
        IEnumerable<SpellEffect> Pool(SpellEffect _) =>
            [Does(EffectKind.FireDamage, EffectTargets.InArea, 4), Does(EffectKind.FireDamage, EffectTargets.InArea, 8)];
        int power = FightSpells.PowerOf(draw, 10, Pool);
        Assert.Equal(6, power);
        Assert.Equal(0, FightSpells.PowerOf(draw, 10, _ => []));
        Assert.Equal(12, FightSpells.PowerOf(Does(EffectAction.GroupSomeByLot, Enemy, 3), 10, Pool));
        var (fight, me, near, _) = Met(Spell(draw) with { Inside = Pool, Cost = 6, Power = power }, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.True(near.Health is 96 or 92);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_ground_attack_can_hit_two_enemies_from_an_empty_centre(bool byRule)
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var spell = Shot with { Effects = [hit], Cost = 6, OnFreeCellOnly = byRule, Criterion = byRule ? "" : "IsTargetCellFree()" };
        var (fight, me, near, far) = Met(spell, (2, 0), (4, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 95, 0), (near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void An_illegal_landing_or_an_empty_blast_does_not_spend_points()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var spell = Shot with { Effects = [hit], MaxRange = 2, OnFreeCellOnly = true, Criterion = "IsFreeCell(\"target\", -1, 0)" };
        var (fight, me, near, _) = Met(spell, (3, 0), (7, 0));
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 6), (near.Health, me.ActionPoints));
    }

    [Fact]
    public void A_caster_group_turns_towards_the_enemy_even_when_initially_facing_away()
    {
        var group = Does(EffectAction.Group, EffectTargets.Caster);
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Cone, AreaSize = [2] };
        var spell = Spell(group) with { MinRange = 1, MaxRange = 2, Cost = 6, Inside = _ => [hit] };
        var (fight, me, near, far) = Met(spell, (0, 1), (4, 0));
        near.Direction = 7;
        me.Direction = 1;
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100, 0, 3), (near.Health, far.Health, me.ActionPoints, me.Direction));
    }

    [Fact]
    public void A_caster_group_can_cover_both_enemies_by_aiming_at_the_farther_one()
    {
        var group = Does(EffectAction.Group, EffectTargets.Caster);
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.DirectedRectangle, AreaSize = [1, 3] };
        var spell = Spell(group) with { MinRange = 1, MaxRange = 2, Cost = 6, Inside = _ => [hit] };
        var (fight, me, near, far) = Met(spell, (1, 0), (0, 2));
        far.Direction = 7;
        me.Direction = 1;
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 95, 0, 3), (near.Health, far.Health, me.ActionPoints, me.Direction));
    }

    [Fact]
    public void A_group_on_the_caster_checks_its_own_neighbours_before_casting()
    {
        var group = Does(EffectAction.Group, EffectTargets.Caster);
        var hit = Does(EffectKind.FireDamage, EffectTargets.InArea | EffectTargets.NotCaster, 5) with { Area = AreaShape.Cross, AreaSize = [1] };
        var spell = Spell(group) with { MinRange = 1, Cost = 6, Inside = _ => [hit] };
        var (fight, me, near, far) = Met(spell, (2, 0), (3, 0));
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal(6, me.ActionPoints);
        near.Cell = new Cell(1, 0, 0);
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 95, 100, 0), (me.Health, near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void A_free_target_cell_can_have_conditions_on_the_neighbouring_cells()
    {
        var spell = Shot with { OnFreeCellOnly = true, Criterion = "IsTargetCellFree() and IsFreeCell(\"target\", -1, 0)" };
        var (fight, me, near, _) = Met(spell, (3, 0), (6, 0));
        Assert.True(fight.CanCast(me, spell, me.Cell, new Cell(1, 0, 0)));
        Assert.False(fight.CanCast(me, spell, me.Cell, new Cell(2, 0, 0)));
        Assert.False(fight.CanCast(me, spell with { MaxRange = 10 }, me.Cell, new Cell(9, 0, 0)));
        Assert.False(fight.CanCast(me, spell with { Criterion = "IsFreeCell(\"caster\", 3, 0)" }, me.Cell, new Cell(1, 0, 0)));
        Assert.Equal(100, near.Health);
    }

    [Fact]
    public void The_upstream_limit_applies_to_the_whole_turn_including_retargeting()
    {
        var (fight, me, near, far) = Met(Shot with { Cost = 1 }, (1, 0), (3, 0));
        me.ActionPoints = 40;
        MonsterMind.Play(fight, me);
        Assert.False(near.Alive);
        Assert.Equal((100, 20), (far.Health, me.ActionPoints));
    }

    [Fact]
    public void A_boss_uses_the_spells_of_its_current_form_then_its_own_again()
    {
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 17, 10, place) { Health = 100, ActionPoints = 6, Spells = [Shot] };
        var victim = boss with { Id = -2, Breed = 1, Place = new Place(1, 2, 0, 0) };
        var area = new MonsterArea(1, 0, 0, 1, 1, [17]) { Boss = 17 };
        var fight = new Fight(1, new Arena(place, null), [boss], [victim], new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, area, []) };
        Fighter me = fight.Fighters[0], target = fight.Fighters[1];
        me.Lasting.Add(new Lasting(1, Shot.Effects[0], me, me, 1) { Instead = [Shot with { Uid = 2, Cost = 6 }] });
        MonsterMind.Play(fight, me);
        Assert.Equal(95, target.Health);
        me.Lasting.Clear();
        me.Rest();
        me.StartTurn();
        MonsterMind.Play(fight, me);
        Assert.Equal(85, target.Health);
    }

    [Fact]
    public void A_borrowed_spell_can_reach_beyond_the_normal_deck()
    {
        var (fight, me, near, _) = Met(Shot with { MaxRange = 1 }, (3, 0), (5, 0));
        me.MovementPoints = 0;
        me.Lasting.Add(new Lasting(1, Shot.Effects[0], me, me, 1) { Lends = Shot with { Uid = 2 } });
        MonsterMind.Play(fight, me);
        Assert.Equal(90, near.Health);
    }

    [Theory]
    [InlineData(FightProperty.Invisible, false)]
    [InlineData(FightProperty.WellHidden, false)]
    [InlineData(FightProperty.Invisible, true)]
    public void Only_visible_opponents_are_aimed_at(int property, bool revealed)
    {
        var (fight, me, near, far) = Met(Shot, (1, 0), (3, 0));
        void Give(int value) => near.Lasting.Add(new Lasting(value, Does(EffectAction.Property, Enemy), me, near, 1) { Value = value });
        Give(property);
        if (revealed)
            Give(FightProperty.Revealed);
        MonsterMind.Play(fight, me);
        Assert.Equal(revealed ? (90, 100) : (100, 90), (near.Health, far.Health));
    }

    [Fact]
    public void An_attack_limited_only_per_target_can_be_used_once_on_each()
    {
        var (fight, me, near, far) = Met(Shot with { Cost = 0, PerTarget = 1 }, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 95, 6), (near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void A_ranged_monster_steps_back_to_meet_its_minimum_range()
    {
        var (fight, me, near, _) = Met(Shot with { MinRange = 3 }, (2, 0), (8, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(3, Arena.Distance(me.Cell, near.Cell));
        Assert.Equal(2, me.MovementPoints);
        Assert.True(near.Health < 100);
    }

    [Fact]
    public void It_can_step_off_the_direct_path_to_line_up_a_diagonal_spell()
    {
        var (fight, me, near, _) = Met(Shot with { DiagonallyOnly = true }, (2, 0), (8, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(1, me.MovementPoints);
        Assert.True(near.Health < 100);
    }

    [Fact]
    public void A_line_of_sight_preview_does_not_count_the_caster_as_its_own_obstacle()
    {
        var (fight, me, near, _) = Met(Shot with { MinRange = 3, InLineOnly = true, NeedsSight = true }, (2, 0), (8, 0));
        me.MovementPoints = 1;
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(-1, 0, 0), me.Cell);
        Assert.Equal(90, near.Health);
    }

    [Fact]
    public void An_unmet_requirement_is_not_a_reason_to_leave_melee()
    {
        var (fight, me, near, _) = Met(Shot with { Criterion = "GetCharac(\"MP\", \"caster\") > 100" }, (1, 0), (3, 0));
        var start = me.Cell;
        MonsterMind.Play(fight, me);
        Assert.Equal(start, me.Cell);
        Assert.Equal((6, 3, 100), (me.ActionPoints, me.MovementPoints, near.Health));
    }

    [Fact]
    public void An_immobile_monster_cannot_reposition_for_a_shot()
    {
        var (fight, me, near, _) = Met(Shot with { MinRange = 3 }, (2, 0), (8, 0));
        me.Lasting.Add(new Lasting(1, Does(EffectAction.Property, Enemy), me, me, 1) { Value = FightProperty.DoesNotMove });
        var start = me.Cell;
        MonsterMind.Play(fight, me);
        Assert.Equal(start, me.Cell);
        Assert.Equal(100, near.Health);
    }

    [Fact]
    public void A_nearer_enemy_off_the_line_does_not_hide_a_clear_shot()
    {
        var (fight, me, near, far) = Met(Shot with { InLineOnly = true }, (1, 1), (3, 0));
        var start = me.Cell;
        MonsterMind.Play(fight, me);
        Assert.Equal(start, me.Cell);
        Assert.Equal(100, near.Health);
        Assert.Equal(90, far.Health);
        Assert.Equal(0, me.ActionPoints);
    }

    [Fact]
    public void A_limit_on_one_target_still_allows_a_second_target()
    {
        var (fight, me, near, far) = Met(Shot with { PerTarget = 1 }, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 95, 0), (near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void Another_enemy_can_be_hit_after_the_first_falls()
    {
        var (fight, me, near, far) = Met(Shot, (1, 0), (3, 0));
        near.Hurt(95);
        MonsterMind.Play(fight, me);
        Assert.False(near.Alive);
        Assert.Equal(95, far.Health);
    }

    [Fact]
    public void The_cost_of_the_current_cast_decides_whether_a_monster_can_afford_it()
    {
        var expensive = Shot with { Cost = 7, Others = [("GetCharac(\"MP\", \"caster\") >= 2", Shot with { MovementCost = 2 })] };
        var (fight, me, near, far) = Met(expensive, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100, 3, 1), (near.Health, far.Health, me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void A_cost_increase_does_not_make_the_monster_retry_a_rejected_cast()
    {
        var spell = Shot with { Others = [("GetCharac(\"MP\", \"caster\") >= 2", Shot with { Cost = 7 })] };
        var (fight, me, near, far) = Met(spell, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 100, 6), (near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void The_cost_is_checked_again_after_spending_movement_points()
    {
        var spell = Shot with { Others = [("GetCharac(\"MP\", \"caster\") >= 2", Shot with { Cost = 0, MovementCost = 2 })] };
        var (fight, me, near, far) = Met(spell, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((85, 100, 0, 1), (near.Health, far.Health, me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void A_free_spell_with_a_per_turn_limit_cannot_exceed_it_by_switching_targets()
    {
        var (fight, me, near, far) = Met(Shot with { Cost = 0, PerTurn = 1 }, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100, 6), (near.Health, far.Health, me.ActionPoints));
    }

    [Fact]
    public void A_spell_that_pays_for_itself_cannot_keep_a_turn_going()
    {
        var spell = Shot with { Effects = [.. Shot.Effects, Does(EffectAction.ActionPointsGain, EffectTargets.Caster, 3)] };
        var (fight, me, near, far) = Met(spell, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100, 6), (near.Health, far.Health, me.ActionPoints));
    }

    private sealed class Rolls : Random
    {
        public int Count { get; private set; }
        public override int Next(int maxValue) => maxValue == 17 ? Count++ % 17 : base.Next(maxValue);
        public override float NextSingle() => 0; // A fractional drain rounds up on this roll.
    }

    [Theory]
    [InlineData(EffectAction.ActionPointsLoss, 1)]
    [InlineData(EffectAction.MovementPointsLoss, 1)]
    [InlineData(EffectAction.WakfuPointsLoss, 1)]
    [InlineData(EffectAction.ActionPointsLoss, 0)]
    [InlineData(EffectAction.MovementPointsLoss, 0)]
    [InlineData(EffectAction.WakfuPointsLoss, 0)]
    public void A_boss_rolls_a_drain_variant_only_for_a_nonempty_gauge(int action, int available)
    {
        var rolls = new Rolls();
        var cheap = Spell(Does(action, Enemy, 1)) with { Cost = 6 };
        var drain = cheap with { Cost = 7, Others = [("GetRandomNumber(17) = 0", cheap)] };
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 17, 10, place) { Health = 100, ActionPoints = 6, Spells = [drain], Stat = stat => stat == FighterStat.Willpower ? 100 : 0 };
        var victim = boss with
        {
            Id = -2, Breed = 1, Place = new Place(1, 2, 0, 0), ActionPoints = available, Stat = _ => 0,
            MovementPoints = available, WakfuPoints = available,
        };
        var area = new MonsterArea(1, 0, 0, 1, 1, [17]) { Boss = 17 };
        var fight = new Fight(1, new Arena(place, null), [boss], [victim], new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, area, []), Lots = rolls };
        Fighter me = fight.Fighters[0], target = fight.Fighters[1];
        MonsterMind.Play(fight, me);
        Assert.Equal(available, rolls.Count);
        Assert.Equal(available * 2, target.ActionPoints + target.MovementPoints + target.WakfuPoints);
        Assert.Equal(available == 0 ? 6 : 0, me.ActionPoints);
    }

    [Theory]
    [InlineData(1, 0, 95)]
    [InlineData(2, 1, 100)]
    public void A_healer_rolls_a_random_variant_only_if_a_version_can_reach(int reach, int count, int health)
    {
        var rolls = new Rolls();
        var heal = Spell(Does(EffectAction.FireHeal, EffectTargets.InArea | EffectTargets.OtherAllies, 5)) with { MaxRange = 1 };
        var known = heal with { Others = [("GetRandomNumber(17) = 0", heal with { MaxRange = reach })] };
        var place = new Place(1, 0, 0, 0);
        var caster = new Challenger(-1, ActorKind.Monster, 1, 10, place) { Health = 100, ActionPoints = 6, Spells = [known] };
        var ally = caster with { Id = -2, Place = new Place(1, 2, 0, 0) };
        var foe = caster with { Id = -3, Place = new Place(1, 3, 0, 0) };
        var fight = new Fight(1, new Arena(place, null), [caster, ally], [foe], new HandClock(), _ => Task.CompletedTask) { Lots = rolls };
        fight.Fighters[0].Cell = new Cell(0, 0, 0);
        fight.Fighters[1].Cell = new Cell(2, 0, 0);
        fight.Fighters[1].Hurt(5);
        MonsterMind.Play(fight, fight.Fighters[0]);
        Assert.Equal(count, rolls.Count);
        Assert.Equal(health, fight.Fighters[1].Health);
    }

    [Fact]
    public void A_heal_does_not_roll_its_cost_for_an_ineligible_target()
    {
        var rolls = new Rolls();
        var heal = Spell(Does(EffectAction.FireHeal, EffectTargets.InArea | EffectTargets.OtherAllies, 5));
        var conditional = heal with { Cost = 7, Others = [("GetRandomNumber(17) = 0", heal)] };
        var place = new Place(1, 0, 0, 0);
        var caster = new Challenger(-1, ActorKind.Monster, 1, 10, place) { Health = 100, ActionPoints = 6, Spells = [conditional] };
        var ally = caster with { Id = -2, Place = new Place(1, 2, 0, 0) };
        var foe = caster with { Id = -3, Place = new Place(1, 3, 0, 0) };
        var fight = new Fight(1, new Arena(place, null), [caster, ally], [foe], new HandClock(), _ => Task.CompletedTask) { Lots = rolls };
        fight.Fighters[0].Hurt(50);
        fight.Fighters[1].Hurt(5);
        MonsterMind.Play(fight, fight.Fighters[0]);
        Assert.Equal(1, rolls.Count);
        Assert.Equal(100, fight.Fighters[1].Health);
    }

    private static (Fight Fight, Fighter Runner, Fighter Player, Rolls Rolls) Chase(params FightSpell[] spells)
    {
        var rolls = new Rolls();
        var player = new Challenger(1, ActorKind.Player, 1, 10, new Place(1, 0, 0, 0))
            { Health = 100, Properties = [FightProperty.CannotLock] };
        var runner = new Challenger(-1, ActorKind.Monster, 1, 10, new Place(1, 1, 0, 0))
            { Health = 100, ActionPoints = 6, MovementPoints = 2, Spells = spells };
        var guard = new Challenger(2, ActorKind.Player, 1, 10, new Place(1, 3, 0, 0))
            { Health = 100, Stat = stat => stat == FighterStat.Lock ? 100 : 0 };
        var fight = new Fight(1, new Arena(player.Place, null), [player, guard], [runner], new HandClock(),
            _ => Task.CompletedTask, new Puzzle([0, 0, 0]) { Flees = true }) { Lots = rolls };
        fight.Fighters[0].Cell = new Cell(0, 0, 0);
        fight.Fighters[1].Cell = new Cell(3, 0, 0);
        fight.Fighters[2].Cell = new Cell(1, 0, 0);
        return (fight, fight.Fighters[2], fight.Fighters[0], rolls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_fleeing_monster_checks_the_resolved_cast_only_once(bool discount)
    {
        var spell = discount
            ? Shot with { Cost = 7, Others = [("GetRandomNumber(17) = 0", Shot)] }
            : Shot with { Criterion = "GetRandomNumber(17) = 0" };
        var (fight, runner, player, rolls) = Chase(spell);
        MonsterMind.Play(fight, runner);
        Assert.Equal(1, rolls.Count);
        Assert.True(player.Health < 100);
        Assert.Equal(3, runner.ActionPoints);
    }

    [Fact]
    public void A_fleeing_monster_avoids_a_route_that_would_be_cut_short_by_lock()
    {
        var (fight, runner, player, _) = Chase();
        MonsterMind.Play(fight, runner);
        Assert.Equal(3, Arena.Distance(player.Cell, runner.Cell));
        Assert.Equal(0, runner.MovementPoints);
    }

    [Fact]
    public void A_fleeing_monster_stops_when_its_pursuer_changes_sides()
    {
        var switchSide = Spell(Does(EffectAction.ChangeSide, Enemy, 0));
        var (fight, runner, player, _) = Chase(switchSide, Shot with { Id = 2, Uid = 2 });
        var start = runner.Cell;
        MonsterMind.Play(fight, runner);
        Assert.Equal(runner.Team, player.Team);
        Assert.Equal(start, runner.Cell);
        Assert.Equal(4, runner.ActionPoints);
    }

    [Fact]
    public void A_fleeing_monster_does_not_cast_from_a_replaced_deck()
    {
        var change = Spell(Does(EffectAction.SpellsOfMonster, EffectTargets.Caster, 11)) with
        {
            SummonOf = (_, _) => new Challenger(-3, ActorKind.Monster, 11, 10, default) { Health = 10 },
        };
        var (fight, runner, player, _) = Chase(change, Shot with { Id = 2, Uid = 2 });
        MonsterMind.Play(fight, runner);
        Assert.Empty(runner.Castable);
        Assert.Equal(100, player.Health);
    }

    [Fact]
    public void A_target_limit_follows_the_fighter_after_a_swap()
    {
        var spell = Shot with { PerTarget = 1 };
        var (fight, me, near, far) = Met(spell, (1, 0), (3, 0));
        Assert.True(fight.Cast(me, spell, near.Cell));
        (near.Cell, far.Cell) = (far.Cell, near.Cell);
        Assert.False(fight.Cast(me, spell, near.Cell));
        Assert.True(fight.Cast(me, spell, far.Cell));
        Assert.Equal((95, 95), (near.Health, far.Health));
    }

    [Fact]
    public void An_area_can_be_aimed_at_the_middle_of_a_group_instead_of_the_closest_edge()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var spell = Shot with { Effects = [hit], Cost = 6 };
        var place = new Place(1, 0, 0, 0);
        var who = new Challenger(-1, ActorKind.Monster, 1, 10, place) { Health = 100, ActionPoints = 6, Spells = [spell] };
        var crowd = Enumerable.Range(1, 3).Select(i => who with { Id = -1 - i }).ToArray();
        var fight = new Fight(1, new Arena(place, null), [who], crowd, new HandClock(), _ => Task.CompletedTask);
        for (int i = 0; i < fight.Fighters.Count; i++)
            fight.Fighters[i].Cell = new Cell(i, 0, 0);
        MonsterMind.Play(fight, fight.Fighters[0]);
        Assert.All(fight.Fighters.Skip(1), enemy => Assert.True(enemy.Health < 100));
    }

    [Fact]
    public void The_centre_of_a_point_and_ring_spell_is_a_valid_hit_even_with_an_empty_ring()
    {
        var ring = Does(EffectKind.FireDamage, Enemy, 4) with { Area = AreaShape.Ring, AreaSize = [1, 1] };
        var (fight, me, near, far) = Met(Shot with { Effects = [.. Shot.Effects, ring], Cost = 6 }, (2, 0), (7, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100), (near.Health, far.Health));
    }

    [Fact]
    public void An_area_that_hits_both_sides_is_aimed_away_from_the_caster()
    {
        var hit = Does(EffectKind.FireDamage, EffectTargets.InArea, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var (fight, me, near, far) = Met(Shot with { Effects = [hit], Cost = 6 }, (1, 0), (3, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((100, 100, 95), (me.Health, near.Health, far.Health));
    }

    [Theory]
    [InlineData(0, 2, 1, 0)]
    [InlineData(1, 1, 0, 1)]
    public void An_approaching_burst_covers_more_enemies_only_if_it_can_still_pay(int cost, int x, int y, int left)
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var spell = Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6, MovementCost = cost };
        var (fight, me, near, far) = Met(spell, (2, 0), (2, 2));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(x, y, 0), me.Cell);
        Assert.Equal((0, left), (me.ActionPoints, me.MovementPoints));
        Assert.True(near.Health < 100);
        Assert.Equal(cost == 0, far.Health < 100);
    }

    [Fact]
    public void A_self_cast_cone_stops_at_the_first_step_covering_both_enemies()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Cone, AreaSize = [3] };
        var spell = Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6 };
        var (fight, me, near, far) = Met(spell, (3, 0), (3, 1));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(1, 0, 0), me.Cell);
        Assert.True(near.Health < 100 && far.Health < 100);
    }

    [Theory]
    [InlineData(1, 2, 1, 3, 3)]
    [InlineData(2, 1, 3, 1, 1)]
    public void An_approach_can_end_on_the_same_cell_facing_either_way(int x, int y, int a, int b, int facing)
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.DirectedRectangle, AreaSize = [0, 3] };
        var spell = Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6, MovementCost = 1 };
        var (fight, me, near, far) = Met(spell, (x, y), (a, b));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(1, 1, 0), me.Cell);
        Assert.Equal((0, 0, facing), (me.ActionPoints, me.MovementPoints, me.Direction));
        Assert.True(near.Health < 100 && far.Health < 100);
    }

    [Fact]
    public void A_ring_attack_stops_before_the_enemy_is_inside_its_blind_spot()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Ring, AreaSize = [2, 2] };
        var spell = Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6 };
        var (fight, me, near, _) = Met(spell, (3, 0), (7, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(1, 0, 0), me.Cell);
        Assert.Equal((0, 2, 95), (me.ActionPoints, me.MovementPoints, near.Health));
    }

    [Fact]
    public void An_approaching_burst_avoids_the_ally_on_the_shortest_route()
    {
        var hit = Does(EffectKind.FireDamage, EffectTargets.InArea | EffectTargets.NotCaster, 5)
            with { Area = AreaShape.Circle, AreaSize = [1] };
        var spell = Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6 };
        var (fight, me, near, ally) = Met(spell, (2, 0), (1, 1));
        ally.Team = me.Team;
        MonsterMind.Play(fight, me);
        Assert.True(near.Health < 100);
        Assert.Equal((100, 100), (ally.Health, me.Health));
    }

    [Fact]
    public void A_burst_around_the_caster_is_used_only_when_an_enemy_is_in_the_area()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var (fight, me, near, far) = Met(Shot with { Effects = [hit], MinRange = 0, MaxRange = 0, Cost = 6 }, (1, 0), (4, 0));
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 100), (near.Health, far.Health));
        near.Cell = new Cell(2, 0, 0);
        me.Rest();
        me.StartTurn();
        me.MovementPoints = 0;
        MonsterMind.Play(fight, me);
        Assert.Equal(6, me.ActionPoints);
        Assert.Equal(95, near.Health);
    }

    [Theory]
    [InlineData(EffectAction.Group)]
    [InlineData(EffectAction.GroupSomeByLot)]
    public void A_random_draw_condition_is_rolled_once_per_recipient(int action)
    {
        var rolls = new Rolls();
        var caster = new Challenger(-1, ActorKind.Monster, 1, 10, new Place(1, 0, 0, 0)) { Health = 100 };
        var first = caster with { Id = -2, Place = new Place(1, 1, 0, 0) };
        var second = first with { Id = -3, Place = new Place(1, 2, 0, 0) };
        var fight = new Fight(1, new Arena(caster.Place, null), [caster], [first, second], new HandClock(), _ => Task.CompletedTask) { Lots = rolls };
        for (int i = 0; i < 3; i++)
            fight.Fighters[i].Cell = new Cell(i, 0, 0);
        var draw = Does(action, Enemy, 1, 1, 1, 1);
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with
        {
            Area = AreaShape.Cross, AreaSize = [1], Criterion = "GetRandomNumber(17) = 0",
        };
        new SpellRun(fight, Spell(draw) with { Inside = _ => [hit] }).Go(fight.Fighters[0], fight.Fighters[1].Cell);
        Assert.Equal(2, rolls.Count);
        Assert.True(fight.Fighters[1].Health < 100);
        Assert.Equal(100, fight.Fighters[2].Health);
    }

    [Fact]
    public void A_drawn_listener_checks_its_condition_when_it_triggers()
    {
        var draw = Does(EffectAction.GroupSomeByLot, EffectTargets.Caster, 1);
        var delayed = RoundEncounterTests.Listen(FightEvent.TurnStart) with
        {
            Action = EffectAction.ArmorGain, Values = [new(5, 0)], Criterion = "GetCharacInPct(\"HP\", \"caster\") < 90",
        };
        var spell = Spell(draw) with { Inside = _ => [delayed] };
        var (fight, me, _, _) = Met(spell, (1, 0), (3, 0));
        new SpellRun(fight, spell).Go(me, me.Cell);
        Assert.Contains(me.Lasting, item => item.Effect == delayed);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal(0, me.Armor);
        me.Hurt(20);
        fight.Raise(FightEvent.TurnStart, me);
        Assert.Equal(5, me.Armor);
    }

    [Fact]
    public void An_excluded_blow_does_not_dilute_the_estimate_of_a_random_attack()
    {
        var draw = Does(EffectAction.GroupSomeByLot, Enemy, 1);
        var hit = Does(EffectKind.FireDamage, Enemy, 8);
        Assert.Equal(8, FightSpells.PowerOf(draw, 10, _ => [hit, hit with { Criterion = "GetLevel() > 10" }]));
    }

    [Fact]
    public void A_random_cast_requirement_is_checked_once_when_attacking()
    {
        var rolls = new Rolls();
        var spell = Shot with { Criterion = "GetRandomNumber(17) = 0" };
        var caster = new Challenger(-1, ActorKind.Monster, 1, 10, new Place(1, 0, 0, 0)) { Health = 100, ActionPoints = 6, Spells = [spell] };
        var target = caster with { Id = -2, Place = new Place(1, 1, 0, 0), Health = 1 };
        var fight = new Fight(1, new Arena(caster.Place, null), [caster], [target], new HandClock(), _ => Task.CompletedTask) { Lots = rolls };
        MonsterMind.Play(fight, fight.Fighters[0]);
        Assert.False(fight.Fighters[1].Alive);
        Assert.Equal(1, rolls.Count);
    }

    [Fact]
    public void A_cast_condition_is_not_rolled_again_after_the_spell_is_chosen()
    {
        var rolls = new Rolls();
        var spell = Shot with { Others = [("GetRandomNumber(17) > 0", Shot with { Cost = 7 })] };
        var caster = new Challenger(-1, ActorKind.Monster, 1, 10, new Place(1, 0, 0, 0)) { Health = 100, ActionPoints = 6, Spells = [spell] };
        var target = caster with { Id = -2, Place = new Place(1, 1, 0, 0), Health = 1 };
        var fight = new Fight(1, new Arena(caster.Place, null), [caster], [target], new HandClock(), _ => Task.CompletedTask) { Lots = rolls };
        MonsterMind.Play(fight, fight.Fighters[0]);
        Assert.False(fight.Fighters[1].Alive);
        Assert.Equal(1, rolls.Count);
    }
}
