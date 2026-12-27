using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>Two players give each other things and kamas, once both agree with what they see.</summary>
public sealed class ExchangeHandler(ItemHandler items, Population population, Action<string> log)
{
    /// <summary>How far from each other they may be, in cells.</summary>
    private const int Reach = 6;

    private sealed class Side(WakfuConnection who)
    {
        public WakfuConnection Who { get; } = who;
        public Dictionary<long, int> Items { get; } = [];
        public long Kamas { get; set; }
        public bool Ready { get; set; }
    }

    private sealed class Exchange(long id, WakfuConnection from, WakfuConnection to)
    {
        public long Id { get; } = id;
        public Side[] Sides { get; } = [new(from), new(to)];
        public bool Running { get; set; }
        public Side Of(WakfuConnection client) => Sides[0].Who == client ? Sides[0] : Sides[1];
        public Side Other(WakfuConnection client) => Sides[0].Who == client ? Sides[1] : Sides[0];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<WakfuConnection, Exchange> _running = [];
    private long _lastId;

    /// <summary>Whether somebody cannot be asked now: it fights.</summary>
    public Func<WakfuConnection, bool> IsBusy { get; set; } = _ => false;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ExchangeRequest"] = (client, body) => AskAsync(client, body.Long());
        handlers["ExchangeAnswerRequest"] = (client, body) =>
        {
            long id = body.Long();
            return AnswerAsync(client, id, body.Byte() == 0);
        };
        handlers["ExchangeItemAddRequest"] = (client, body) => ExchangeItemRequest.Read(body) is var asked ? PutAsync(client, asked.Uid, asked.Quantity) : Task.CompletedTask;
        handlers["ExchangeItemsAddRequest"] = (client, body) => EachAsync(ExchangeItemsRequest.Read(body).Uids, uid => PutAsync(client, uid, 0));
        handlers["ExchangeItemRemoveRequest"] = (client, body) => ExchangeItemRequest.Read(body) is var asked ? TakeBackAsync(client, asked.Uid, asked.Quantity) : Task.CompletedTask;
        handlers["ExchangeItemsRemoveRequest"] = (client, body) => EachAsync(ExchangeItemsRequest.Read(body).Uids, uid => TakeBackAsync(client, uid, 0));
        handlers["ExchangeKamasRequest"] = (client, body) =>
        {
            body.Long();
            return PayAsync(client, body.Long());
        };
        handlers["ExchangeReadyRequest"] = (client, _) => ReadyAsync(client);
        handlers["ExchangeCancelRequest"] = (client, _) => LeaveAsync(client);
    }

    private static async Task EachAsync(IReadOnlyList<long> uids, Func<long, Task> what)
    {
        foreach (long uid in uids)
            await what(uid);
    }

    public bool IsExchanging(WakfuConnection client)
    {
        lock (_gate)
            return _running.ContainsKey(client);
    }

    private async Task AskAsync(WakfuConnection client, long characterId)
    {
        if (client.Character is not { } character || population.Around(client).FirstOrDefault(each => each != client && each.Character?.Id == characterId) is not { Character: { } other } to)
            return;
        Exchange? exchange = null;
        lock (_gate)
            if (!_running.ContainsKey(client) && !_running.ContainsKey(to) && !IsBusy(client) && !IsBusy(to)
                && Math.Max(Math.Abs(other.Place.X - character.Place.X), Math.Abs(other.Place.Y - character.Place.Y)) <= Reach)
                _running[client] = _running[to] = exchange = new Exchange(++_lastId, client, to);
        if (exchange is null)
        {
            await client.SendAsync(new ExchangeAnswer(0, ExchangeAnswer.Busy, character.Id, other.Id));
            return;
        }

        await client.SendAsync(new ExchangeAnswer(exchange.Id, ExchangeAnswer.Asked, other.Id, character.Id));
        await to.SendAsync(new ExchangeInvitation(exchange.Id, character.Id));
    }

    private async Task AnswerAsync(WakfuConnection client, long id, bool accepted)
    {
        Exchange? exchange;
        lock (_gate)
        {
            if (!_running.TryGetValue(client, out exchange) || exchange.Id != id || exchange.Running)
                return;
            if (accepted && exchange.Sides[1].Who == client)
                exchange.Running = true;
            else
                End(exchange);
        }

        WakfuConnection from = exchange.Sides[0].Who, to = exchange.Sides[1].Who;
        byte answer = exchange.Running ? ExchangeAnswer.Accepted : ExchangeAnswer.Refused;
        long asked = to.Character?.Id ?? 0, asker = from.Character?.Id ?? 0;
        await Population.TellAsync([(from, new ExchangeAnswer(id, answer, asked, asker)), (to, new ExchangeAnswer(id, answer, asked, asker))]);
    }

    private void End(Exchange exchange)
    {
        foreach (Side side in exchange.Sides)
            _running.Remove(side.Who);
    }

    /// <summary>The running exchange of somebody; whatever changes in it, nobody agrees with it yet.</summary>
    private Exchange? Changing(WakfuConnection client)
    {
        if (!_running.TryGetValue(client, out Exchange? exchange) || !exchange.Running)
            return null;
        foreach (Side side in exchange.Sides)
            side.Ready = false;
        return exchange;
    }

