using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server.Items;

/// <summary>What a character has been given without room for it in its bags: it waits until it is put somewhere, broken or given up.</summary>
public sealed class WaitingItems(Action<string> log)
{
    // The 1.94.3 temporary inventory (fqU) rejects a 101st entry.
    private const int Capacity = 100;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["WaitingMoveRequest"] = (client, body) => MoveAsync(client, WaitingMoveRequest.Read(body));
        handlers["WaitingTakeAllRequest"] = TakeAllAsync;
        handlers["WaitingCloseRequest"] = (client, _) =>
        {
            if (client.Waiting.Count > 0 && client.Belongings?.Discard(client.Waiting) != true)
                return Task.CompletedTask;
            if (client.Waiting.Count > 0)
                log($"character {client.Character?.Id} gives up {client.Waiting.Count} items");
            bool full = client.Waiting.Count == Capacity;
            client.Waiting.Clear();
            return full ? RefillAsync(client) : Task.CompletedTask;
        };
    }

    public static async Task KeepAsync(WakfuConnection client, IReadOnlyList<OwnedItem> items)
    {
        if (client.Belongings is not { } bags || client.Character?.Id != bags.Owner)
            return;
        var pending = items.Select(item => item with { Bag = OwnedItem.Pending }).ToArray();
        if (bags.Queue(pending))
            await ShowAsync(client, pending);
    }

    internal static async Task ShowAsync(WakfuConnection client, IReadOnlyList<OwnedItem> items)
    {
        if (items.Count == 0 || client.Character is not { Id: var id } || items.Any(i => i.Owner != id))
            return;
        var visible = items.Where(item => !client.Waiting.Any(w => w.Uid == item.Uid))
            .Take(Capacity - client.Waiting.Count).ToArray();
        if (visible.Length == 0) return;
        client.Waiting.AddRange(visible);
        await client.SendAsync(new ItemsWait(id, [.. visible.Select(item => item.Sheet)]));
    }

    // Only the items the player has actually seen may be discarded on close.
    private static Task RefillAsync(WakfuConnection client) =>
        client.Belongings is { } bags ? ShowAsync(client, bags.Pending()) : Task.CompletedTask;

    private static async Task MoveAsync(WakfuConnection client, WaitingMoveRequest asked)
    {
        if (client is not { Belongings: { } belongings } || client.Waiting.Find(item => item.Uid == asked.Uid) is not { } item || asked.Quantity <= 0)
            return;
        int quantity = Math.Min(asked.Quantity, item.Quantity);
        if (!belongings.Claim(item, quantity, (asked.Bag, asked.Place), out int left, out var changes))
            return;
        await TakenAsync(client, [(item, left)]);
        await client.SendAsync(new InventoryChanges(changes, Announced: false));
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
            if (belongings.Claim(item, item.Quantity, null, out int left, out var changes))
            {
                news.AddRange(changes);
                taken.Add((item, left));
            }
        }

        if (taken.Count == 0)
            return;
        await TakenAsync(client, taken);
        await client.SendAsync(new InventoryChanges(news, Announced: false));
    }

    /// <summary>So many are left of some of those that waited.</summary>
    public static async Task TakenAsync(WakfuConnection client, IReadOnlyList<(OwnedItem Item, int Left)> taken)
    {
        bool full = client.Waiting.Count == Capacity;
        foreach (var (item, left) in taken)
        {
            int place = client.Waiting.IndexOf(item);
            if (place < 0)
                continue;
            if (left > 0)
                client.Waiting[place] = item with { Quantity = left };
            else
                client.Waiting.RemoveAt(place);
        }

        await client.SendAsync(new WaitingTaken(client.Character!.Id, [.. taken.Select(each => (each.Item.Uid, each.Left))]));
        if (full && client.Waiting.Count < Capacity)
            await RefillAsync(client);
    }
}
