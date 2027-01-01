using System.Text.RegularExpressions;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a 2.x character does with its items: wearing and taking off, destroying, receiving them, and the monsters'
/// drops at the end of a won fight.
/// </summary>
internal static class Dofus2Inventory
{
    private const string Tag = "items";

    // ObjectErrorEnum
    private const int CannotEquipTwice = 2, CannotDestroy = 6, LevelTooLow = 7, CannotUnequip = 9;

    private const int WeaponSlot = 1, ShieldSlot = 15;

    /// <summary>The slots whose item may show on the character: all but the bag.</summary>
    private static bool Shows(int position) => position != Dofus2Items.Bag;

    /// <summary>What is worn changes on a map or while a fight is being prepared.</summary>
    public static bool CanChange(Dofus2Player player) => player.Fight is null || player.Fight.InPlacement;

    public static async Task SetPositionAsync(Dofus2Player player, long uid, int position, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid);
        if (item is null || item.Position == position || quantity > item.Quantity) return;
        if (Refusal(player, item, position) is { } refusal)
        {
            await player.Connection.SendAsync(refusal);
            return;
        }
        if (position != Dofus2Items.Bag && Dofus2LivingObjects.CategoryOf(item.Gid) > 0)
        {
            await Dofus2LivingObjects.AssociateAsync(player, item, position);
            return;
        }
        if (Dofus2Boosts.IsSlot(position))
        {
            await Dofus2Boosts.PutOnAsync(player, item);
            return;
        }

