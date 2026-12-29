using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Achievements;
using Stats = Jondo.Unity.Server.Managers.CharacterStatistics;

namespace Jondo.Unity.Server.Network;

/// <summary>A character's lifetime figures on its sheet: what <c>.statistics</c> and <c>.statistics records</c> say.</summary>
internal static partial class WebApi
{
    private const int RecordsShown = 10;

    /// <param name="economy">Whether to tell its kamas and its trade, which are its owner's business.</param>
    private static object Statistics(long id, bool economy)
    {
        // The minute being played is not written yet.
        if (SessionRegistry.FindByCharacter(id) is { } session) PlayTime.WriteNow(session.Id);
        return Statistics(Stats.Of(id), DatabaseManager.LoadAchievementCounters(id), economy);
    }

    internal static object Statistics(IReadOnlyDictionary<(string Kind, long Key), long> figures,
        IReadOnlyDictionary<(string Kind, long Key), long> counters, bool economy)
    {
        long One(string kind) => figures.GetValueOrDefault((kind, 0));
        long? Known(string kind) => One(kind) is > 0 and var value ? value : null;
        List<(long Key, long Value)> Best(string kind, int most) => figures.Where(f => f.Key.Kind == kind)
            .OrderByDescending(f => f.Value).ThenBy(f => f.Key.Key).Take(most).Select(f => (f.Key.Key, f.Value)).ToList();
        object? Monster(IEnumerable<(long Key, long Value)> best)
            => best.Select(m => new { id = m.Key, name = Stats.MonsterName(m.Key), count = m.Value }).FirstOrDefault();

        var beaten = CommandHandler.MonstersBeaten(counters);
        var weapons = Best(Stats.WeaponHit, RecordsShown);
        var templates = Templates(weapons.Select(w => (int)w.Key));
        return new
        {
            createdAt = Known(Stats.CreatedAt) is { } made ? DateTimeOffset.FromUnixTimeSeconds(made) : (DateTimeOffset?)null,
            secondsPlayed = One(Stats.SecondsPlayed), secondsInFight = One(Stats.SecondsInFight), longestFight = One(Stats.LongestFight),
            fights = Enum.GetValues<Stats.FightKind>().Select(kind => new
            {
                kind, won = figures.GetValueOrDefault((Stats.Wins, (long)kind)), lost = figures.GetValueOrDefault((Stats.Losses, (long)kind)),
                abandoned = figures.GetValueOrDefault((Stats.Abandons, (long)kind)),
            }).Where(f => f.won + f.lost + f.abandoned > 0),
            streak = One(Stats.Streak), bestStreak = One(Stats.BestStreak),
            knockOuts = One(Stats.KnockOuts), nemesis = Monster(Best(Stats.KnockedOutBy, 1)),
            monsters = beaten.Sum(m => m.Count), prey = Monster(beaten.OrderByDescending(m => m.Count).Take(1).Select(m => (m.Monster, m.Count))),
            damageDealt = One(Stats.DamageDealt), damageTaken = One(Stats.DamageTaken), healingDone = One(Stats.HealingDone),
            spellHits = Best(Stats.SpellHit, RecordsShown).Select(s => new { id = s.Key, name = Stats.SpellName(s.Key), damage = s.Value }),
            weaponHits = weapons.Select(w => new { item = templates.GetValueOrDefault((int)w.Key) ?? new((int)w.Key), damage = w.Value }),
            harvested = One(Stats.Harvested), crafted = counters.Where(c => c.Key.Kind == AchievementCatalogue.CraftKey).Sum(c => c.Value),
            maps = One(Stats.MapsEntered), zaaps = One(Stats.ZaapsTaken),
            economy = !economy ? null : new
            {
                fightKamas = One(Stats.FightKamas), sales = One(Stats.Sales), salesKamas = One(Stats.SalesKamas),
                purchases = One(Stats.Purchases), purchasesKamas = One(Stats.PurchasesKamas),
            },
        };
    }
}
