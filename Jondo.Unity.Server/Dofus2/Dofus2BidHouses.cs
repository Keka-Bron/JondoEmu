using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The bid houses (content/dofus2/bidhouses.json): one market per kind, the same at every city's counter. The NPC's
/// action 6 opens the buyer's window and 5 the seller's. The taxes are worked out by the 3.6 market's own rules.
/// </summary>
internal static class Dofus2BidHouses
{
    private const string Tag = "bidhouses";

    private const int SellAction = 5, BuyAction = 6;

    /// <summary>A kind of bid house: who keeps it and its rules (item types, sizes, taxes, time on sale).</summary>
    internal sealed record House(int Id, HashSet<int> Npcs, Marketplaces.House Rules);

    /// <summary>A lot on sale: its item's stack is the whole lot, and its uid the lot's.</summary>
    private sealed class Lot
    {
        public required Dofus2Item Item { get; init; }
        public required int House { get; init; }
        public required long Seller { get; init; }
        public required long Price { get; set; }
        public required DateTimeOffset ListedAt { get; set; }
    }

    private static List<House> _houses = [];

    private static readonly object Gate = Dofus2Ledger.Gate;
    private static List<Lot>? _lots;

    /// <summary>The clock, for the lots that run out of time.</summary>
    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public static IReadOnlyList<House> Houses => _houses;

    public static void Open()
    {
        var houses = new List<House>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/bidhouses.json"))).RootElement;
            var settings = root.GetProperty("settings");
            foreach (var house in root.GetProperty("houses").EnumerateArray())
            {
                houses.Add(new House(house.GetProperty("id").GetInt32(), [.. Numbers(house, "npcs")], new Marketplaces.House
                {
                    Id = house.GetProperty("id").GetInt32(),
                    Name = house.GetProperty("name").GetString() ?? "",
                    Lots = Numbers(settings, "lots"),
                    ItemTypes = Numbers(house, "types"),
                    MaxItemLevel = settings.GetProperty("maxItemLevel").GetInt32(),
                    MaxListings = settings.GetProperty("maxListings").GetInt32(),
                    TaxPercentage = settings.GetProperty("taxPercentage").GetSingle(),
                    TaxModificationPercentage = settings.GetProperty("taxModificationPercentage").GetSingle(),
                    HoursOnSale = settings.GetProperty("hoursOnSale").GetInt32(),
                }));
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the bid houses could not be read: {ex.Message}");
        }
        _houses = houses;
        Dofus2Log.Info(Tag, $"{houses.Count} bid houses");

        static List<int> Numbers(JsonElement e, string name) => [.. e.GetProperty(name).EnumerateArray().Select(n => n.GetInt32())];
    }

    public static House? KeptBy(int npc) => _houses.FirstOrDefault(h => h.Npcs.Contains(npc));

    /// <summary>The bid house whose keeper the character asks to buy from or sell at, if that is what it asks.</summary>
    public static (House House, Dofus2Npcs.Npc Npc)? Counter(Dofus2Player player, NpcGenericActionRequestMessage act) =>
        act.NpcActionId is SellAction or BuyAction && Dofus2Npcs.On(player.MapId).FirstOrDefault(n => n.ActorId == act.NpcId) is { } npc
        && KeptBy(npc.NpcId) is { } house ? (house, npc) : null;

    // ----- lots -----------------------------------------------------------------------------------------------

