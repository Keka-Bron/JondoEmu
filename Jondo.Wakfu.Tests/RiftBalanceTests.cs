using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class RiftBalanceTests
{
    [Theory]
    [InlineData(4, false, 0, 0)]
    [InlineData(3, false, 1, 2)]
    [InlineData(2, false, 2, 3)]
    [InlineData(1, false, 3, 5)]
    [InlineData(4, true, 1, 2)]
    [InlineData(1, true, 4, 6)]
    public void The_missing_fighters_help_only_their_own_rift(int size, bool ultimate, int stacks, int movement)
    {
        var before = new Challenger(1, ActorKind.Player, 8, 40, new Place(1, 0, 0, 0))
            { Health = 500, ActionPoints = 7, MovementPoints = 3, Stat = _ => 5 };
        var after = FightHandler.RiftBonus(before, size, ultimate);
        Assert.Equal(500 + 240 * stacks, after.Health);
        Assert.Equal(7 + 3 * stacks, after.ActionPoints);
        Assert.Equal(3 + movement, after.MovementPoints);
        Assert.Equal(5 + 90 * stacks, after.Stat(FighterStat.ElementalResistance));
        Assert.Equal(5 + 30 * stacks, after.Stat(FighterStat.HealsPerformed));
        Assert.Equal(5 + 30 * stacks, after.Stat(FighterStat.DamageInflicted));
        Assert.Equal(5, after.Stat(FighterStat.Initiative));
        Assert.Equal(500, before.Health);
        Assert.Equal(5, before.Stat(FighterStat.ElementalResistance));
    }

    [Theory]
    [InlineData(1, false, 100)]
    [InlineData(15, false, 220)]
    [InlineData(38, false, 404)]
    [InlineData(100, false, 900)]
    [InlineData(15, true, 370)]
    public void The_final_wave_determines_the_whole_reward(int wave, bool ultimate, int rate) =>
        Assert.Equal(rate, Fight.RiftGain(wave, ultimate));

    [Theory]
    [InlineData(1, 0, 0, 0, 0)]
    [InlineData(15, 0, 0, 1, 50)]
    [InlineData(38, 2, 2, 2, 120)]
    [InlineData(47, 2, 3, 2, 150)]
    [InlineData(71, 3, 3, 2, 180)]
    [InlineData(85, 3, 3, 2, 220)]
    [InlineData(100, 3, 3, 3, 260)]
    public void Monster_checkpoints_preserve_the_base_build(int wave, int ap, int mp, int range, int resistance)
    {
        var before = new Challenger(-1, ActorKind.Monster, 8, 40, new Place(1, 0, 0, 0))
            { ActionPoints = 7, MovementPoints = 3, Stat = _ => 2 };
        var after = Challengers.AtWave(before, wave, false);
        Assert.Equal(7 + ap, after.ActionPoints);
        Assert.Equal(3 + mp, after.MovementPoints);
        Assert.Equal(2 + range, after.Stat(FighterStat.Range));
        Assert.Equal(2 + resistance, after.Stat(FighterStat.ElementalResistance));
        Assert.Equal(2, after.Stat(FighterStat.Initiative));
        Assert.Same(before, Challengers.AtWave(before, wave, true));
    }

    [Fact]
    public void Each_client_rift_supplies_a_full_wave_for_solo_and_full_parties()
    {
        if (MapTests.Client is not { } folder)
            return;
        var factory = Challengers.From(folder);
        var rifts = Rift.All(folder).Values;
        Assert.NotEmpty(rifts);
        long id = 0;
        foreach (var rift in rifts.Where(r => r.Monsters.Any(m => factory.KindOf(m) != null)))
            foreach (int size in new[] { 1, 4 })
            {
                var enemies = factory.Wave(rift, 1, size, rift.Level, new Place(rift.World, 0, 0, 0), () => --id);
                Assert.Equal(rift.Ultimate ? 2 : 4, enemies.Count);
                Assert.Equal(enemies.Count, enemies.Select(each => each.Id).Distinct().Count());
                Assert.All(enemies, enemy => Assert.Contains(enemy.Breed, rift.Monsters));
            }
    }

    [Theory]
    [InlineData(1, 2, false, 150)]
    [InlineData(2, 5, false, 262.5)]
    [InlineData(4, 6, false, 343.75)]
    [InlineData(2, 2, true, 150)]
    [InlineData(3, 3, false, 200)]
    [InlineData(5, 5, false, 310)]
    [InlineData(6, 6, false, 350)]
    public void Group_and_enemy_count_bonuses_combine_once(int size, int count, bool boss, double percent)
    {
        var enemy = new Monster(1, 1, 35, 35) { ExperienceFactor = 1 };
        var beaten = Enumerable.Repeat((enemy, 35), count).ToArray();
        long xp = FightRewards.GroupShare(beaten, Enumerable.Repeat(35, size).ToArray(), boss);
        Assert.Equal((long)(enemy.ExperienceAt(35) * percent / 100), xp);
    }

    [Fact]
    public void A_character_below_one_third_of_the_highest_level_does_not_inflate_the_bonus()
    {
        var enemy = new Monster(1, 1, 30, 30) { ExperienceFactor = 1 };
        var pair = new[] { (enemy, 30), (enemy, 30) };
        Assert.Equal(enemy.ExperienceAt(30), FightRewards.GroupShare(pair, [90, 29], false));
        Assert.Equal(enemy.ExperienceAt(30) * 3 / 2, FightRewards.GroupShare(pair, [90, 30], false));
        Assert.Equal(0, FightRewards.GroupShare(pair, [], false));
    }
}
