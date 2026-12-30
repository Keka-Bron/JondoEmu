using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class RewardTests
{
    private static readonly Dungeon Dungeon = new(7, 30, 0, 1, 3, [17, 18]) { HasStasis = true };
    private static readonly DungeonRun Run = new(Dungeon, 4, Competitive: true) { Turns = 9 };

    [Fact]
    public void Potion_rates_are_per_fighter_and_add_to_competitive_stasis()
    {
        var (fight, me, ally, _) = TacticsTests.Party();
        var run = Run with { Level = 10 };
        var passive = SpellRunTests.Spell(
            SpellRunTests.Does(EffectAction.AnyGain, EffectTargets.Caster, 50, 0, 118) with { Id = 295732, Turns = new PerLevel(-1, 0) },
            SpellRunTests.Does(EffectAction.AnyGain, EffectTargets.Caster, 50, 0, 119) with { Id = 295735, Turns = new PerLevel(-1, 0) }) with { IsPassive = true };
        new SpellRun(fight, passive).Stand(me);
        Assert.Equal(150, FightRewards.LootRate(me, null, 100));
        Assert.Equal(760, FightRewards.LootRate(me, run, 100));
        Assert.Equal(710, FightRewards.LootRate(ally, run, 100));
        int bonus = me.Stat(FighterStat.FightExperienceBonus);
        Assert.Equal(150, FightRewards.Earned(100, null, true, false, bonus));
        Assert.Equal(760, FightRewards.Earned(100, run, true, false, bonus));
        Assert.Equal(0, FightRewards.Earned(100, run, false, false, bonus));
    }

    [Fact]
    public void Shop_potion_states_from_the_client_reach_battle_rewards()
    {
        if (MapTests.Client is not { } folder)
            return;
        var spells = new FightSpells(new SpellBook(folder));
        var (fight, me, ally, _) = TacticsTests.Party();
        new SpellRun(fight, spells.Being(6254, 1)).Stand(me);
        new SpellRun(fight, spells.Being(6255, 1)).Stand(ally);
        Assert.Equal(50, me.Stat(FighterStat.FightExperienceBonus));
        Assert.Equal(100, FightRewards.LootRate(me, null, 100));
        Assert.Equal(0, ally.Stat(FighterStat.FightExperienceBonus));
        Assert.Equal(150, FightRewards.LootRate(ally, null, 100));
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(79, 10)]
    [InlineData(80, 20)]
    [InlineData(119, 20)]
    [InlineData(120, 30)]
    [InlineData(245, 30)]
    public void Natural_wisdom_and_prospecting_use_the_effective_level(int level, int expected) =>
        Assert.Equal(expected, Challengers.NaturalBonus(level));

    [Fact]
    public void Stele_and_stasis_conditions_are_independent_and_quantities_are_preserved()
    {
        Monster boss = new(17, 1, 20, 20)
        {
            Drops = [new(10, 1, 4, 4), new(10, 1, 20, 20, 0, true), new(10, 1, 20, 20, 0, true),
                new(20, 1, 1, 1, 3), new(30, 1, 2, 2, 3, true)],
        };
        var active = Run with { Stele = new(8, [], [new(1, 10, 20, false), new(2, 30, 2, true)]) };
        Assert.Equal([(10, 4)], Loot.Of([boss], 0, new Random(1)));
        Assert.Equal([(10, 4), (20, 1)], Loot.Of([boss], 0, new Random(1), run: active, boss: 99));
        Assert.Equal([(10, 24)], Loot.Of([boss], 0, new Random(1), run: active with { Level = 2 }, boss: 17));
        Assert.Equal([(10, 24), (20, 1), (30, 2)], Loot.Of([boss], 0, new Random(1), run: active, boss: 17));
    }

    [Fact]
    public void Some_things_are_tried_so_many_times_among_all_the_winners()
    {
        Monster rich = new(17, 1, 20, 20) { Drops = [new(10, 1) { Tries = 100 }, new(20, 1) { Tries = 1 }, new(30, 1) { Tries = -1, Limit = 1 }, new(40, 1, 10, 10) { Tries = -1 }] };
        var (luck, shared) = (new Random(5), new SharedTries(3));
        Dictionary<int, int>[] all = [.. Enumerable.Range(0, 3).Select(_ => Loot.Of([rich, rich], 0, luck, shared: shared).ToDictionary(each => each.Item, each => each.Quantity))];
        Assert.Equal(200, all.Sum(each => each[10]));
        Assert.All(all, each => Assert.InRange(each[10], 40, 95));
        Assert.Equal(2, all.Sum(each => each.GetValueOrDefault(20)));
        Assert.All(all, each => Assert.Equal((1, 20), (each[30], each[40])));
    }

    [Fact]
    public void Outside_it_is_as_in_the_second_level_of_stasis()
    {
        Monster rare = new(17, 1, 20, 20) { Drops = [new(10, 1, Stasis: 2), new(20, 1, Stasis: 3)] };
        Assert.Equal([(10, 1)], Loot.Of([rare], 0, new Random(1)));
    }

    [Fact]
    public void Some_things_are_only_left_in_some_places()
    {
        MonsterDrop[] drops =
        [
            new(1, 1, Only: DropPlace.InDungeon), new(2, 1, Only: DropPlace.OutOfDungeons), new(3, 1, Only: DropPlace.OutOfRifts),
            new(4, 1, Only: DropPlace.InDungeon | DropPlace.Competitive), new(5, 1, Score: 1000), new(6, 1),
        ];
        int[] Left(DungeonRun? run, bool rift = false) => [.. Loot.Of([new Monster(17, 1, 20, 20) { Drops = drops }], 0, new Random(1), run: run, rift: rift).Select(each => each.Item)];
        Assert.Equal([2, 3, 6], Left(null));
        Assert.Equal([1, 3, 4, 6], Left(Run));
        Assert.Equal([1, 3, 6], Left(Run with { Competitive = false }));
        Assert.Equal([1, 6], Left(null, rift: true));
        if (MapTests.Client is not { } folder)
            return;
        MonsterDrop[] all = [.. Monster.All(folder).Values.SelectMany(kind => kind.Drops)];
        int Only(DropPlace place) => all.Count(drop => drop.Only.HasFlag(place));
        Assert.Equal((214, 177, 136, 162, 268), (Only(DropPlace.InDungeon), Only(DropPlace.OutOfDungeons), Only(DropPlace.OutOfRifts), Only(DropPlace.Competitive), all.Count(drop => drop.Score > 0)));
    }

    [Fact]
    public void The_noirespore_boss_has_distinct_token_and_stele_rows()
    {
        if (MapTests.Client is not { } folder)
            return;
        var kinds = Monster.All(folder);
        var boss = Dungeon.All(folder)[84].Monsters.Where(kinds.ContainsKey).Select(id => kinds[id]).MaxBy(kind => kind.MinLevel)!;
        Assert.Contains(boss.Drops, d => d.Item == 21006 && d.Fewest == 4 && !d.Stele);
        Assert.Contains(boss.Drops, d => d.Item == 21006 && d.Fewest == 20 && d.Stele);
        Assert.Contains(boss.Drops, d => d.Item == 31626 && d.Stasis == 3 && d.Stele && d.Rate == 0.005);
    }

    private static Fighter Fallen(long id, int breed, int team = 1, Fighter? owner = null)
    {
        var who = new Challenger(id, ActorKind.Monster, breed, 30, new Place(1, 0, 0, 0)) { Health = 10 };
        var monster = new Fighter(who, team, new Cell(1, 0, 0)) { Summoner = owner };
        monster.Fall();
        return monster;
    }

    private static FightRewards Reward(bool rift, int boss, params Fighter[] fallen)
    {
        var place = new Place(1, 0, 0, 0);
        var one = new Challenger(1, ActorKind.Player, 1, 30, place) { Health = 10 };
        var area = new MonsterArea(1, 0, 0, 1, 1, [17, 18]) { Dungeon = Dungeon.Id, Boss = boss };
        var fight = new Fight(1, new Arena(place, null), [one], [one with { Id = -1, Kind = ActorKind.Monster }],
            new HandClock(), _ => Task.CompletedTask)
        {
            Against = rift ? null : new MonsterGroup(-1, area, []),
            NextWave = rift ? _ => [] : null,
        };
        return new FightRewards(new FightResult(fight, [], []) { Fallen = fallen, Rounds = 3 });
    }

    [Fact]
    public void The_boss_objectives_ignore_summons_duplicates_and_friendly_losses()
    {
        var boss = Fallen(-1, 17);
        var add = Fallen(-2, 18);
        var summoned = Fallen(-3, 18, owner: boss);
        var friendly = Fallen(-4, 18, team: 0);
        var first = Reward(false, 17, friendly, boss, add, boss, summoned);
        Assert.True(first.BossFirst);
        Assert.False(first.BossLast);
        var last = Reward(false, 17, add, boss, summoned);
        Assert.False(last.BossFirst);
        Assert.True(last.BossLast);
    }

    [Fact]
    public void Rift_rewards_count_distinct_actual_defeats_with_known_breeds()
    {
        var boss = Fallen(-1, 17);
        var add = Fallen(-2, 17);
        var raised = Fallen(-3, 17);
        raised.Rise(1);
        var rift = Reward(true, 0, boss, boss, add, raised, Fallen(-4, 99), Fallen(-5, 17, owner: add));
        var known = new Monster(17, 1, 30, 30) { ExperienceFactor = 1 };
        var beaten = rift.Beaten(id => id == 17 ? known : null);
        Assert.Equal(2, beaten.Count);
        Assert.Equal(known.ExperienceAt(30), FightRewards.Share(beaten, 2));
        Assert.Equal(0, FightRewards.Share(beaten, 0));
        Assert.False(rift.BossFirst || rift.BossLast);
        Assert.Null(rift.RunOf(Run));
    }

    [Fact]
    public void An_unrelated_encounter_cannot_spend_or_progress_a_dungeon_run()
    {
        var room = Reward(false, 0);
        var away = Run with { Dungeon = Dungeon with { Id = 9 } };
        Assert.Null(room.RunOf(away));
        Assert.Null(room.CompletedRoom(away));
        Assert.Equal(100, FightRewards.Earned(100, room.RunOf(away), true, false));
        var completed = room.CompletedRoom(Run);
        Assert.True(completed!.Begun);
        Assert.Equal(12, completed.Turns);
        Assert.Equal(9, Run.Turns);
        Assert.Null(room.Ranked([completed]));
    }

    [Theory]
    [InlineData(true, false, 250)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 100)]
    public void Only_the_matching_run_scales_the_experience_share(bool alive, bool rift, int expected)
    {
        var rewards = Reward(rift, 0);
        Assert.Equal(expected, FightRewards.Earned(100, rewards.RunOf(Run), alive, rift));
    }

    [Fact]
    public void The_competitive_board_requires_a_consistent_boss_party()
    {
        var boss = Reward(false, 17);
        Assert.Same(Run, boss.Ranked([Run, Run]));
        Assert.Null(boss.Ranked([]));
        Assert.Null(boss.Ranked([Run, null]));
        Assert.Null(boss.Ranked([Run, Run with { Turns = 2 }]));
        Assert.Null(boss.Ranked([Run, Run with { Unranked = true }]));
        Assert.Null(boss.Ranked([Run, Run.Register([7, 9])]));
        Assert.Null(boss.Ranked([Run, Run with { Competitive = false }]));
        Assert.Null(boss.Ranked([Run, Run with { Level = 3 }]));
        Assert.Null(boss.Ranked([Run, Run with { Dungeon = Dungeon with { Id = 9 } }]));
    }

    [Fact]
    public void The_report_combines_the_amounts_actually_received_from_different_sources()
    {
        var loot = Loot.Report([(1, 3), (2, 0), (3, 2), (1, 4)]);
        Assert.Equal([(1, 7), (3, 2)], loot.ToArray());
    }
}