    private static List<Lot> Lots
    {
        get
        {
            if (_lots is not null) return _lots;
            var items = Dofus2Items.Load(Dofus2CommerceStore.Lots).ToDictionary(i => i.Uid);
            return _lots = [.. Dofus2CommerceStore.Read("SELECT Uid, House, SellerAccount, Price, ListedAt FROM Dofus2BidLots ORDER BY Uid;",
                    r => items.TryGetValue(r.GetInt64(0), out var item) ? new Lot
                    {
                        Item = item, House = r.GetInt32(1), Seller = r.GetInt64(2), Price = r.GetInt64(3),
                        ListedAt = DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(4)),
                    } : null).OfType<Lot>()];
        }
    }

    /// <summary>Forgets what is in memory, as a server that starts again.</summary>
    internal static void Reload()
    {
        lock (Gate) _lots = null;
    }

    private static void Write(Lot lot) => Dofus2CommerceStore.Run(
        "INSERT OR REPLACE INTO Dofus2BidLots (Uid, House, SellerAccount, Price, ListedAt) VALUES ($0, $1, $2, $3, $4);",
        lot.Item.Uid, lot.House, lot.Seller, lot.Price, lot.ListedAt.ToUnixTimeSeconds());

    /// <summary>Takes the lot off sale. Its item is the caller's to give to somebody.</summary>
    private static void Remove(Lot lot)
    {
        KeepLots();
        Lots.Remove(lot);
        Dofus2CommerceStore.Run("DELETE FROM Dofus2BidLots WHERE Uid = $0;", lot.Item.Uid);
    }

    private static void KeepLots()
    {
        List<Lot> before = [.. Lots];
        Dofus2Ledger.Undo(() => _lots = before);
    }

    private static IEnumerable<Lot> OnSale(House house, int gid) => Lots.Where(l => l.House == house.Id && l.Item.Gid == gid);

    /// <summary>Sends the lots whose time is over to their sellers' banks.</summary>
    public static async Task ExpireAsync()
    {
        var expired = new List<(Lot Lot, NetworkMessage Stored, List<Dofus2Player> Seller)>();
        var sent = new List<Task>();
        lock (Gate)
        {
            foreach (var house in _houses)
            {
                foreach (var lot in Lots.Where(l => l.House == house.Id && l.ListedAt + house.Rules.OnSale <= Now()).ToList())
                {
                    try
                    {
                        expired.Add(Dofus2Ledger.Together(() =>
                        {
                            Remove(lot);
                            var stored = Dofus2Bank.Store(lot.Seller, lot.Item, lot.Item.Quantity);
                            Dofus2Items.Consume(lot.Item);
                            return (lot, stored, News(lot.Seller, 67));
                        }));
                    }
                    catch (Exception ex)
                    {
                        // It stays on sale and goes back at the next look; whoever asked for this look goes on.
                        Dofus2Log.Warn(Tag, $"a lot whose time is over could not go to its seller's bank: {ex.Message}");
                        continue;
                    }
                    sent.AddRange(Refresh(house, lot.Item.Gid, had: true));
                }
            }
        }
        await Task.WhenAll(sent);
        foreach (var (lot, stored, seller) in expired)
        {
            await Dofus2Bank.ShowAsync(lot.Seller, stored);
            foreach (var player in seller) await player.Connection.SendAsync(Dofus2Commerce.Info(0, 67));
        }
    }

    /// <summary>
    /// Who of a seller's account is there to be told something. When nobody is, the line waits for the first that comes in.
    /// </summary>
    private static List<Dofus2Player> News(long account, uint away, params object[] parameters)
    {
        var there = Dofus2World.Online.Where(p => p.Connection.AccountId == account && !p.Connection.Closed).ToList();
        if (there.Count == 0) Dofus2CommerceStore.PostNews(account, 0, away, parameters);
        return there;
    }

    // ----- windows --------------------------------------------------------------------------------------------

    public static async Task OpenAsync(Dofus2Player player, NpcGenericActionRequestMessage act)
    {
        if (Counter(player, act) is not var (house, npc)) return;
        // The two windows change into each other without closing: the client drops the frame on ExchangeLeave.
        bool switching = Dofus2Commerce.WindowOf(player) is { Kind: Dofus2Commerce.Kind.BidBuy or Dofus2Commerce.Kind.BidSell };
        if (!switching && Dofus2Commerce.Busy(player))
        {
            await player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Occupied));
            return;
        }
        await ExpireAsync();
        bool buying = act.NpcActionId == BuyAction;
        var descriptor = new SellerBuyerDescriptor
        {
            Quantities = [.. house.Rules.Lots.Select(q => (uint)q)],
            Types = [.. house.Rules.ItemTypes.Select(t => (uint)t)],
            TaxPercentage = house.Rules.TaxPercentage,
            MaxItemLevel = (uint)house.Rules.MaxItemLevel,
            MaxItemPerAccount = (uint)house.Rules.MaxListings,
            NpcContextualId = npc.ActorId,
            UnsoldDelay = (uint)house.Rules.HoursOnSale,
        };
        Task sent;
        lock (Gate)
        {
            Dofus2Commerce.Open(player, new Dofus2Commerce.Window(buying ? Dofus2Commerce.Kind.BidBuy : Dofus2Commerce.Kind.BidSell) { House = house });
            sent = player.Connection.SendAsync(buying
                ? new ExchangeStartedBidBuyerMessage { BuyerDescriptor = descriptor }
                : new ExchangeStartedBidSellerMessage
                {
                    SellerDescriptor = descriptor,
                    ObjectsInfos = [.. Mine(player, house).Select(l => ForSeller(l, house))],
                });
        }
        await sent;
    }

    private static IEnumerable<Lot> Mine(Dofus2Player player, House house) =>
        Lots.Where(l => l.House == house.Id && l.Seller == player.Connection.AccountId);

    private static ObjectItemToSellInBid ForSeller(Lot lot, House house)
    {
        var shown = lot.Item.ToObjectItem();
        return new ObjectItemToSellInBid
        {
            ObjectGID = shown.ObjectGID, PowerRate = shown.PowerRate, OverMax = shown.OverMax, Effects = shown.Effects,
            ObjectUID = shown.ObjectUID, Quantity = shown.Quantity, ObjectPrice = (uint)lot.Price,
            UnsoldDelay = (uint)Math.Max(0, Math.Ceiling((lot.ListedAt + house.Rules.OnSale - Now()).TotalHours)),
        };
    }

    public static Task HandleAsync(Dofus2Player player, Dofus2Commerce.Window window, NetworkMessage message)
    {
        var house = window.House!;
        return (window.Kind, message) switch
        {
            (_, ExchangeBidHousePriceMessage ask) => player.Connection.SendAsync(
                new ExchangeBidPriceMessage { GenericId = ask.GenId, AveragePrice = (uint)AveragePrice((int)ask.GenId) }),
            (Dofus2Commerce.Kind.BidBuy, ExchangeBidHouseTypeMessage ask) => ListTypeAsync(player, window, house, (int)ask.Type),
            (Dofus2Commerce.Kind.BidBuy, ExchangeBidHouseListMessage ask) => ListItemAsync(player, window, house, (int)ask.Id),
            (Dofus2Commerce.Kind.BidBuy, ExchangeBidHouseSearchMessage ask) => SearchAsync(player, window, house, (int)ask.Type, (int)ask.GenId),
            (Dofus2Commerce.Kind.BidBuy, ExchangeBidHouseBuyMessage buy) => BuyAsync(player, house, buy.Uid, (int)buy.Qty, buy.Price),
            (Dofus2Commerce.Kind.BidSell, ExchangeObjectModifyPricedMessage change) => ChangePriceAsync(player, house, change.ObjectUID, change.Price),
            (Dofus2Commerce.Kind.BidSell, ExchangeObjectMovePricedMessage sell) => SellAsync(player, house, sell.ObjectUID, sell.Quantity, sell.Price),
            (Dofus2Commerce.Kind.BidSell, ExchangeObjectMoveMessage { Quantity: < 0 } back) => TakeBackAsync(player, house, back.ObjectUID),
            _ => player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Impossible)),
        };
    }

    // ----- looking --------------------------------------------------------------------------------------------

    private static async Task ListTypeAsync(Dofus2Player player, Dofus2Commerce.Window window, House house, int type)
    {
        Task sent;
        lock (Gate)
        {
            if (!house.Rules.Accepts(type)) return;
            (window.Type, window.Gid) = (type, 0);
            sent = player.Connection.SendAsync(new ExchangeTypesExchangerDescriptionForUserMessage
            {
                TypeDescription = [.. Lots.Where(l => l.House == house.Id && TypeOf(l.Item.Gid) == type).Select(l => (uint)l.Item.Gid).Distinct()],
            });
        }
        await sent;
    }

    private static async Task ListItemAsync(Dofus2Player player, Dofus2Commerce.Window window, House house, int gid)
    {
        Task sent;
        lock (Gate)
        {
            window.Gid = gid;
            sent = player.Connection.SendAsync(Listing(house, gid));
        }
        await sent;
    }

    /// <summary>An item looked for by name: its lots, or "nothing found" when there are none.</summary>
    private static async Task SearchAsync(Dofus2Player player, Dofus2Commerce.Window window, House house, int type, int gid)
    {
        Task sent;
        lock (Gate)
        {
            if (!house.Rules.Accepts(type) || TypeOf(gid) != type || !OnSale(house, gid).Any())
            {
                // The client now stands on a type it has no list of: nothing may be added to it.
                (window.Type, window.Gid) = (0, 0);
                sent = player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.SearchError));
            }
            else
            {
                (window.Type, window.Gid) = (type, gid);
                sent = player.Connection.SendAsync(new ExchangeBidSearchOkMessage(), Listing(house, gid));
            }
        }
        await sent;
    }

    private static int TypeOf(int gid) => Dofus2Items.Template(gid)?.TypeId ?? 0;

    /// <summary>One line for each different set of effects, with its cheapest lot of each size (0 when there is none).</summary>
    private static ExchangeTypesItemsExchangerDescriptionForUserMessage Listing(House house, int gid) => new()
    {
        ItemTypeDescriptions = [.. OnSale(house, gid).GroupBy(l => EffectsOf(l.Item)).Select(group =>
        {
            var first = group.MinBy(l => l.Item.Uid)!.Item.ToObjectItem();
            return new BidExchangerObjectInfo
            {
                ObjectUID = first.ObjectUID, PowerRate = first.PowerRate, OverMax = first.OverMax, Effects = first.Effects,
                Prices = [.. house.Rules.Lots.Select(size => (uint)(Cheapest(group, size)?.Price ?? 0))],
            };
        })],
    };

    private static string EffectsOf(Dofus2Item item) => string.Join(',', item.Effects.Select(e => $"{e.EffectId}:{e.Value}"));

    private static Lot? Cheapest(IEnumerable<Lot> lots, int size) =>
        lots.Where(l => l.Item.Quantity == size).OrderBy(l => l.Price).ThenBy(l => l.Item.Uid).FirstOrDefault();

    /// <summary>What one of the item has been sold for on average, 0 when none ever was.</summary>
    private static long AveragePrice(int gid) => Dofus2CommerceStore.Read(
        "SELECT Kamas / Quantity FROM Dofus2BidPrices WHERE Gid = $0 AND Quantity > 0;", r => r.GetInt64(0), gid).FirstOrDefault();

    /// <summary>Shows the buyers a change in an item's lots, given whether it had any before.</summary>
    private static List<Task> Refresh(House house, int gid, bool had)
    {
        bool has = OnSale(house, gid).Any();
        int type = TypeOf(gid);
        var gone = new ExchangeBidHouseGenericItemRemovedMessage { ObjGenericId = gid };
        var came = new ExchangeBidHouseGenericItemAddedMessage { ObjGenericId = gid };
        var sent = new List<Task>();
        foreach (var (player, window) in Dofus2Commerce.With(w => w.Kind == Dofus2Commerce.Kind.BidBuy && w.House == house && w.Type == type))
        {
            // Whoever has the item open may keep it in the list even with no lots, so it goes out before it comes in.
            if (window.Gid == gid)
                sent.Add(player.Connection.SendAsync(has ? had ? [Listing(house, gid)] : [gone, came, Listing(house, gid)] : [Listing(house, gid), gone]));
            else if (has != had) sent.Add(player.Connection.SendAsync(has ? came : gone));
        }
        return sent;
    }

    // ----- buying ---------------------------------------------------------------------------------------------

    private static async Task BuyAsync(Dofus2Player player, House house, long uid, int size, long price)
    {
        var sent = new List<Task>();
        Lot? sold = null;
        NetworkMessage? credited = null;
        List<Dofus2Player> told = [];
        await ExpireAsync();
        lock (Gate)
        {
            var line = Lots.FirstOrDefault(l => l.House == house.Id && l.Item.Uid == uid)?.Item;
            var lot = line is null ? null : Cheapest(OnSale(house, line.Gid).Where(l => EffectsOf(l.Item) == EffectsOf(line)), size);
            if (lot is null || lot.Price != price)
            {
                // Somebody was faster, or the price is another one by now: the client gets the list as it is.
                sent.Add(player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.BuyError)));
                if (Dofus2Commerce.WindowOf(player) is { Gid: > 0 } open) sent.Add(player.Connection.SendAsync(Listing(house, open.Gid)));
            }
            else if (lot.Price > player.Progress.Kamas) sent.Add(player.Connection.SendAsync(Dofus2Commerce.Info(1, 71)));
            else if (Dofus2Commerce.Fits(player, lot.Item.Gid, size) < size) sent.Add(player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Overloaded)));
            else
            {
                var (paid, got) = Dofus2Ledger.Together(() =>
                {
                    Remove(lot);
                    var purse = Dofus2Commerce.Pay(player, -lot.Price);
                    var bag = Dofus2Commerce.PutInBag(player, lot.Item, size);
                    Dofus2Items.Consume(lot.Item);
                    credited = Dofus2Bank.Credit(lot.Seller, lot.Price);
                    Dofus2CommerceStore.Run("INSERT INTO Dofus2BidPrices (Gid, Quantity, Kamas) VALUES ($0, $1, $2) " +
                        "ON CONFLICT (Gid) DO UPDATE SET Quantity = Quantity + $1, Kamas = Kamas + $2;", lot.Item.Gid, size, lot.Price);
                    told = News(lot.Seller, 73, lot.Price, lot.Item.Gid, lot.Item.Gid, size);
                    return (purse, bag);
                }, player);
                sold = lot;
                sent.Add(player.Connection.SendAsync(paid, got, Dofus2World.WeightOf(player), Dofus2Commerce.Info(0, 68)));
                sent.AddRange(Refresh(house, lot.Item.Gid, had: true));
            }
        }
        await Task.WhenAll(sent);
        if (sold is null) return;
        await Dofus2Bank.ShowAsync(sold.Seller, credited!);
        foreach (var seller in told)
            await seller.Connection.SendAsync(Dofus2Commerce.Info(0, 65, sold.Price, sold.Item.Gid, sold.Item.Gid, size));
        // A seller with its window open sees the lot leave its list.
        var gone = new ExchangeBidHouseItemRemoveOkMessage { SellerId = (int)sold.Item.Uid };
        foreach (var (seller, _) in Dofus2Commerce.With(w => w.Kind == Dofus2Commerce.Kind.BidSell && w.House == house))
            if (seller.Connection.AccountId == sold.Seller) await seller.Connection.SendAsync(gone);
        Dofus2Log.Info(Tag, $"{size} of item {sold.Item.Gid} sold for {sold.Price} K at the {house.Rules.Name} bid house");
    }

    // ----- selling --------------------------------------------------------------------------------------------

    private static async Task SellAsync(Dofus2Player player, House house, long uid, int size, long price)
    {
        var sent = new List<Task>();
        lock (Gate)
        {
            var item = Dofus2Commerce.InBag(player, uid);
            long tax = house.Rules.Tax(price);
            NetworkMessage? refused =
                item is null || size > item.Quantity || house.Rules.LotIndex(size) < 0 || price <= 0 ? Dofus2Commerce.Error(Dofus2Commerce.SellError)
                : !house.Rules.Accepts(TypeOf(item.Gid)) || !Dofus2Commerce.Sellable(item)
                  || Dofus2Items.Template(item.Gid)!.Level > house.Rules.MaxItemLevel ? Dofus2Commerce.Info(1, 64)
                : Mine(player, house).Count() >= house.Rules.MaxListings ? Dofus2Commerce.Info(1, 66)
                : tax > player.Progress.Kamas ? Dofus2Commerce.Info(1, 65)
                : null;
            if (refused is not null) sent.Add(player.Connection.SendAsync(refused));
            else
            {
                bool had = OnSale(house, item!.Gid).Any();
                var (lot, paid, taken) = Dofus2Ledger.Together(() =>
                {
                    KeepLots();
                    var listed = new Lot
                    {
                        // A bag of its own keeps the lot apart from any other of the same item.
                        Item = Dofus2Items.Receive(Dofus2CommerceStore.Lots, new Dofus2Bag(), item, size).Item,
                        House = house.Id, Seller = player.Connection.AccountId, Price = price, ListedAt = Now(),
                    };
                    Lots.Add(listed);
                    Write(listed);
                    return (listed, Dofus2Commerce.Pay(player, -tax), Dofus2Commerce.TakeFromBag(player, item, size));
                }, player);
                sent.Add(player.Connection.SendAsync(paid, taken,
                    Dofus2World.WeightOf(player), new ExchangeBidHouseItemAddOkMessage { ItemInfo = ForSeller(lot, house) }));
                sent.AddRange(Refresh(house, item.Gid, had));
            }
        }
        await Task.WhenAll(sent);
    }

    private static async Task TakeBackAsync(Dofus2Player player, House house, long uid)
    {
        var sent = new List<Task>();
        lock (Gate)
        {
            if (Mine(player, house).FirstOrDefault(l => l.Item.Uid == uid) is not { } lot)
                sent.Add(player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Impossible)));
            else if (Dofus2Commerce.Fits(player, lot.Item.Gid, lot.Item.Quantity) < lot.Item.Quantity)
                sent.Add(player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Overloaded)));
            else
            {
                var got = Dofus2Ledger.Together(() =>
                {
                    Remove(lot);
                    var bag = Dofus2Commerce.PutInBag(player, lot.Item, lot.Item.Quantity);
                    Dofus2Items.Consume(lot.Item);
                    return bag;
                }, player);
                sent.Add(player.Connection.SendAsync(got, Dofus2World.WeightOf(player),
                    new ExchangeBidHouseItemRemoveOkMessage { SellerId = (int)uid }));
                sent.AddRange(Refresh(house, lot.Item.Gid, had: true));
            }
        }
        await Task.WhenAll(sent);
    }

    /// <summary>Another price for a lot on sale, for the tax the 3.6 market takes. The client shows it as a new line.</summary>
    private static async Task ChangePriceAsync(Dofus2Player player, House house, long uid, long price)
    {
        var sent = new List<Task>();
        lock (Gate)
        {
            var lot = Mine(player, house).FirstOrDefault(l => l.Item.Uid == uid);
            long tax = lot is null ? 0 : house.Rules.ModificationTax(lot.Price, price);
            if (lot is null || price <= 0) sent.Add(player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.SellError)));
            else if (tax > player.Progress.Kamas) sent.Add(player.Connection.SendAsync(Dofus2Commerce.Info(1, 65)));
            else
            {
                var paid = Dofus2Ledger.Together(() =>
                {
                    long before = lot.Price;
                    Dofus2Ledger.Undo(() => lot.Price = before);
                    lot.Price = price;
                    Write(lot);
                    return Dofus2Commerce.Pay(player, -tax);
                }, player);
                sent.Add(player.Connection.SendAsync(paid,
                    new ExchangeBidHouseItemRemoveOkMessage { SellerId = (int)uid },
                    new ExchangeBidHouseItemAddOkMessage { ItemInfo = ForSeller(lot, house) }));
                sent.AddRange(Refresh(house, lot.Item.Gid, had: true));
            }
        }
        await Task.WhenAll(sent);
    }
}
