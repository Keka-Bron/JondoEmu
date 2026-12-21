using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Trades between characters of the 2.x world: one asks another on its map, the other accepts, each puts items
/// of its bag and kamas on the table, and when both say they are ready everything changes hands at once. Any change
/// on the table takes back both "ready"; either side can leave, and nothing moves.
/// </summary>
internal static class Dofus2Trades
{
    private const string Tag = "trades";

    /// <summary>ExchangeTypeEnum.PLAYER_TRADE.</summary>
    private const int PlayerTrade = 1;

    private const int Impossible = 1, Occupied = 2, Overloaded = 5;

    private sealed class Side(Dofus2Player player)
    {
        public Dofus2Player Player { get; } = player;
        /// <summary>What it puts on the table: item uid and quantity.</summary>
        public Dictionary<long, int> Items { get; } = [];
        public long Kamas { get; set; }
        public bool Ready { get; set; }
    }

    private sealed class Trade(Dofus2Player source, Dofus2Player target)
    {
        public Side Source { get; } = new(source);
        public Side Target { get; } = new(target);
        public bool Started { get; set; }
        public Side Of(Dofus2Player player) => Source.Player == player ? Source : Target;
        public Side Other(Dofus2Player player) => Source.Player == player ? Target : Source;
    }

    private static readonly object Gate = new();
    private static readonly List<Trade> Trades = [];

    private static Trade? TradeOf(Dofus2Player player) =>
        Trades.FirstOrDefault(t => t.Source.Player == player || t.Target.Player == player);

    /// <summary>Whether the character is asking for, answering or in a trade.</summary>
    public static bool Busy(Dofus2Player player)
    {
        lock (Gate) return TradeOf(player) is not null;
    }

