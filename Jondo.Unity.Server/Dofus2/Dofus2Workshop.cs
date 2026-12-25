using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The workshops: a crafter alone at his bench, or with the customer who brings him the ingredients. Here is what lies
/// on the bench and who may put it there; what comes of it is in Dofus2Craft.cs and Dofus2Smithmagic.cs.
/// </summary>
internal sealed partial class Dofus2Jobs
{
    /// <summary>ExchangeErrorEnum.</summary>
    private const int RequestImpossible = 1, TargetOccupied = 2, ToolNotEquipped = 3, BagOverloaded = 5;

    /// <summary>What the windows of an exchange are closed with, as in Dofus2Trades.</summary>
    private const uint ExchangeDialog = 5;

    /// <summary>What <see cref="Dofus2Player.Dialog"/> holds while at a bench or the directory, so that nobody else calls.</summary>
    private const uint WorkshopDialog = 5;

    private const int PotionType = 26;

    /// <summary>Everyone at a bench, the crafter and his customer alike.</summary>
    private static readonly ConcurrentDictionary<long, Bench> Benches = new();

    /// <summary>A quantity of an item, which stays in its owner's bag until the work is done.</summary>
    private sealed class Stake(Dofus2Player owner, Dofus2Item item)
    {
        public Dofus2Player Owner { get; } = owner;
        public Dofus2Item Item { get; } = item;
        public int Quantity { get; set; }

        public ObjectItem Shown()
        {
            var shown = Item.ToObjectItem();
            shown.Quantity = (uint)Quantity;
            return shown;
        }

        /// <summary>Whether the bag still holds enough of it, so many times over.</summary>
        public bool Holds(int times = 1) => Item.Position == Dofus2Items.Bag && Item.Quantity >= Quantity * times && Owner.Inventory.Contains(Item);
    }

    private sealed class Bench(Dofus2Player crafter, Dofus2Skill skill, Dofus2Player? customer = null, Dofus2Player? asker = null)
    {
        public Dofus2Player Crafter { get; } = crafter;
        public Dofus2Player? Customer { get; } = customer;
        public Dofus2Player? Asker { get; } = asker;
        public Dofus2Skill Skill { get; } = skill;

        /// <summary>The other has accepted, so the windows are open.</summary>
        public bool Started { get; set; } = customer is null;

        public int Count { get; set; } = 1;
        public bool Working { get; set; }
        public bool StopAsked { get; set; }

        public List<Stake> Table { get; } = [];

        /// <summary>Smithmagic for another: what the customer hands over, for the crafter to use.</summary>
        public List<Stake> Bag { get; } = [];
        public bool CrafterMayUseHisOwn { get; set; }

        public HashSet<Dofus2Player> Ready { get; } = [];

        /// <summary>The price: whatever comes of it, and more only for a success.</summary>
        public Payment Always { get; } = new();
        public Payment OnSuccess { get; } = new();

        public IEnumerable<Dofus2Player> Both => Customer is null ? [Crafter] : [Crafter, Customer];
        public Dofus2Player Beneficiary => Customer ?? Crafter;

        public int Slots => Skill.IsForAll ? 8 : Dofus2JobData.SlotsAt(LevelOf(Crafter, Skill.Job));

        public Task SendAsync(params NetworkMessage[] messages) => Task.WhenAll(Both.Select(p => p.Connection.SendAsync(messages)));

        /// <summary>The same message for both, each told whose side it happened on.</summary>
        public Task SendAsync(Dofus2Player actor, Func<bool, NetworkMessage> message) =>
            Task.WhenAll(Both.Select(p => p.Connection.SendAsync(message(p != actor))));

        /// <summary>How much of an item is already lying on the bench or in the price.</summary>
        public int Staked(Dofus2Item item) => new[] { Table, Bag, Always.Items, OnSuccess.Items }.SelectMany(l => l)
            .Where(s => s.Item == item).Sum(s => s.Quantity);
    }

    private sealed class Payment
    {
        public long Kamas { get; set; }
        public List<Stake> Items { get; } = [];
    }

    private static Bench? BenchOf(Dofus2Player player) => Benches.GetValueOrDefault(player.Character.Id);

    private static async Task OpenWorkshopAsync(Dofus2Player player, Dofus2Skill skill)
    {
        var bench = new Bench(player, skill);
        if (!Benches.TryAdd(player.Character.Id, bench)) return;
        player.Dialog = WorkshopDialog;
        await player.Connection.SendAsync(new ExchangeStartOkCraftWithInformationMessage { NbCase = (uint)bench.Slots, SkillId = (uint)skill.Id });
    }