    private static Task TellBothAsync(Exchange exchange, IToClient what) => Population.TellAsync(exchange.Sides.Select(side => (side.Who, what)));

    private async Task PutAsync(WakfuConnection client, long uid, int quantity)
    {
        Exchange? exchange;
        OwnedItem? item;
        int more;
        lock (_gate)
        {
            item = client.Belongings?.Find(uid);
            if ((exchange = Changing(client)) is null || item is null || item.Bag is OwnedItem.Worn or OwnedItem.IsBag || client.Belongings!.KindOf(item) is not { CanBeTraded: true })
                return;
            Dictionary<long, int> put = exchange.Of(client).Items;
            more = Math.Min(quantity <= 0 ? item.Quantity : quantity, item.Quantity - put.GetValueOrDefault(uid));
            if (more <= 0)
                return;
            put[uid] = put.GetValueOrDefault(uid) + more;
        }

        await TellBothAsync(exchange, new ExchangeItemAdded(exchange.Id, client.Character!.Id, uid, item.Kind, more));
    }

    private async Task TakeBackAsync(WakfuConnection client, long uid, int quantity)
    {
        Exchange? exchange;
        OwnedItem? item;
        int less;
        lock (_gate)
        {
            if ((exchange = Changing(client)) is null || (item = client.Belongings?.Find(uid)) is null || !exchange.Of(client).Items.TryGetValue(uid, out int put))
                return;
            less = quantity <= 0 ? put : Math.Min(put, quantity);
            if (less == put)
                exchange.Of(client).Items.Remove(uid);
            else
                exchange.Of(client).Items[uid] = put - less;
        }

        await TellBothAsync(exchange, new ExchangeItemRemoved(exchange.Id, client.Character!.Id, uid, item.Kind, less));
    }

    private async Task PayAsync(WakfuConnection client, long kamas)
    {
        Exchange? exchange;
        lock (_gate)
        {
            if ((exchange = Changing(client)) is null || client.Account is not { } account)
                return;
            exchange.Of(client).Kamas = kamas = Math.Clamp(kamas, 0, items.Kamas(account.Id));
        }

        await TellBothAsync(exchange, new ExchangeKamas(exchange.Id, client.Character!.Id, kamas));
    }

    internal Func<WakfuConnection, WakfuConnection, Task> Traded { get; set; } = (_, _) => Task.CompletedTask;

    private async Task ReadyAsync(WakfuConnection client)
    {
        Exchange? exchange;
        bool both;
        lock (_gate)
        {
            if (!_running.TryGetValue(client, out exchange) || !exchange.Running)
                return;
            exchange.Of(client).Ready = true;
            both = exchange.Sides.All(side => side.Ready);
            if (both)
                End(exchange);
        }

        await TellBothAsync(exchange, new ExchangeReady(exchange.Id, client.Character!.Id, Ready: true));
        if (!both)
            return;
        bool done = exchange.Sides.All(CanGive) && exchange.Sides.All(side => HasRoom(exchange.Other(side.Who).Who, side));
        await TellBothAsync(exchange, new ExchangeEnd(exchange.Id, done ? ExchangeEnd.Done : ExchangeEnd.Failed));
        if (!done)
            return;
        log($"exchange {exchange.Id} is done between characters {exchange.Sides[0].Who.Character!.Id} and {exchange.Sides[1].Who.Character!.Id}");
        foreach (Side side in exchange.Sides)
        {
            WakfuConnection to = exchange.Other(side.Who).Who;
            foreach ((long uid, int quantity) in side.Items)
                await items.HandAsync(side.Who, to, uid, quantity);
            if (side.Kamas > 0 && await items.PayAsync(side.Who, -side.Kamas))
                await items.PayAsync(to, side.Kamas);
        }
        if (exchange.Sides.Any(side => side.Kamas > 0 || side.Items.Count > 0))
            await Traded(exchange.Sides[0].Who, exchange.Sides[1].Who);
    }

    private bool CanGive(Side side) => side.Who is { Belongings: { } belongings, Account: { } account }
        && side.Items.All(each => belongings.Find(each.Key)?.Quantity >= each.Value) && items.Kamas(account.Id) >= side.Kamas;

    private static bool HasRoom(WakfuConnection to, Side from) => to.Belongings is { } belongings && belongings.FreePlaces >= from.Items.Count;

    /// <summary>Somebody does not want it any more, or is gone.</summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        Exchange? exchange;
        lock (_gate)
        {
            if (!_running.TryGetValue(client, out exchange))
                return;
            End(exchange);
        }

        IToClient news = exchange.Running ? new ExchangeEnd(exchange.Id, exchange.Sides[0].Who == client ? ExchangeEnd.LeftByFirst : ExchangeEnd.LeftBySecond)
            : new ExchangeAnswer(exchange.Id, ExchangeAnswer.Refused, exchange.Other(client).Who.Character?.Id ?? 0, client.Character?.Id ?? 0);
        await TellBothAsync(exchange, news);
    }
}
