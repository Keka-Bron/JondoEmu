using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What happens to the fighters themselves: carried, raised, of the other side, with somebody else's spells.</summary>
public sealed class FighterTests
{
    private const EffectTargets Anybody = EffectTargets.InArea;

    [Fact]
    public void A_fresh_sheet_only_has_properties_that_still_apply()
    {
        var (_, me, _, _) = TacticsTests.Party();
        me.Who = me.Who with { Properties = [FightProperty.Rooted, FightProperty.Stabilized] };
        me.Lose(FightProperty.Rooted);
        for (int id = 1; id <= 2; id++)
            me.Lasting.Add(new Lasting(id, Does(EffectAction.Property, Anybody), me, me, 2) { Value = FightProperty.CannotCast });
        var before = me.Sheet(1, 527);
        Assert.Equal([FightProperty.Stabilized, FightProperty.CannotCast], before.Properties);
        me.Lose(FightProperty.CannotCast);
        Assert.Contains(FightProperty.CannotCast, me.Sheet(1, 527).Properties);
        me.Lose(FightProperty.CannotCast);
        Assert.Equal([FightProperty.Stabilized], me.Sheet(1, 527).Properties);
        Assert.Contains(FightProperty.CannotCast, before.Properties);
    }

    [Theory]
    [InlineData(true, 50)]
    [InlineData(false, 13)]
    public void A_fresh_sheet_only_shows_remaining_armor(bool player, int maximum)
    {
        var (_, monster, _, rival) = TacticsTests.Party();
        Fighter target = player ? rival : monster;
        target.Armor = 20;
        target.Hurt(7);
        Gauge armor = Assert.Single(target.Sheet(1, 527).Gauges, gauge => gauge.What == Characteristic.Armor);
        Assert.Equal((13, maximum), (armor.Now, armor.Most));
        target.Hurt(13);
        Assert.DoesNotContain(target.Sheet(1, 527).Gauges, gauge => gauge.What == Characteristic.Armor);
    }

    [Fact]
    public void A_fresh_sheet_reports_current_caps_even_after_spending_points()
    {
        var (_, me, _, _) = TacticsTests.Party();
        me.SetPoints(true, 9, true);
        me.SetPoints(false, 5, true);
        me.SetWakfuPoints(3, true);
        me.SetPoints(true, 2, false);
        me.SetPoints(false, 1, false);
        me.SetWakfuPoints(0, false);
        var sheet = me.Sheet(1, 527);
        (int Now, int Most) Read(Characteristic stat)
        {
            Gauge gauge = sheet.Gauges.Single(each => each.What == stat);
            return (gauge.Now, gauge.Most);
        }
        Assert.Equal((2, 9), Read(Characteristic.ActionPoints));
        Assert.Equal((1, 5), Read(Characteristic.MovementPoints));
        Assert.Equal((0, 3), Read(Characteristic.WakfuPoints));
    }

    [Fact]
    public void Whoever_is_taken_up_goes_along_and_can_be_thrown()
    {
        FightSpell takes = Spell(Does(EffectAction.Carry, Anybody)), throws = Spell(Does(EffectAction.Throw, Anybody)) with { Uid = 2, Id = 2 };
        var (fight, me, one, other) = Met(takes, (1, 0), (4, 0));
        fight.Cast(me, takes, one.Cell);
        Assert.Equal((one, me, me.Cell), (me.Carries, one.CarriedBy, one.Cell));
        Assert.Same(me, fight.StandingAt(me.Cell));
        Assert.True(fight.Walk(me, [me.Cell, new Cell(0, 1, 0)]));
        Assert.Equal(new Cell(0, 1, 0), one.Cell);

        fight.Cast(me, throws, other.Cell);                                          // there is somebody there
        Assert.Same(one, me.Carries);
        fight.Cast(me, throws, new Cell(3, 1, 0));
        Assert.Equal((null, null, new Cell(3, 1, 0)), (me.Carries, one.CarriedBy, one.Cell));
        Assert.Equal(new Cell(0, 1, 0), me.Cell);
    }

