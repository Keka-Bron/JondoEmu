using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>The chest of each account: its client has the whole of it from the start, and is told what changes.</summary>
public sealed class ChestHandler(IWakfuItems items, IWakfuChests tabs, ItemHandler bags)
{
    private const int LongestName = 15;

    private readonly ConcurrentDictionary<long, AccountChest> _chests = new();

    public ItemNames? Names { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ChestPutRequest"] = (client, body) => ChangeAsync(client, chest => Put(client, chest, ChestPutRequest.Read(body)));
        handlers["ChestTakeRequest"] = (client, body) => ChangeAsync(client, chest => Take(client, chest, ChestTakeRequest.Read(body)));
        handlers["ChestMoveRequest"] = (client, body) => ChangeAsync(client, chest =>
        {
            ChestMoveRequest asked = ChestMoveRequest.Read(body);
            foreach (var (place, quantity, to, toPlace) in asked.Items)
                chest.Move(asked.Tab, place, quantity, to, toPlace);
            return [];
        });
        handlers["ChestKeepRequest"] = (client, body) => ChangeAsync(client, chest =>
        {
            ChestKeepRequest asked = ChestKeepRequest.Read(body);
            chest.Keep(asked.Tab, asked.Places, asked.Kept);
            return [];
        });
        handlers["ChestPlanRequest"] = (client, body) => ChangeAsync(client, chest =>
        {
            ChestPlanRequest asked = ChestPlanRequest.Read(body);
            chest.Plan(asked.Tab, asked.Places);
            return [];
        });
        handlers["ChestSortRequest"] = (client, body) => ChangeAsync(client, chest =>
        {
            ChestSortRequest asked = ChestSortRequest.Read(body);
            chest.Sort(asked.Tab, item => By(asked, item), asked.Ascending);
            return [];
        });
        handlers["ChestLookRequest"] = LookAsync;
        handlers["ChestTabMoveRequest"] = MoveTabAsync;
    }

    /// <summary>How many tabs an account has besides those of everybody.</summary>
    internal Func<long, int> ExtraTabs { get; set; } = _ => 0;

    /// <summary>How many everybody has.</summary>
    internal Func<int> Tabs { get; set; } = () => AccountChest.Tabs;

    private int TabsOf(WakfuConnection client) => Tabs() + (client is { IsSimulated: false, Account: { } account } ? ExtraTabs(account.Id) : 0);

    private AccountChest? Of(WakfuConnection client) =>
        client.Account is { } account && bags.Book is { } book ? _chests.GetOrAdd(account.Id, id => new AccountChest(id, items, tabs, book, TabsOf(client))) : null;

    /// <summary>What there is in the chest of an account has to be looked at again.</summary>
    internal void Forget(long account) => _chests.TryRemove(account, out _);

    /// <summary>Somebody has just come in: its client opens the chest by itself, and needs all of it.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Greeted || Of(client) is not { } chest)
            return;
        IReadOnlyList<ChestTabSheet> sheets;
        lock (chest)
        {
            chest.Grow(TabsOf(client));                  // it may have got another since it was last here
            sheets = chest.Sheets;
        }

        for (int tab = 0; tab < sheets.Count; tab++)
            await client.SendAsync(new AccountChestTabs([sheets[tab]], Last: tab == sheets.Count - 1));
    }

    /// <summary>Changes the chest and tells of it; the client waits for an answer, whatever it is.</summary>
    /// <param name="how">What it does; gives back what changes in the bags.</param>
    private async Task ChangeAsync(WakfuConnection client, Func<AccountChest, IReadOnlyList<ItemChange>> how)
    {
        if (Of(client) is not { } chest || bags.IsBusy(client))
        {
            await client.SendAsync(new AccountChestAnswer(AccountChestAnswer.Failed));
            return;
        }

        IReadOnlyList<ItemChange> inBags;
        AccountChestCells? inChest;
        lock (chest)
            (inBags, inChest) = (how(chest), chest.Changes());
        await ItemHandler.TellAsync(client, client.Character?.Id ?? 0, inBags);
        await client.SendAsync(inChest is not null ? inChest : new AccountChestAnswer(AccountChestAnswer.Silent));
    }

    private IReadOnlyList<ItemChange> Put(WakfuConnection client, AccountChest chest, ChestPutRequest asked)
    {
        List<ItemChange> news = [];
        foreach (var (tab, uid, place, quantity) in asked.Items)
        {
            if (bags.With(client, uid) is not { } belongings || belongings.Find(uid) is not { Bag: > 0, Locked: false } item || belongings.KindOf(item) is { IsOfOneCharacter: true })
                continue;
            int going = Math.Min(Math.Min(quantity, item.Quantity), chest.RoomFor(tab, place, item));
            if (going <= 0)
                continue;
            news.AddRange(belongings.Remove(uid, going));
            chest.Put(tab, place, item with { Uid = going == item.Quantity ? uid : items.NextUid(), Quantity = going });
        }

        return news;
    }

    private IReadOnlyList<ItemChange> Take(WakfuConnection client, AccountChest chest, ChestTakeRequest asked)
    {
        if (bags.BagsOf(client, asked.Character) is not { } belongings)
            return [];
        List<ItemChange> news = [];
        foreach (var (place, quantity, bag, bagPlace) in asked.Items)
        {
            if (chest.At(asked.Tab, place) is not { Quantity: > 0 } item)
                continue;
            int going = Math.Min(quantity, item.Quantity);
            OwnedItem taken = item with { Uid = going == item.Quantity ? item.Uid : items.NextUid(), Owner = belongings.Owner, Quantity = going, Locked = false };
            if (going <= 0 || belongings.PutAt(taken, bag, bagPlace) is not { } put)
                continue;
            news.Add(put);
            chest.Take(asked.Tab, place, going);
        }

        return news;
    }

    private IComparable By(ChestSortRequest asked, OwnedItem item)
    {
        var order = new ItemOrder(bags.Book!, bags.Effects);
        return asked.Order switch
        {
            ChestOrder.Name => Names?.Of(item.Kind, asked.Language) ?? "",
            ChestOrder.Rarity => order.Rarity(item),
            ChestOrder.Type => order.Type(item),
            ChestOrder.Level => order.Level(item),
            ChestOrder.Quantity => item.Quantity,
            ChestOrder.Sockets => ItemOrder.Sockets(item),
            ChestOrder.Sublimations => order.Sublimation(item),
            _ => item.Kind,
        };
    }

    private async Task LookAsync(WakfuConnection client, WireReader body)
    {
        ChestLookRequest asked = ChestLookRequest.Read(body);
        string? name = string.IsNullOrWhiteSpace(asked.Name) ? null : asked.Name.Trim();
        if (name?.Length > LongestName || Of(client)?.Change(asked.Tab, name, asked.Colour, asked.Icon) is not { } tab)
            await client.SendAsync(new AccountChestAnswer(AccountChestAnswer.Failed));
        else
            await client.SendAsync(new AccountChestTabLook(tab.Id, tab.Name, tab.Colour, tab.Icon));
    }

    private async Task MoveTabAsync(WakfuConnection client, WireReader body)
    {
        IReadOnlyList<ChestTab> changed = Of(client)?.MoveTab(body.ShortText(), body.ShortText()) ?? [];
        await client.SendAsync(changed.Count > 0 ? new AccountChestOrder(changed.ToDictionary(tab => tab.Id, tab => tab.Order)) : new AccountChestAnswer(AccountChestAnswer.Silent));
    }
}
