using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Items;

/// <summary>Bags put in order, items handed between characters of a player and sets made of their pieces.</summary>
public sealed partial class ItemHandler
{
    /// <summary>The use of an item that gives the pieces of a set.</summary>
    private const int Splits = 26;

    /// <summary>For the place of a bag: all of them, as if they were one.</summary>
    private const int EveryBag = byte.MaxValue;

    public ItemNames? Names { get; set; }

    /// <summary>What a character has, if it is the one a player plays or one of its heroes.</summary>
    public Func<WakfuConnection, long, Belongings?> BagsOf { get; set; } = (client, id) => client.Character?.Id == id ? client.Belongings : null;

    /// <summary>What each character that a player leads has: the one it plays first, and then its heroes.</summary>
    public Func<WakfuConnection, IEnumerable<Belongings>> AllOf { get; set; } = client => client.Belongings is { } own ? [own] : [];

    /// <summary>Who has an item or a bag. The client names them by their number alone, whichever of its characters it is that has them.</summary>
    public Belongings? With(WakfuConnection client, long uid) => AllOf(client).FirstOrDefault(each => each.Find(uid) is not null);

    /// <summary>
    /// Out of whose bags so many of each kind come, those of the one a player plays first and then those of its heroes; null when there are
    /// not so many among them all. What is for quests is not lent.
    /// </summary>
    public IReadOnlyList<(Belongings Bags, int Kind, int Quantity)>? Among(WakfuConnection client, IReadOnlyDictionary<int, int> wanted)
    {
        List<Belongings> team = [.. AllOf(client)];
        List<(Belongings, int, int)> all = [];
        foreach (var (kind, quantity) in wanted)
        {
            int left = quantity;
            foreach (Belongings bags in Book?.Items.GetValueOrDefault(kind) is { IsForQuests: true } or { IsForAccountQuests: true } ? team.Take(1) : team)
                if (Math.Min(left, bags.Count(kind)) is > 0 and var some)
                {
                    all.Add((bags, kind, some));
                    left -= some;
                }

            if (left > 0)
                return null;
        }

        return all;
    }

    /// <summary>Takes some of a kind out of the bags of the characters of a player that are together, the one it plays first; null, and nothing done, when there are not so many among them all.</summary>
    public IReadOnlyList<ItemChange>? TakeFromAny(WakfuConnection client, int kind, int quantity)
    {
        List<(Belongings Bags, int Has)> all = [.. AllOf(client).Select(each => (each, each.Count(kind)))];
        if (all.Sum(each => (long)each.Has) < quantity)
            return null;
        List<ItemChange> news = [];
        foreach (var (bags, has) in all)
        {
            int taken = Math.Min(has, quantity);
            if (taken > 0 && bags.Take(kind, taken) is { } gone)
            {
                news.AddRange(gone);
                quantity -= taken;
            }
        }

        return news;
    }

    /// <summary>Puts some of a kind in the bags of whoever has room for them, the one it plays first.</summary>
    /// <param name="left">Those that nobody has room for.</param>
    public IReadOnlyList<ItemChange> AddToAny(WakfuConnection client, int kind, int quantity, out int left)
    {
        List<ItemChange> news = [];
        left = quantity;
        foreach (Belongings bags in AllOf(client))
            if (left > 0)
                news.AddRange(bags.Add(kind, left, out left));
        return news;
    }

    /// <summary>Its client looks by itself for who has each thing: the character only counts for what is for quests.</summary>
    internal static async Task TellAsync(WakfuConnection client, long character, IReadOnlyList<ItemChange> news)
    {
        foreach (IReadOnlyList<ItemChange> part in InTurns(news))
            await client.SendAsync(new InventoryChanges(part, Announced: false) { CharacterId = character });
    }

    /// <summary>
    /// The client keeps one change for each item of a message, the last, and refuses to put what it still has:
    /// what goes from a place to another has to go in one message and come in the next.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<ItemChange>> InTurns(IReadOnlyList<ItemChange> news)
    {
        for (IReadOnlyList<ItemChange> left = news; left.Count > 0;)
        {
            HashSet<long> told = [];
            int first = left.TakeWhile(change => told.Add(change.Uid)).Count();
            yield return [.. left.Take(first)];
            left = [.. left.Skip(first)];
        }
    }

    private async Task SortAsync(WakfuConnection client, SortBagRequest asked)
    {
        if (IsBusy(client) || BagsOf(client, asked.CharacterId) is not { } belongings)
            return;
        const int byKind = 0, byName = 2, byRarity = 4, byType = 6, byLevel = 8, byQuantity = 10, bySockets = 12, byShards = 14, bySublimation = 16;
        if (Book is not { } book)
            return;
        var order = new ItemOrder(book, Effects);
        Func<OwnedItem, IComparable>? key = (asked.Order & ~1) switch
        {
            byKind => item => item.Kind,
            byName => item => Names?.Of(item.Kind, client.Language) ?? "",
            byRarity => order.Rarity,
            byType => order.Type,
            byLevel => order.Level,
            byQuantity => item => item.Quantity,
            bySockets => item => ItemOrder.Sockets(item),
            byShards => item => (ItemOrder.Shards(item), ItemOrder.Sockets(item)),
            bySublimation => order.Sublimation,
            _ => null,
        };
        if (key is null)
            return;
        OwnedItem[] bags = [.. belongings.Bags.Where(bag => asked.Slot == EveryBag || bag.Place == asked.Slot)];
        await TellAsync(client, asked.CharacterId, belongings.Sort(bags, key, fromTheMost: (asked.Order & 1) != 0));
    }

    private async Task HandAsync(WakfuConnection client, HandItemsRequest asked)
    {
        if (asked.To == asked.From || IsBusy(client) || BagsOf(client, asked.From) is not { } from || BagsOf(client, asked.To) is not { } to)
            return;
        var (gone, come) = from.Hand(to, asked.Uids, asked.Bag);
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
