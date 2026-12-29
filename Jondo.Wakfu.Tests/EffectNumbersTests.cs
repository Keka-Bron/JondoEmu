using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using static Jondo.Wakfu.Tests.RoundEncounterTests;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What each number of an effect means, read in the client's own code.</summary>
public sealed class EffectNumbersTests
{
    private const int InState = 77;

    private static (Fighter Me, Fighter One, Fighter Other) Cast(FightSpell spell, (int, int) one, (int, int) other, Func<FighterStat, int>? stat = null,
        Action<Fighter, Fighter>? before = null, (int X, int Y)? at = null)
    {
        var (fight, me, first, second) = Met(spell, one, other, stat);
        before?.Invoke(me, first);
        Assert.True(fight.Cast(me, spell, at is { } cell ? new Cell(cell.X, cell.Y, 0) : first.Cell));
        return (me, first, second);
    }

    [Theory]
    [InlineData(1, 0.6f, 1, 1)]
    [InlineData(1, 0.6f, 4, 3)]
    [InlineData(10, -0.6f, 1, 10)]
    public void A_number_is_rounded_down_and_up_when_it_gets_less(float from, float step, int level, int comes) =>
        Assert.Equal(comes, new PerLevel(from, step).Rounded(level));

    [Theory]
    [InlineData(-1, 4, 0)]      // away from the caster
    [InlineData(0, 2, -2)]
    [InlineData(2, 1, 0)]       // to the caster, which stops it
    [InlineData(3, 2, 2)]
    [InlineData(4, 4, 0)]       // it looks at the caster, so backwards
    [InlineData(7, 4, 0)]
    public void A_push_goes_the_way_it_says(int way, int x, int y) =>
        Assert.Equal(new Cell(x, y, 0), Cast(Spell(Does(EffectAction.Push, Enemy, 2, 0, way)), (2, 0), (8, 8)).One.Cell);

