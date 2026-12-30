using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What the monsters of the rifts leave behind them: it is all in the state of the wave, in the client's own rows.</summary>
public sealed class RiftGlobeTests
{
    private const int Life = 1574, UltimateLife = 1575, Power = 1576, Armor = 1577, Health = 1578, UltimateArmor = 1579, UltimateHealth = 1580;
    private const int Boss = 43;                             // the property of the world that the rows ask for
    private static readonly Place Here = new(1, 0, 0, 0);
    private static readonly Lazy<FightSpells> Spells = new(() => new FightSpells(new SpellBook(MapTests.Client!)));

    private static (Fight Fight, Fighter Me, Fighter Friend, Fighter Dead, Fighter Left) Met(bool boss, int seed, int level = 50)
    {
        FightSpells spells = Spells.Value;
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 1, level, Here) { Health = 1000, ActionPoints = 100, MovementPoints = 4 };
        Challenger Foe(int id) => Who(id) with { WorldProperties = boss ? [Boss] : [], Passives = [spells.Being(Rift.WaveState, 1)] };
        var fight = new Fight(7, new Arena(Here, null), [Who(1), Who(2)], [Foe(-1), Foe(-2)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(seed) };
        Fighter[] all = [.. fight.Fighters];
        (all[0].Cell, all[1].Cell, all[2].Cell, all[3].Cell) = (new(0, 0, 0), new(-3, 0, 0), new(2, 0, 0), new(6, 0, 0));
        foreach (Fighter foe in all[2..])
            new SpellRun(fight, foe.Who.Passives[0]).Stand(foe);
        return (fight, all[0], all[1], all[2], all[3]);
    }

    private static void Slay(Fight fight, Fighter killer, Fighter dead)
    {
        FightSpell blow = Spell(Does(EffectKind.FireDamage, Enemy, 100000));
        fight.Cast(killer, blow, dead.Cell);
        Assert.False(dead.Alive);
    }

    [Fact]
    public void Each_monster_of_a_rift_leaves_one_globe_where_it_falls()
    {
        if (MapTests.Client is null)
            return;
        HashSet<int> seen = [];
        for (int seed = 0; seed < 60; seed++)
        {
            var (fight, me, _, dead, _) = Met(boss: false, seed);
            Slay(fight, me, dead);
            Zone globe = Assert.Single(fight.Zones);
            Assert.Equal(dead.Cell, globe.Cell);
            Assert.Equal(me, globe.Caster);
            seen.Add(globe.Row.Id);
        }

        Assert.Equal([Life, Power, Armor, Health], seen.Order());
    }

    [Fact]
    public void Each_boss_of_an_ultimate_rift_leaves_the_three_ultimate_globes()
    {
        if (MapTests.Client is null)
            return;
        for (int seed = 0; seed < 20; seed++)
        {
            var (fight, me, _, dead, _) = Met(boss: true, seed);
            Slay(fight, me, dead);
            Assert.Equal([UltimateLife, UltimateArmor, UltimateHealth], fight.Zones.Select(each => each.Row.Id).Order());
            Assert.Equal(dead.Cell, fight.Zones.Single(each => each.Row.Id == UltimateLife).Cell);
            Assert.Equal(3, fight.Zones.Select(each => each.Cell).Distinct().Count());
            Assert.All(fight.Zones, each => Assert.InRange(Arena.Distance(each.Cell, dead.Cell), 0, 2));
        }
    }

    /// <summary>One fight in which the globe on the ground is a certain one.</summary>
    private static (Fight Fight, Fighter Me, Fighter Friend, Fighter Left, Zone Globe) With(int globe, int level = 50)
    {
        for (int seed = 0; ; seed++)
        {
            Assert.True(seed < 200, "no such globe");
            var (fight, me, friend, dead, left) = Met(globe is UltimateLife or UltimateArmor or UltimateHealth, seed, level);
            Slay(fight, me, dead);
            if (fight.Zones.FirstOrDefault(each => each.Row.Id == globe) is not { } found)
                continue;
            foreach (Zone other in fight.Zones.Where(each => each != found).ToList())
                fight.Clear(other);
            return (fight, me, friend, left, found);
        }
    }