    public static bool Handles(NetworkMessage message) => message is ExchangePlayerRequestMessage or ExchangeAcceptMessage
        or ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeReadyMessage;

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        ExchangePlayerRequestMessage ask => AskAsync(player, ask.ExchangeType, ask.Target),
        ExchangeAcceptMessage => AcceptAsync(player),
        ExchangeObjectMoveMessage move => MoveItemAsync(player, move.ObjectUID, move.Quantity),
        ExchangeObjectMoveKamaMessage kamas => MoveKamasAsync(player, kamas.Quantity),
        ExchangeReadyMessage ready => ReadyAsync(player, ready.Ready),
        _ => Task.CompletedTask,
    };

    // ----- asking and answering -------------------------------------------------------------------------------

    private static async Task AskAsync(Dofus2Player source, int type, uint targetId)
    {
        var target = Dofus2World.OnMap(source.MapId, targetId);
        if (type != PlayerTrade || target is null || target == source)
        {
            await source.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = Impossible });
            return;
        }
        bool busy(Dofus2Player p) => p.Fight is not null || p.Dialog != 0 || Dofus2Duels.Busy(p);
        lock (Gate)
        {
            if (TradeOf(source) is null && TradeOf(target) is null && !busy(source) && !busy(target))
            {
                Trades.Add(new Trade(source, target));
                target = target!;
            }
            else target = null;
        }
        if (target is null)
        {
            await source.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = Occupied });
            return;
        }
        var asked = new ExchangeRequestedTradeMessage { ExchangeType = PlayerTrade, Source = (uint)source.ActorId, Target = (uint)target.ActorId };
        await Task.WhenAll(source.Connection.SendAsync(asked), target.Connection.SendAsync(asked));
        Dofus2Log.Info(Tag, $"{source.Character.Name} asks {target.Character.Name} to trade");
    }

    private static async Task AcceptAsync(Dofus2Player target)
    {
        Trade? trade;
        lock (Gate)
        {
            trade = TradeOf(target);
            if (trade is null || trade.Started || trade.Target.Player != target) return;
            trade.Started = true;
        }
        var (a, b) = (trade.Source.Player, trade.Target.Player);
        var started = new ExchangeStartedWithPodsMessage
        {
            ExchangeType = PlayerTrade,
            FirstCharacterId = a.ActorId, FirstCharacterCurrentWeight = (uint)Dofus2Items.Weight(a.Inventory), FirstCharacterMaxWeight = (uint)a.WeightMax,
            SecondCharacterId = b.ActorId, SecondCharacterCurrentWeight = (uint)Dofus2Items.Weight(b.Inventory), SecondCharacterMaxWeight = (uint)b.WeightMax,
        };
        await Task.WhenAll(a.Connection.SendAsync(started), b.Connection.SendAsync(started));
    }

    /// <summary>Either side leaves (or refuses, or takes its request back): nothing changes hands.</summary>
    public static async Task LeaveAsync(Dofus2Player player)
    {
        Trade? trade;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null) return;
            Trades.Remove(trade);
        }
        var leave = new ExchangeLeaveMessage { DialogType = 5, Success = false };
        await Task.WhenAll(trade.Source.Player.Connection.SendAsync(leave), trade.Target.Player.Connection.SendAsync(leave));
    }

    public static Task Forget(Dofus2Player player) => LeaveAsync(player);

    // ----- the table ------------------------------------------------------------------------------------------

    /// <summary>Puts items of the bag on the table (a positive quantity) or takes them back (a negative one).</summary>
    private static async Task MoveItemAsync(Dofus2Player player, uint uid, int quantity)
    {
        Trade? trade;
        NetworkMessage? mine = null, theirs = null;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started || quantity == 0) return;
            var item = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
            if (item is null) return;
            var side = trade.Of(player);
            int before = side.Items.GetValueOrDefault(item.Uid);
            int after = Math.Clamp(before + quantity, 0, item.Quantity);
            if (after == before) return;
            if (after == 0) side.Items.Remove(item.Uid);
            else side.Items[item.Uid] = after;
            var shown = item.ToObjectItem();
            shown.Quantity = (uint)after;
            (mine, theirs) = after == 0
                ? (new ExchangeObjectRemovedMessage { Remote = false, ObjectUID = uid }, new ExchangeObjectRemovedMessage { Remote = true, ObjectUID = uid })
                : before == 0
                    ? (new ExchangeObjectAddedMessage { Remote = false, Object = shown }, new ExchangeObjectAddedMessage { Remote = true, Object = shown })
                    : ((NetworkMessage)new ExchangeObjectModifiedMessage { Remote = false, Object = shown },
                       (NetworkMessage)new ExchangeObjectModifiedMessage { Remote = true, Object = shown });
        }
        await ChangedAsync(trade, player, mine!, theirs!);
    }

    private static async Task MoveKamasAsync(Dofus2Player player, int quantity)
    {
        Trade? trade;
        long kamas;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started) return;
            var side = trade.Of(player);
            kamas = Math.Clamp((long)quantity, 0, player.Progress.Kamas);
            if (kamas == side.Kamas) return;
            side.Kamas = kamas;
        }
        await ChangedAsync(trade, player,
            new ExchangeKamaModifiedMessage { Remote = false, Quantity = (uint)Math.Min(kamas, uint.MaxValue) },
            new ExchangeKamaModifiedMessage { Remote = true, Quantity = (uint)Math.Min(kamas, uint.MaxValue) });
    }

    /// <summary>Something on the table changed: both sides see it, and neither is ready any more.</summary>
    private static async Task ChangedAsync(Trade trade, Dofus2Player player, NetworkMessage mine, NetworkMessage theirs)
    {
        var other = trade.Other(player).Player;
        var unready = new List<NetworkMessage>();
        lock (Gate)
        {
            foreach (var side in new[] { trade.Source, trade.Target }.Where(s => s.Ready))
            {
                side.Ready = false;
                unready.Add(new ExchangeIsReadyMessage { Id = (uint)side.Player.ActorId, Ready = false });
            }
        }
        await Task.WhenAll(player.Connection.SendAsync([mine, .. unready]), other.Connection.SendAsync([theirs, .. unready]));
    }

    private static async Task ReadyAsync(Dofus2Player player, bool ready)
    {
        Trade? trade;
        bool done;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started) return;
            trade.Of(player).Ready = ready;
            done = trade.Source.Ready && trade.Target.Ready;
        }
        var shown = new ExchangeIsReadyMessage { Id = (uint)player.ActorId, Ready = ready };
        await Task.WhenAll(trade.Source.Player.Connection.SendAsync(shown), trade.Target.Player.Connection.SendAsync(shown));
        if (done) await FinishAsync(trade);
    }

    // ----- changing hands -------------------------------------------------------------------------------------

    private static async Task FinishAsync(Trade trade)
    {
        lock (Gate)
        {
            if (!Trades.Remove(trade)) return;
        }
        var (a, b) = (trade.Source, trade.Target);
        // Everything is checked again: what is on the table must still be there, and fit in the other's bag.
        bool valid = new[] { a, b }.All(s => s.Kamas <= s.Player.Progress.Kamas && s.Items.All(kv =>
            s.Player.Inventory.FirstOrDefault(i => i.Uid == kv.Key && i.Position == Dofus2Items.Bag) is { } item && item.Quantity >= kv.Value));
        bool fits(Side from, Side to) =>
            Dofus2Items.Weight(to.Player.Inventory) + WeightOf(from) - WeightOf(to) <= to.Player.WeightMax;
        if (!valid || !fits(a, b) || !fits(b, a))
        {
            var failed = new ExchangeLeaveMessage { DialogType = 5, Success = false };
            await Task.WhenAll(
                a.Player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = valid ? Overloaded : Impossible }, failed),
                b.Player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = valid ? Overloaded : Impossible }, failed));
            return;
        }

        var messages = new Dictionary<Dofus2Player, List<NetworkMessage>>
        {
            [a.Player] = [new ExchangeLeaveMessage { DialogType = 5, Success = true }],
            [b.Player] = [new ExchangeLeaveMessage { DialogType = 5, Success = true }],
        };
        foreach (var (from, to) in new[] { (a, b), (b, a) })
        {
            foreach (var (uid, quantity) in from.Items)
            {
                var item = from.Player.Inventory.First(i => i.Uid == uid);
                item.Quantity -= quantity;
                Dofus2Items.Update(item);
                if (item.Quantity == 0)
                {
                    from.Player.Inventory.Remove(item);
                    messages[from.Player].Add(new ObjectDeletedMessage { ObjectUID = (uint)item.Uid });
                }
                else messages[from.Player].Add(new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
                var (got, created) = Dofus2Items.Receive(to.Player.Character.Id, to.Player.Inventory, item, quantity);
                messages[to.Player].Add(created
                    ? new ObjectAddedMessage { Object = got.ToObjectItem() }
                    : new ObjectQuantityMessage { ObjectUID = (uint)got.Uid, Quantity = (uint)got.Quantity });
            }
            from.Player.Progress.Kamas -= from.Kamas;
            to.Player.Progress.Kamas += from.Kamas;
        }
        foreach (var side in new[] { a, b })
        {
            side.Player.Progress.Save();
            messages[side.Player].Add(new KamasUpdateMessage { KamasTotal = (int)Math.Min(side.Player.Progress.Kamas, int.MaxValue) });
            messages[side.Player].Add(Dofus2World.WeightOf(side.Player));
        }
        Dofus2Log.Info(Tag, $"{a.Player.Character.Name} and {b.Player.Character.Name} trade: " +
                            $"{a.Items.Count} stacks and {a.Kamas} K for {b.Items.Count} stacks and {b.Kamas} K");
        await Task.WhenAll(messages.Select(m => m.Key.Connection.SendAsync([.. m.Value])));
    }

    private static int WeightOf(Side side) => side.Items.Sum(kv =>
        (Dofus2Items.Template(side.Player.Inventory.First(i => i.Uid == kv.Key).Gid)?.Weight ?? 0) * kv.Value);
}