        var before = Worn(player);
        var messages = new List<NetworkMessage>();
        bool looks = Shows(item.Position) || Shows(position);
        Dofus2Ledger.Together(() =>
        {
            if (position == Dofus2Items.Bag)
            {
                ToBag(player, item, messages);
                return;
            }
            foreach (var worn in player.Inventory.Where(i => InTheWay(i, item, position)).ToList()) ToBag(player, worn, messages);
            if (item.Quantity > 1)
            {
                // One of the stack goes on; the rest stays in the bag.
                item.Quantity--;
                Dofus2Items.Update(item);
                var one = Dofus2Items.Split(player.Character.Id, item, position);
                player.Inventory.Add(one);
                messages.Add(new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
                messages.Add(new ObjectAddedMessage { Object = one.ToObjectItem() });
            }
            else
            {
                item.Position = position;
                Dofus2Items.Update(item);
                messages.Add(new ObjectMovementMessage { ObjectUID = (uint)item.Uid, Position = (uint)position });
            }
        }, player);
        await ChangedAsync(player, before, messages, looks);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} puts item {item.Gid} at {position}");
    }

    private static NetworkMessage? Refusal(Dofus2Player player, Dofus2Item item, int position)
    {
        bool living = Dofus2LivingObjects.CategoryOf(item.Gid) > 0;
        if (!CanChange(player) || (player.Fight is not null && (living || Dofus2Boosts.IsSlot(position)))) return Dofus2Belongings.Line(1, 91);
        // A boost ends with its fights: it goes nowhere else.
        if (Dofus2Boosts.IsSlot(item.Position)) return new ObjectErrorMessage { Reason = CannotUnequip };
        if (position == Dofus2Items.Bag || living) return null;
        if (Dofus2Items.Template(item.Gid) is not { } template || !Dofus2Items.SlotsFor(item.Gid).Contains(position))
            return new ObjectErrorMessage { Reason = CannotEquipTwice };
        if (template.Level > player.Level) return new ObjectErrorMessage { Reason = LevelTooLow };
        if (!Dofus2ItemCriteria.Meets(player, template)) return Dofus2Belongings.Line(1, 1);
        // The same item may not be worn twice (two identical rings, two identical Dofus).
        return !Dofus2Boosts.IsSlot(position)
               && player.Inventory.Any(i => i != item && i.Gid == item.Gid && i.Position != Dofus2Items.Bag && i.Position != position)
            ? new ObjectErrorMessage { Reason = CannotEquipTwice } : null;
    }

    /// <summary>What comes off for an item to go on: what was in its slot, and a shield for a two-handed weapon or the other way round.</summary>
    private static bool InTheWay(Dofus2Item worn, Dofus2Item item, int position) =>
        worn != item && (worn.Position == position
            || (position == WeaponSlot && worn.Position == ShieldSlot && Dofus2Items.Template(item.Gid)!.TwoHanded)
            || (position == ShieldSlot && worn.Position == WeaponSlot && Dofus2Items.Template(worn.Gid) is { TwoHanded: true }));

    /// <summary>The sets worn and the weapon in hand, to tell what a change did to them.</summary>
    internal static (Dictionary<int, List<int>> Sets, int Tool) Worn(Dofus2Player player) =>
        (Dofus2ItemSets.Worn(player.Inventory), player.Inventory.FirstOrDefault(i => i.Position == WeaponSlot)?.Gid ?? 0);

    /// <summary>Something went on or came off: the sets, the sheet, the bars, the look, and the fighter of a fight being prepared.</summary>
    internal static async Task ChangedAsync(Dofus2Player player, (Dictionary<int, List<int>> Sets, int Tool) before,
        List<NetworkMessage> messages, bool looks)
    {
        looks |= Dofus2Wearing.Settle(player, messages);
        var now = Worn(player);
        player.FitLife();
        messages.AddRange(Dofus2ItemSets.Changes(before.Sets, now.Sets));
        messages.Add(Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
        if (player.Fight is { } fight) await fight.RedressAsync(player);
        else if (looks) await Dofus2World.ShowLookAsync(player);
        if (now.Tool != before.Tool && Dofus2JobHooks.ToolChanged is { } changed) await changed(player);
        // A new most life starts the regeneration the client draws over.
        await Dofus2Social.RestAsync(player);
    }

    /// <summary>Takes an item off: it joins an identical stack in the bag, or lies there on its own.</summary>
    internal static void ToBag(Dofus2Player player, Dofus2Item item, List<NetworkMessage> messages)
    {
        var same = Dofus2Ledger.Together(() =>
        {
            var there = player.Inventory.FirstOrDefault(i => i != item && i.Gid == item.Gid && i.Position == Dofus2Items.Bag
                                                             && i.Effects.SequenceEqual(item.Effects));
            if (there is not null)
            {
                there.Quantity += item.Quantity;
                Dofus2Items.Update(there);
                Dofus2Items.Consume(item);
                player.Inventory.Remove(item);
                return there;
            }
            item.Position = Dofus2Items.Bag;
            Dofus2Items.Update(item);
            return null;
        }, player);
        if (same is not null)
        {
            messages.Add(new ObjectDeletedMessage { ObjectUID = (uint)item.Uid });
            messages.Add(new ObjectQuantityMessage { ObjectUID = (uint)same.Uid, Quantity = (uint)same.Quantity });
            return;
        }
        messages.Add(new ObjectMovementMessage { ObjectUID = (uint)item.Uid, Position = Dofus2Items.Bag });
    }

    public static async Task DestroyAsync(Dofus2Player player, long uid, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid);
        if (item is null || quantity <= 0 || quantity > item.Quantity)
        {
            await player.Connection.SendAsync(new ObjectErrorMessage { Reason = CannotDestroy });
            return;
        }
        bool worn = item.Position != Dofus2Items.Bag;
        if (worn && !CanChange(player))
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 91));
            return;
        }
        var before = Worn(player);
        var messages = new List<NetworkMessage>();
        Take(player, item, quantity, messages);
        await LostAsync(player, item, worn, before, messages);
    }

    /// <summary>Tells the character what an item that left it changes: the load and the bars, and all it wears if it was worn.</summary>
    internal static async Task LostAsync(Dofus2Player player, Dofus2Item item, bool worn, (Dictionary<int, List<int>> Sets, int Tool) before,
        List<NetworkMessage> messages)
    {
        if (worn)
        {
            await ChangedAsync(player, before, messages, Shows(item.Position));
            if (Dofus2Boosts.IsSlot(item.Position)) await Dofus2World.ShowAgainAsync(player);
            return;
        }
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
    }

    /// <summary>So many of a stack leave the character: what the client is told goes to the caller's messages.</summary>
    public static void Take(Dofus2Player player, Dofus2Item item, int quantity, List<NetworkMessage> messages)
    {
        lock (Dofus2Ledger.Gate) Dofus2Commerce.Take(player.Inventory, item, Math.Min(quantity, item.Quantity));
        messages.Add(item.Quantity > 0
            ? new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity }
            : new ObjectDeletedMessage { ObjectUID = (uint)item.Uid });
    }

    /// <summary>Puts items in the bag and tells the client.</summary>
    public static async Task<bool> GiveAsync(Dofus2Player player, int gid, int quantity, bool best = false)
    {
        var messages = new List<NetworkMessage>();
        if (!Give(player, gid, quantity, messages, best)) return false;
        await GivenAsync(player, gid, messages);
        return true;
    }

    // A transformation, a follower or a blessing acts from a slot of its own and the client offers no way to put it
    // there (none is usable in Items.d2o): it goes straight to it, as the ones that come out of sweets do.
    private static bool GoesToItsSlot(int gid) =>
        Dofus2Items.Template(gid) is { Usable: false } boost && Dofus2ItemEffects.IsBoost(boost);

    /// <summary>Puts items in the bag and leaves what the client is told in the caller's messages, for <see cref="GivenAsync"/>.</summary>
    internal static bool Give(Dofus2Player player, int gid, int quantity, List<NetworkMessage> messages, bool best = false)
    {
        if (GoesToItsSlot(gid)) return Dofus2Boosts.Give(player, gid, messages);
        if (Dofus2Items.Give(player.Character.Id, player.Inventory, gid, quantity, best) is not { } given) return false;
        messages.Add(given.Created
            ? new ObjectAddedMessage { Object = given.Item.ToObjectItem() }
            : new ObjectQuantityMessage { ObjectUID = (uint)given.Item.Uid, Quantity = (uint)given.Item.Quantity });
        return true;
    }

    /// <summary>Tells the character what <see cref="Give"/> put in its bag.</summary>
    internal static Task GivenAsync(Dofus2Player player, int gid, List<NetworkMessage> messages) => GoesToItsSlot(gid)
        ? Dofus2Boosts.SendAsync(player, messages, looks: true)
        : player.Connection.SendAsync([.. messages, Dofus2World.WeightOf(player), .. Dofus2ShortcutBars.Follow(player)]);

    // ----- drops ----------------------------------------------------------------------------------------------

    private static readonly Regex LevelCondition = new(@"^PL([<>=])(\d+)$");
    private static readonly Regex JobCondition = new(@"^PJ=(\d+)$");

    /// <summary>
    /// What a won fight drops: each monster's official drop table (the one the 3.x data keeps), limited to items the
    /// 2.07 client knows, each row rolled once per monster, its chance raised by prospecting. Rows whose condition
    /// is anything but the character's level or its jobs are left out: they belong to quests and seasons of later versions.
    /// </summary>
    public static Dictionary<int, int> Roll(Dofus2Player player, IEnumerable<(int MonsterId, int Grade)> monsters) =>
        Roll(player.Total("prospecting"), player.Level, monsters, hasJob: job => Dofus2Jobs.LevelOf(player, job) > 0);

    public static Dictionary<int, int> Roll(int prospectingPoints, int level, IEnumerable<(int MonsterId, int Grade)> monsters,
        double bonus = 1, Func<int, bool>? hasJob = null)
    {
        var loot = new Dictionary<int, int>();
        double prospecting = Math.Max(0, prospectingPoints) / 100.0;
        foreach (var (monsterId, grade) in monsters)
        {
            foreach (var drop in DatabaseManager.GetMonsterDrops(monsterId, Math.Max(0, grade - 1)))
            {
                if (!Dofus2Items.Exists(drop.ObjectId) || !Meets(drop.ReceiverCriterion, level, hasJob ?? (_ => false))) continue;
                double chance = drop.PercentDrop * (drop.NoProspecting ? 1 : prospecting) * bonus;
                if (Random.Shared.NextDouble() * 100 < chance) loot[drop.ObjectId] = loot.GetValueOrDefault(drop.ObjectId) + 1;
            }
        }
        return loot;
    }

    internal static bool Meets(string criterion, int level, Func<int, bool> hasJob)
    {
        if (string.IsNullOrEmpty(criterion)) return true;
        foreach (var part in criterion.Split('&'))
        {
            // Subscribers only, which everybody is here; and those who have a job.
            if (part.Trim() == "PZ=1") continue;
            if (JobCondition.Match(part.Trim()) is { Success: true } job)
            {
                if (!hasJob(int.Parse(job.Groups[1].Value))) return false;
                continue;
            }
            var m = LevelCondition.Match(part.Trim());
            if (!m.Success) return false;
            int value = int.Parse(m.Groups[2].Value);
            bool ok = m.Groups[1].Value switch { "<" => level < value, ">" => level > value, _ => level == value };
            if (!ok) return false;
        }
        return true;
    }
}
