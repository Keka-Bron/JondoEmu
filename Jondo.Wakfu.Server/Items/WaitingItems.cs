using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What a character has been given without room for it in its bags: it waits until it is put somewhere, broken or given up.</summary>
public sealed class WaitingItems(Action<string> log)
{
    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["WaitingMoveRequest"] = (client, body) => MoveAsync(client, WaitingMoveRequest.Read(body));
        handlers["WaitingTakeAllRequest"] = TakeAllAsync;
        handlers["WaitingCloseRequest"] = (client, _) =>
        {
            if (client.Waiting.Count > 0)
                log($"character {client.Character?.Id} gives up {client.Waiting.Count} items");
            client.Waiting.Clear();                      // its client has told its player so
            return Task.CompletedTask;
        };
    }

    public static async Task KeepAsync(WakfuConnection client, IReadOnlyList<OwnedItem> items)
    {
        if (client.Character is not { Id: var id })
            return;
        client.Waiting.AddRange(items);
        await client.SendAsync(new ItemsWait(id, [.. items.Select(item => item.Sheet)]));
    }

    private static async Task MoveAsync(WakfuConnection client, WaitingMoveRequest asked)
    {
        if (client is not { Belongings: { } belongings } || client.Waiting.Find(item => item.Uid == asked.Uid) is not { } item || asked.Quantity <= 0)
            return;
        int quantity = Math.Min(asked.Quantity, item.Quantity);
        OwnedItem part = quantity == item.Quantity ? item : item with { Uid = belongings.NextUid(), Quantity = quantity };
        if (belongings.PutAt(part, asked.Bag, asked.Place) is not { } put)
            return;
        await TakenAsync(client, [(item, item.Quantity - quantity)]);
        await client.SendAsync(new InventoryChanges([put], Announced: false));
    }

    private static async Task TakeAllAsync(WakfuConnection client, WireReader body)
    {
        body.Long();                                     // whose they are, and who takes them: only one's own
        body.Long();
        HashSet<long> wanted = [.. Enumerable.Range(0, body.Short()).Select(_ => body.Long())];
        if (client.Belongings is not { } belongings)
            return;
        List<ItemChange> news = [];
        List<(OwnedItem Item, int Left)> taken = [];
        foreach (OwnedItem item in client.Waiting.Where(item => wanted.Contains(item.Uid)).ToList())
        {
            news.AddRange(belongings.Add(item.Kind, item.Quantity, out int left, item));
            if (left < item.Quantity)
                taken.Add((item, left));
        }

        if (taken.Count == 0)
            return;
        await TakenAsync(client, taken);
        await client.SendAsync(new InventoryChanges(news, Announced: false));
    }

    /// <summary>So many are left of some of those that waited.</summary>
    public static Task TakenAsync(WakfuConnection client, IReadOnlyList<(OwnedItem Item, int Left)> taken)
    {
        foreach (var (item, left) in taken)
        {
            int place = client.Waiting.IndexOf(item);
            if (left > 0)
                client.Waiting[place] = item with { Quantity = left };
            else
                client.Waiting.RemoveAt(place);
        }

        return client.SendAsync(new WaitingTaken(client.Character!.Id, [.. taken.Select(each => (each.Item.Uid, each.Left))]));
    }
}