    private static bool HandlesBench(Dofus2Player player, NetworkMessage message) => BenchOf(player) is not null && message
        is ExchangeObjectMoveMessage or ExchangeObjectUseInWorkshopMessage or ExchangeReplayMessage or ExchangeReplayStopMessage
        or ExchangeReadyMessage or ExchangeAcceptMessage or LeaveDialogRequestMessage or ExchangeMultiCraftSetCrafterCanUseHisRessourcesMessage
        or ExchangeItemGoldAddAsPaymentMessage or ExchangeItemObjectAddAsPaymentMessage;

    private static async Task BenchAsync(Dofus2Player player, NetworkMessage message)
    {
        if (BenchOf(player) is not { } bench) return;
        switch (message)
        {
            case LeaveDialogRequestMessage:
                await CloseBenchAsync(player);
                return;
            case ExchangeAcceptMessage:
                await AcceptAsync(bench, player);
                return;
        }
        if (!bench.Started) return;
        if (message is ExchangeReplayStopMessage || bench.Working && message is ExchangeReadyMessage { Ready: false })
        {
            bench.StopAsked = true;
            return;
        }
        // What is being worked on stays where it is.
        if (bench.Working) return;
        switch (message)
        {
            case ExchangeObjectMoveMessage move:
                await MoveAsync(bench, player, move.ObjectUID, move.Quantity);
                break;
            case ExchangeObjectUseInWorkshopMessage use when player == bench.Crafter && bench.Customer is not null:
                await UseFromBagAsync(bench, use.ObjectUID, use.Quantity);
                break;
            case ExchangeReplayMessage replay when replay.Count is -1 or > 0:
                bench.Count = replay.Count;
                await UnreadyAsync(bench);
                await bench.SendAsync(new ExchangeReplayCountModifiedMessage { Count = bench.Count });
                break;
            case ExchangeReadyMessage ready:
                await ReadyAsync(bench, player, ready.Ready);
                break;
            case ExchangeMultiCraftSetCrafterCanUseHisRessourcesMessage allow when player == bench.Customer:
                bench.CrafterMayUseHisOwn = allow.Allow;
                await bench.SendAsync(new ExchangeMultiCraftCrafterCanUseHisRessourcesMessage { Allowed = allow.Allow });
                break;
            case ExchangeItemGoldAddAsPaymentMessage gold when player == bench.Customer:
                await PayKamasAsync(bench, player, gold.PaymentType, gold.Quantity);
                break;
            case ExchangeItemObjectAddAsPaymentMessage item when player == bench.Customer:
                await PayItemAsync(bench, player, item);
                break;
        }
    }

