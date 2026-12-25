using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The windows with the character's bag on one side and something that keeps items on the other: a house's chest,
/// which also takes kamas, and the bags a mount carries.
/// </summary>
internal sealed class Dofus2EstateStorage
{
    private const uint ExchangeDialog = 11;
    private static readonly ConcurrentDictionary<long, Dofus2EstateStorage> Opened = new();

    /// <summary>The key its items are kept under in Dofus2Items, where a character's would have its id.</summary>
    public long Key { get; }
    public Dofus2Bag Items { get; }
    public HouseChest? Chest { get; private init; }
    /// <summary>What it can carry, 0 when weight does not matter.</summary>
    public int MaxWeight { get; set; }
    private readonly HashSet<Dofus2Player> _viewers = [];

    private Dofus2EstateStorage(long key)
    {
        Key = key;
        Items = Dofus2Items.Load(key);
    }

    public static Dofus2EstateStorage Of(HouseChest chest) => Opened.GetOrAdd(chest.Key, key => new Dofus2EstateStorage(key) { Chest = chest });

    public static Dofus2EstateStorage Of(Dofus2Mount mount)
    {
        var storage = Opened.GetOrAdd(mount.StockKey, key => new Dofus2EstateStorage(key));
        storage.MaxWeight = Dofus2MountViews.PodsOf(mount);
        return storage;
    }

    // ----- opening and closing --------------------------------------------------------------------------------

    public static async Task OpenAsync(Dofus2Player player, HouseChest chest)
    {
        var storage = Of(chest);
        storage.Join(player, EstateWindow.Chest);
        await player.Connection.SendAsync(
            new ExchangeStartedWithStorageMessage { ExchangeType = ExchangeTypeEnum.STORAGE, StorageMaxSlot = StorageProtocol.ChestSlots },
            new StorageInventoryContentMessage { Objects = storage.Objects(), Kamas = (uint)Math.Min(chest.Kamas, int.MaxValue) });
    }

    public static async Task OpenAsync(Dofus2Player player, Dofus2Mount mount)
    {
        var storage = Of(mount);
        storage.Join(player, EstateWindow.MountStock);
        await player.Connection.SendAsync(new ExchangeStartedMountStockMessage { ObjectsInfos = storage.Objects() }, storage.Weight());
    }

    private List<ObjectItem> Objects() => Items.Select(i => i.ToObjectItem()).ToList();
    private ExchangeWeightMessage Weight() => new() { CurrentWeight = (uint)Dofus2Items.Weight(Items), MaxWeight = (uint)MaxWeight };

    private void Join(Dofus2Player player, EstateWindow window)
    {
        Dofus2Estates.Open(player, window).Storage = this;
        lock (_viewers) _viewers.Add(player);
    }

    public void Forget(Dofus2Player player) { lock (_viewers) _viewers.Remove(player); }

    /// <summary>Whoever has it open sees it close.</summary>
    public async Task CloseAsync()
    {
        List<Dofus2Player> viewers;
        lock (_viewers) viewers = [.. _viewers];
        foreach (var viewer in viewers) await Dofus2Estates.CloseAsync(viewer);
    }

    /// <summary>The bags of a mount that is gone are not kept in memory.</summary>
    public static void Forget(Dofus2Mount mount) => Opened.TryRemove(mount.StockKey, out _);

    /// <summary>Takes everything out of a chest that changes hands, and its code off.</summary>
    public static (long Kamas, List<Dofus2Item> Items) Empty(HouseChest chest) => Dofus2Ledger.Together(() =>
    {
        var storage = Of(chest);
        Dofus2Ledger.Keep(storage.Items);
        Dofus2HouseStore.Keep(chest);
        var items = storage.Items.Select(i => new Dofus2Item { Gid = i.Gid, Quantity = i.Quantity, Effects = [.. i.Effects] }).ToList();
        foreach (var item in storage.Items) Dofus2Items.Consume(item);
        storage.Items.Clear();
        long kamas = chest.Kamas;
        chest.Kamas = 0;
        chest.Code = "";
        Dofus2HouseStore.Save(chest);
        return (kamas, items);
    });

    // ----- moving things --------------------------------------------------------------------------------------

