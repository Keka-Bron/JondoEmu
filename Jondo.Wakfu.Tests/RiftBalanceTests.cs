using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class RiftBalanceTests
{
    private static readonly Place Here = new(1, 0, 0, 0);

    /// <summary>A fight against one, who is in a state of the client from the beginning, as the ones of a rift are.</summary>
    private static (Fighter Who, List<Fighter> All) Standing(string folder, int state, int level, bool ofPlayers, int health = 500)
    {
        var spells = new FightSpells(new SpellBook(folder));
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 8, 40, Here) { Health = health, ActionPoints = 7, MovementPoints = 3, Stat = _ => 5 };
        var fight = new Fight(7, new Arena(Here, null), [Who(1)], [Who(-1)], new HandClock(), _ => Task.CompletedTask);
        Fighter who = fight.Fighters.First(each => each.Team == (ofPlayers ? 0 : 1));
        new SpellRun(fight, spells.Being(state, level)).Stand(who);
        return (who, [.. fight.Fighters]);
    }

    [Theory]
    [InlineData(4, false, 0, 0)]
    [InlineData(3, false, 1, 2)]
    [InlineData(2, false, 2, 3)]
    [InlineData(1, false, 3, 5)]
    [InlineData(4, true, 1, 2)]
    [InlineData(1, true, 4, 6)]
    public void The_missing_fighters_help_only_their_own_rift(int size, bool ultimate, int stacks, int movement)
    {
        Assert.Equal(stacks, FightHandler.HelpInRift(size, ultimate));
        if (stacks == 0 || MapTests.Client is not { } folder)
            return;
        Fighter after = Standing(folder, Rift.PartyState, stacks, ofPlayers: true).Who;
        Assert.Equal(500 + 240 * stacks, after.MostHealth);
        Assert.Equal(after.MostHealth, after.Health);
        Assert.Equal(7 + 3 * stacks, after.MostActionPoints);
        Assert.Equal(3 + movement, after.MostMovementPoints);
        Assert.Equal(5 + 90 * stacks, after.Stat(FighterStat.ElementalResistance));
        Assert.Equal(5 + 30 * stacks, after.Stat(FighterStat.HealsPerformed));
        Assert.Equal(5 + 30 * stacks, after.Stat(FighterStat.DamageInflicted));
        Assert.Equal(5, after.Stat(FighterStat.Initiative));
        Assert.True(after.InState(Rift.PartyState) is { Shown: true });    // the sheet of each lists it
    }

    /// <summary>
    /// A wave of the rift of Astrub gave at 245 as much as four monsters of 245, for some with a twentieth of their health. In every rift they are worth what they are in
    /// a group of the level of the rift, or of their own, however high the players are; and no more than they are raised to when these are lower.
    /// </summary>
    [Fact]
    public void A_wave_is_worth_no_more_than_a_group_of_the_same_monsters_at_their_own_level()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        foreach (Rift rift in Rift.All(folder).Values)
        {
            Monster[] wave = [.. rift.Monsters.Where(kinds.ContainsKey).Select(kind => kinds[kind])];
            int Own(Monster kind) => Math.Max(kind.MaxLevel, rift.Level);
            foreach (int level in new[] { 1, rift.Level, 120, 245 })
            {
                var fight = new Fight(7, new Arena(Here, null), [new Challenger(1, ActorKind.Player, 8, level, Here) { Health = 500 }],
                    [.. wave.Select((kind, at) => new Challenger(-1 - at, ActorKind.Monster, kind.Id, Math.Max(level, rift.Level), Here) { Health = 1 })], new HandClock(), _ => Task.CompletedTask)
                    { RiftBattle = rift, NextWave = _ => [] };
                var fallen = fight.Fighters.Where(each => each.Team == 1).ToList();
                fallen.ForEach(each => each.Fall());
                var beaten = new FightRewards(new FightResult(fight, [], []) { Fallen = fallen }).Beaten(kinds.GetValueOrDefault);
                Assert.Equal(wave.Length, beaten.Count);
                long given = FightRewards.Share(beaten, 1), group = FightRewards.Share([.. wave.Select(kind => (kind, Own(kind)))], 1);
                Assert.True(given <= group, $"rift {rift.Id} at {level}: {given} for a group of {group}");
                if (level == 245)
                    Assert.Equal(group, given);
            }
        }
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
    [InlineData(1, 100, 0, 0, 0, 0)]
    [InlineData(15, 198, 0, 0, 1, 50)]
    [InlineData(38, 608, 2, 2, 2, 120)]
    [InlineData(47, 943, 2, 3, 2, 150)]
    [InlineData(71, 3020, 3, 3, 2, 180)]
    [InlineData(85, 5857, 3, 3, 2, 220)]
    [InlineData(100, 11595, 4, 4, 3, 260)]
    public void The_state_of_the_wave_makes_its_monsters_stronger(int wave, int health, int ap, int mp, int range, int resistance)
    {
        if (MapTests.Client is not { } folder)
            return;
        Fighter after = Standing(folder, Rift.WaveState, wave, ofPlayers: false).Who;
        Assert.InRange(after.MostHealth, 5 * health - 60, 5 * health + 60);
        Assert.Equal(7 + ap, after.MostActionPoints);
        Assert.Equal(3 + mp, after.MostMovementPoints);
        Assert.Equal(5 + range, after.Stat(FighterStat.Range));
        Assert.Equal(5 + resistance, after.Stat(FighterStat.ElementalResistance));
        Assert.Equal(5, after.Stat(FighterStat.Initiative));
        Assert.True(after.InState(Rift.WaveState) is { Shown: true, Level: var level } && level == wave);
    }

    [Fact]
    public void A_monster_of_a_late_wave_keeps_positive_health_at_the_upper_limit()
    {
        if (MapTests.Client is not { } folder)
            return;
        Fighter after = Standing(folder, Rift.WaveState, 100, ofPlayers: false, health: 200_000_000).Who;
        Assert.Equal((int.MaxValue, int.MaxValue), (after.MostHealth, after.Health));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(15, false)]
    [InlineData(15, true)]
    public void What_the_state_of_the_loot_says_is_what_is_given(int wave, bool ultimate)
    {
        if (MapTests.Client is not { } folder)
            return;
        const FighterStat experience = (FighterStat)115, loot = (FighterStat)116;
        Fighter player = Standing(folder, new Rift(1, 1, 21, 0, []) { Ultimate = ultimate }.LootState, wave, ofPlayers: true).Who;
        Assert.Equal(5 + Fight.RiftGain(wave, ultimate) - 100, player.Stat(loot));
        Assert.Equal(5 + Fight.RiftGain(wave, ultimate) - 100, player.Stat(experience));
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
    [InlineData(1, 2, 200)]
    [InlineData(1, 4, 400)]
    [InlineData(2, 5, 375)]
    [InlineData(4, 6, 412.5)]
    [InlineData(2, 2, 150)]
    [InlineData(3, 3, 200)]
    [InlineData(5, 5, 310)]
    [InlineData(6, 6, 350)]
    public void A_group_learns_more_and_all_the_enemies_count_whole(int size, int count, double percent)
    {
        var enemy = new Monster(1, 1, 35, 35) { ExperienceFactor = 1 };
        var beaten = Enumerable.Repeat((enemy, 35), count).ToArray();
        long xp = FightRewards.GroupShare(beaten, Enumerable.Repeat(35, size).ToArray());
        Assert.Equal((long)(enemy.ExperienceAt(35) * percent / 100), xp);
    }

    [Fact]
    public void A_character_below_one_third_of_the_highest_level_does_not_inflate_the_bonus()
    {
        var enemy = new Monster(1, 1, 30, 30) { ExperienceFactor = 1 };
        var pair = new[] { (enemy, 30), (enemy, 30) };
        Assert.Equal(enemy.ExperienceAt(30), FightRewards.GroupShare(pair, [90, 29]));
        Assert.Equal(enemy.ExperienceAt(30) * 3 / 2, FightRewards.GroupShare(pair, [90, 30]));
        Assert.Equal(0, FightRewards.GroupShare(pair, []));
    }
}