    [Fact]
    public void Somebody_of_the_other_side_is_back_when_it_ends()
    {
        SpellEffect turns = Does(EffectAction.ChangeSide, Enemy, 1) with { Turns = new PerLevel(1, 0) };
        FightSpell spell = Spell(turns);
        var (fight, me, one, _) = Met(spell, (1, 0), (4, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(0, one.Team);
        fight.TakeAway(one.Lasting.Single());
        Assert.Equal(1, one.Team);
    }

    [Fact]
    public void Only_a_player_can_be_raised()
    {
        FightSpell kills = Spell(Does(EffectAction.KnockOut, Anybody)), raises = Spell(Does(EffectAction.Raise, Anybody, 30)) with { Uid = 2, Id = 2 };
        var (fight, me, one, other) = Met(kills, (1, 0), (4, 0), kind: ActorKind.Player);
        fight.Cast(me, kills, one.Cell);
        Assert.False(one.Alive);
        fight.Cast(me, raises, one.Cell);
        Assert.Equal(30, one.Health);

        (fight, me, one, other) = Met(kills, (1, 0), (4, 0));
        fight.Cast(me, kills, one.Cell);
        fight.Cast(me, raises, one.Cell);
        Assert.False(one.Alive);
        Assert.True(other.Alive);
    }

    [Fact]
    public void An_aura_goes_with_who_has_it()
    {
        SpellEffect gift = Does(EffectAction.MovementPointsBoost, Anybody, 2) with { Turns = new PerLevel(-1, 0) };
        const int turnStart = 10000, comesIn = 10001, goesOut = 10002, putUnder = 10006;
        var aura = new GroundArea(5, "AURA")
        {
            Shape = AreaShape.Circle, Size = [1], Times = -1, SetOffBy = [turnStart, comesIn, putUnder], UndoneBy = [goesOut], Effects = [9],
        };
        FightSpell spell = Spell(Does(EffectAction.AuraOn, Anybody, 5) with { Turns = new PerLevel(3, 0) }) with { AreaOf = _ => aura, EffectOf = _ => gift };
        var (fight, me, one, other) = Met(spell, (2, 0), (4, 0));
        fight.Cast(me, spell, me.Cell);
        Assert.Equal((5, 3), (me.MostMovementPoints, one.MostMovementPoints));
        me.MovementPoints = 9;
        fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]);                                // it comes over the first one
        Assert.Equal((5, 5, 3), (me.MostMovementPoints, one.MostMovementPoints, other.MostMovementPoints));
        Assert.Equal(5, one.Sheet(1, 527).Gauges.Single(each => each.What == Characteristic.MovementPoints).Most);
        fight.Walk(me, [me.Cell, new Cell(0, 0, 0)]);
        Assert.Equal(3, one.Sheet(1, 527).Gauges.Single(each => each.What == Characteristic.MovementPoints).Most);
        Assert.Equal(3, one.MostMovementPoints);
        fight.TakeAway(me.Lasting.Single(each => each.Zone is not null));
        Assert.Equal(3, me.MostMovementPoints);
        Assert.Empty(fight.Zones);
    }

    [Theory]
    [InlineData(1, 1, 2)]                                                             // in front of it: three, the odd one of movement
    [InlineData(3, 1, 1)]                                                             // at its side
    [InlineData(5, 0, 1)]                                                             // behind it
    public void Going_away_from_an_enemy_costs_points(int looks, int action, int movement)
    {
        var (fight, me, one, _) = Met(Spell(Does(EffectAction.Kill, Anybody)), (1, 0), (9, 0));
        one.Direction = (Fight.Towards(one.Cell, me.Cell) + looks - 1) % 8;
        int level = me.Who.Level, lost = (int)Math.Floor(4 * Math.Min(0.5 + level / 200.0, 1)) - (looks - 1) / 2;
        (int Action, int Movement) loss = fight.LossAt(me, me.Cell);
        Assert.Equal(Math.Max(0, lost), loss.Action + loss.Movement);
        Assert.InRange(loss.Movement - loss.Action, 0, 1);
        Assert.True(loss.Action <= action && loss.Movement <= movement);
        Assert.Equal((0, 0), fight.LossAt(me, new Cell(5, 5, 0)));

        (int before, int steps) = (me.ActionPoints, me.MovementPoints);
        Assert.True(fight.Walk(me, [me.Cell, new Cell(0, 1, 0)]));
        Assert.Equal((before - loss.Action, steps - 1 - loss.Movement), (me.ActionPoints, me.MovementPoints));
    }

