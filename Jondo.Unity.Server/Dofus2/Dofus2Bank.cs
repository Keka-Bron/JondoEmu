using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The bank: one vault per account, whichever banker opens it. Opening it costs one kama for each stack inside (as in
/// the 3.6 bank), and a character under level 10 is turned away by the banker's own words.
/// </summary>
internal static class Dofus2Bank
{
    private const string Tag = "bank";

    /// <summary>ExchangeTypeEnum.STORAGE.</summary>
    private const int Storage = 5;

    private sealed class Vault(long account)
    {
        public long Account { get; } = account;
        public long Owner { get; } = Dofus2CommerceStore.BankOf(account);
        public Dofus2Bag Items { get; } = Dofus2Items.Load(Dofus2CommerceStore.BankOf(account));
        public long Kamas { get; set; } =
            Dofus2CommerceStore.Read("SELECT Kamas FROM Dofus2BankKamas WHERE AccountId = $0;", r => r.GetInt64(0), account).FirstOrDefault();

        public StorageKamasUpdateMessage Pay(long kamas)
        {
            long before = Kamas;
            Dofus2Ledger.Undo(() => Kamas = before);
            Kamas += kamas;
            Dofus2CommerceStore.Run("INSERT OR REPLACE INTO Dofus2BankKamas (AccountId, Kamas) VALUES ($0, $1);", Account, Kamas);
            return new StorageKamasUpdateMessage { KamasTotal = (int)Math.Min(Kamas, int.MaxValue) };
        }
    }

    /// <summary>Vaults by account, read and changed under the ledger's gate.</summary>
    private static readonly Dictionary<long, Vault> Vaults = [];

    private static Vault Of(long account)
    {
        lock (Dofus2Ledger.Gate)
        {
            if (!Vaults.TryGetValue(account, out var vault)) Vaults[account] = vault = new Vault(account);
            return vault;
        }
    }

    /// <summary>What the banker asks to open the vault.</summary>
    public static long FeeOf(long account) => Of(account).Items.Count;

    public static async Task OpenAsync(Dofus2Player player)
    {
        if (Dofus2Commerce.Busy(player))
        {
            await player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Occupied));
            return;
        }
        if (!Managers.Bankers.MayOpen(player.Level)) return;
        await Dofus2BidHouses.ExpireAsync();
        var vault = Of(player.Connection.AccountId);
        var messages = new List<NetworkMessage>();
        lock (Dofus2Ledger.Gate)
        {
            long fee = vault.Items.Count;
            if (fee > player.Progress.Kamas)
            {
                messages.Add(Dofus2Commerce.Info(4, 10, fee));
            }
            else
            {
                if (fee > 0) messages.AddRange([Dofus2Commerce.Pay(player, -fee), Dofus2Commerce.Info(0, 20, fee)]);
                Dofus2Commerce.Open(player, new Dofus2Commerce.Window(Dofus2Commerce.Kind.Bank));
                messages.Add(new ExchangeStartedWithStorageMessage { ExchangeType = Storage, StorageMaxSlot = 0 });
                messages.Add(new StorageInventoryContentMessage
                {
                    Objects = [.. vault.Items.Select(i => i.ToObjectItem())], Kamas = (uint)Math.Min(vault.Kamas, int.MaxValue),
                });
            }
        }
        await player.Connection.SendAsync([.. messages]);
    }

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        var vault = Of(player.Connection.AccountId);
        var answer = Dofus2Ledger.Together<List<NetworkMessage>>(() =>
        {
            Dofus2Ledger.Keep(vault.Items);
            return message switch
            {
                // A priced move belongs to the shops.
                ExchangeObjectMovePricedMessage => [Dofus2Commerce.Error(Dofus2Commerce.Impossible)],
                ExchangeObjectMoveMessage { Quantity: > 0 } move => Deposit(player, vault, move.ObjectUID, move.Quantity),
                ExchangeObjectMoveMessage { Quantity: < 0 } move => Withdraw(player, vault, move.ObjectUID, -(long)move.Quantity),
                ExchangeObjectMoveKamaMessage kamas => MoveKamas(player, vault, kamas.Quantity),
                ExchangeObjectTransfertAllFromInvMessage => DepositAll(player, vault, _ => true),
                ExchangeObjectTransfertListFromInvMessage list => DepositAll(player, vault, i => list.Ids.Contains((uint)i.Uid)),
                ExchangeObjectTransfertExistingFromInvMessage => DepositAll(player, vault, i => vault.Items.Any(o => o.Gid == i.Gid)),
                ExchangeObjectTransfertAllToInvMessage => WithdrawAll(player, vault, _ => true),
                ExchangeObjectTransfertListToInvMessage list => WithdrawAll(player, vault, i => list.Ids.Contains((uint)i.Uid)),
                ExchangeObjectTransfertExistingToInvMessage =>
                    WithdrawAll(player, vault, i => player.Inventory.Any(o => o.Gid == i.Gid && o.Position == Dofus2Items.Bag)),
                _ => [],
            };
        }, player);
        return player.Connection.SendAsync([.. answer]);
    }

    // ----- one by one -----------------------------------------------------------------------------------------

    private static List<NetworkMessage> Deposit(Dofus2Player player, Vault vault, long uid, int quantity)
    {
        if (Dofus2Commerce.InBag(player, uid) is not { } item) return [Dofus2Commerce.Error(Dofus2Commerce.Impossible)];
        quantity = Math.Min(quantity, item.Quantity);
        var (stored, _) = Dofus2Items.Receive(vault.Owner, vault.Items, item, quantity);
        return
        [
            Dofus2Commerce.TakeFromBag(player, item, quantity),
            new StorageObjectUpdateMessage { Object = stored.ToObjectItem() },
            Dofus2World.WeightOf(player),
        ];
    }

    private static List<NetworkMessage> Withdraw(Dofus2Player player, Vault vault, long uid, long asked)
    {
        if (vault.Items.FirstOrDefault(i => i.Uid == uid) is not { } item) return [Dofus2Commerce.Error(Dofus2Commerce.Impossible)];
        int quantity = (int)Math.Min(asked, item.Quantity);
        if (Dofus2Commerce.Fits(player, item.Gid, quantity) < quantity) return [Dofus2Commerce.Error(Dofus2Commerce.Overloaded)];
        var got = Dofus2Commerce.PutInBag(player, item, quantity);
        Dofus2Commerce.Take(vault.Items, item, quantity);
        return
        [
            got,
            item.Quantity == 0
                ? new StorageObjectRemoveMessage { ObjectUID = (uint)item.Uid }
                : new StorageObjectUpdateMessage { Object = item.ToObjectItem() },
            Dofus2World.WeightOf(player),
        ];
    }

    /// <summary>Kamas into the vault (positive) or out of it (negative), no more than there are.</summary>
    private static List<NetworkMessage> MoveKamas(Dofus2Player player, Vault vault, int quantity)
    {
        long moved = Math.Clamp((long)quantity, -Math.Max(0, vault.Kamas), Math.Max(0, player.Progress.Kamas));
        if (moved == 0) return [];
        return [Dofus2Commerce.Pay(player, -moved), vault.Pay(moved)];
    }

    // ----- many at once ---------------------------------------------------------------------------------------

    private static List<NetworkMessage> DepositAll(Dofus2Player player, Vault vault, Func<Dofus2Item, bool> which)
    {
        var items = player.Inventory.Where(i => i.Position == Dofus2Items.Bag && which(i)).ToList();
        if (items.Count == 0) return [];
        var stored = new Dictionary<long, Dofus2Item>();
        foreach (var item in items)
        {
            var (kept, _) = Dofus2Items.Receive(vault.Owner, vault.Items, item, item.Quantity);
            stored[kept.Uid] = kept;
            Dofus2Commerce.Take(player.Inventory, item, item.Quantity);
        }
        return
        [
            new ObjectsDeletedMessage { ObjectUID = [.. items.Select(i => (uint)i.Uid)] },
            new StorageObjectsUpdateMessage { ObjectList = [.. stored.Values.Select(i => i.ToObjectItem())] },
            Dofus2World.WeightOf(player),
        ];
    }

    /// <summary>What fits comes out; the client is told when something had to stay.</summary>
    private static List<NetworkMessage> WithdrawAll(Dofus2Player player, Vault vault, Func<Dofus2Item, bool> which)
    {
        var items = vault.Items.Where(which).ToList();
        if (items.Count == 0) return [];
        List<Dofus2Item> gone = [], left = [], added = [], grown = [];
        bool whole = true;
        foreach (var item in items)
        {
            int quantity = Dofus2Commerce.Fits(player, item.Gid, item.Quantity);
            whole &= quantity == item.Quantity;
            if (quantity == 0) continue;
            var (got, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, item, quantity);
            if (created) added.Add(got);
            else if (!added.Contains(got) && !grown.Contains(got)) grown.Add(got);
            Dofus2Commerce.Take(vault.Items, item, quantity);
            (item.Quantity == 0 ? gone : left).Add(item);
        }
        var messages = new List<NetworkMessage>();
        if (added.Count > 0) messages.Add(new ObjectsAddedMessage { Object = [.. added.Select(i => i.ToObjectItem())] });
        if (grown.Count > 0)
            messages.Add(new ObjectsQuantityMessage
            {
                ObjectsUIDAndQty = [.. grown.Select(i => new ObjectItemQuantity { ObjectUID = (uint)i.Uid, Quantity = (uint)i.Quantity })],
            });
        if (gone.Count > 0) messages.Add(new StorageObjectsRemoveMessage { ObjectUIDList = [.. gone.Select(i => (uint)i.Uid)] });
        if (left.Count > 0) messages.Add(new StorageObjectsUpdateMessage { ObjectList = [.. left.Select(i => i.ToObjectItem())] });
        if (added.Count + grown.Count > 0) messages.Add(Dofus2World.WeightOf(player));
        if (!whole) messages.Add(Dofus2Commerce.Info(1, added.Count + grown.Count > 0 ? 266u : 267u));
        return messages;
    }

    // ----- from the bid houses --------------------------------------------------------------------------------

    /// <summary>The kamas of a sale. What it answers is for <see cref="ShowAsync"/>, once the move is done.</summary>
    public static NetworkMessage Credit(long account, long kamas)
    {
        lock (Dofus2Ledger.Gate) return Of(account).Pay(kamas);
    }

    /// <summary>Items that come back to the account. What it answers is for <see cref="ShowAsync"/>.</summary>
    public static NetworkMessage Store(long account, Dofus2Item item, int quantity)
    {
        lock (Dofus2Ledger.Gate)
        {
            var vault = Of(account);
            Dofus2Ledger.Keep(vault.Items);
            var (stored, _) = Dofus2Items.Receive(vault.Owner, vault.Items, item, quantity);
            Dofus2Log.Info(Tag, $"{quantity} of item {item.Gid} come back to a bank");
            return new StorageObjectUpdateMessage { Object = stored.ToObjectItem() };
        }
    }

    /// <summary>Whoever of the account has the vault open sees it arrive.</summary>
    public static Task ShowAsync(long account, NetworkMessage message) => Task.WhenAll(
        Dofus2Commerce.With(w => w.Kind == Dofus2Commerce.Kind.Bank).Where(w => w.Player.Connection.AccountId == account)
            .Select(w => w.Player.Connection.SendAsync(message)));
}
