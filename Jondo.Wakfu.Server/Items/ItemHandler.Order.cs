using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>Bags put in order, items handed between characters of a player and sets made of their pieces.</summary>
public sealed partial class ItemHandler
{
    /// <summary>The use of an item that gives the pieces of a set.</summary>
    private const int Splits = 26;

    /// <summary>For the place of a bag: all of them, each by itself.</summary>
    private const int EveryBag = byte.MaxValue;

    public ItemNames? Names { get; set; }

    /// <summary>What a character has, if it is the one a player plays or one of its heroes.</summary>
    public Func<WakfuConnection, long, Belongings?> BagsOf { get; set; } = (client, id) => client.Character?.Id == id ? client.Belongings : null;

    private static Task TellAsync(WakfuConnection client, long character, IReadOnlyList<ItemChange> news) => news.Count == 0 ? Task.CompletedTask
        : client.SendAsync(client.Character?.Id == character ? new InventoryChanges(news, Announced: false) : new HeroInventoryChanges(character, news));

    private async Task SortAsync(WakfuConnection client, SortBagRequest asked)
    {
        if (IsBusy(client) || BagsOf(client, asked.CharacterId) is not { } belongings)
            return;
        const int byKind = 0, byName = 2, byRarity = 4, byType = 6, byLevel = 8, byQuantity = 10, bySockets = 12, byShards = 14, bySublimation = 16;
        Func<OwnedItem, IComparable>? key = (asked.Order & ~1) switch
        {
            byKind => item => item.Kind,
            byName => item => Names?.Of(item.Kind, client.Language) ?? "",
            byRarity => item => belongings.KindOf(item)?.Rarity ?? 0,
            byType => item => belongings.KindOf(item)?.Type ?? 0,
            byLevel => item => belongings.KindOf(item)?.Level ?? 0,
            byQuantity => item => item.Quantity,
            bySockets => item => item.Sockets.Count,
            byShards => item => item.Sockets.Count(socket => socket.Rune != 0),
            bySublimation => item => item.Sublimation,
            _ => null,
        };
        if (key is null)
            return;
        foreach (OwnedItem bag in belongings.Bags.Where(bag => asked.Slot == EveryBag || bag.Place == asked.Slot).ToList())
            await TellAsync(client, asked.CharacterId, belongings.Sort(bag, key, fromTheMost: (asked.Order & 1) != 0));
    }

    private async Task HandAsync(WakfuConnection client, HandItemsRequest asked)
    {
        if (asked.To == asked.From || IsBusy(client) || BagsOf(client, asked.From) is not { } from || BagsOf(client, asked.To) is not { } to)
            return;
        List<ItemChange> gone = [], come = [];
        foreach (long uid in asked.Uids.Distinct())
        {
            if (from.Find(uid) is not { Bag: > 0, Locked: false } item || from.KindOf(item)?.IsOfOneCharacter == true
                || !to.HasRoom(item, item.Quantity))
                continue;
            gone.AddRange(from.Remove(uid));
            come.AddRange(to.Receive(item, asked.Bag));
        }

        await TellAsync(client, asked.From, gone);
        await TellAsync(client, asked.To, come);
    }

    /// <summary>The pieces of a set become the one item that holds them all.</summary>
    private async Task MakeSetAsync(WakfuConnection client, int set, long character)
    {
        if (Book is not { } book || IsBusy(client) || BagsOf(client, character) is not { } belongings || !book.Sets.TryGetValue(set, out ItemSet? pieces)
            || book.Items.Values.FirstOrDefault(item => item.Actions.Any(action => action.Kind == Splits && action.Values is [var of, ..] && int.TryParse(string.Concat(of.Where(char.IsAsciiDigit)), out int which) && which == set)) is not { } whole
            || !pieces.Items.All(piece => belongings.Count(piece) > 0))
            return;
        List<ItemChange> news = [.. pieces.Items.SelectMany(piece => belongings.Take(piece, 1) ?? [])];
        news.AddRange(belongings.Add(whole.Id, 1, out _));
        await TellAsync(client, character, news);
    }
}