    /// <summary>Either of the two leaves (or refuses): the bench is put away for both, and nothing has changed hands.</summary>
    private static async Task CloseBenchAsync(Dofus2Player player)
    {
        if (BenchOf(player) is not { } bench) return;
        bench.StopAsked = true;
        foreach (var one in bench.Both)
            if (Benches.TryRemove(new KeyValuePair<long, Bench>(one.Character.Id, bench)) && one.Dialog == WorkshopDialog) one.Dialog = 0;
        await bench.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = false });
    }

    /// <summary>A level gained at the bench may give another slot at once.</summary>
    private static async Task SlotsGrewAsync(Dofus2Player player, int job, int before, int after)
    {
        int slots = Dofus2JobData.SlotsAt(after);
        if (slots > Dofus2JobData.SlotsAt(before) && BenchOf(player) is { } bench && bench.Crafter == player && bench.Skill.Job == job)
            await bench.SendAsync(new ExchangeCraftSlotCountIncreasedMessage { NewMaxSlot = (uint)slots });
    }

    // ----- what lies on the bench -----------------------------------------------------------------------------

    private static bool IsSignature(Dofus2Item item) => item.Gid == Forgemagic.SignatureRune;

    private static bool MaySign(Bench bench) => !bench.Skill.IsForAll && LevelOf(bench.Crafter, bench.Skill.Job) == Dofus2JobData.MaxLevel;

    /// <summary>The three slots of smithmagic: the item, the rune or potion, and the signature.</summary>
    private enum Slot { None, Item, Rune, Signature }

    private static Slot SlotOf(Dofus2Skill skill, Dofus2Item item) => Dofus2Items.Template(item.Gid) is not { } template ? Slot.None
        : IsSignature(item) ? Slot.Signature
        : template.TypeId == skill.Modifies ? Slot.Item
        : template.TypeId == PotionType || template.TypeId == Forgemagic.RuneType && !skill.Repair ? Slot.Rune : Slot.None;

    /// <summary>Whether an item may be put on the table as it stands.</summary>
    private static bool Fits(Bench bench, Dofus2Player player, Dofus2Item item)
    {
        if (IsSignature(item) && bench.Skill.Crafts.Count == 0 && !bench.Skill.IsSmithmagic) return false;
        if (IsSignature(item)) return player == bench.Crafter && MaySign(bench) && bench.Table.All(s => !IsSignature(s.Item));
        if (bench.Skill.IsCrushing) return Dofus2Items.SlotsFor(item.Gid).Length > 0;
        if (bench.Skill.IsSmithmagic)
        {
            var slot = SlotOf(bench.Skill, item);
            return slot != Slot.None && bench.Table.All(s => SlotOf(bench.Skill, s.Item) != slot || slot == Slot.Rune && s.Item == item);
        }
        return bench.Table.Where(s => !IsSignature(s.Item)).Select(s => s.Item.Gid).Append(item.Gid).Distinct().Count() <= bench.Slots;
    }

    private static async Task MoveAsync(Bench bench, Dofus2Player player, uint uid, int quantity)
    {
        if (player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag) is not { } item || quantity == 0) return;
        if (bench is { Customer: not null, Skill.IsSmithmagic: true })
        {
            if (player == bench.Customer)
            {
                await FillBagAsync(bench, player, item, quantity);
                return;
            }
            // The crafter works on what he is handed, with runes of his own only if he is let.
            if (quantity > 0 && !IsSignature(item) && !(bench.CrafterMayUseHisOwn && SlotOf(bench.Skill, item) == Slot.Rune)) return;
        }
        await PutAsync(bench, player, item, quantity, item.Quantity - bench.Staked(item));
    }

    /// <summary>Adds to the table, or takes from it; both see it, and nobody is ready any more.</summary>
    private static async Task<bool> PutAsync(Bench bench, Dofus2Player owner, Dofus2Item item, int quantity, int free)
    {
        var stake = bench.Table.FirstOrDefault(s => s.Item == item);
        if (quantity > 0)
        {
            quantity = Math.Min(quantity, free);
            if (quantity <= 0 || stake is null && !Fits(bench, owner, item)) return false;
            bool one = IsSignature(item) || bench.Skill.IsSmithmagic && SlotOf(bench.Skill, item) == Slot.Item;
            if (one && stake is not null) return false;
            if (one) quantity = 1;
        }
        else if (stake is null) return false;
        bool added = stake is null;
        if (stake is null) bench.Table.Add(stake = new Stake(owner, item));
        stake.Quantity = Math.Max(0, stake.Quantity + quantity);
        if (stake.Quantity == 0) bench.Table.Remove(stake);
        await bench.SendAsync(owner, remote => stake.Quantity == 0
            ? new ExchangeObjectRemovedMessage { Remote = remote, ObjectUID = (uint)item.Uid }
            : added ? new ExchangeObjectAddedMessage { Remote = remote, Object = stake.Shown() }
            : new ExchangeObjectModifiedMessage { Remote = remote, Object = stake.Shown() });
        // Smithmagic for another goes on while its customer is ready: only the crafter handles the table there.
        if (bench.Customer is not null && !bench.Skill.IsSmithmagic) await UnreadyAsync(bench);
        return true;
    }

    private static async Task FillBagAsync(Bench bench, Dofus2Player customer, Dofus2Item item, int quantity)
    {
        if (bench.Ready.Contains(customer)) return;
        var stake = bench.Bag.FirstOrDefault(s => s.Item == item);
        if (quantity > 0)
        {
            quantity = Math.Min(quantity, item.Quantity - bench.Staked(item));
            if (quantity <= 0 || SlotOf(bench.Skill, item) == Slot.None) return;
        }
        else if (stake is null) return;
        await ChangeBagAsync(bench, customer, item, quantity);
    }

    private static Task ChangeBagAsync(Bench bench, Dofus2Player customer, Dofus2Item item, int quantity)
    {
        var stake = bench.Bag.FirstOrDefault(s => s.Item == item);
        bool added = stake is null;
        if (stake is null) bench.Bag.Add(stake = new Stake(customer, item));
        stake.Quantity = Math.Max(0, stake.Quantity + quantity);
        if (stake.Quantity == 0) bench.Bag.Remove(stake);
        return bench.SendAsync(customer, remote => stake.Quantity == 0
            ? new ExchangeObjectRemovedFromBagMessage { Remote = remote, ObjectUID = (uint)item.Uid }
            : added ? new ExchangeObjectPutInBagMessage { Remote = remote, Object = stake.Shown() }
            : new ExchangeObjectModifiedInBagMessage { Remote = remote, Object = stake.Shown() });
    }

    /// <summary>
    /// The crafter takes something from the customer's bag to the table, or gives it back. His client also names his own
    /// things this way when they are dragged instead of double clicked.
    /// </summary>
    private static async Task UseFromBagAsync(Bench bench, uint uid, int quantity)
    {
        var customer = bench.Customer!;
        if (!bench.Ready.Contains(customer) || quantity == 0) return;
        var from = quantity > 0 ? bench.Bag : bench.Table;
        if (from.FirstOrDefault(s => s.Item.Uid == uid && s.Owner == customer) is not { } stake)
        {
            await MoveAsync(bench, bench.Crafter, uid, quantity);
            return;
        }
        int moved = Math.Min(Math.Abs(quantity), stake.Quantity);
        if (quantity > 0)
        {
            int before = bench.Table.FirstOrDefault(s => s.Item == stake.Item)?.Quantity ?? 0;
            if (!await PutAsync(bench, customer, stake.Item, moved, stake.Quantity)) return;
            await ChangeBagAsync(bench, customer, stake.Item, before - bench.Table.First(s => s.Item == stake.Item).Quantity);
        }
        else
        {
            await PutAsync(bench, customer, stake.Item, -moved, 0);
            await ChangeBagAsync(bench, customer, stake.Item, moved);
        }
    }

    // ----- ready ----------------------------------------------------------------------------------------------

    private static async Task UnreadyAsync(Bench bench)
    {
        foreach (var one in bench.Ready.ToList())
        {
            bench.Ready.Remove(one);
            await bench.SendAsync(new ExchangeIsReadyMessage { Id = (uint)one.ActorId, Ready = false });
        }
    }

    private static async Task ReadyAsync(Bench bench, Dofus2Player player, bool ready)
    {
        if (bench.Customer is null)
        {
            if (ready) StartWork(bench);
            return;
        }
        if (bench.Skill.IsSmithmagic && player == bench.Crafter)
        {
            if (ready && bench.Ready.Contains(bench.Customer)) StartWork(bench);
            return;
        }
        if (ready) bench.Ready.Add(player);
        else bench.Ready.Remove(player);
        await bench.SendAsync(new ExchangeIsReadyMessage { Id = (uint)player.ActorId, Ready = ready });
        if (bench.Skill.IsSmithmagic)
        {
            // He takes his things back: what the crafter had on the table returns to the bag.
            if (!ready)
                foreach (var stake in bench.Table.Where(s => s.Owner == player).ToList())
                {
                    int quantity = stake.Quantity;
                    await PutAsync(bench, player, stake.Item, -quantity, 0);
                    await ChangeBagAsync(bench, player, stake.Item, quantity);
                }
        }
        else if (bench.Ready.Count == 2) StartWork(bench);
    }

    /// <summary>
    /// The work runs beside the connection, which has to go on reading: a series takes its time, and either of them may
    /// stop it or leave.
    /// </summary>
    private static void StartWork(Bench bench)
    {
        // Each of the two answers on a connection of its own: only one of them starts it.
        lock (bench)
        {
            if (bench.Working) return;
            bench.Working = true;
        }
        bench.StopAsked = false;
        _ = RunAsync();

        async Task RunAsync()
        {
            try
            {
                if (bench.Skill.IsSmithmagic) await SmithmagicAsync(bench);
                else if (bench.Skill.IsCrushing) await CrushAsync(bench);
                else if (bench.Skill.Id == Dofus2JobData.WrapGift) await WrapAsync(bench);
                else await CraftAsync(bench);
            }
            catch (Exception e)
            {
                Dofus2Log.Warn(Tag, $"workshop {bench.Skill.Id}: {e.Message}");
            }
            finally
            {
                bench.Working = false;
                bench.Count = 1;
            }
            if (bench is { Customer: not null, Skill.IsSmithmagic: false }) await UnreadyAsync(bench);
        }
    }

    private static bool StillOpen(Bench bench) => BenchOf(bench.Crafter) == bench;

    /// <summary>Takes a quantity out of a bag for good.</summary>
    private static NetworkMessage Consume(Dofus2Player owner, Dofus2Item item, int quantity) =>
        Dofus2Commerce.TakeFromBag(owner, item, quantity);

    private static NetworkMessage Put(Dofus2Player owner, Dofus2Item item, int quantity) => Dofus2Commerce.PutInBag(owner, item, quantity);

    private static ObjectItemNotInContainer Described(Dofus2Item item, int quantity = 1) => new()
    {
        ObjectGID = (uint)item.Gid, ObjectUID = (uint)item.Uid, Quantity = (uint)quantity, Effects = item.ToObjectItem().Effects,
    };
}