    [Fact]
    public void Those_around_a_cell_are_pushed_away_from_it_and_not_from_the_caster()
    {
        SpellEffect gust = Does(EffectAction.Push, Enemy, 2, 0, 5) with { Area = AreaShape.Circle, AreaSize = [2] };
        var (_, one, other) = Cast(Spell(gust), (3, 1), (3, -1), at: (3, 0));
        Assert.Equal((new Cell(3, 3, 0), new Cell(3, -3, 0)), (one.Cell, other.Cell));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void Both_lose_a_point_when_one_is_pushed_into_the_other(int hurts, bool lose)
    {
        FightSpell spell = Spell(Does(EffectAction.Push, Enemy, 3, hurts));
        var (fight, me, one, other) = Met(spell, (2, 0), (4, 0));
        SpellEffect hears = Listen(FightEvent.Collision, moment: 3) with { Listens = TriggerListener.Target };
        new SpellRun(fight, Watch(hears, Does(EffectKind.FireDamage, EffectTargets.Caster, 1))).Stand(other);
        const int times = 20;                            // half a point goes by lot: one of so many takes it
        for (int time = 0; time < times; time++)
        {
            (one.Cell, other.Cell) = (new Cell(2, 0, 0), new Cell(4, 0, 0));
            new SpellRun(fight, spell).Go(me, one.Cell);
            Assert.Equal(new Cell(3, 0, 0), one.Cell);
        }

        Assert.Equal((lose, lose), (one.ActionPoints < 6, other.ActionPoints < 6));
        Assert.Equal(100 - times, other.Health);         // what waits for a collision hears of it either way
    }

    [Fact]
    public void Coming_closer_goes_so_many_cells_and_no_farther_than_the_target()
    {
        Assert.Equal(new Cell(2, 0, 0), Cast(Spell(Does(EffectAction.Approach, Enemy, 3)), (3, 0), (8, 8)).Me.Cell);
        Assert.Equal(new Cell(2, 0, 0), Cast(Spell(Does(EffectAction.Approach, Enemy, 2)), (6, 0), (8, 8)).Me.Cell);
        Assert.Equal(new Cell(5, 0, 0), Cast(Spell(Does(EffectAction.Approach, Enemy)), (6, 0), (8, 8)).Me.Cell);
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 16)]
    public void Without_the_state_it_counts_a_group_still_has_the_level_it_begins_with(bool inIt, int lost)
    {
        SpellEffect group = Does(EffectAction.GroupByState, Enemy, 0, 0, 1, 0, 0, 0, InState, 0, 2.5f, 4);
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy) with { Values = [new PerLevel(0, 1)] };
        FightSpell spell = Spell(group) with { Inside = each => each == group ? [blow] : [] };
        var one = Cast(spell, (2, 0), (8, 8), before: (me, first) =>
        {
            if (inIt)
                first.Lasting.Add(new Lasting(5, group, me, first, -1) { State = new SpellState(InState, 20), Level = 5 });
        }).One;
        Assert.Equal(lost, 100 - one.Health);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 50)]
    public void A_group_hands_on_its_level_only_when_it_says_so(bool says, int lost)
    {
        SpellEffect outer = Does(EffectAction.GroupByLevel, Enemy, 0, 0, 1, 0, 0, 0, 0, 500);
        SpellEffect inner = Does(EffectAction.Group, Enemy) with { Id = 2, Marks = says ? [(int)EffectMark.HandsOnLevel] : [] };
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy) with { Id = 3, Values = [new PerLevel(0, 1)] };
        FightSpell spell = Spell(outer) with { Inside = each => each.Id == 1 ? [inner] : each.Id == 2 ? [blow] : [] };
        Assert.Equal(lost, 100 - Cast(spell, (2, 0), (8, 8)).One.Health);
    }

    [Fact]
    public void Light_is_resisted_in_the_best_element_of_the_caster()
    {
        // The caster is best at earth, and nobody resists earth: what they do resist does not count, nor does what they lack.
        int Of(FighterStat stat) => stat switch { FighterStat.EarthMastery => 100, FighterStat.FireResistance => 300, FighterStat.WaterResistance => -300, _ => 0 };
        Assert.Equal(20, 100 - Cast(Spell(Does(1083, Enemy, 10)), (2, 0), (8, 8), Of).One.Health);
    }

    [Theory]
    [InlineData(true, 2, 13)]
    [InlineData(false, 2, 10)]
    [InlineData(true, 1, 10)]                            // one of no element
    public void From_behind_it_hurts_more_only_when_the_blow_says_so(bool says, int action, int lost)
    {
        int kind = action == 1 ? 1 : EffectKind.FireDamage;
        var one = Cast(Spell(Does(kind, Enemy, 10) with { ByFacing = says }), (2, 0), (8, 8), before: (_, first) => first.Direction = 1).One;
        Assert.Equal(lost, 100 - one.Health);
    }

    [Fact]
    public void Stolen_health_is_given_as_it_is_whatever_the_mastery()
    {
        SpellEffect heal = Does(EffectAction.LifeStealHeal, EffectTargets.Caster, 20);
        var me = Cast(Spell(heal), (2, 0), (8, 8), stat => stat is FighterStat.ElementalMastery or FighterStat.HealingMastery ? 500 : 0, (caster, _) => caster.SetHealth(10, false)).Me;
        Assert.Equal(30, me.Health);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void The_nearest_or_the_farthest_is_taken_first(int order, int hit)
    {
        SpellEffect group = Does(EffectAction.GroupOnTargets, Enemy, 1, 1, 0, order) with { Area = AreaShape.Circle, AreaSize = [4] };
        FightSpell spell = Spell(group) with { Inside = each => each == group ? [Does(EffectKind.FireDamage, Enemy, 10)] : [] };
        var (_, one, other) = Cast(spell, (2, 0), (4, 0));
        Assert.True((hit == 1 ? one : other).Health < 100);
        Assert.Equal(100, (hit == 1 ? other : one).Health);
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 7)]
    [InlineData(3, 1)]
    [InlineData(4, 3)]
    [InlineData(7, 5)]                                   // against the way the caster looks, which is 1
    [InlineData(10, 3)]                                  // and a quarter of a turn from it
    public void Somebody_is_turned_each_way_there_is(int how, int after)
    {
        int before = after == 1 ? 3 : 1;
        Assert.Equal(after, Cast(Spell(Does(EffectAction.Turn, Enemy, how)), (2, 0), (8, 8), before: (_, one) => one.Direction = before).One.Direction);
    }

    [Fact]
    public void Points_taken_make_it_harder_to_take_more()
    {
        const int forceOfWill = 5227;
        FightSpell spell = Spell(Does(EffectAction.MovementPointsLoss, Enemy, 2)) with { StateOf = id => new SpellState(id, 245) { Turns = new PerLevel(1, 0), Cumulative = true } };
        var one = Cast(spell, (2, 0), (8, 8)).One;
        Assert.Equal(2, one.MovementPoints);
        Assert.Equal(10, one.InState(forceOfWill)?.Level);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_gives_health_back_does_nothing_when_nothing_was_taken(bool healed)
    {
        SpellEffect both = Does(EffectAction.OneAfterAnother, Enemy, 100, 5), blow = Does(EffectKind.FireDamage, Enemy, 10);
        SpellEffect heal = Does(EffectAction.LifeStealHeal, EffectTargets.Caster, 1);
        FightSpell spell = Spell(both) with { Inside = each => each == both ? [healed ? blow : Does(EffectAction.MovementPointsLoss, Enemy, 0), heal] : [] };
        var me = Cast(spell, (2, 0), (8, 8), before: (caster, _) => caster.SetHealth(90, false)).Me;
        Assert.Equal(healed ? 100 : 90, me.Health);
    }

    [Fact]
    public void A_creature_has_the_place_in_the_turns_that_it_is_called_for()
    {
        var (fight, me, _, _) = Met(Spell(), (2, 0), (8, 8));
        int breed = 23;
        Fighter Call(Fighter caller, int after, SummonedAfter from) => fight.Summon(caller, Does(EffectAction.Summon, Enemy),
            me.Who with { Id = 0, Breed = ++breed }, new Cell(0, breed - 22, 0), me.Team, null, after, from)!;
        Fighter first = Call(me, 0, SummonedAfter.Start), last = Call(me, -1, SummonedAfter.Start);
        Assert.Equal([first, last], fight.Order);
        Fighter second = Call(first, 1, SummonedAfter.Caster), third = Call(first, 2, SummonedAfter.Caster);
        Assert.Equal([first, second, third, last], fight.Order);
        Fighter beforeAll = Call(first, 0, SummonedAfter.Start);
        Assert.Equal([beforeAll, first, second, third, last], fight.Order);
    }

    // The client keeps what there is no room for (fbd.fRq and fju.i): not hurt meanwhile, it is all there again, whatever the row says.
    [Theory]
    [InlineData(1, 1, 70, 100)]
    [InlineData(0, 1, 70, 100)]
    [InlineData(0, 0, 70, 100)]
    public void Health_there_is_less_room_for_comes_back_with_the_room(int back, int now, int then, int later)
    {
        FightSpell spell = Spell(Does(EffectAction.HealthLower, Enemy, 30, 0, back, now) with { Turns = new PerLevel(5, 0) });
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8));
        new SpellRun(fight, spell).Go(me, one.Cell);
        Assert.Equal((then, 70), (one.Health, one.MostHealth));
        fight.TakeAway(one.Lasting.Single(each => each.Effect.Action == EffectAction.HealthLower));
        Assert.Equal((later, 100), (one.Health, one.MostHealth));
    }

    [Fact]
    public void A_blow_between_two_amounts_is_one_of_them()
    {
        HashSet<int> seen = [];
        FightSpell spell = Spell(Does(637, Enemy, 5, 7) with { ByFacing = false });
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8));
        for (int time = 0; time < 60; time++)
        {
            one.SetHealth(100, false);
            new SpellRun(fight, spell).Go(me, one.Cell);
            seen.Add(100 - one.Health);
        }
        Assert.Equal([5, 6, 7], seen.Order());
    }

    [Fact]
    public void Two_masteries_change_over_and_back()
    {
        FightSpell spell = Spell(Does(EffectAction.Exchange, Enemy, (int)FighterStat.FireMastery, (int)FighterStat.AirMastery) with { Turns = new PerLevel(3, 0) });
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8), stat => stat switch { FighterStat.FireMastery => 40, FighterStat.AirMastery => 7, _ => 0 });
        new SpellRun(fight, spell).Go(me, one.Cell);
        Assert.Equal((7, 40), (one.Stat(FighterStat.FireMastery), one.Stat(FighterStat.AirMastery)));
        fight.TakeAway(one.Lasting.Single());
        Assert.Equal((40, 7), (one.Stat(FighterStat.FireMastery), one.Stat(FighterStat.AirMastery)));
    }

    [Fact]
    public void Somebody_has_more_health_by_what_the_caster_has()
    {
        var one = Cast(Spell(Does(EffectAction.HealthBoostByCaster, Enemy, 300, 1, 0) with { Turns = new PerLevel(-1, 0) }), (2, 0), (8, 8)).One;
        Assert.Equal((400, 400), (one.Health, one.MostHealth));
    }

    [Fact]
    public void A_group_goes_once_for_each_of_the_others_and_another_has_a_level_by_powers()
    {
        SpellEffect each = Does(EffectAction.GroupForEachAlly, Enemy), blow = Does(EffectKind.FireDamage, Enemy, 10);
        FightSpell spell = Spell(each) with { Inside = effect => effect == each ? [blow] : [] };
        var (fight, me, one, other) = Met(spell, (2, 0), (3, 0));
        new SpellRun(fight, spell).Go(one, me.Cell);
        Assert.Equal((90, 100), (me.Health, other.Health));

        SpellEffect powers = Does(EffectAction.GroupByPowers, Enemy, 1, 0.5f, 0.1f);     // 1 + 5 + 10 at level 10
        FightSpell curve = Spell(powers) with { Inside = effect => effect == powers ? [blow with { Values = [new PerLevel(0, 1)] }] : [] };
        Assert.Equal(16, 100 - Cast(curve, (2, 0), (8, 8)).One.Health);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 15)]
    public void A_state_does_what_goes_with_the_hit_that_put_it_on(bool critical, int lost)
    {
        SpellEffect put = Does(EffectAction.PutState, Enemy, InState, 1, -1) with { Critical = critical };
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy, 10) with { Id = 20 }, other = Does(EffectKind.FireDamage, Enemy, 15) with { Id = 21, Critical = true };
        FightSpell spell = Spell(put) with
        {
            StateOf = id => new SpellState(id, 1) { Effects = [20, 21] }, EffectOf = id => id == 20 ? blow : id == 21 ? other : null, CriticalEffects = [put],
        };
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8));
        new SpellRun(fight, spell, critical).Go(me, one.Cell);
        Assert.Equal(lost, 100 - one.Health);
    }

    [Fact]
    public void What_starts_later_waits_for_so_many_turns_of_who_does_it()
    {
        FightSpell spell = Spell(Does(EffectKind.FireDamage, Enemy, 10) with { ByFacing = false, Delay = new PerLevel(2, 0) });
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8));
        new SpellRun(fight, spell).Go(me, one.Cell);
        fight.StartDelayed(me);
        fight.StartDelayed(one);
        Assert.Equal(100, one.Health);
        fight.StartDelayed(me);
        Assert.Equal(90, one.Health);
        fight.StartDelayed(me);
        Assert.Equal(90, one.Health);                    // and only once
    }

    [Fact]
    public void One_takes_away_what_it_had_left_before_wherever_it_is()
    {
        const int dial = 4;
        SpellEffect clear = Does(EffectAction.ClearGround, EffectTargets.InArea | EffectTargets.OwnArea | EffectTargets.AreasToo, dial);
        SpellEffect anywhere = clear with { Targets = EffectTargets.OwnArea | EffectTargets.AreasToo };
        FightSpell spell = Spell(clear);
        var (fight, me, one, _) = Met(spell, (2, 0), (8, 8));
        var row = new GroundArea(dial, "BASIC") { Shape = AreaShape.Point };
        Zone Leave(Fighter who, int x) => fight.Leave(new SpellRun(fight, spell), Does(EffectAction.LeaveOnGround, EffectTargets.InArea), row, who, new Cell(x, 1, 0), 1, 0, null, null);
        Zone near = Leave(me, 4), far = Leave(me, 6), theirs = Leave(one, 5);
        new SpellRun(fight, spell).Go(me, near.Cell);
        Assert.Equal([far, theirs], fight.Zones);
        new SpellRun(fight, Spell(anywhere)).Go(me, one.Cell);
        Assert.Equal([theirs], fight.Zones);
    }

    [Fact]
    public void Before_a_fight_the_sheet_already_has_what_the_passives_change()
    {
        FightSpell passive = Spell(Does(EffectAction.HealthShare, EffectTargets.Caster, -30) with { Turns = new PerLevel(-1, 0) }) with
        {
            Effects = [Does(EffectAction.HealthShare, EffectTargets.Caster, -30), Does(EffectAction.MovementPointsBoost, EffectTargets.Caster, 1, 1, 0),
                Does(EffectAction.WakfuPointsLower, EffectTargets.Caster, 2), Does(EffectAction.MovementPointsBoost, EffectTargets.Caster, 5, 1, 0) with { Criterion = "False" }],
        };
        var who = new Challenger(1, ActorKind.Player, 1, 10, new Jondo.Wakfu.Server.World.Place(1, 0, 0, 0))
            { Health = 200, ActionPoints = 6, MovementPoints = 3, WakfuPoints = 6, Passives = [passive] };
        var fight = new Fight(1, new Arena(who.Place, null), [who], [who with { Id = 2, Place = who.Place with { X = 5 }, Passives = [] }], new HandClock(), _ => Task.CompletedTask);
        FighterSheet sheet = fight.SheetOf(fight.Fighters[0]);
        Gauge Of(Characteristic what) => sheet.Gauges.Single(gauge => gauge.What == what);
        Assert.Equal(new Gauge(Characteristic.Health, 140, 200) { More = -30 }, Of(Characteristic.Health));   // the client works out the 140
        Assert.Equal((4, 4), (Of(Characteristic.MovementPoints).Now, Of(Characteristic.MovementPoints).Most));
        Assert.Equal((4, 4), (Of(Characteristic.WakfuPoints).Now, Of(Characteristic.WakfuPoints).Most));
        Assert.Equal((6, 6), (Of(Characteristic.ActionPoints).Now, Of(Characteristic.ActionPoints).Most));
    }

    [Fact]
    public void A_group_that_goes_by_cells_leaves_the_rest_to_everybody_who_meets_the_condition()
    {
        if (MapTests.Client is not { } client)
            return;
        // The first blow of the Carbine: it marks whoever it hits, and those marked are hurt wherever they are.
        FightSpell carbine = new FightSpells(new SpellBook(client), Monster.All(client)).Of([6475], 200)[0];
        var (fight, me, one, other) = Met(carbine, (2, 0), (8, 8));
        one.SetHealth(5000, most: true);
        new SpellRun(fight, carbine).Go(me, one.Cell);
        Assert.Equal((84, 0), (5000 - one.Health, 100 - other.Health));
        Assert.Null(one.InState(3656));
    }
}
