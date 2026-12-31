using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// What a character works with at a bench, or sells from at a marketplace: his bag, and his bank and
/// haven bag chest when he has them switched on in the window.
/// </summary>
/// <remarks>
/// <para>
/// The client's own doing (3.6.10.11; 3.8 has the same request). Its craft and its forgemagic
/// windows carry two switches over the inventory, «Afficher les objets de la banque dans
/// l'inventaire» and «Afficher les objets du havre-sac» (CraftBehavior and SmithMagicBehavior,
/// OnInventoryOriginChanged), and ask for the inventory again with what is on, as they open and
/// at every change: an InventorySourceSelectionRequest of context Craft. The marketplaces' have
/// them too (BidHouseBehavior, context BidHouse). It was answered with the bag alone.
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

        /// <summary>What each place holds of it, in the order they are taken from.</summary>
        public IReadOnlyList<Game.ObjectStorageQuantity> Shares
            => new[] { Game.ObjectStorage.Inventory, Game.ObjectStorage.Bank, Game.ObjectStorage.HavenBag }
                .Select(s => new Game.ObjectStorageQuantity(Of(s), s)).Where(q => q.Quantity > 0).ToArray();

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

    /// <summary>
    /// The storages that count beside the bag in the window he has open: none without one, nor at the
    /// grinder, the book, a recycling or a commission's table.
    /// </summary>
    /// <remarks>
    /// A window asks the first time it is shown and at each change of its buttons, and opened again it
    /// has them as they were left and does not ask (seen in 3.6.10.11 and 3.8.2.5). Each has its own: a
    /// marketplace opened with both off leaves the bench's on. So the choice is the session's, by window.
    /// </remarks>
    internal static IReadOnlyList<Game.ObjectStorage> SourcesOf(GameSession session)
        => WindowOf(session.State) is { } window && session.State.StoragesShown.TryGetValue(window, out var shown)
            ? Allowed(session, shown) : [];

    /// <summary>The windows that have the two buttons.</summary>
    internal enum Window { Marketplace, Bench, MagusTable }

    private static Window? WindowOf(SessionState state) => state.Workshop switch
    {
        null => state.Marketplace != null ? Window.Marketplace : null,
        { Breaker: false, Book: false, Recycle: null, Commission: null } bench => bench.Magus ? Window.MagusTable : Window.Bench,
        _ => null,
    };

    /// <summary>How a window's buttons are now. With none open it is kept for those its context may be.</summary>
    internal static void Choose(SessionState state, Game.InventorySourceSelectionRequest request)
    {
        var asking = (request.Context, WindowOf(state)) switch
        {
            (Game.InventorySourceContext.BidHouse, _) => [Window.Marketplace],
            (Game.InventorySourceContext.Craft, Window.Bench or Window.MagusTable) => [WindowOf(state)!.Value],
            (Game.InventorySourceContext.Craft, _) when state.Workshop == null => [Window.Bench, Window.MagusTable],
            _ => Array.Empty<Window>(),
        };
        foreach (var window in asking) state.StoragesShown[window] = request.AdditionalSources.Distinct().ToArray();
    }

    /// <summary>The inventory as the window he has open shows it: the bag, and the storages that are on.</summary>
    internal static async Task ShowAsync(GameSession session)
    {
        var sources = SourcesOf(session);
        if (sources.Count > 0) await session.SendAsync(Snapshot(session, sources));
        else await InventoryMessages.FromCatalogue.SendAsync(session);
        await InventoryBoxHandler.RefreshAsync(session);
    }

    /// <summary>
    /// What the bag's messages say counts the bag alone: with the storages on, the inventory is told
    /// again behind them.
    /// </summary>
    internal static Task ShowAgainAsync(GameSession session)
        => SourcesOf(session).Count > 0 ? ShowAsync(session) : Task.CompletedTask;

    private static string Same(int gid, IEnumerable<Equipment.ItemEffect> effects) => gid + "|" + Forgemagic.Serialize(effects);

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

        var shown = plain.Objects.Select(shown => shown.Position == Equipment.Bag && byBagUid.TryGetValue(shown.Item.Uid, out var entry)
                ? shown with { Item = shown.Item with { Quantity = entry.Whole.Quantity, StorageQuantities = entry.Shares } }
                : shown)
            .Concat(entries.Where(e => e.InBag == null).Select(e =>
            {
                var item = InventoryMessages.FromCatalogue.InventoryItem(e.Whole, session.State.Language);
                return item with { Item = item.Item with { StorageQuantities = e.Shares } };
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
        // His other characters at a bench or a marketplace see the same storages.
        foreach (var other in SessionRegistry.InWorld())
        {
            if (other.Id == session.Id || AccountOnServer.Of(other) != owner || SourcesOf(other) is not { Count: > 0 } theirs) continue;
            await TellAsync(other, () => Snapshot(other, theirs));
        }
        Console.WriteLine($"[Workshop] {moved} unit(s) of {stack!.Template} brought to the bag from the storages.");
        return (moved, stack);
    }

    /// <summary>
    /// A lot of one item out of the bag, brought there first from the storages that are on when the
    /// bag has not that many. All of it or none: what was brought stays in the bag, and what had
    /// left it is put back.
    /// </summary>
    internal static async Task<List<TradeHandler.GivenStack>?> LotAsync(GameSession session,
        IReadOnlyList<Game.ObjectStorage> sources, Entry entry, int units)
    {
        int lacking = units - entry.Of(Game.ObjectStorage.Inventory);
        if (lacking > 0 && (await BringAsync(session, sources, i => i.Uid == entry.Whole.Uid, lacking)).Moved < lacking) return null;

        // The same item may lie in more than one of the bag's stacks: what came goes to the first
        // whose effects are written alike, letter for letter.
        string same = Same(entry.Whole.Template, entry.Whole.Effects);
        var given = new List<TradeHandler.GivenStack>();
        foreach (var stack in Of(session, []).Select(e => e.Whole).Where(i => Same(i.Template, i.Effects) == same)
                                             .OrderByDescending(i => i.Uid == entry.Whole.Uid))
        {
            if (units == 0) break;
            int part = Math.Min(units, stack.Quantity);
            if (TradeHandler.Give(session, stack.Uid, part) is not { } gone) break;
            given.Add(gone with { Units = part });
            units -= part;
        }
        if (units == 0) return given;
        GiveBack(session, given);
        return null;
    }

    /// <summary>What <see cref="LotAsync"/> took out of the bag, into it again.</summary>
    internal static IReadOnlyList<TradeHandler.ReceivedStack> GiveBack(GameSession session, IEnumerable<TradeHandler.GivenStack> given)
        => given.Select(g => TradeHandler.Receive(session, g.Gid, g.Units, g.Effects)).OfType<TradeHandler.ReceivedStack>().ToList();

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
