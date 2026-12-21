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
    private const int CannotEquipTwice = 2, CannotDestroy = 6, LevelTooLow = 7;

    /// <summary>The slots whose item may show on the character: all but the bag and the pet's.</summary>
    private static bool Shows(int position) => position != Dofus2Items.Bag && position != 8;

    public static async Task SetPositionAsync(Dofus2Player player, long uid, int position, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid);
        if (item is null || item.Position == position) return;
        var template = Dofus2Items.Template(item.Gid);
        var messages = new List<NetworkMessage>();
        bool looks = Shows(item.Position) || Shows(position);

        if (position == Dofus2Items.Bag)
        {
            ToBag(player, item, messages);
        }
        else
        {
            if (template is null || !Dofus2Items.SlotsFor(item.Gid).Contains(position))
            {
                await player.Connection.SendAsync(new ObjectErrorMessage { Reason = CannotEquipTwice });
                return;
            }
            if (template.Level > player.Level)
            {
                await player.Connection.SendAsync(new ObjectErrorMessage { Reason = LevelTooLow });
                return;
            }
            // The same item may not be worn twice (two identical rings, two identical Dofus).
            if (player.Inventory.Any(i => i.Gid == item.Gid && i.Position != Dofus2Items.Bag && i.Position != position))
            {
                await player.Connection.SendAsync(new ObjectErrorMessage { Reason = CannotEquipTwice });
                return;
            }
            if (player.Inventory.FirstOrDefault(i => i.Position == position) is { } worn) ToBag(player, worn, messages);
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
        }

        player.Life = Math.Min(player.Life, player.MaxLife);
        messages.Add(Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        messages.Add(Dofus2World.WeightOf(player));
        await player.Connection.SendAsync([.. messages]);
        if (looks) await Dofus2World.ShowLookAsync(player);
        Dofus2Log.Info(Tag, $"{player.Character.Name} puts item {item.Gid} at {position}");
    }

    /// <summary>Takes an item off: it joins an identical stack in the bag, or lies there on its own.</summary>
    private static void ToBag(Dofus2Player player, Dofus2Item item, List<NetworkMessage> messages)
    {
        var same = player.Inventory.FirstOrDefault(i => i != item && i.Gid == item.Gid && i.Position == Dofus2Items.Bag
                                                        && i.Effects.SequenceEqual(item.Effects));
        if (same is not null)
        {
            same.Quantity += item.Quantity;
            Dofus2Items.Update(same);
            item.Quantity = 0;
            Dofus2Items.Update(item);
            player.Inventory.Remove(item);
            messages.Add(new ObjectDeletedMessage { ObjectUID = (uint)item.Uid });
            messages.Add(new ObjectQuantityMessage { ObjectUID = (uint)same.Uid, Quantity = (uint)same.Quantity });
            return;
        }
        item.Position = Dofus2Items.Bag;
        Dofus2Items.Update(item);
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
        item.Quantity -= quantity;
        Dofus2Items.Update(item);
        var messages = new List<NetworkMessage>();
        if (item.Quantity == 0)
        {
            player.Inventory.Remove(item);
            messages.Add(new ObjectDeletedMessage { ObjectUID = (uint)item.Uid });
        }
        else messages.Add(new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
        if (worn) messages.Add(Dofus2World.StatsOf(player, player.Life = Math.Min(player.Life, player.MaxLife), player.ActionPoints, player.MovementPoints));
        messages.Add(Dofus2World.WeightOf(player));
        await player.Connection.SendAsync([.. messages]);
        if (worn && Shows(item.Position)) await Dofus2World.ShowLookAsync(player);
    }

    /// <summary>Puts items in the bag and tells the client.</summary>
    public static async Task<bool> GiveAsync(Dofus2Player player, int gid, int quantity)
    {
        if (Dofus2Items.Give(player.Character.Id, player.Inventory, gid, quantity) is not { } given) return false;
        await player.Connection.SendAsync(
            given.Created
                ? new ObjectAddedMessage { Object = given.Item.ToObjectItem() }
                : new ObjectQuantityMessage { ObjectUID = (uint)given.Item.Uid, Quantity = (uint)given.Item.Quantity },
            Dofus2World.WeightOf(player));
        return true;
    }

    // ----- drops ----------------------------------------------------------------------------------------------

    private static readonly Regex LevelCondition = new(@"^PL([<>=])(\d+)$");

    /// <summary>
    /// What a won fight drops: each monster's official drop table (the one the 3.x data keeps), limited to items the
    /// 2.07 client knows, each row rolled once per monster, its chance raised by prospecting. Rows whose condition
    /// is anything but the character's level are left out: they belong to quests and seasons of later versions.
    /// </summary>
    public static Dictionary<int, int> Roll(Dofus2Player player, IEnumerable<(int MonsterId, int Grade)> monsters)
    {
        var loot = new Dictionary<int, int>();
        double prospecting = Math.Max(0, player.Total("prospecting")) / 100.0;
        foreach (var (monsterId, grade) in monsters)
        {
            foreach (var drop in DatabaseManager.GetMonsterDrops(monsterId, Math.Max(0, grade - 1)))
            {
                if (!Dofus2Items.Exists(drop.ObjectId) || !Meets(drop.ReceiverCriterion, player.Level)) continue;
                double chance = drop.PercentDrop * (drop.NoProspecting ? 1 : prospecting);
                if (Random.Shared.NextDouble() * 100 < chance) loot[drop.ObjectId] = loot.GetValueOrDefault(drop.ObjectId) + 1;
            }
        }
        return loot;
    }

    private static bool Meets(string criterion, int level)
    {
        if (string.IsNullOrEmpty(criterion)) return true;
        foreach (var part in criterion.Split('&'))
        {
            var m = LevelCondition.Match(part.Trim());
            if (!m.Success) return false;
            int value = int.Parse(m.Groups[2].Value);
            bool ok = m.Groups[1].Value switch { "<" => level < value, ">" => level > value, _ => level == value };
            if (!ok) return false;
        }
        return true;
    }
}
