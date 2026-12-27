using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class GaugeFlowTests
{
    [Fact]
    public void The_health_floor_still_works_on_a_large_opponent()
    {
        var (fight, me, _, enemy) = Party();
        enemy.SetHealth(100_000_000, true);
        var floor = Does(EffectAction.LeastHealth, Enemy, 35, 1) with { Turns = new(1, 0) };
        new SpellRun(fight, Spell(floor)).Go(me, enemy.Cell);
        Assert.Equal(65_000_000, enemy.Hurt(100_000_000));
        fight.TakeAway(Assert.Single(enemy.Lasting));
        Assert.Equal(35_000_000, enemy.Hurt(100_000_000));
    }

    [Fact]
    public void A_percentage_can_set_health_and_bring_a_player_back()
    {
        var (fight, me, _, enemy) = Party();
        enemy.SetHealth(100_000_000, true);
        new SpellRun(fight, Spell(Does(EffectAction.SetHealth, Enemy, 60, 0, 1))).Go(me, enemy.Cell);
        Assert.Equal(60_000_000, enemy.Health);
        fight.Kill(me, enemy, Does(EffectAction.Kill, Enemy));
        new SpellRun(fight, Spell(Does(EffectAction.Raise, EffectTargets.Anybody, 40))).Go(me, enemy.Cell);
        Assert.Equal(40_000_000, enemy.Health);
    }

    [Fact]
    public void Health_copied_from_an_injured_fighter_keeps_both_amounts()
    {
        var (fight, me, _, enemy) = Party();
        me.SetHealth(100_000_000, true);
        me.Hurt(20_000_000);
        fight.CopyOnce(me, enemy, Does(EffectAction.CopyOnce, Enemy), FighterStat.Health, 50);
        Assert.Equal((40_000_000, 50_000_000), enemy.Gauge(FighterStat.Health));
        Assert.Equal(37_500_000, Blow.Share(75, 4, me, enemy));
        Assert.Equal(5_000_000, Blow.Share(50, 6, me, enemy));
    }

    [Theory]
    [InlineData(101, 50, 51, 50)]
    [InlineData(101, -50, -50, -50)]
    [InlineData(100_000_001, 75, 75_000_001, 75_000_000)]
    [InlineData(int.MaxValue, 200, int.MaxValue, int.MaxValue)]
    public void Rounded_and_truncated_shares_keep_their_own_rules(int basis, int share, int rounded, int truncated)
    {
        Assert.Equal(rounded, Blow.Percent(basis, share));
        Assert.Equal(truncated, Blow.TruncatedPercent(basis, share));
    }

    [Fact]
    public void Lowering_max_health_also_limits_current_health_and_player_armour()
    {
        var (fight, me, _, enemy) = Party();
        enemy.Armor = 50;
        new SpellRun(fight, Spell(Does(EffectAction.HealthLower, Enemy, 30))).Go(me, enemy.Cell);
        Assert.Equal((70, 70, 35), (enemy.Health, enemy.MostHealth, enemy.Armor));
        fight.TakeAway(Assert.Single(enemy.Lasting));
        Assert.Equal((70, 100, 35), (enemy.Health, enemy.MostHealth, enemy.Armor));
    }

    [Fact]
    public void A_heal_or_a_health_bonus_cannot_raise_a_fallen_player()
    {
        var (_, _, _, player) = Party();
        player.Fall();
        player.Give(FighterStat.Health, 40);
        Assert.Equal(0, player.Heal(25));
        Assert.False(player.Alive);
    }
}
