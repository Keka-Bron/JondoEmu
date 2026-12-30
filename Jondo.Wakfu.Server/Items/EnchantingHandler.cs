using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Items;

/// <summary>
/// What is done to the sockets of the items. Its client asks for a table (dbD.feL) to change the sockets, to give an item up and to
/// lower, take out or change a bonus; new bonuses, more of one and the sublimations go anywhere.
/// </summary>
public sealed class EnchantingHandler(ItemHandler items, Scenery scenery, Action<string> log)
{
    /// <summary>What the companions of a player wear, which is in nobody's bags, and how it is kept: the table takes it like the rest.</summary>
    public Func<WakfuConnection, IEnumerable<OwnedItem>> OnCompanions { get; init; } = _ => [];
    public Action<OwnedItem> KeepOnCompanion { get; init; } = _ => { };

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["SocketBonusesRequest"] = (client, body) => PutBonusesAsync(client, SocketBonusesRequest.Read(body));
        handlers["SocketActionRequest"] = (client, body) =>
        {
            (long uid, var action) = (body.Long(), (SocketAction)body.Byte());
            return DoAsync(client, uid, atTable: true, (item, kind, _) => Enchanting.Changed(item, kind, action, Random.Shared), (error, who, item) => new SocketActionDone(error, who, item, action), () => EnchantingError.WrongAction);
        };
        handlers["SacrificeRequest"] = (client, body) => SacrificeAsync(client, SacrificeRequest.Read(body));
        handlers["SublimationPutRequest"] = (client, body) =>
        {
            (long uid, int with) = (body.Long(), body.Int());
            return DoAsync(client, uid, atTable: false, (item, kind, news) =>
            {
                if (items.Book?.Items.GetValueOrDefault(with) is not { } sublimation || Enchanting.Sublimated(item, kind, sublimation) is not { } after || items.TakeFromAny(client, with, 1) is not { } taken)
                    return null;
                news.AddRange(taken);
                return after;
            }, (error, who, item) => new SublimationPut(error, who, item));
        };
        handlers["SublimationTakeRequest"] = (client, body) =>
        {
            (long uid, bool special) = (body.Long(), body.Bool());
            return DoAsync(client, uid, atTable: false, (item, _, _) => (special ? item.SpecialSublimation : item.Sublimation) == 0 ? null
                : special ? item with { SpecialSublimation = 0 } : item with { Sublimation = 0 }, (error, who, item) => new SublimationTaken(error, who, item));
        };
    }

    private async Task PutBonusesAsync(WakfuConnection client, SocketBonusesRequest asked)
    {
        int left = 0;
        bool away = false;
        await DoAsync(client, asked.Item, atTable: false, (item, kind, news) =>
        {
            (OwnedItem Item, int Cost)? With(bool atTable) => Enchanting.WithBonuses(item, kind, asked.Bonuses, id => items.Book?.Items.GetValueOrDefault(id), atTable);
            if (With(IsAtTable(client)) is not { } done)
            {
                away = With(atTable: true) is not null;
                return null;
            }
            // Its client counts the shards of all the characters that are together, whoever wears the item.
            IReadOnlyList<ItemChange>? paid = done.Cost > 0 ? items.TakeFromAny(client, Enchanting.Shards, done.Cost) : items.AddToAny(client, Enchanting.Shards, -done.Cost, out left);
            if (paid is null)
                return null;
            news.AddRange(paid);
            return done.Item;
        }, (error, who, item) => new SocketBonusesDone(error, who, item), () => away ? EnchantingError.NotAtTable : EnchantingError.WrongBonus);
        if (left > 0 && client.Belongings is { } own)
            await WaitingItems.KeepAsync(client, own.Apart(Enchanting.Shards, left));
    }

    /// <summary>Its client offers whatever is of the same kind and in a bag, bound to somebody or with a lock on it as well, unless it has a sublimation (bsJ.a, bss.dHs).</summary>
    private Task SacrificeAsync(WakfuConnection client, SacrificeRequest asked) => DoAsync(client, asked.Item, atTable: true, (item, kind, news) =>
    {
        if (items.With(client, asked.Other) is not { } belongings || belongings.Find(asked.Other) is not { Bag: > 0, Sublimation: 0, SpecialSublimation: 0 } other || other.Uid == item.Uid || other.Kind != item.Kind
            || Enchanting.Improved(item, kind, asked, Random.Shared, id => items.Book?.Items.GetValueOrDefault(id)?.Sublimation) is not { } after)
            return null;
        news.AddRange(belongings.Remove(other.Uid, 1));
        return after;
    }, (error, who, item) => new SacrificeDone(error, who, item, asked.For));

    private async Task DoAsync(
        WakfuConnection client, long uid, bool atTable, Func<OwnedItem, Item, List<ItemChange>, OwnedItem?> how, Func<EnchantingError, long, ItemSheet?, IToClient> answer,
        Func<EnchantingError>? otherwise = null)
    {
        if (client.Character is not { } character)
            return;
        List<ItemChange> news = [];
        EnchantingError error = items.IsBusy(client) ? EnchantingError.InTrade : atTable && !IsAtTable(client) ? EnchantingError.NotAtTable : EnchantingError.None;
        OwnedItem? after = null;
        long owner = character.Id;                                   // its client looks there for the item, and then reckons again how that one is
        if (error == EnchantingError.None)
        {
            Belongings? belongings = items.With(client, uid);
            if ((belongings is null ? OnCompanions(client).FirstOrDefault(each => each.Uid == uid) : belongings.Find(uid)) is not { Quantity: 1 } item || items.Book?.Items.GetValueOrDefault(item.Kind) is not { } kind)
                error = EnchantingError.NoItem;
            else if ((after = how(item, kind, news)) is null)
                error = otherwise?.Invoke() ?? EnchantingError.WrongItem;
            else
            {
                owner = item.Owner;
                if (belongings is null)
                    KeepOnCompanion(after);
                else
                    belongings.Change(uid, _ => after);
            }
        }

        if (error != EnchantingError.None)
            log($"character {character.Id} cannot enchant {uid}: {error}");
        if (news.Count > 0)
            await client.SendAsync(new InventoryChanges(news, Announced: false));
        await client.SendAsync(answer(error, owner, after?.Sheet));
    }

    private bool IsAtTable(WakfuConnection client) => client.Character is { Place: var place } && scenery.IsBeside(place, ElementKind.EnchantingTable);
}
