using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    private bool _mountOutfitted;
    private bool _managedDungeonStyled;
    private bool _cosmeticsOutfitted;

    private static readonly Lazy<IReadOnlyList<(int Gid, int Slot, int Level)>> NativeGarments = new(() =>
    {
        var items = new List<(int Gid, int Slot, int Level)>();
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            // Only wearable items with measured skins and no eligibility criterion.
            command.CommandText = "SELECT Id, Data FROM ItemTemplates WHERE Type IN (246,247,199,299,300);";
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                int gid = rows.GetInt32(0);
                if (Cosmetics.Of(gid) == null || Cosmetics.SkinsOf(gid, 0).Count == 0) continue;
                int slot = Cosmetics.SlotOf(gid);
                if (slot is not (Cosmetics.SlotHat or Cosmetics.SlotCape or Cosmetics.SlotCostume or Cosmetics.SlotShoulders or Cosmetics.SlotWings)) continue;
                using var doc = JsonDocument.Parse(rows.GetString(1));
                var item = doc.RootElement;
                if (item.TryGetProperty("criterions", out var criterion)
                    && criterion.ValueKind == JsonValueKind.String
                    && !string.IsNullOrEmpty(criterion.GetString())) continue;
                int level = Cosmetics.Of(gid)!.Level;
                if (level is >= 1 and <= 200) items.Add((gid, slot, level));
            }
        }
        catch (Exception ex) { SimulatedPlayers.Journal("[Appearance] Cosmetic catalogue: " + ex.Message); }
        return items.OrderBy(x => x.Gid).ToArray();
    });

    internal static int AvailableGarments(int level)
        => NativeGarments.Value.Count(g => g.Level <= level);

    internal static int AvailableMounts(int level)
        => NativeRideStyles.Value.Count(m => m.Level <= level);

    // A stable look per bot, independent between slots and independent of the combat set.
    internal static int StyleIndex(int number, int slot, int count)
    {
        if (count <= 0) return -1;
        unchecked
        {
            uint x = (uint)number ^ (uint)slot * 0x9E3779B9u;
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            return (int)((x ^ (x >> 16)) % (uint)count);
        }
    }

    private static readonly Lazy<Dictionary<int, (int Gid, int Slot, int Level)[]>> ByGarmentSlot =
        new(() => NativeGarments.Value.GroupBy(g => g.Slot)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Level).ThenBy(x => x.Gid).ToArray()));

    internal static IEnumerable<(int Slot, int Gid)> DungeonLook(int number, int level)
    {
        int accent = StyleIndex(number, 37, 6) switch
        {
            0 => Cosmetics.SlotCostume,
            1 => Cosmetics.SlotWings,
            2 or 3 => Cosmetics.SlotShoulders,
            _ => -1,
        };
        foreach (int slot in new[] { Cosmetics.SlotHat, Cosmetics.SlotCape, accent })
        {
            if (!ByGarmentSlot.Value.TryGetValue(slot, out var pieces)) continue;
            int eligible = 0;
            while (eligible < pieces.Length && pieces[eligible].Level <= level) eligible++;
            int pick = StyleIndex(number, slot, eligible);
            if (pick >= 0) yield return (slot, pieces[pick].Gid);
        }
    }

    private async Task OutfitCosmeticsAsync(GameSession session, CancellationToken stop)
    {
        if (_cosmeticsOutfitted || session.State.IsInFight) return;
        if (_characterId <= 0 || _accountId <= 0 || stop.IsCancellationRequested) return;
        bool changed = false;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
        {
            if (session.State.IsInFight) return;
            var worn = Wardrobe.AppearanceOf(_characterId);
            foreach (var (slot, gid) in DungeonLook(_number, session.State.CharacterLevel))
            {
                if (stop.IsCancellationRequested || session.State.IsInFight) return;
                if (worn.Any(g => g.Slot == slot && g.Gid == gid && !g.Hidden)) continue;
                var entry = CosmeticCollection.Of(_accountId).FirstOrDefault(g => g.Gid == gid)
                    ?? CosmeticCollection.Add(_accountId, gid, "");
                if (entry == null) continue;
                // The native appearance editor stores the chosen variant in the
                // wardrobe uid; variant zero has the same encoding here.
                Wardrobe.Wear(_characterId, slot, gid * 1000L, gid);
                changed = true;
            }
            if (changed) await Jondo.Unity.Server.Handlers.SlotLookHandler.RedrawAsync(session);
            _cosmeticsOutfitted = true;
        }
    }

    // Real native mount templates with a known skeleton. Query the local
    // item catalogue once for the population rather than 5,000 times.
    private static readonly Lazy<IReadOnlyList<(int Gid, int Level)>> NativeRideStyles = new(() =>
    {
        var items = new List<(int Gid, int Level)>();
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                SELECT Id, Data FROM ItemTemplates
                WHERE Type IN (97,331,196,332,207,333,121);
                """;
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                int gid = rows.GetInt32(0);
                if (Mounts.Of(gid) is not { Bones: > 0 }) continue;
                using var document = JsonDocument.Parse(rows.GetString(1));
                var item = document.RootElement;
                string criteria = item.TryGetProperty("criterions", out var criterion)
                    && criterion.ValueKind == JsonValueKind.String ? criterion.GetString() ?? "" : "";
                // PL>59 is the ordinary level-60 mount rule, not a quest gate.
                // Other exotic criteria are intentionally not bypassed.
                if (criteria.Length > 0 && criteria != "PL>59") continue;
                int level = item.TryGetProperty("level", out var required)
                    && required.ValueKind == JsonValueKind.Number ? required.GetInt32() : 0;
                if (criteria == "PL>59") level = Math.Max(60, level);
                if (level is >= 1 and <= 200) items.Add((gid, level));
            }
        }
        catch (Exception ex) { SimulatedPlayers.Journal("[Appearance] Mount catalogue: " + ex.Message); }
        return items.OrderBy(x => x.Level).ThenBy(x => x.Gid).ToArray();
    });

    internal static bool ShouldRide(int number, int level, int day)
        => level >= 60 && unchecked((uint)(number + day * 31)) % 5 == 0;

    private async Task OutfitMountAsync(GameSession session, CancellationToken stop)
    {
        if (_mountOutfitted || session.State.IsInFight) return;
        _mountOutfitted = true;
        int level = session.State.CharacterLevel;
        bool mounted = ShouldRide(_number, level, DateTime.UtcNow.DayOfYear);
        var worn = WornIn(session, Mounts.Slot);
        if (!mounted)
        {
            // Different bots are on foot; a bot's mount can change with the day,
            // without deleting or selling the existing mount.
            if (worn != null && Mounts.IsRideable(worn.Template))
                await SendAsync(Op.Iuk, Pb.New().Var(1, 1)
                    .Var(2, worn.Uid).Var(3, Equipment.Bag).Build());
            return;
        }
        if (worn != null) return; // Do not replace an existing companion pet.
        var candidates = NativeRideStyles.Value.Where(x => x.Level <= level).ToArray();
        if (candidates.Length == 0) return;
        int index = (int)(unchecked((uint)(_number * 1103515245 + level * 937))
            % (uint)candidates.Length);
        int gid = candidates[index].Gid;
        var item = InBag(session, gid);
        if (item == null)
        {
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
            {
                var added = await Equipment.GrantAsync(session, gid, 1);
                if (added != null && !IsLobbyBot && _characterId != 0)
                {
                    PlayerbotStarterKit.RecordItem(_characterId, added.Uid);
                    _starterItemUids.Add(added.Uid);
                }
            }
            item = InBag(session, gid);
        }
        if (item == null || stop.IsCancellationRequested || session.State.IsInFight) return;
        await SendAsync(Op.Iuk, Pb.New().Var(1, 1)
            .Var(2, item.Uid).Var(3, Mounts.Slot).Build());
    }

    private async Task OutfitManagedDungeonStyleAsync(GameSession session, CancellationToken stop)
    {
        if (_managedDungeonStyled || !HasPartyCommitment || session.State.IsInFight) return;
        var plan = Outfitter.Diverse(session.State.CharacterLevel, MyElement,
            Outfitter.Craftable.Value, _number % 32);
        foreach (int slot in new[] { Outfitter.Hat, Outfitter.Cloak })
        {
            stop.ThrowIfCancellationRequested();
            if (!plan.Slots.TryGetValue(slot, out var desired)) continue;
            var worn = WornIn(session, slot);
            if (worn?.Template == desired.Gid) continue;
            // Do not replace a superior/unique player-like outfit with an inferior
            // crafted hat just to force a cosmetic variation.
            var current = worn == null ? null : Outfitter.PieceOf(worn.Template);
            if (worn != null && current == null) continue;
            if (current != null
                && Outfitter.Score(current, MyElement) > Outfitter.Score(desired, MyElement) * 1.25)
                continue;
            var item = InBag(session, desired.Gid);
            if (item == null)
            {
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session))
                {
                    var granted = await Equipment.GrantAsync(session, desired.Gid, 1);
                    if (granted != null && _characterId != 0)
                    {
                        PlayerbotStarterKit.RecordItem(_characterId, granted.Uid);
                        _starterItemUids.Add(granted.Uid);
                    }
                }
                item = InBag(session, desired.Gid);
            }
            if (item != null && !session.State.IsInFight)
            {
                await SendAsync(Op.Iuk, Pb.New().Var(1, 1).Var(2, item.Uid).Var(3, slot).Build());
                await Task.Delay(350, stop);
            }
        }
        await OutfitCosmeticsAsync(session, stop);
        await OutfitMountAsync(session, stop);
        _managedDungeonStyled = true;
    }
}
