using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// What a character works with at a bench: his bag, and his bank and haven bag chest when he has
/// them switched on in the window.
/// </summary>
/// <remarks>
/// <para>
/// The client's own doing (3.6.10.11; 3.8 has the same request). Its craft and its forgemagic
/// windows carry two switches over the inventory, «Afficher les objets de la banque dans
/// l'inventaire» and «Afficher les objets du havre-sac» (CraftBehavior and SmithMagicBehavior,
/// OnInventoryOriginChanged), and ask for the inventory again with what is on, as they open and
/// at every change: an InventorySourceSelectionRequest of context Craft. It was answered with
/// the bag alone.
/// </para>
/// <para>
/// The answer is one list. An item kept in several places is one entry with one uid, its whole
/// quantity and how much of it each place holds, and the client takes from them in this order: the
/// bag, the bank, the haven bag (mb.odl). So is it here.
/// </para>
/// <para>
/// What the bag is short of is brought into it, by the same move a player makes from the bank or the
/// chest, and spent from there like the rest: whatever goes wrong in between, the units are in one
/// place or in the other. INFERRED: which uid the entry goes by (the bag's stack, or else the first
/// place's), that an item to be maged is brought into the bag, and that nothing is paid for it.
/// </para>
/// </remarks>
internal static class WorkshopStock
{
    /// <summary>A stack in one of the storages.</summary>
    internal readonly record struct Share(Game.ObjectStorage Storage, HavenBagStore.StoredItem Item);

    /// <summary>An item as the window shows it: the bag's stack, if any, and what the storages hold of it.</summary>
    internal sealed class Entry
    {
        public Equipment.Item? InBag { get; init; }
        public List<Share> Elsewhere { get; } = [];

        public int Of(Game.ObjectStorage storage) => storage == Game.ObjectStorage.Inventory
            ? InBag?.Quantity ?? 0 : Elsewhere.Where(s => s.Storage == storage).Sum(s => s.Item.Quantity);

        /// <summary>The entry as one stack: the uid it goes by, all of it.</summary>
        public Equipment.Item Whole { get; private set; } = new();

        internal Entry Counted()
        {
            var first = InBag == null ? Elsewhere[0].Item : null;
            Whole = new Equipment.Item
            {
                Uid = InBag?.Uid ?? first!.Uid,
                Template = InBag?.Template ?? first!.Gid,
                Position = Equipment.Bag,
                Quantity = (int)Math.Min(int.MaxValue, (long)Of(Game.ObjectStorage.Inventory) + Elsewhere.Sum(s => (long)s.Item.Quantity)),
            };
            Whole.Effects.AddRange(InBag?.Effects ?? Equipment.ParseEffects(first!.Effects));
            return this;
        }
    }

    /// <summary>The storages asked for that are his to use, in the order they are taken from.</summary>
    internal static IReadOnlyList<Game.ObjectStorage> Allowed(GameSession session, IReadOnlyList<Game.ObjectStorage> asked)
    {
        var allowed = new List<Game.ObjectStorage>();
        if (asked.Contains(Game.ObjectStorage.Bank) && AccountOnServer.Of(session).AccountId > 0
            && Bankers.MayOpen(session.State.CharacterLevel)) allowed.Add(Game.ObjectStorage.Bank);
        if (asked.Contains(Game.ObjectStorage.HavenBag)) allowed.Add(Game.ObjectStorage.HavenBag);
        return allowed;
    }

    /// <summary>Every item he may lay on the bench: the bag's by uid, then what only the storages hold.</summary>
    internal static List<Entry> Of(GameSession session, IReadOnlyList<Game.ObjectStorage> sources)
    {
        static string Same(int gid, IEnumerable<Equipment.ItemEffect> effects) => gid + "|" + Forgemagic.Serialize(effects);

        var entries = Equipment.All(session).Where(i => i.Position == Equipment.Bag && i.Quantity > 0)
            .OrderBy(i => i.Uid).Select(i => new Entry { InBag = i }).ToList();
        var known = new Dictionary<string, Entry>();
        foreach (var entry in entries) known.TryAdd(Same(entry.InBag!.Template, entry.InBag.Effects), entry);
        foreach (var storage in sources)
        {
            var held = storage == Game.ObjectStorage.Bank ? Bank.ItemsOf(AccountOnServer.Of(session))
                                                          : HavenBagStore.ChestOf(session.CharacterId);
            foreach (var stack in held.Where(i => i.Quantity > 0 && !InvisibleItems.Conceal(i.Gid, i.Uid)))
            {
                string same = Same(stack.Gid, Equipment.ParseEffects(stack.Effects));
                if (!known.TryGetValue(same, out var entry))
                {
                    known[same] = entry = new Entry();
                    entries.Add(entry);
                }
                entry.Elsewhere.Add(new Share(storage, stack));
            }
        }
        return entries.Select(e => e.Counted()).ToList();
    }

