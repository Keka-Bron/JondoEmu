using System.Collections.Concurrent;
using System.Reflection;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    private sealed record Purse(GameSession Session, long Xp, long Kamas)
    {
        public static Purse Read(GameSession s) => new(s, s.State.Experience, s.State.Kamas);
    }

    private sealed record Settlement(Purse Master, Purse[] Absent, HeroesSettings Settings,
        FightInstance? Fight, HashSet<int> PreviousChallenges, int Bonus, long[] Reserves);
    private readonly ConcurrentDictionary<long, Settlement> _beforePay = new();

    private static FightInstance? CurrentFight(ICharacterSession session) =>
        session is GameSession master && master.State.FightId > 0 ? FightHandler.FightById(master.State.FightId) : null;

    internal static bool ShareFight(HeroesSettings settings, FightInstance? fight, long leaderMap, long heroMap)
    {
        if (settings.RequireSameMap && heroMap != (fight is { RoleplayMapId: > 0 } ? fight.RoleplayMapId : leaderMap))
            return false;
        // A missing fight can occur in an older host. Only share when both kinds are enabled.
        return fight == null ? settings.SyncSoloFights && settings.SyncOtherFights :
            fight.PeopleCap == 1 ? settings.SyncSoloFights : settings.SyncOtherFights;
    }

    // The host names winning characters before distributing rewards and brings them back
    // afterwards. Snapshot only idle, connected heroes, then settle once per controller.
    private void NotePurses(IReadOnlyList<long> winners)
    {
        var settings = _settings;
        foreach (long winner in winners)
        {
            _beforePay.TryRemove(winner, out _);
            if (!settings.SyncSoloFights && !settings.SyncOtherFights) continue;
            try
            {
                var group = MembersOf(winner);
                var master = group.FirstOrDefault()?.Owner as GameSession;
                if (master == null && settings.RewardReserves) master = SessionRegistry.FindByCharacter(winner);
                if (master == null || master.CharacterId != winner) continue;
                var fight = CurrentFight(master);
                var absent = group.Where(h => !winners.Contains(h.CharacterId) && !h.Session.IsInFight
                    && SharesRewards(h.CharacterId) && ShareFight(settings, fight, master.MapId, h.Session.Position.MapId))
                    .Select(h => Purse.Read((GameSession)h.Session)).ToArray();
                if (settings.DebugSync)
                    log($"Fight {fight?.FightId} · leader {winner} · solo {fight?.PeopleCap == 1} · {absent.Length} eligible.");
                var reserves = settings.RewardReserves && !settings.RequireSameMap
                    && ShareFight(settings, fight, master.MapId, master.MapId) ? Reserves(master, winners) : [];
                if (absent.Length == 0 && reserves.Length == 0) continue;
                _beforePay[winner] = new(Purse.Read(master), absent, settings, fight,
                    settings.SyncChallenges ? master.State.ChallengesDone.ToHashSet() : [],
                    fight != null && (settings.SyncDrops || settings.SyncQuestDrops) ? ChallengeWatcher.EndBonus(fight, true) : 0,
                    reserves);
            }
            catch (Exception ex) { log($"Could not prepare shared rewards for {winner}. {ex.Message}"); }
        }
    }

    internal static long Owed(long gain, long received, int percent)
    {
        if (gain <= 0) return 0;
        long share = (long)((decimal)gain * Math.Clamp(percent, 0, 100) / 100);
        return Math.Max(0, share - Math.Max(0, received));
    }

    private async Task ShareWinningsAsync(ICharacterSession controller)
    {
        if (!_beforePay.TryRemove(controller.CharacterId, out var before)
            || !ReferenceEquals(before.Master.Session, controller)) return;
        var settings = before.Settings;
        var leader = before.Master.Session;
        long xp = leader.State.Experience - before.Master.Xp, kamas = leader.State.Kamas - before.Master.Kamas;
        if (before.Reserves.Length > 0) BankRewards(before, xp, kamas);
        foreach (var old in before.Absent)
        {
            var hero = old.Session;
            var member = Find(hero.CharacterId);
            if (member == null || member.Session != hero || member.ControllerId != controller.CharacterId
                || hero.State.IsInFight || !SharesRewards(hero.CharacterId)) continue;
            using var context = SessionContext.Push(hero);
            try
            {
                long addXp = settings.SyncMissedFightXp ? Owed(xp, hero.State.Experience - old.Xp, settings.XpPercent) : 0;
                long addKamas = settings.SyncMissedFightKamas ? Owed(kamas, hero.State.Kamas - old.Kamas, settings.KamasPercent) : 0;
                if (addKamas > 0) await CharacterRewards.GiveKamasAsync(hero.Stream!, addKamas);
                bool up = addXp > 0 && await CharacterRewards.GiveExperienceAsync(hero.Stream!, addXp, false, true);
                if (addXp > 0 || addKamas > 0) CharacterRewards.Save();
                if (up) await Achievements.AfterLevelAsync(hero);
                if (settings.DebugSync) log($"Shared with {hero.CharacterId} · {addXp} XP · {addKamas} kamas.");
                if (before.Fight is not { } fight) continue;
                await ShareProgressAsync(before, hero, fight);
                if (settings.SyncDrops || settings.SyncQuestDrops) await RollDropsAsync(hero, fight, before);
            }
            catch (Exception ex) { log($"Could not finish sharing the win with {hero.CharacterId}. {ex.GetBaseException().Message}"); }
        }
    }

    internal static void RecordCheckpoint(HeroesSettings settings, GameSession hero, FightInstance fight)
    {
        if (settings.SyncCheckpoints && DungeonManager.IsRoom(fight.RoleplayMapId) && fight.Reglas.AvanzaDeSala
            && hero.MapId == fight.RoleplayMapId && fight.SoulStoneFight != true)
            HostMethod(typeof(DungeonHandler), "RecordFightProgress").Invoke(null, [hero.CharacterId, fight.RoleplayMapId, true]);
    }

    private async Task ShareProgressAsync(Settlement before, GameSession hero, FightInstance fight)
    {
        var settings = before.Settings;
        bool dungeon = DungeonManager.IsRoom(fight.RoleplayMapId);
        RecordCheckpoint(settings, hero, fight);
        bool kills = dungeon ? settings.SyncDungeonAchievements : settings.SyncFightAchievements;
        if (!kills && !settings.SyncChallenges) return;
        var monsters = fight.Rojo.Where(m => m.BeatenAsGroupMember && m.MonsterId > 0)
            .GroupBy(m => m.MonsterId).ToDictionary(g => g.Key, g => g.Count());
        if (monsters.Count == 0) return;
        // Jondo forgets the verdict before it calls RestoreFollowerPresenceAsync.
        // Never infer success from the absence of a failure.
        int[] challenges = settings.SyncChallenges ? fight.ChallengesFixed.Select(c => c.Id).Distinct().Where(id =>
            fight.ChallengesMet.Contains(id) || (!before.PreviousChallenges.Contains(id)
            && before.Master.Session.State.ChallengesDone.Contains(id))).ToArray() : [];
        foreach (int challenge in challenges)
            if (Challenges.Get(challenge)?.ImposedByContent == true) DatabaseManager.MarkChallengeDone(hero.CharacterId, challenge);
        Achievements.AfterFight(kills ? monsters : new Dictionary<int, int>(), dungeon, challenges,
            fight.Rojo.Sum(m => m.Level) >= hero.State.CharacterLevel, AdventureMode.IsAdventureMap(fight.RoleplayMapId));
        await questWorld.DeliverQuestAchievementsAsync(before.Master.Session, hero);
    }

    // These three host operations have no public mod service in API 2. Use the same
    // loot generator, piece creation and checkpoint handling as a participating hero.
    private static MethodInfo HostMethod(Type host, string name) =>
        host.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(host.FullName, name);

    private async Task RollDropsAsync(GameSession hero, FightInstance fight, Settlement before)
    {
        var settings = before.Settings;
        var personal = new Dictionary<int, int>();
        var perfect = new List<RandomLoot.Drop>();
        var give = HostMethod(typeof(FightHandler), "EntregarBotin");
        var rolls = (Dictionary<int, int>)HostMethod(typeof(FightHandler), "RollLoot")
            .Invoke(null, [fight, before.Bonus, perfect, personal])!;
        var loot = new Dictionary<int, int>();
        foreach (var (item, count) in rolls)
        {
            int type = DatabaseManager.GetItemTemplateType(item);
            if (BonusSlots.IsSlotType(type)) continue;
            int? family = RandomLoot.FamilyOf(type);
            bool quest = item != JondoCoin.TemplateId && (family == 14 || personal.ContainsKey(item));
            if (quest)
            {
                if (!settings.SyncQuestDrops || !SharesQuests(hero.CharacterId)) continue;
            }
            else if (!settings.SyncDrops || !IncludesDrop(settings.DropFamilies, type, family)) continue;
            loot[item] = count;
        }
        if (loot.Count == 0) return;
        give.Invoke(null, [loot, null, perfect.Where(p => loot.ContainsKey(p.Gid)).ToList()]);
        CharacterRewards.Save();
        if (settings.SyncQuestDrops && SharesQuests(hero.CharacterId))
            foreach (var (id, count) in loot) await Quests.OnGatheredAsync(hero, id, fight.RoleplayMapId, count);
    }

    private static bool IncludesDrop(string category, int type, int? family) => category switch
    {
        "Resources" => family == 9,
        "Equipment" => RandomLoot.IsWorn(type),
        "Consumables" => family == 6,
        _ => true
    };
}
