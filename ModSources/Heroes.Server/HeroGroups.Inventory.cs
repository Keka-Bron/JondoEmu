using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Microsoft.Data.Sqlite;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    private readonly ConcurrentDictionary<long, Purse[]> _participating = new();

    private void NoteParticipatingKamas(IReadOnlyList<long> winners)
    {
        foreach (long id in winners)
        {
            _participating.TryRemove(id, out _);
            if (!_settings.LeaderKamas) continue;
            var fighters = MembersOf(id).Where(m => winners.Contains(m.CharacterId) && m.Session.IsInFight)
                .Select(m => m.Session).OfType<GameSession>().Select(Purse.Read).ToArray();
            if (fighters.Length > 0) _participating[id] = fighters;
        }
    }

    private async Task TransferKamasAsync(ICharacterSession controller)
    {
        if (!_participating.TryRemove(controller.CharacterId, out var heroes) || controller is not GameSession master) return;
        try
        {
            long moved = 0;
            foreach (var old in heroes)
            {
                var hero = old.Session;
                if (Find(hero.CharacterId) is not { } member || member.Owner != master || member.Session != hero
                    || hero.AccountId != master.AccountId || hero.State.IsInFight || hero.State.Kamas <= old.Kamas) continue;
                long amount = hero.State.Kamas - old.Kamas;
                long next = checked(master.State.Kamas + amount);
                // Both characters have been saved by Jondo. Abort on a changed balance.
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
                db.Open();
                using var tx = db.BeginTransaction();
                bool Set(GameSession who, long target)
                {
                    using var update = db.CreateCommand();
                    update.Transaction = tx;
                    update.CommandText = "UPDATE Characters SET Kamas=$new WHERE Id=$id AND AccountId=$account AND Kamas=$old";
                    update.Parameters.AddWithValue("$new", target);
                    update.Parameters.AddWithValue("$id", who.CharacterId);
                    update.Parameters.AddWithValue("$account", master.AccountId);
                    update.Parameters.AddWithValue("$old", who.State.Kamas);
                    return update.ExecuteNonQuery() == 1;
                }
                if (!Set(hero, old.Kamas) || !Set(master, next)) continue;
                tx.Commit();
                hero.State.Kamas = old.Kamas;
                master.State.Kamas = next;
                moved += amount;
            }
            if (moved > 0) await master.SendAsync(new Jondo.Unity.Protocol.Game.KamasUpdateEvent(master.State.Kamas));
        }
        catch (Exception ex) { log($"Could not collect fight kamas. {ex.Message}"); }
    }

    private static long FreeSpace(GameSession session) =>
        Math.Max(0, ConnectionProtocol.Capacity(session.State) - ConnectionProtocol.Carried(session.State));

    private static bool Available(GameSession session) =>
        !session.State.IsInFight && session.State.Trade == null && session.State.Workshop == null && session.State.BankMapId == 0;

    private async Task<int> MoveStackAsync(GameSession source, GameSession destination, int item, int requested)
    {
        if (!Available(source) || !Available(destination) || source.AccountId != destination.AccountId) return 0;
        int count = Math.Min(requested, questWorld.SpareQuestItems(source, item, 0));
        int weight = DatabaseManager.GetItemRealWeight(item);
        if (weight > 0) count = (int)Math.Min(count, FreeSpace(destination) / weight);
        return count > 0 ? await questWorld.MoveQuestItemsAsync(source, destination, item, count) : 0;
    }

    internal async Task<string> MoveSuppliesAsync(ICharacterSession? controller, ModCommandRequest request)
    {
        const string help = ".hbag get ITEM COUNT or .hbag give ITEM COUNT NAME";
        var args = request.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (controller is not GameSession master || !CanConfigure(master, request) || !Available(master))
            return "Close trades, workshops and the bank before moving items.";
        if (!(args is ["get", _, _] or ["give", _, _, _]) || !int.TryParse(args[1], out int item)
            || !int.TryParse(args[2], out int count) || item <= 0 || count <= 0) return help;
        int? family = RandomLoot.FamilyOf(DatabaseManager.GetItemTemplateType(item));
        if (!(family == 9 && _settings.ShareResources || family == 6 && _settings.ShareConsumables))
            return "That item category is not enabled for transfers.";
        int moved = 0;
        foreach (var member in MembersOf(master.CharacterId))
        {
            if (member.Owner != master || member.Session is not GameSession hero || hero.MapId != master.MapId) continue;
            if (args[0] == "get") moved += await MoveStackAsync(hero, master, item, count - moved);
            else if (string.Equals(args[3], hero.State.CharacterName, StringComparison.OrdinalIgnoreCase))
                moved += await MoveStackAsync(master, hero, item, count - moved);
            if (moved >= count) break;
        }
        return $"Moved {moved} of {count} units of item {item}.";
    }

    private sealed record Harvest(long Leader, long Map, Dictionary<int, (int Count, int Job, long Xp)> Items);
    private readonly ConditionalWeakTable<GameSession, Harvest> _harvests = new();

    private void ObserveHarvest(ICharacterSession owner)
    {
        if (owner is not GameSession master) return;
        if (!_settings.ShareResources || !_settings.DistributeHarvest)
        {
            _harvests.Remove(master);
            return;
        }
        var items = Resources.On(master.MapId).Where(r => r.JobId > 0 && r.ItemId > 0).DistinctBy(r => r.ItemId)
            .ToDictionary(r => r.ItemId, r => (Equipment.HowMany(master, r.ItemId), r.JobId, master.State.JobExperienceOf(r.JobId)));
        _harvests.AddOrUpdate(master, new(master.CharacterId, master.MapId, items));
    }

    private async Task DistributeHarvestAsync(ICharacterSession owner, long mapLeft)
    {
        if (owner is not GameSession master) return;
        try
        {
            if (!_settings.ShareResources || !_settings.DistributeHarvest || mapLeft <= 0
                || !_harvests.TryGetValue(master, out var before) || before.Leader != master.CharacterId
                || mapLeft != before.Map || mapLeft == master.MapId) return;
            var heroes = MembersOf(master.CharacterId).Where(m => m.Owner == master && m.Session.Position.MapId == mapLeft)
                .Select(m => m.Session).OfType<GameSession>().Where(Available).ToArray();
            foreach (var (item, stack) in before.Items)
            {
                int count = Equipment.HowMany(master, item) - stack.Count;
                if (count <= 0 || master.State.JobExperienceOf(stack.Job) <= stack.Xp
                    || RandomLoot.FamilyOf(DatabaseManager.GetItemTemplateType(item)) != 9) continue;
                foreach (var hero in heroes.OrderByDescending(FreeSpace))
                {
                    if (count <= 0 || FreeSpace(hero) <= FreeSpace(master)) break;
                    count -= await MoveStackAsync(master, hero, item, count);
                }
            }
        }
        catch (Exception ex) { log($"Could not distribute resources. {ex.Message}"); }
        finally { ObserveHarvest(master); }
    }
}