    /// <summary>The inventory with the storages' items in it, each entry with what every place holds.</summary>
    internal static Game.InventoryContentEvent Snapshot(GameSession session, IReadOnlyList<Game.ObjectStorage> sources)
    {
        var plain = InventoryMessages.FromCatalogue.Snapshot(session.State);
        var entries = Of(session, sources);
        var byBagUid = entries.Where(e => e.InBag != null).ToDictionary(e => checked((int)e.InBag!.Uid));

        IReadOnlyList<Game.ObjectStorageQuantity> Shares(Entry entry)
            => new[] { Game.ObjectStorage.Inventory, Game.ObjectStorage.Bank, Game.ObjectStorage.HavenBag }
                .Select(s => new Game.ObjectStorageQuantity(entry.Of(s), s)).Where(q => q.Quantity > 0).ToArray();

        var shown = plain.Objects.Select(shown => shown.Position == Equipment.Bag && byBagUid.TryGetValue(shown.Item.Uid, out var entry)
                ? shown with { Item = shown.Item with { Quantity = entry.Whole.Quantity, StorageQuantities = Shares(entry) } }
                : shown)
            .Concat(entries.Where(e => e.InBag == null).Select(e =>
            {
                var item = InventoryMessages.FromCatalogue.InventoryItem(e.Whole, session.State.Language);
                return item with { Item = item.Item with { StorageQuantities = Shares(e) } };
            }));
        return plain with { Objects = shown.ToArray() };
    }

    /// <summary>
    /// Units of an item out of the storages and into the bag, the bank's before the haven bag's.
    /// </summary>
    /// <returns>How many came, and the bag's stack the last of them went to.</returns>
    internal static async Task<(int Moved, Equipment.Item? Stack)> BringAsync(GameSession session,
        IReadOnlyList<Game.ObjectStorage> sources, Func<Equipment.Item, bool> which, int units)
    {
        int moved = 0;
        Equipment.Item? stack = null;
        var owner = AccountOnServer.Of(session);
        bool fromBank = false;
        foreach (var share in Of(session, sources).Where(e => which(e.Whole)).SelectMany(e => e.Elsewhere)
                                                  .OrderBy(s => s.Storage).ThenBy(s => s.Item.Uid))
        {
            if (moved >= units) break;
            HavenBagStore.StoredItem arrived;
            int came;
            if (share.Storage == Game.ObjectStorage.Bank)
            {
                if (await Bank.WithdrawAsync(owner, session.CharacterId, share.Item.Uid, units - moved) is not { } bank) continue;
                (arrived, came, fromBank) = (bank.InBag, bank.Moved, true);
            }
            else
            {
                var place = StorageStacks.HavenBag(session.CharacterId);
                if (StorageStacks.Take(place, session.CharacterId, share.Item.Uid, units - moved) is not { } chest) continue;
                (arrived, came) = (chest.InBag, chest.Moved);
                await TellOtherChestsAsync(session, place, chest.LeftInStorage == null
                    ? new Game.StorageObjectRemovedEvent(checked((int)chest.FromUid))
                    : new Game.StorageObjectUpdateEvent(InventoryMessages.FromCatalogue.StoredItem(chest.LeftInStorage)));
            }
            stack = Equipment.Add(session, arrived.Uid, arrived.Gid, came, Equipment.Bag, arrived.Effects);
            moved += came;
        }
        if (moved == 0) return (0, null);

        session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
        if (fromBank) await BankHandler.RefreshWindowsAsync(owner, session.Id);
        // His other characters at a bench of theirs see the same storages.
        foreach (var other in SessionRegistry.InWorld())
        {
            if (other.Id == session.Id || AccountOnServer.Of(other) != owner || other.State.Workshop is not { Sources.Count: > 0 } bench) continue;
            await TellAsync(other, () => Snapshot(other, bench.Sources));
        }
        Console.WriteLine($"[Workshop] {moved} unit(s) of {stack!.Template} brought to the bag from the storages.");
        return (moved, stack);
    }

    /// <summary>The chest's side of a move, to his other characters who have it open.</summary>
    private static async Task TellOtherChestsAsync(GameSession session, StorageStacks.Place place, Game.GameEvent update)
    {
        foreach (var other in SessionRegistry.InWorld())
        {
            if (other.Id == session.Id || !other.State.IsChestOpen || StorageStacks.HavenBag(other.CharacterId).Key != place.Key) continue;
            await TellAsync(other, () => update);
        }
    }

    private static async Task TellAsync(GameSession other, Func<Game.GameEvent> update)
    {
        try { await other.SendAsync(update()); }
        catch (Exception ex) { Console.WriteLine($"[Workshop] {other.CharacterId} could not be told of the storages: {ex.Message}"); }
    }
}
