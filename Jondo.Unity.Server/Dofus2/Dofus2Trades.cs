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
        /// <summary>How many changes the table has seen, as each client counts them: a "ready" names the last one it saw.</summary>
        public uint Step { get; set; }
        public Side Of(Dofus2Player player) => Source.Player == player ? Source : Target;
        public Side Other(Dofus2Player player) => Source.Player == player ? Target : Source;
    }

    private static readonly object Gate = Dofus2Ledger.Gate;
    private static readonly List<Trade> Trades = [];

    private static Trade? TradeOf(Dofus2Player player) =>
        Trades.FirstOrDefault(t => t.Source.Player == player || t.Target.Player == player);

    /// <summary>Whether the character is asking for, answering or in a trade.</summary>
    public static bool Busy(Dofus2Player player)
    {
        lock (Gate) return TradeOf(player) is not null;
    }

    public static bool Handles(NetworkMessage message) => message is ExchangePlayerRequestMessage or ExchangeAcceptMessage
        or ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeReadyMessage
        or ExchangeObjectTransfertAllFromInvMessage or ExchangeObjectTransfertAllToInvMessage
        or ExchangeObjectTransfertExistingFromInvMessage or ExchangeObjectTransfertExistingToInvMessage
        or ExchangeObjectTransfertListFromInvMessage or ExchangeObjectTransfertListToInvMessage;

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        ExchangePlayerRequestMessage ask => AskAsync(player, ask.ExchangeType, ask.Target),
        ExchangeAcceptMessage => AcceptAsync(player),
        ExchangeObjectMoveMessage move => MoveItemAsync(player, move.ObjectUID, move.Quantity),
        ExchangeObjectMoveKamaMessage kamas => MoveKamasAsync(player, kamas.Quantity),
        ExchangeObjectTransfertAllFromInvMessage => MoveManyAsync(player, toTable: true, (_, _) => true),
        ExchangeObjectTransfertAllToInvMessage => MoveManyAsync(player, toTable: false, (_, _) => true),
        ExchangeObjectTransfertExistingFromInvMessage => MoveManyAsync(player, toTable: true, (item, there) => there.Contains(item.Gid)),
        ExchangeObjectTransfertExistingToInvMessage => MoveManyAsync(player, toTable: false, (item, there) => there.Contains(item.Gid)),
        ExchangeObjectTransfertListFromInvMessage list => MoveManyAsync(player, toTable: true, (item, _) => list.Ids.Contains((uint)item.Uid)),
        ExchangeObjectTransfertListToInvMessage list => MoveManyAsync(player, toTable: false, (item, _) => list.Ids.Contains((uint)item.Uid)),
        ExchangeReadyMessage ready => ReadyAsync(player, ready.Ready, ready.Step),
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
        lock (Gate)
        {
            if (TradeOf(source) is null && TradeOf(target) is null && !Taken(source) && !Taken(target))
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
        Dofus2Log.Info(Tag, $"character {source.Character.Id} asks character {target.Character.Id} to trade");
    }

    /// <summary>Whether something else has the character: a fight, death, a window, a challenge.</summary>
    private static bool Taken(Dofus2Player p) =>
        p.Fight is not null || Dofus2Souls.IsDead(p) || p.Dialog != 0 || Dofus2Duels.Busy(p);

    private static async Task AcceptAsync(Dofus2Player target)
    {
        Trade? trade;
        int refused = 0;
        lock (Gate)
        {
            trade = TradeOf(target);
            if (trade is null || trade.Started || trade.Target.Player != target) return;
            // Between the question and the answer either of them may have gone elsewhere or begun something else.
            var source = trade.Source.Player;
            if (Dofus2World.OnMap(source.MapId, target.ActorId) != target || Dofus2World.OnMap(source.MapId, source.ActorId) != source)
                refused = Impossible;
            else if (Taken(source) || Taken(target)) refused = Occupied;
            if (refused == 0) trade.Started = true;
            else Trades.Remove(trade);
        }
        var (a, b) = (trade.Source.Player, trade.Target.Player);
        if (refused != 0)
        {
            await CancelAsync(trade, refused);
            return;
        }
        var started = new ExchangeStartedWithPodsMessage
        {
            ExchangeType = PlayerTrade,
            FirstCharacterId = a.ActorId, FirstCharacterCurrentWeight = (uint)Dofus2Items.Weight(a.Inventory), FirstCharacterMaxWeight = (uint)a.WeightMax,
            SecondCharacterId = b.ActorId, SecondCharacterCurrentWeight = (uint)Dofus2Items.Weight(b.Inventory), SecondCharacterMaxWeight = (uint)b.WeightMax,
        };
        await Task.WhenAll(a.Connection.SendAsync(started), b.Connection.SendAsync(started));
    }

    /// <summary>A trade that cannot go on, told to both with the reason.</summary>
    private static Task CancelAsync(Trade trade, int reason)
    {
        NetworkMessage[] failed = [new ExchangeErrorMessage { ErrorType = reason }, new ExchangeLeaveMessage { DialogType = 5, Success = false }];
        return Task.WhenAll(trade.Source.Player.Connection.SendAsync(failed), trade.Target.Player.Connection.SendAsync(failed));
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
        List<NetworkMessage> unready;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started || quantity == 0) return;
            var item = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
            // What is bound to its owner, and what a quest gave, stay with him, as in the shops.
            if (item is null || quantity > 0 && !Dofus2Commerce.Sellable(item)) return;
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
            unready = Changed(trade);
        }
        await ShowAsync(trade, player, mine!, theirs!, unready);
    }

    /// <summary>
    /// Many stacks at once, from the bag to the table or back: the ones chosen, given the items (by kind) the other
    /// place already has.
    /// </summary>
    private static async Task MoveManyAsync(Dofus2Player player, bool toTable, Func<Dofus2Item, HashSet<int>, bool> chosen)
    {
        List<(uint Uid, int Quantity)> moves;
        lock (Gate)
        {
            if (TradeOf(player) is not { Started: true } trade) return;
            var table = trade.Of(player).Items;
            var bag = player.Inventory.Where(i => i.Position == Dofus2Items.Bag).ToList();
            int here(Dofus2Item i) => toTable ? i.Quantity - table.GetValueOrDefault(i.Uid) : table.GetValueOrDefault(i.Uid);
            var there = bag.Where(i => here(i) < i.Quantity).Select(i => i.Gid).ToHashSet();
            moves = [.. bag.Where(i => here(i) > 0 && chosen(i, there)).Select(i => ((uint)i.Uid, toTable ? here(i) : -here(i)))];
        }
        foreach (var (uid, quantity) in moves) await MoveItemAsync(player, uid, quantity);
    }

    private static async Task MoveKamasAsync(Dofus2Player player, int quantity)
    {
        Trade? trade;
        long kamas;
        List<NetworkMessage> unready;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started) return;
            var side = trade.Of(player);
            kamas = Math.Clamp((long)quantity, 0, Math.Max(0, player.Progress.Kamas));
            if (kamas == side.Kamas) return;
            side.Kamas = kamas;
            unready = Changed(trade);
        }
        await ShowAsync(trade, player,
            new ExchangeKamaModifiedMessage { Remote = false, Quantity = (uint)Math.Min(kamas, uint.MaxValue) },
            new ExchangeKamaModifiedMessage { Remote = true, Quantity = (uint)Math.Min(kamas, uint.MaxValue) }, unready);
    }

    /// <summary>
    /// Something on the table changed: neither side is ready any more. Under the same lock as the change: a yes must
    /// never fall between the two.
    /// </summary>
    private static List<NetworkMessage> Changed(Trade trade)
    {
        var unready = new List<NetworkMessage>();
        trade.Step++;
        foreach (var side in new[] { trade.Source, trade.Target }.Where(s => s.Ready))
        {
            side.Ready = false;
            unready.Add(new ExchangeIsReadyMessage { Id = (uint)side.Player.ActorId, Ready = false });
        }
        return unready;
    }

    private static Task ShowAsync(Trade trade, Dofus2Player player, NetworkMessage mine, NetworkMessage theirs, List<NetworkMessage> unready) =>
        Task.WhenAll(player.Connection.SendAsync([mine, .. unready]), trade.Other(player).Player.Connection.SendAsync([theirs, .. unready]));

    private static async Task ReadyAsync(Dofus2Player player, bool ready, uint step)
    {
        Trade? trade;
        bool done, late;
        lock (Gate)
        {
            trade = TradeOf(player);
            if (trade is null || !trade.Started) return;
            // Ready for a table that has changed since: it has to look again.
            late = ready && step != trade.Step;
            if (!late) trade.Of(player).Ready = ready;
            done = trade.Source.Ready && trade.Target.Ready;
        }
        if (late)
        {
            await player.Connection.SendAsync(new ExchangeIsReadyMessage { Id = (uint)player.ActorId, Ready = false });
            return;
        }
        var shown = new ExchangeIsReadyMessage { Id = (uint)player.ActorId, Ready = ready };
        await Task.WhenAll(trade.Source.Player.Connection.SendAsync(shown), trade.Target.Player.Connection.SendAsync(shown));
        if (done) await FinishAsync(trade);
    }

    // ----- changing hands -------------------------------------------------------------------------------------

    private static async Task FinishAsync(Trade trade)
    {
        int refused = 0;
        Dictionary<Dofus2Player, List<NetworkMessage>>? messages = null;
        try
        {
            lock (Gate)
            {
                // Something on the table changed after the second yes, or somebody left.
                if (!trade.Source.Ready || !trade.Target.Ready || !Trades.Remove(trade)) return;
                messages = Dofus2Ledger.Together(() => Swap(trade, out refused), trade.Source.Player, trade.Target.Player);
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"A trade could not be written, nothing changes hands: {ex.Message}");
            refused = Impossible;
        }
        if (refused != 0 || messages is null)
        {
            await CancelAsync(trade, refused);
            return;
        }
        var (a, b) = (trade.Source, trade.Target);
        Dofus2Log.Info(Tag, $"character {a.Player.Character.Id} and character {b.Player.Character.Id} trade: " +
                            $"{a.Items.Count} stacks and {a.Kamas} K for {b.Items.Count} stacks and {b.Kamas} K");
        await Task.WhenAll(messages.Select(m => m.Key.Connection.SendAsync([.. m.Value])));
    }

    /// <summary>Looks at the table once more and changes everything on it over. What both have to be told, or why not.</summary>
    private static Dictionary<Dofus2Player, List<NetworkMessage>>? Swap(Trade trade, out int refused)
    {
        refused = 0;
        var (a, b) = (trade.Source, trade.Target);
        // Everything is checked again: what is on the table must still be there, and fit in the other's bag.
        bool valid = new[] { a, b }.All(s => s.Kamas <= s.Player.Progress.Kamas && s.Items.All(kv =>
            s.Player.Inventory.FirstOrDefault(i => i.Uid == kv.Key && i.Position == Dofus2Items.Bag) is { } item && item.Quantity >= kv.Value));
        bool fits(Side from, Side to) =>
            WeightOf(from) <= WeightOf(to) || // an overloaded player may still give away
            Dofus2Items.Weight(to.Player.Inventory) + WeightOf(from) - WeightOf(to) <= to.Player.WeightMax;
        if (!valid || !fits(a, b) || !fits(b, a))
        {
            refused = valid ? Overloaded : Impossible;
            return null;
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
        return messages;
    }

    private static int WeightOf(Side side) => side.Items.Sum(kv =>
        (Dofus2Items.Template(side.Player.Inventory.First(i => i.Uid == kv.Key).Gid)?.Weight ?? 0) * kv.Value);
}