    private static void StepOn(Fight fight, Fighter who, Zone globe)
    {
        who.Cell = new Cell(globe.Cell.X, globe.Cell.Y + 1, 0);
        fight.Walk(who, [who.Cell, globe.Cell]);
    }

    [Theory]
    [InlineData(Life, 200, 0)]
    [InlineData(UltimateLife, 750, 0)]
    [InlineData(Armor, 0, 312)]                               // 2.5 for each level of the globe, which has 2.5 for each of whoever gave the last blow
    [InlineData(UltimateArmor, 0, 150)]
    public void Whoever_of_the_players_picks_a_globe_up_has_what_it_gives(int kind, int healed, int armor)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, friend, _, globe) = With(kind);
        friend.Hurt(900, throughArmor: true);
        StepOn(fight, friend, globe);
        Assert.Equal((100 + healed, armor), (friend.Health, friend.Armor));
        Assert.Empty(fight.Zones);
    }

    [Theory]
    [InlineData(Health, 100)]                                // by the thousand: 10 % and 30 %
    [InlineData(UltimateHealth, 300)]
    public void The_globe_of_health_takes_resistance_to_heals_away(int kind, int less)
    {
        if (MapTests.Client is null)
            return;
        var (fight, _, friend, _, globe) = With(kind);
        int before = friend.Stat(FighterStat.HealingResistance);
        StepOn(fight, friend, globe);
        Assert.Equal(before - less, friend.Stat(FighterStat.HealingResistance));
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void The_globe_of_power_hurts_the_enemies_around_whoever_picks_it_up()
    {
        if (MapTests.Client is null)
            return;
        var (fight, me, friend, left, globe) = With(Power);
        left.Cell = new Cell(globe.Cell.X + 2, globe.Cell.Y, 0);
        me.Cell = new Cell(globe.Cell.X - 1, globe.Cell.Y, 0);
        int before = left.Health, mine = me.Health, own = friend.Health;
        StepOn(fight, friend, globe);
        Assert.InRange(before - left.Health, 1, 200);
        Assert.Equal((mine, own), (me.Health, friend.Health));
        Assert.Empty(fight.Zones);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void They_go_as_the_next_turn_of_whoever_gave_the_last_blow_starts(bool boss)
    {
        if (MapTests.Client is null)
            return;
        var (fight, me, _, dead, _) = Met(boss, seed: 1);
        Slay(fight, me, dead);
        Lasting[] left = [.. me.Lasting.Where(each => each.Zone is not null)];
        Assert.Equal((boss ? 3 : 1, fight.Zones.Count), (left.Length, left.Length));
        // One start of a turn of its own, and nobody else's: that of the round after the one in which the fight stands.
        Assert.All(left, each => Assert.Equal((me, 1, false, 2), (each.Clock, each.Turns, each.EndsWithTurn, each.Until ?? 0)));
        left.ToList().ForEach(fight.TakeAway);
        Assert.Empty(fight.Zones);
    }

    [Fact]
    public void A_monster_cannot_pick_one_up_and_a_summon_can()
    {
        if (MapTests.Client is null)
            return;
        var (fight, me, _, left, globe) = With(Life);
        StepOn(fight, left, globe);
        Assert.Single(fight.Zones);
        left.Cell = new Cell(6, 0, 0);
        Fighter summon = fight.Summon(me, Does(EffectAction.Summon, EffectTargets.InArea, 1), me.Who with { Kind = ActorKind.Monster, Breed = 18 }, new Cell(5, 5, 0), me.Team, null)!;
        summon.Hurt(900, throughArmor: true);
        StepOn(fight, summon, globe);
        Assert.Equal(300, summon.Health);
        Assert.Empty(fight.Zones);
    }
}
