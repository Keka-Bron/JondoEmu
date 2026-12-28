using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

/// <summary>The actions of the effects that the server did nothing with.</summary>
public sealed class ActionAuditTests
{
    /// <summary>A block of the Foggernaut (Earthy Assistance) takes the blows of those beside it, for as much as it has health.</summary>
    [Fact]
    public void A_block_of_the_Foggernaut_takes_the_blows_of_the_allies_beside_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int block = 3792, itsAura = 344975;
        var book = new SpellBook(folder);
        var spells = new FightSpells(book, Monster.All(folder));
        var (fight, me, ally, enemy) = Party();
        (ally.Cell, enemy.Cell) = (new Cell(1, 1, 0), new Cell(3, 1, 0));
        Challenger kind = spells.With(Spell()).SummonOf(block, 10)! with { Health = 30, Passives = [], Stat = _ => 0 };
        Fighter stands = fight.Summon(me, Does(EffectAction.Summon, EffectTargets.InArea), kind, new Cell(1, 0, 0), me.Team, null)!;
        new SpellRun(fight, spells.With(Spell(book.Effect(itsAura)!))).Go(me, stands.Cell);
        Assert.Equal(stands, fight.Zones.Single().Caster);                 // it is its own, and not of the Foggernaut
        FightSpell blow = Spell(Does(EffectKind.FireDamage, Enemy, 20) with { Marks = [(int)EffectMark.CannotBeBlocked] });
        new SpellRun(fight, blow).Go(enemy, ally.Cell);
        Assert.Equal((100, 100), (ally.Health, me.Health));
        int left = stands.Health;
        Assert.InRange(left, 1, 29);
        new SpellRun(fight, blow).Go(enemy, ally.Cell);                    // what is more than it has goes on
        Assert.False(stands.Alive);
        Assert.Equal(100 - (30 - left - left), ally.Health);
    }

    [Theory]
    [InlineData(75, 0, 85, 95)]
    [InlineData(75, 4, 96, 84)]
    [InlineData(100, -1, 80, 100)]
    public void A_share_of_a_blow_falls_on_somebody_else(int percent, int most, int guard, int hit)
    {
        var (fight, me, ally, enemy) = Party();
        SpellEffect shares = Does(EffectAction.Group, EffectTargets.InArea) with
        {
            Id = 50, Turns = new PerLevel(-1, 0), Listens = TriggerListener.Target, HitsWhenSetOff = TriggerRole.Other, CastsWhenSetOff = TriggerRole.OutsideCaster,
            Times = new PerLevel(-1, 0), Triggers = [[], [FightEvent.Damage], [], [], [], [], []],
        };
        new SpellRun(fight, Spell(shares) with { Inside = each => each.Id == 50 ? [Does(EffectAction.TakesShare, EffectTargets.Anybody, percent, most) with { Id = 51 }] : [] }).Go(me, ally.Cell);
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 20))).Go(enemy, ally.Cell);
        Assert.Equal((guard, hit), (me.Health, ally.Health));
    }

    /// <summary>What Luminous Arrow does to something on the ground, which is seen through while it lasts.</summary>
    [Fact]
    public void Something_on_the_ground_can_be_seen_through_for_a_while()
    {
        var (fight, me, _, enemy) = Party();
        var row = new GroundArea(9, "WALL") { Shape = AreaShape.Point, Times = -1 };
        new SpellRun(fight, Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 9)) with { AreaOf = _ => row }).Go(me, new Cell(1, 0, 0));
        Assert.False(fight.Sees(me.Cell, enemy.Cell));
        SpellEffect clear = Does(EffectAction.AreaProperty, EffectTargets.EffectArea | EffectTargets.InArea, 10) with { Turns = new PerLevel(1, 0) };
        new SpellRun(fight, Spell(clear)).Go(me, new Cell(1, 0, 0));
        Assert.True(fight.Sees(me.Cell, enemy.Cell));
        fight.TakeAway(Assert.Single(fight.Zones.Single().Body.Lasting));
        Assert.False(fight.Sees(me.Cell, enemy.Cell));
    }

    [Fact]
    public void One_thing_on_the_ground_takes_the_place_of_another()
    {
        var (fight, me, ally, _) = Party();
        FightSpell On(SpellEffect effect) => Spell(effect) with { AreaOf = id => new GroundArea(id, "GLYPH") { Shape = AreaShape.Point, Times = -1 } };
        new SpellRun(fight, On(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 12))).Go(ally, new Cell(1, 0, 0));
        SpellEffect replaces = Does(EffectAction.ReplaceThing, EffectTargets.EffectArea | EffectTargets.InArea, 13, 14);
        new SpellRun(fight, On(replaces)).Go(me, new Cell(1, 0, 0));
        Assert.Equal(12, fight.Zones.Single().Row.Id);                     // not that one
        new SpellRun(fight, On(replaces with { Values = [new(12, 0), new(14, 0)] })).Go(me, new Cell(1, 0, 0));
        Assert.Equal((14, ally, new Cell(1, 0, 0)), (fight.Zones.Single().Row.Id, fight.Zones.Single().Caster, fight.Zones.Single().Cell));
    }

    [Fact]
    public void Somebody_can_be_left_without_its_passive_spells_and_be_played_by_the_server()
    {
        var (fight, me, _, enemy) = Party();
        SpellEffect gift = Does(EffectAction.AnyGain, EffectTargets.Caster, 30, 0, (int)FighterStat.Lock) with { Id = 80, Turns = new PerLevel(-1, 0) };
        FightSpell passive = Spell(gift) with { IsPassive = true };
        enemy.Who = enemy.Who with { Passives = [passive] };
        new SpellRun(fight, passive).Stand(enemy);
        new SpellRun(fight, Spell(gift with { Id = 81, Targets = Enemy })).Go(me, enemy.Cell);
        Assert.Equal(60, enemy.Stat(FighterStat.Lock));
        new SpellRun(fight, Spell(Does(EffectAction.NoPassives, Enemy))).Go(me, enemy.Cell);
        Assert.Equal(30, enemy.Stat(FighterStat.Lock));

        Assert.Null(enemy.ActsAlone);
        new SpellRun(fight, Spell(Does(EffectAction.TakesControl, Enemy) with { Turns = new PerLevel(1, 0) })).Go(me, enemy.Cell);
        Assert.True(enemy.ActsAlone);
    }

    [Fact]
    public void A_characteristic_goes_up_one_for_each_so_many_of_another()
    {
        var (fight, me, _, _) = Party();
        me.SetStat(FighterStat.Lock, 95);
        SpellEffect copies = Does(EffectAction.CopyStatBySteps, EffectTargets.Caster, (int)FighterStat.Lock, (int)FighterStat.Dodge, 1, 10, 7);
        new SpellRun(fight, Spell(copies)).Go(me, me.Cell);
        Assert.Equal(7, me.Stat(FighterStat.Dodge));
        me.SetStat(FighterStat.Lock, 45);
        Assert.Equal(4, me.Stat(FighterStat.Dodge));
    }

    /// <summary>Clock Skew turns each spell a quarter of a turn before it is cast.</summary>
    [Fact]
    public void A_spell_can_be_turned_aside_before_it_goes()
    {
        var (fight, me, ally, enemy) = Party();
        (ally.Cell, enemy.Cell) = (new Cell(0, 2, 0), new Cell(2, 0, 0));
        SpellEffect skew = Does(EffectAction.Group, EffectTargets.Caster) with
        {
            Id = 50, Turns = new PerLevel(-1, 0), Listens = TriggerListener.Caster, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.OutsideTarget,
            Times = new PerLevel(-1, 0), Triggers = [[], [], [], [], [], [FightEvent.BeforeCast], []],
        };
        SpellEffect turns = Does(EffectAction.GroupInSymmetry, EffectTargets.InArea, 0, 0) with { Id = 51 }, aims = Does(EffectAction.AimElsewhere, EffectTargets.InArea) with { Id = 52 };
        new SpellRun(fight, Spell(skew) with { Inside = each => each.Id == 50 ? [turns] : each.Id == 51 ? [aims] : [] }).Go(me, me.Cell);
        fight.CastChecked(me, Spell(Does(EffectKind.FireDamage, EffectTargets.Anybody, 20)), enemy.Cell);
        Assert.Equal((100, 78), (enemy.Health, ally.Health));    // it is hit from the side
    }

    [Fact]
    public void Action_points_can_be_movement_points_as_well()
    {
        var (fight, me, _, _) = Party();
        me.ActionPoints = me.MostActionPoints;
        (int action, int movement) = (me.MostActionPoints, me.MostMovementPoints);
        me.MovementPoints = movement;
        new SpellRun(fight, Spell(Does(EffectAction.ActionIsMovement, EffectTargets.Caster) with { Turns = new PerLevel(-1, 0) })).Go(me, me.Cell);
        Assert.Equal((movement + action, movement + action), (me.MovementPoints, me.MostMovementPoints));
        me.Pay(Spell() with { Cost = 2 });
        Assert.Equal((action - 2, movement + action - 2), (me.ActionPoints, me.MovementPoints));
        fight.TakeAway(me.Lasting.Single());
        Assert.Equal(movement, me.MostMovementPoints);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void Something_on_the_ground_can_outlast_the_state_that_left_it(int remains, int left)
    {
        var (fight, me, _, _) = Party();
        var state = new SpellState(700, 1) { Turns = new PerLevel(-1, 0), Effects = [60] };
        SpellEffect leaves = Does(EffectAction.LeaveOnGround, EffectTargets.InArea, 9, 1, remains) with { Id = 60, Turns = new PerLevel(-1, 0) };
        FightSpell spell = Spell(Does(EffectAction.PutState, EffectTargets.Caster, 700, 1, -1)) with
        {
            StateOf = _ => state, EffectOf = _ => leaves, AreaOf = _ => new GroundArea(9, "GLYPH") { Shape = AreaShape.Point, Times = -1 },
        };
        new SpellRun(fight, spell).Go(me, me.Cell);
        Assert.Single(fight.Zones);
        fight.TakeAway(me.InState(700)!);
        Assert.Equal(left, fight.Zones.Count);
    }

    /// <summary>The Hairy Hermit sets down what it carries where it says, whoever is there.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Who_is_thrown_can_land_on_a_cell_that_is_taken(int overAnything, bool lands)
    {
        var (fight, me, ally, enemy) = Party();
        ally.Cell = new Cell(1, 0, 0);
        Assert.True(fight.Carry(me, ally, Does(EffectAction.Carry, EffectTargets.InArea)));
        new SpellRun(fight, Spell(Does(EffectAction.Throw, EffectTargets.InArea, overAnything))).Go(me, enemy.Cell);
        Assert.Equal(lands, me.Carries is null);
        Assert.Equal(lands, ally.Cell == enemy.Cell);
    }
}
