using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Which rewards and dungeon objectives belong to the fight that just ended.</summary>
internal sealed class FightRewards(FightResult result)
{
    // Keep the order of the actual opposing monsters. A summon, a player or
    // a duplicate notification cannot add a kill or move the boss to last.
    internal IReadOnlyList<Fighter> Defeated { get; } = [.. result.Fallen.Where(each =>
        each.Team == 1 && each.Who.Kind == ActorKind.Monster && each.Summoner is null && !each.Gone && !each.Alive)
        .DistinctBy(each => each.Id)];

    internal bool BossFirst => result.DungeonBoss != 0 && Defeated.FirstOrDefault()?.Who.Breed == result.DungeonBoss;
    internal bool BossLast => result.DungeonBoss != 0 && Defeated.LastOrDefault()?.Who.Breed == result.DungeonBoss;

    internal IReadOnlyList<(Monster Kind, int Level)> Beaten(Func<int, Monster?> kindOf) =>
        result.Fight.Game is { Kitchen: > 0 } ? [] : result.Fight.NextWave is null
            ? [.. (result.Fight.Against?.Monsters ?? []).Select(monster => (monster.Kind, monster.Level)), .. Mimics(kindOf)]
            : [.. from fighter in Defeated
                  let kind = kindOf(fighter.Who.Breed)
                  where kind is not null
                  select (kind, result.Fight.RiftBattle?.WorthAt(kind, fighter.Who.Level) ?? fighter.Who.Level)];

    /// <summary>The mimics that were beaten before they got away, which were in nobody's group.</summary>
    private IEnumerable<(Monster Kind, int Level)> Mimics(Func<int, Monster?> kindOf) =>
        from fighter in result.Fallen.Where(each => each is { Team: 1, Gone: false, Alive: false, Summoner: not null, Who.Kind: ActorKind.Monster } && !result.Fight.GotAway(each)).DistinctBy(each => each.Id)
        let kind = kindOf(fighter.Who.Breed)
        where kind is { Family: Fight.MimicFamily }
        select (kind, fighter.Who.Level);

    // A character may still have a run while a different encounter is settled.
    internal DungeonRun? RunOf(DungeonRun? run) =>
        result.Fight.NextWave is null ? Fight.RunFor(result.Fight.Against, run) : null;

    internal DungeonRun? CompletedRoom(DungeonRun? run) =>
        RunOf(run) is { } here ? here with { Begun = true, Turns = here.Turns + result.Rounds } : null;

    internal DungeonRun? Ranked(IReadOnlyList<DungeonRun?> runs)
    {
        if (result.DungeonBoss == 0 || runs.Count == 0 || RunOf(runs[0]) is not { Competitive: true, Dungeon.HasStasis: true } first)
            return null;
        return runs.All(run => RunOf(run) is { Competitive: true, Unranked: false } here && here.Level == first.Level && here.Turns == first.Turns && here.Team.SequenceEqual(first.Team)) ? first : null;
    }

    internal static long Share(IReadOnlyList<(Monster Kind, int Level)> beaten, int players) =>
        players <= 0 ? 0 : beaten.Sum(monster => monster.Kind.ExperienceAt(monster.Level)) / players;

    internal static long GroupShare(IReadOnlyList<(Monster Kind, int Level)> beaten, int[] levels)
    {
        if (beaten.Count == 0 || levels.Length == 0)
            return 0;
        int highest = levels.Max();
        int eligible = levels.Count(level => 3 * level >= highest);
        int percent = eligible switch { 2 => 150, 3 => 200, 4 => 275, 5 => 310, >= 6 => 350, _ => 100 };
        decimal total = beaten.Sum(enemy => (decimal)enemy.Kind.ExperienceAt(enemy.Level));
        return (long)(total * percent / (100 * levels.Length));
    }

    /// <summary>
    /// The kamas that each level of a beaten monster is worth, and how many levels above it one still gets any. The client only says that there are some ("It's
    /// also possible to get kamas", of the end of a fight) and has the column for them. By the blog of its makers and by its players it is about one for each level,
    /// "split among surviving party members", and none for those far above the monsters. How far is ours: the measure the quests of the guilds have for it.
    /// Two sheets of the game, by players: larvae with six at level 20 gave 7 each, which is this, and neither stasis 6 nor the level of the run added anything; the
    /// Sandyoptera of 155 with their boss gave 290 or more each, about half as much again as this. One of them does not tell why, so it is left as it is.
    /// </summary>
    internal const int KamasPerLevel = 1, KamasReach = 35;

    /// <summary>The part of those kamas of somebody of a level, among all that are left standing.</summary>
    internal static long KamasOf(IReadOnlyList<(Monster Kind, int Level)> beaten, int level, int standing) =>
        standing <= 0 ? 0 : beaten.Where(monster => level - monster.Level <= KamasReach).Sum(monster => (long)Math.Max(0, monster.Level) * KamasPerLevel) / standing;

    // Potion bonuses add points to the dungeon rate, outside the wisdom and prospecting caps.
    internal static int LootRate(Fighter winner, DungeonRun? run, int rate) =>
        Math.Max(0, (run is null ? rate : Stasis.Gain(run.Level, run.Competitive)) + winner.Stat(FighterStat.FightLootBonus));

    internal static long Earned(long share, DungeonRun? run, bool standing, bool rift, int bonus = 0) =>
        standing || rift ? share * Math.Max(0, (run is null ? 100 : Stasis.Gain(run.Level, run.Competitive)) + bonus) / 100 : 0;
}