    [Fact]
    public void Whoever_is_in_the_way_is_not_seen_through()
    {
        FightSpell kills = Spell(Does(EffectAction.Kill, Anybody)) with { NeedsSight = true };
        var (fight, me, one, other) = Met(kills, (1, 0), (3, 0));
        Assert.False(fight.CanCast(me, kills, me.Cell, other.Cell));
        Assert.True(fight.CanCast(me, kills, me.Cell, one.Cell));
        Assert.True(fight.CanCast(me, kills with { NeedsSight = false }, me.Cell, other.Cell));
        fight.Cast(me, kills, one.Cell);
        Assert.True(fight.CanCast(me, kills, me.Cell, other.Cell));
    }

    [Fact]
    public void The_ground_is_in_the_way_when_it_is_high()
    {
        Ground low = new(0, 0, false, 0, 0, 0), wall = new(12, 12, false, -1, 0, 0), bridge = new(12, 2, false, 0, 0, 0);
        bool Sees(params Ground[] between) => new Sight((x, _) => x == 2 ? between : [low], (_, _) => false).IsClear(new Cell(0, 0, 0), new Cell(4, 0, 0));
        Assert.True(Sees(low));
        Assert.False(Sees(wall));
        Assert.True(Sees(low, bridge));                                              // under it
        Assert.True(Sees(wall with { SeenThrough = true }));
        Assert.False(Sees(wall with { Hollow = true }));                             // one goes through it, but does not see through it
        Assert.False(Sees());
    }

    [Fact]
    public void One_looks_over_what_is_low_though_nobody_can_step_on_it()
    {
        if (MapTests.Client is not { } client)
            return;
        var arena = new Arena(new Jondo.Wakfu.Server.World.Place(527, -96, -80, 0), new Jondo.Wakfu.Server.World.WorldMaps(client));
        Assert.Null(arena.At(-95, -80));
        Assert.Empty(arena.FloorsOf(-95, -80));
        Assert.True(new Sight(arena.SeenAt, (_, _) => false).IsClear(arena.At(-96, -80)!.Value, arena.At(-94, -80)!.Value));
    }

