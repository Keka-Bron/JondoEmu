using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>Gives a piece of equipment the looks of another of its family, and its own back.</summary>
public sealed class LookMerger(ItemHandler items, Action<string> log)
{
    /// <summary>What the item that does it is for, and the property of those that take no other looks.</summary>
    private const int Merger = 52, KeepsItsLooks = 25;

    private static readonly WornAt[] Seen = [WornAt.Head, WornAt.Chest, WornAt.Shoulders, WornAt.Back, WornAt.Legs, WornAt.FirstWeapon, WornAt.SecondWeapon];

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["LookMergeRequest"] = (client, body) => MergeAsync(client, LookMergeRequest.Read(body));
        handlers["LookUnmergeRequest"] = (client, body) => UnmergeAsync(client, body.Long());
    }

    private async Task MergeAsync(WakfuConnection client, LookMergeRequest asked)
    {
        if (client is not { Character: { } character } || items.IsBusy(client))
            return;
        // Each of the three can be in the bags of another of its characters.
        if (items.With(client, asked.With) is not { } first || first.Find(asked.With) is not { Bag: > 0 } with || first.KindOf(with)?.Actions.Any(action => action.Kind == Merger) != true
            || items.With(client, asked.Uid) is not { } belongings || items.With(client, asked.Other) is not { } last
            || FamilyOf(belongings, asked.Uid) is not { } family || FamilyOf(last, asked.Other) != family || asked.Uid == asked.Other
            || belongings.Find(asked.Uid) is not { } item || last.Find(asked.Other) is not { } other || LooksOf(other) is var look && (look == item.Kind || look == LooksOf(item)))
        {
            log($"character {character.Id} cannot give {asked.Uid} the looks of {asked.Other}");
            return;
        }

        List<ItemChange> used = [.. first.Remove(with.Uid, 1), .. last.Remove(other.Uid)];
        belongings.Change(item.Uid, each => each with { Look = look });
        await client.SendAsync(new InventoryChanges(used, Announced: false));
        await client.SendAsync(new LookMerged(item.Uid, look));
    }

    private async Task UnmergeAsync(WakfuConnection client, long uid)
    {
        if (items.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Look: not 0, Bag: > 0 })
            return;
        belongings.Change(uid, each => each with { Look = 0 });
        await client.SendAsync(new LookUnmerged(uid));
    }

    private static int LooksOf(OwnedItem item) => item.Look != 0 ? item.Look : item.Kind;

    /// <summary>The family whose looks go with those of an item; null when it is not one that can be merged.</summary>
    private int? FamilyOf(Belongings belongings, long uid)
    {
        if (belongings.Find(uid) is not { Bag: > 0, Quantity: 1, Locked: false } item || belongings.KindOf(item) is not { } kind || kind.Properties.Contains(KeepsItsLooks)
            || items.Book?.Types is not { } types || !types.TryGetValue(kind.Type, out ItemType? type) || type.Positions.Count == 0 || type.Positions.Except(Seen).Any())
            return null;
        while (type.InParent && types.TryGetValue(type.Parent, out ItemType? above))
            type = above;
        return type.Id;
    }
}