    public Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        List<Dofus2Item> bag = player.Inventory.Where(i => i.Position == Dofus2Items.Bag).ToList(), kept = [.. Items];
        return message switch
        {
            ExchangeObjectMoveMessage { Quantity: > 0 } move => PutAsync(player, bag.Where(i => i.Uid == move.ObjectUID), move.Quantity),
            ExchangeObjectMoveMessage { Quantity: < 0 } move => TakeAsync(player, kept.Where(i => i.Uid == move.ObjectUID), -(long)move.Quantity),
            ExchangeObjectMoveKamaMessage move => MoveKamasAsync(player, move.Quantity),
            ExchangeObjectTransfertAllFromInvMessage => PutAsync(player, bag, int.MaxValue),
            ExchangeObjectTransfertListFromInvMessage list => PutAsync(player, bag.Where(i => list.Ids.Contains((uint)i.Uid)), int.MaxValue),
            ExchangeObjectTransfertExistingFromInvMessage => PutAsync(player, bag.Where(i => kept.Any(k => k.Gid == i.Gid)), int.MaxValue),
            ExchangeObjectTransfertAllToInvMessage => TakeAsync(player, kept, int.MaxValue),
            ExchangeObjectTransfertListToInvMessage list => TakeAsync(player, kept.Where(i => list.Ids.Contains((uint)i.Uid)), int.MaxValue),
            ExchangeObjectTransfertExistingToInvMessage => TakeAsync(player, kept.Where(k => bag.Any(i => i.Gid == k.Gid)), int.MaxValue),
            _ => Task.CompletedTask,
        };
    }

    private async Task PutAsync(Dofus2Player player, IEnumerable<Dofus2Item> chosen, long quantity)
    {
        List<NetworkMessage> mine = [], everybodys = [];
        bool full = false;
        Dofus2Ledger.Together(() =>
        {
            Dofus2Ledger.Keep(Items);
            foreach (var item in chosen.ToList())
            {
                if (!player.Inventory.Contains(item)) continue;
                int count = (int)Math.Min(quantity, item.Quantity);
                int each = Dofus2Items.Template(item.Gid)?.Weight ?? 0;
                if (MaxWeight > 0 && each > 0) count = Math.Min(count, Math.Max(0, (MaxWeight - Dofus2Items.Weight(Items)) / each));
                // A mount's certificate stays out of a mount's bags, and a chest has so many slots.
                bool stacks = Items.Any(i => i.Gid == item.Gid && i.Effects.SequenceEqual(item.Effects));
                if (count <= 0 || Chest is null && Dofus2EstateData.MountOfCertificate(item.Gid) > 0 ||
                    Chest is not null && !stacks && Items.Count >= StorageProtocol.ChestSlots) { full = true; continue; }
                var (stored, _) = Dofus2Items.Receive(Key, Items, item, count);
                mine.Add(Dofus2Estates.Lose(player, item, count));
                everybodys.Add(new StorageObjectUpdateMessage { Object = stored.ToObjectItem() });
            }
        }, player);
        if (mine.Count > 0) await ShowAsync(player, mine, everybodys);
        if (full && Chest is null) await Dofus2Estates.SayAsync(player, 1, 287);
    }

    private async Task TakeAsync(Dofus2Player player, IEnumerable<Dofus2Item> chosen, long quantity)
    {
        List<NetworkMessage> mine = [], everybodys = [];
        bool heavy = false;
        Dofus2Ledger.Together(() =>
        {
            Dofus2Ledger.Keep(Items);
            foreach (var item in chosen.ToList())
            {
                if (!Items.Contains(item)) continue;
                int count = (int)Math.Min(quantity, item.Quantity);
                int each = Dofus2Items.Template(item.Gid)?.Weight ?? 0;
                if (each > 0) count = Math.Min(count, Math.Max(0, (player.WeightMax - Dofus2Items.Weight(player.Inventory)) / each));
                if (count <= 0) { heavy = true; continue; }
                var (got, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, item, count);
                mine.Add(Dofus2Estates.Received(got, created));
                item.Quantity -= count;
                Dofus2Items.Update(item);
                if (item.Quantity > 0) everybodys.Add(new StorageObjectUpdateMessage { Object = item.ToObjectItem() });
                else
                {
                    Items.Remove(item);
                    everybodys.Add(new StorageObjectRemoveMessage { ObjectUID = (uint)item.Uid });
                }
            }
        }, player);
        if (mine.Count > 0) await ShowAsync(player, mine, everybodys);
        if (heavy) await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = ExchangeErrorEnum.REQUEST_CHARACTER_OVERLOADED });
    }

    private async Task MoveKamasAsync(Dofus2Player player, long quantity)
    {
        if (Chest is null || quantity == 0) return;
        bool done = Dofus2Ledger.Together(() =>
        {
            Dofus2HouseStore.Keep(Chest);
            // A purse past what the client can count has no room left, not less than none.
            long moved = Math.Clamp(quantity, -Math.Min(Chest.Kamas, Math.Max(0, int.MaxValue - player.Progress.Kamas)),
                Math.Min(player.Progress.Kamas, Math.Max(0, int.MaxValue - Chest.Kamas)));
            if (moved == 0) return false;
            player.Progress.Kamas -= moved;
            Chest.Kamas += moved;
            player.Progress.Save();
            Dofus2HouseStore.Save(Chest);
            return true;
        }, player);
        if (done) await ShowAsync(player, [Dofus2Estates.Purse(player)], [new StorageKamasUpdateMessage { KamasTotal = (int)Chest.Kamas }]);
    }

    private async Task ShowAsync(Dofus2Player player, List<NetworkMessage> mine, List<NetworkMessage> everybodys)
    {
        await player.Connection.SendAsync([.. mine, Dofus2World.WeightOf(player)]);
        if (MaxWeight > 0) everybodys.Add(Weight());
        List<Dofus2Player> viewers;
        lock (_viewers) viewers = [.. _viewers];
        foreach (var viewer in viewers) await viewer.Connection.SendAsync([.. everybodys]);
    }
}
