using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal sealed class InventoryMessages(ItemEffectMessages effects)
{
    internal static InventoryMessages FromCatalogue { get; } = new(ItemEffectMessages.FromCatalogue);

    internal InventoryContentEvent Snapshot(SessionState state)
        // The invisible items (type 203) are in the bag but not in the list: the client would show them.
        => new(state.Kamas, state.EquipmentItems.Values.Where(item => !InvisibleItems.Conceal(item.Template, item.Uid))
            .Select(item => item.Template == Handlers.DungeonHandler.Keyring
                ? KeyringItem(state, item, DateTime.Now)
                : InventoryItem(item, state.Language)).ToArray());

    // Effect 814 on item 10207 names a key by its template id. Keep the saved list
    // intact so Tuesday and a renewed Kwismas order can bring those lines back.
    internal static IEnumerable<Equipment.ItemEffect> AvailableKeys(IEnumerable<Equipment.ItemEffect> stored,
        IReadOnlySet<int> spent, IReadOnlyDictionary<int, DungeonManager.Dungeon> catalogue)
    {
        if (spent.Count == 0) return stored;
        var hidden = new HashSet<long>();
        foreach (int id in spent)
        {
            if (!catalogue.TryGetValue(id, out var dungeon) || !dungeon.OnKeyring) continue;
            foreach (var (key, _) in dungeon.Required)
            {
                // A deeper room may require another dungeon's key as well (Blops,
                // Minotoror). Its own entry must not hide the outer door's key.
                if (dungeon.Required[0].Item != key && catalogue.Values.Any(other =>
                    other.OnKeyring && other.Required.Count > 0 && other.Required[0].Item == key)) continue;
                hidden.Add(key);
            }
        }
        return stored.Where(effect => effect.Effect != 814 || !hidden.Contains(effect.Value));
    }

    // The classic ready check reads effect 814 locally before it sends an acceptance.
    // Include dimension keys in the projection only. Never grant a tradeable item or edit saved effects.
    internal static IEnumerable<Equipment.ItemEffect> UnlimitedKeys(IEnumerable<Equipment.ItemEffect> stored,
        IEnumerable<DungeonManager.Dungeon> dungeons)
    {
        var seen = new HashSet<long>();
        foreach (var effect in stored)
        {
            if (effect.Effect == 814) seen.Add(effect.Value);
            yield return effect;
        }
        foreach (var dungeon in dungeons)
            foreach (var (key, _) in dungeon.Required)
                if (key > 0 && seen.Add(key)) yield return new Equipment.ItemEffect(814, key, 0, 0);
    }

    private ObjectItemInventory KeyringItem(SessionState state, Equipment.Item item, DateTime now)
    {
        var spent = DungeonKeyring.SpentDungeons(state.CharacterId, now);
        state.KeyringRefreshAt = spent.Count == 0 ? null : DungeonKeyring.NextReset(now);
        var visible = ServerSettings.Current.UnlimitedDungeonKeys
            ? UnlimitedKeys(item.Effects, DungeonManager.All.Values)
            : AvailableKeys(item.Effects, spent, DungeonManager.All);
        return new(item.Position, false, Item(item.Template, visible, item.Quantity, item.Uid, state.Language));
    }

    internal static async Task RefreshKeyringAsync(GameSession session)
    {
        var state = session.State;
        state.KeyringRefreshAt = null;
        var now = DateTime.Now;
        foreach (var item in state.EquipmentItems.Values.Where(i => i.Template == Handlers.DungeonHandler.Keyring).ToArray())
            await session.SendAsync(new ObjectModifiedEvent(FromCatalogue.KeyringItem(state, item, now)));
    }

    internal ObjectItemInventory InventoryItem(Equipment.Item item, string? language = null)
        => new(item.Position, false, Item(item.Template, item.Effects, item.Quantity, item.Uid, language));

    internal ObjectItem Item(int template, IEnumerable<Equipment.ItemEffect> attributes, int quantity, long uid, string? language = null)
        => new(template, effects.Effects(attributes, language, template),
            Math.Max(1, quantity), checked((int)uid), []);

    internal Task SendAsync(GameSession session) => session.SendAsync(Snapshot(session.State));

    internal static GameEvent StackRemaining(long uid, int remaining) => remaining == 0
        ? new ObjectDeletedEvent(checked((int)uid))
        : new ObjectQuantityEvent(ObjectOrigin.OriginUndefined, new(checked((int)uid), remaining), []);

    internal static Task WeighAsync(GameSession session) => session.SendAsync(new InventoryWeightEvent(
        checked((int)ConnectionProtocol.Carried(session.State)), checked((int)ConnectionProtocol.Capacity(session.State))));

    /// <summary>Whether this message changes what the client carries, which it does not weigh by itself.</summary>
    internal static bool ChangesWeight(GameEvent message) => message is ObjectAddedEvent or ObjectsAddedEvent
        or ObjectQuantityEvent or ObjectsQuantityEvent or ObjectDeletedEvent;

    /// <summary>The weight, when the bag changed since the client was last told it (<see cref="GameSession.OwesWeight"/>).</summary>
    internal static Task WeighOwedAsync(GameSession session)
        => session.OwesWeight && session.HasCharacter ? WeighAsync(session) : Task.CompletedTask;

    internal ObjectItemInventory StoredItem(HavenBagStore.StoredItem item)
        => new(Equipment.Bag, false, new(item.Gid, Equipment.ParseEffects(item.Effects)
            .Select(effects.Effect).OfType<ObjectEffect>().ToArray(), Math.Max(1, item.Quantity), checked((int)item.Uid), []));

    internal StorageInventoryContentEvent Storage(IEnumerable<HavenBagStore.StoredItem> items, long kamas = 0)
        => new(items.Where(i => !InvisibleItems.Conceal(i.Gid, i.Uid)).Select(StoredItem).ToArray(), kamas);
}