    [Fact]
    public void Nobody_goes_through_a_wall()
    {
        var wall = new GroundArea(5, "WALL") { Shape = AreaShape.Point, Times = -1 };
        FightSpell spell = Spell(Does(EffectAction.LeaveThing, Anybody, 5) with { Turns = new PerLevel(1, 0) }) with { AreaOf = _ => wall };
        var (fight, me, _, _) = Met(spell, (2, 0), (4, 0));
        fight.Cast(me, spell, new Cell(1, 0, 0));
        Assert.False(fight.IsFree(new Cell(1, 0, 0)));
        Assert.False(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
    }

    [Fact]
    public void A_spell_can_be_lent_and_a_characteristic_copied()
    {
        FightSpell lent = Spell(Does(EffectKind.FireDamage, Enemy, 10)) with { Id = 77, Uid = 3 };
        FightSpell gives = Spell(Does(EffectAction.LendSpell, Anybody, 2, -1, 77, -1) with { Turns = new PerLevel(1, 0) }) with { SpellOf = (id, _) => id == 77 ? lent : null };
        var (fight, me, one, _) = Met(gives, (1, 0), (4, 0), stat => stat == FighterStat.Dodge ? 40 : 0);
        fight.Cast(me, gives, me.Cell);
        Assert.Contains(me.Castable, spell => spell.Uid == 77);

        FightSpell copies = Spell(Does(EffectAction.CopyStat, Anybody, (int)FighterStat.Dodge, (int)FighterStat.Lock, 0, 50) with { Turns = new PerLevel(-1, 0) });
        fight.Cast(me, copies, me.Cell);
        Assert.Equal((20, 40, 0), (me.Stat(FighterStat.Lock), me.Stat(FighterStat.Dodge), one.Stat(FighterStat.Lock)));
    }

    [Fact]
    public void What_was_paid_says_how_much_comes_of_it()
    {
        SpellEffect heals = Does(EffectAction.NeutralHeal, Anybody) with { Id = 3, Values = [new PerLevel(0, 5)] };
        const int listAfter = 3, forSpell = 2234;
        SpellEffect waits = Does(EffectAction.GroupByCost, Anybody, 0, 0, 1, 0, 1, 0, 1, 0, 1) with
        {
            Id = 2, Turns = new PerLevel(-1, 0), Triggers = [.. Enumerable.Range(0, 7).Select(list => (IReadOnlyList<int>)(list == listAfter ? [forSpell] : []))],
        };
        FightSpell spell = Spell(waits) with { Inside = effect => effect.Id == 2 ? [heals] : [] };
        var (fight, me, _, _) = Met(spell, (2, 0), (4, 0));
        me.Hurt(50);
        fight.Cast(me, spell, me.Cell);
        Assert.Equal(50, me.Health);                                                 // it was paid before
        fight.Cast(me, spell, me.Cell);
        Assert.Equal(60, me.Health);                                                 // two points, five for each
    }

    [Fact]
    public void A_share_of_health_comes_and_goes()
    {
        FightSpell spell = Spell(Does(EffectAction.HealthShare, Anybody, 40, 1, 0) with { Turns = new PerLevel(1, 0) });
        var (fight, me, _, _) = Met(spell, (2, 0), (4, 0));
        fight.Cast(me, spell, me.Cell);
        Assert.Equal((140, 140), (me.Health, me.MostHealth));
        fight.TakeAway(me.Lasting.Single());
        Assert.Equal((100, 100), (me.Health, me.MostHealth));
    }

    /// <summary>The client adds the share cut to the whole (fju.aYl): 7839 with 30 in 100 less are 5488, and not 5487.</summary>
    [Theory]
    [InlineData(3, -30, 73)]
    [InlineData(4, 15, 119)]
    public void A_share_of_health_is_cut_as_in_the_client(int more, int share, int most)
    {
        FightSpell spell = Spell(Does(EffectAction.HealthShare, Anybody, share, 1, 1) with { Turns = new PerLevel(1, 0) });
        var (fight, me, _, _) = Met(spell, (2, 0), (4, 0));
        fight.Cast(me, Spell(Does(EffectAction.HealthBoost, Anybody, more, 1, 0) with { Turns = new PerLevel(1, 0) }), me.Cell);
        fight.Cast(me, spell, me.Cell);
        Assert.Equal(most, me.MostHealth);
    }

    /// <summary>
    /// Blood Transfer of the Sacrier: once its room for health goes, the client keeps what there was over it, and takes the blows from there.
    /// Cut at once by the server, the client showed more health than there was for the rest of the fight.
    /// </summary>
    [Fact]
    public void Health_over_the_most_there_is_goes_with_the_blows_or_with_a_cure()
    {
        FightSpell spell = Spell(Does(EffectAction.HealthShare, Anybody, 40, 1, 0) with { Turns = new PerLevel(1, 0) });
        var (fight, me, _, _) = Met(spell, (2, 0), (4, 0));
        fight.Cast(me, spell, me.Cell);
        fight.TakeAway(me.Lasting.Single());
        Assert.Equal((100, 40), (me.Health, me.HealthBeyond));
        me.Hurt(30);
        Assert.Equal((100, 10), (me.Health, me.HealthBeyond));
        me.Hurt(30);
        Assert.Equal((80, 0), (me.Health, me.HealthBeyond));
        me.Heal(50);
        Assert.Equal((100, 0), (me.Health, me.HealthBeyond));
        me.Hurt(100);
        Assert.False(me.Alive);
    }

    [Fact]
    public void Portals_take_whoever_walks_and_what_is_cast()
    {
        var gate = new GroundArea(5, "GATE") { Shape = AreaShape.Point, Times = -1 };
        FightSpell opens = Spell(Does(EffectAction.LeaveThing, Anybody, 5)) with { AreaOf = _ => gate };
        FightSpell blow = Spell(Does(EffectKind.FireDamage, Enemy, 10)) with { Uid = 2, Id = 2, Cost = 1, MaxRange = 2 };
        var (fight, me, one, _) = Met(opens, (6, 0), (9, 1));
        Assert.False(fight.CanCast(me, blow, me.Cell, one.Cell));
        fight.Cast(me, opens, new Cell(1, 0, 0));
        fight.Cast(me, opens, new Cell(5, 0, 0));
        Assert.True(fight.Cast(me, blow, one.Cell));
        Assert.Equal(90, one.Health);

        Assert.True(fight.Walk(me, [me.Cell, new Cell(1, 0, 0)]));
        Assert.True(fight.Walk(me, [me.Cell, new Cell(5, 0, 0)]));
        Assert.Equal((new Cell(5, 0, 0), 1), (me.Cell, me.MovementPoints));
        Assert.False(fight.Walk(me, [me.Cell, new Cell(3, 0, 0)]));                  // there is none there
    }
}
