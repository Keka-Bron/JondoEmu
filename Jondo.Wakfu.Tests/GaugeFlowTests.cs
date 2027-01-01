using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class GaugeFlowTests
{
    [Theory]
    [InlineData(FighterStat.OuginakResource)]
    [InlineData(FighterStat.StasisPoints)]
    public void Instant_resource_changes_spend_only_available_points_and_leave_no_modifiers(FighterStat stat)
    {
        var (fight, me, _, _) = Party();
        void Change(int action, int amount, int percent = 0) =>
            new SpellRun(fight, Spell(Does(action, EffectTargets.Caster, amount, percent, (int)stat))).Go(me, me.Cell);
        Change(EffectAction.AnyGain, 7);
        Change(EffectAction.AnyLoss, 50, 1);
        Assert.Equal(4, me.Gauge(stat).Now);
        Change(EffectAction.AnyLoss, 12);
        Assert.Equal(0, me.Gauge(stat).Now);
        Change(EffectAction.AnyGain, 3);
        Assert.Equal(3, me.Stat(stat));
        Assert.Empty(me.Lasting);
    }

    [Fact]
    public void A_timed_resource_bonus_and_a_signed_resistance_still_use_modifiers()
    {
        var (fight, me, _, _) = Party();
        var bonus = Does(EffectAction.AnyGain, EffectTargets.Caster, 2, 0, (int)FighterStat.StasisPoints)
            with { Turns = new PerLevel(2, 0) };
        new SpellRun(fight, Spell(bonus)).Go(me, me.Cell);
        Assert.Equal(2, me.Stat(FighterStat.StasisPoints));
        fight.TakeAway(Assert.Single(me.Lasting));
        Assert.Equal(0, me.Stat(FighterStat.StasisPoints));
        new SpellRun(fight, Spell(Does(EffectAction.AnyLoss, EffectTargets.Caster, 8, 0,
            (int)FighterStat.FireResistance))).Go(me, me.Cell);
        Assert.Equal(-8, me.Stat(FighterStat.FireResistance));
    }

    [Theory]
    [InlineData(FighterStat.Health, 100)]
    [InlineData(FighterStat.ActionPoints, 6)]
    [InlineData(FighterStat.MovementPoints, 3)]
    [InlineData(FighterStat.WakfuPoints, 6)]
    public void A_maximum_change_only_clips_points_when_room_shrinks(FighterStat stat, int capacity)
    {
        var (fight, me, _, enemy) = Party();
        void Change(int action) => new SpellRun(fight, Spell(Does(action, Enemy, (int)stat, 2)
            with { Turns = new PerLevel(2, 0) })).Go(me, enemy.Cell);
        Change(EffectAction.MostGain);
        Assert.Equal((capacity, capacity + 2), enemy.Gauge(stat));
        fight.TakeAway(Assert.Single(enemy.Lasting));
        Assert.Equal((capacity, capacity), enemy.Gauge(stat));
        Change(EffectAction.MostLoss);
        Assert.Equal((capacity - 2, capacity - 2), enemy.Gauge(stat));
        fight.TakeAway(Assert.Single(enemy.Lasting));
        // Health is not cut in the client but kept underneath (fju.ad and fjL.gdl): it is there again with the room for it.
        Assert.Equal((stat == FighterStat.Health ? capacity : capacity - 2, capacity), enemy.Gauge(stat));
    }

    [Fact]
    public void A_health_limit_clips_armor_without_spending_extra_turn_points()
    {
        var (fight, me, _, enemy) = Party();
        enemy.SetArmor(100);
        enemy.ActionPoints += 2;
        enemy.MovementPoints += 2;
        new SpellRun(fight, Spell(Does(EffectAction.MostLoss, Enemy, (int)FighterStat.Health, 60)
            with { Turns = new PerLevel(2, 0) })).Go(me, enemy.Cell);
        Assert.Equal(40, enemy.Health);
        Assert.Equal(20, enemy.Armor);
        Assert.Equal((8, 5), (enemy.ActionPoints, enemy.MovementPoints));
    }

    [Fact]
    public void Setting_the_wakfu_limit_accounts_for_the_full_penalty_even_below_zero()
    {
        var (fight, me, _, enemy) = Party();
        new SpellRun(fight, Spell(Does(EffectAction.WakfuPointsLower, Enemy, 10, 0, 0)
            with { Turns = new PerLevel(2, 0) })).Go(me, enemy.Cell);
        Assert.Equal(0, enemy.MostWakfuPoints);
        enemy.SetWakfuPoints(3, most: true);
        Assert.Equal((3, 3), enemy.Gauge(FighterStat.WakfuPoints));
        fight.TakeAway(Assert.Single(enemy.Lasting));
        Assert.Equal((3, 13), enemy.Gauge(FighterStat.WakfuPoints));
    }

    [Theory]
    [InlineData(101, 75, 0, 0, 75)]
    [InlineData(100_000_001, 75, 0, 0, 75_000_000)]
    [InlineData(100_000_001, 75, 60_000_000, 0, 60_000_000)]
    [InlineData(100_000_001, -75, 0, -80_000_000, -75_000_000)]
    public void A_continuous_stat_copy_truncates_before_applying_its_limits(int amount, int percent, int most, int least, int expected)
    {
        var (_, me, _, _) = Party();
        me.SetStat(FighterStat.Dodge, amount);
        var copy = new StatCopy(me, FighterStat.Dodge, FighterStat.Lock, percent, most, least);
        Assert.Equal(expected, copy.Of(FighterStat.Lock));
        Assert.Equal(0, copy.Of(FighterStat.Dodge));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_permanent_mastery_change_survives_temporary_overrides(bool copied)
    {
        var (fight, me, _, enemy) = Party();
        const FighterStat stat = FighterStat.FireMastery;
        me.SetStat(stat, 30);
        void Apply(SpellEffect effect) => new SpellRun(fight, Spell(effect)).Go(me, me.Cell);
        Apply(Does(122, EffectTargets.Caster, 10) with { Turns = new PerLevel(4, 0) });
        Assert.Equal(40, me.Stat(stat));
        var temporary = Does(EffectAction.SetFireMastery, EffectTargets.Caster, 100) with { Turns = new PerLevel(3, 0) };
        Apply(temporary);
        Assert.Equal(100, me.Stat(stat));
        Apply(Does(EffectAction.SetFireMastery, EffectTargets.Caster, 80) with { Turns = new PerLevel(2, 0) });
        Assert.Equal(80, me.Stat(stat));
        if (copied)
        {
            enemy.SetStat(stat, 65);
            new SpellRun(fight, Spell(Does(EffectAction.CopyOnce, Enemy, (int)stat, 100))).Go(enemy, me.Cell);
        }
        else
            Apply(Does(EffectAction.SetFireMastery, EffectTargets.Caster, 65));
        Assert.Equal(80, me.Stat(stat));
        fight.TakeAway(me.Lasting.Last());
        Assert.Equal(100, me.Stat(stat));
        fight.TakeAway(me.Lasting.Last());
        Assert.Equal(65, me.Stat(stat));
        fight.TakeAway(Assert.Single(me.Lasting));
        Assert.Equal(55, me.Stat(stat));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Same_stat_copies_follow_a_different_fighter_in_either_direction(bool toTarget)
    {
        var (fight, me, _, enemy) = Party();
        const FighterStat stat = FighterStat.Dodge;
        var (source, holder) = toTarget ? (me, enemy) : (enemy, me);
        source.SetStat(stat, 40);
        holder.SetStat(stat, 10);
        var copy = Does(EffectAction.CopyStat, Enemy, (int)stat, (int)stat, toTarget ? 1 : 0, 50)
            with { Turns = new PerLevel(2, 0) };
        new SpellRun(fight, Spell(copy)).Go(me, enemy.Cell);
        Assert.Equal(30, holder.Stat(stat));
        source.SetStat(stat, 60);
        Assert.Equal(40, holder.Stat(stat));
        fight.TakeAway(Assert.Single(holder.Lasting));
        Assert.Equal(10, holder.Stat(stat));
    }

    [Fact]
    public void Independent_copies_can_read_the_same_source_but_not_themselves()
    {
        var (fight, me, _, enemy) = Party();
        const FighterStat stat = FighterStat.Dodge;
        me.SetStat(stat, 40);
        var copy = Does(EffectAction.CopyStat, Enemy, (int)stat, (int)stat, 1, 25) with { Turns = new PerLevel(2, 0) };
        new SpellRun(fight, Spell(copy with { Targets = EffectTargets.Caster })).Go(me, me.Cell);
        Assert.Single(me.Lasting);
        Assert.Equal(40, me.Stat(stat));
        new SpellRun(fight, Spell(copy, copy)).Go(me, enemy.Cell);
        Assert.Equal(20, enemy.Stat(stat));
        fight.TakeAway(enemy.Lasting.First());
        Assert.Equal(10, enemy.Stat(stat));
    }

    [Fact]
    public void Reciprocal_copies_skip_only_the_link_back_to_the_current_stat()
    {
        var (fight, me, _, enemy) = Party();
        me.SetStat(FighterStat.Dodge, 20);
        enemy.SetStat(FighterStat.Lock, 40);
        void Copy(Fighter caster, Fighter target, FighterStat from, FighterStat to)
        {
            var effect = Does(EffectAction.CopyStat, Enemy, (int)from, (int)to, 1, 50)
                with { Turns = new PerLevel(3, 0) };
            new SpellRun(fight, Spell(effect)).Go(caster, target.Cell);
        }
        Copy(me, enemy, FighterStat.Dodge, FighterStat.Lock);
        Copy(enemy, me, FighterStat.Lock, FighterStat.Dodge);
        Assert.Equal(40, me.Stat(FighterStat.Dodge));
        Assert.Equal(50, enemy.Stat(FighterStat.Lock));
        fight.TakeAway(Assert.Single(me.Lasting));
        Assert.Equal(20, me.Stat(FighterStat.Dodge));
        Assert.Equal(50, enemy.Stat(FighterStat.Lock));
    }

    [Fact]
    public void A_captive_uses_separate_rounded_shares_for_health_and_initiative()
    {
        var (fight, me, ally, _) = Party();
        using var store = new CharacterStore();
        var gobgob = store.Storage.Gobgobs.Of(1);
        gobgob.Add(18);
        me.Who = me.Who with { Gobgob = gobgob };
        var pet = ally.Who with { Health = 100_000_001, Initiative = 101, Stat = _ => 40_000_001 };
        var call = Does(EffectAction.SummonCaptive, EffectTargets.InArea);
        Assert.True(fight.SummonCaptive(me, call, (_, _) => pet, new Cell(1, 0, 0), 75, 50, 1));
        var summoned = fight.Fighters[^1];
        Assert.Equal((75_000_001, 51), (summoned.Health, summoned.Who.Initiative));
        Assert.Equal(30_000_001, summoned.Stat(FighterStat.FireResistance));
        Assert.Equal(20_000_001, summoned.Stat(FighterStat.Lock));
        Assert.Equal(40_000_001, summoned.Stat(FighterStat.Range));
    }

    [Fact]
    public void A_scaled_monster_keeps_positive_health_at_the_upper_limit()
    {
        var kind = new Monster(17, 1, 30, 30)
        {
            Characteristics = new Dictionary<FighterStat, PerLevel> { [FighterStat.Health] = new(200_000_000, 0) }
        };
        var monsters = new Dictionary<int, Monster> { [17] = kind };
        var book = new SpellBook("");
        var factory = new Challengers(book, new FightSpells(book, monsters), new Dictionary<int, Breed>(), null!, null!, monsters);
        var start = new Place(1, 0, 0, 0);
        var group = new MonsterGroup(-2, new MonsterArea(1, 0, 0, 1, 1, [17]), [new WorldMonster(-1, kind, 30, start)]);
        var run = new DungeonRun(new Dungeon(7, 30, 0, 1, 0, [17]), Stasis.Highest);
        Assert.Equal(200_000_000, Assert.Single(factory.Of(group, run)).Health);        // what stasis adds is in its state, within the fight, as what a wave does
        Assert.Equal(200_000_000, Assert.Single(factory.Of(group)).Health);
        var rift = new Rift(1, 1, 30, 1, [17]) { Ultimate = true };
        var pair = factory.Wave(rift, 2, 1, 30, start, () => -1);
        Assert.Equal(2, pair.Count);
        // What a wave adds is in its state, within the fight: RiftBalanceTests has the limit of that.
        Assert.All(pair, enemy => Assert.Equal(200_000_000, enemy.Health));
    }

    [Theory]
    [InlineData(53, 100, 0)]
    [InlineData(106, 50, 53)]
    [InlineData(107, 50, 54)]
    [InlineData(84, 75, 21)]
    [InlineData(420, 15, 357)]
    public void Armour_loss_removes_the_exact_integer_share(int armour, int percentage, int left)
    {
        var (fight, me, _, enemy) = Party();
        enemy.SetHealth(2_000, true);
        enemy.Armor = armour;
        var remove = Does(EffectAction.ArmorLoss, Enemy, percentage, 1);
        new SpellRun(fight, Spell(remove)).Go(me, enemy.Cell);
        Assert.Equal(left, enemy.Armor);
    }

    [Theory]
    [InlineData(90, 30, 0, 0, 116)]
    [InlineData(90, 0, 30, 0, 116)]
    [InlineData(90, 0, 0, 30, 116)]
    [InlineData(11, 5, 5, 5, 11)]
    [InlineData(90, -110, 0, 0, 0)]
    public void Armour_bonuses_truncate_at_each_step(int amount, int given, int mastery, int bonus, int expected)
    {
        var (_, me, _, enemy) = Party();
        enemy.SetHealth(2_000, true);
        me.SetStat(FighterStat.ArmorGiven, given);
        me.SetStat(FighterStat.FireMastery, mastery);
        var gift = Does(EffectAction.ArmorGift, Enemy, amount, 3, (int)Element.Fire);
        Assert.Equal(expected, Blow.Armor(me, enemy, gift, 1, amount, bonus));
    }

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
        fight.Kill(me, enemy, Does(EffectAction.KnockOut, Enemy));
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
        Assert.Equal((100, 100, 35), (enemy.Health, enemy.MostHealth, enemy.Armor)); // health comes back with the room, armour does not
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
