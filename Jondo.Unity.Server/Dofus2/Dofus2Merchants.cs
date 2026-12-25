using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The characters' own shops: each one puts items at a price in its stock, pays a tax and leaves the game, and a
/// merchant stands where it was, from whom anybody buys. When its owner comes back, the merchant goes away and the
/// owner gets the kamas; what was not sold stays in the stock.
/// </summary>
internal static class Dofus2Merchants
{
    private const string Tag = "merchants";

    /// <summary>
    /// The merchant's actor id: its owner's, plus this. The messages of a shop carry it unsigned, and it cannot be the
    /// owner's own, which leaves the map just as the merchant comes to it.
    /// </summary>
    private const int ActorIds = 1_000_000_000;

    /// <summary>INFERRED: the client says "no more than %1 sellers on this map" and leaves the number to the server.</summary>
    internal const int MaxOnMap = 5;

    /// <summary>INFERRED: one kama for each thousand of what the stock is worth, and at least one.</summary>
    private const long TaxDivisor = 1000;

    private sealed class Ware(Dofus2Item item, long price)
    {
        public Dofus2Item Item { get; } = item;
        /// <summary>The price of one.</summary>
        public long Price { get; set; } = price;
    }

    /// <summary>A character's stock, whether or not its merchant stands somewhere.</summary>
    private sealed class Shop(long owner)
    {
        public long Owner { get; } = owner;
        public List<Ware> Wares { get; } = [];
    }

    private sealed record Merchant(long Owner, long Account, long Map, int Cell, int Direction, string Name, EntityLook Look)
    {
        public int ActorId => ActorIds + Dofus2Ids.Of(Owner);
    }

    private static readonly object Gate = Dofus2Ledger.Gate;
    private static readonly Dictionary<long, Shop> Shops = [];
    private static Dictionary<long, Merchant>? _standing;

    // ----- what is kept ---------------------------------------------------------------------------------------

    private static Shop ShopOf(long owner)
    {
        if (Shops.TryGetValue(owner, out var known)) return known;
        var shop = new Shop(owner);
        var prices = Dofus2CommerceStore.Read("SELECT Uid, Price FROM Dofus2MerchantStock WHERE CharacterId = $0;",
            r => (Uid: r.GetInt64(0), Price: r.GetInt64(1)), owner).ToDictionary(p => p.Uid, p => p.Price);
        foreach (var item in Dofus2Items.Load(Dofus2CommerceStore.ShopOf(owner)))
            if (prices.TryGetValue(item.Uid, out var price)) shop.Wares.Add(new Ware(item, price));
        return Shops[owner] = shop;
    }

    private static Dictionary<long, Merchant> Standing => _standing ??= Dofus2CommerceStore.Read(
            "SELECT CharacterId, AccountId, MapId, Cell, Direction, Name, Breed, Sex, Colors, Skins FROM Dofus2Merchants WHERE MapId <> 0;",
            r => new Merchant(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt32(3), r.GetInt32(4), r.GetString(5),
                WithBag(Dofus2Looks.Character(r.GetInt32(6), r.GetInt32(7) == 1,
                    CharacterColors.FromRgb([.. Numbers(r.GetString(8))]), Numbers(r.GetString(9)).Select(s => (int)s)))))
        // A character deleted since then keeps no shop.
        .Where(m => DatabaseManager.AccountIdOfCharacter(m.Owner) != 0).ToDictionary(m => m.Owner);

    private static IEnumerable<long> Numbers(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse);

    /// <summary>Forgets what is in memory, as a server that starts again.</summary>
    internal static void Reload()
    {
        lock (Gate)
        {
            _standing = null;
            Shops.Clear();
        }
    }

    /// <summary>The shop's wares go back to how they are now if the move under way fails.</summary>
    private static void Keep(Shop shop)
    {
        var before = shop.Wares.Select(w => (Ware: w, w.Price)).ToList();
        Dofus2Ledger.Undo(() =>
        {
            shop.Wares.Clear();
            foreach (var (ware, price) in before)
            {
                ware.Price = price;
                shop.Wares.Add(ware);
            }
        });
        foreach (var ware in shop.Wares) Dofus2Ledger.Keep(ware.Item);
    }

    /// <summary>The same for the merchants that stand on the maps.</summary>
    private static void KeepStanding()
    {
        var before = new Dictionary<long, Merchant>(Standing);
        Dofus2Ledger.Undo(() => _standing = before);
    }

    private static void WritePrice(Shop shop, Ware ware) => Dofus2CommerceStore.Run(
        "INSERT OR REPLACE INTO Dofus2MerchantStock (Uid, CharacterId, Price) VALUES ($0, $1, $2);", ware.Item.Uid, shop.Owner, ware.Price);

    /// <summary>Takes some of a ware out of the shop, and the ware itself when none is left.</summary>
    private static void Take(Shop shop, Ware ware, int quantity)
    {
        ware.Item.Quantity -= quantity;
        Dofus2Items.Update(ware.Item);
        if (ware.Item.Quantity > 0) return;
        shop.Wares.Remove(ware);
        Dofus2CommerceStore.Run("DELETE FROM Dofus2MerchantStock WHERE Uid = $0;", ware.Item.Uid);
    }

    private static NetworkMessage Shown(Ware ware) => ware.Item.Quantity > 0
        ? new ExchangeShopStockMovementUpdatedMessage { ObjectInfo = ForOwner(ware) }
        : new ExchangeShopStockMovementRemovedMessage { ObjectId = (uint)ware.Item.Uid };

    private static ObjectItemToSell ForOwner(Ware ware)
    {
        var shown = ware.Item.ToObjectItem();
        return new ObjectItemToSell
        {
            ObjectGID = shown.ObjectGID, PowerRate = shown.PowerRate, OverMax = shown.OverMax, Effects = shown.Effects,
            ObjectUID = shown.ObjectUID, Quantity = shown.Quantity, ObjectPrice = (uint)ware.Price,
        };
    }

    // ----- the merchants on their maps ------------------------------------------------------------------------

    public static List<GameRolePlayActorInformations> ActorsOn(long mapId)
    {
        lock (Gate) return [.. Standing.Values.Where(m => m.Map == mapId).Select(Actor)];
    }

    /// <summary>The bag of wares the client hangs on a merchant's own point for it (category 5).</summary>
    internal static EntityLook WithBag(EntityLook look)
    {
        look.Subentities.Add(new SubEntity { BindingPointCategory = 5, SubEntityLook = new EntityLook { BonesId = 237, Scales = [100] } });
        return look;
    }

    private static GameRolePlayActorInformations Actor(Merchant merchant) => new GameRolePlayMerchantInformations
    {
        ContextualId = merchant.ActorId,
        Look = merchant.Look,
        Disposition = new EntityDispositionInformations { CellId = merchant.Cell, Direction = (uint)merchant.Direction },
        Name = merchant.Name,
        SellType = 0,
    };

    /// <summary>Takes a merchant off its map, closing the shop to whoever was looking at it.</summary>
    private static async Task LeaveMapAsync(Merchant merchant)
    {
        foreach (var (viewer, _) in Dofus2Commerce.With(w => w.Kind == Dofus2Commerce.Kind.Vendor && w.Merchant == merchant.Owner))
            await Dofus2Commerce.CloseAsync(viewer);
        await Dofus2World.BroadcastAsync(merchant.Map, new GameContextRemoveElementMessage { Id = merchant.ActorId });
    }

    /// <summary>The owner is back: its merchant goes, and the kamas of the sales are its own.</summary>
    public static async Task ComeBackAsync(Dofus2Player player)
    {
        long owner = player.Character.Id;
        Merchant? merchant = null;
        var paid = Dofus2Ledger.Together(() =>
        {
            KeepStanding();
            Standing.Remove(owner, out merchant);
            long kamas = Dofus2CommerceStore.Read("SELECT Kamas FROM Dofus2Merchants WHERE CharacterId = $0;", r => r.GetInt64(0), owner).FirstOrDefault();
            Dofus2CommerceStore.Run("DELETE FROM Dofus2Merchants WHERE CharacterId = $0;", owner);
            return kamas > 0 ? Dofus2Commerce.Pay(player, kamas) : null;
        }, player);
        if (merchant is not null) await LeaveMapAsync(merchant);
        if (paid is not null) await player.Connection.SendAsync(paid);
    }

    /// <summary>
    /// The owner of a house sends away the merchant sitting on one of its cells. Its goods and what it earned wait for
    /// its character to come back.
    /// </summary>
    public static async Task<bool> SendAwayAsync(long map, int cell)
    {
        Merchant? merchant;
        lock (Gate)
        {
            merchant = Standing.Values.FirstOrDefault(m => m.Map == map && m.Cell == cell);
            if (merchant is null) return false;
            Dofus2CommerceStore.Run("UPDATE Dofus2Merchants SET MapId = 0 WHERE CharacterId = $0;", merchant.Owner);
            Standing.Remove(merchant.Owner);
        }
        await LeaveMapAsync(merchant);
        return true;
    }

    // ----- the stock ------------------------------------------------------------------------------------------

    public static async Task OpenStockAsync(Dofus2Player player)
    {
        if (Dofus2Commerce.Busy(player))
        {
            await player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Occupied));
            return;
        }
        ExchangeShopStockStartedMessage stock;
        lock (Gate)
        {
            Dofus2Commerce.Open(player, new Dofus2Commerce.Window(Dofus2Commerce.Kind.Stock));
            stock = new ExchangeShopStockStartedMessage { ObjectsInfos = [.. ShopOf(player.Character.Id).Wares.Select(ForOwner)] };
        }
        await player.Connection.SendAsync(stock);
    }

    public static Task HandleAsync(Dofus2Player player, Dofus2Commerce.Window window, NetworkMessage message)
    {
        if (window.Kind == Dofus2Commerce.Kind.Vendor)
            return message is ExchangeBuyMessage buy
                ? BuyAsync(player, window, buy.ObjectToBuyId, buy.Quantity)
                : player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Impossible));
        var answer = Dofus2Ledger.Together<List<NetworkMessage>>(() =>
        {
            var shop = ShopOf(player.Character.Id);
            Keep(shop);
            return message switch
            {
                ExchangeObjectModifyPricedMessage change => Change(player, shop, change.ObjectUID, change.Quantity, change.Price),
                ExchangeObjectMovePricedMessage add => Add(player, shop, add.ObjectUID, add.Quantity, add.Price),
                ExchangeObjectMoveMessage { Quantity: < 0 } back => TakeBack(player, shop, back.ObjectUID, -(long)back.Quantity),
                _ => [Dofus2Commerce.Error(Dofus2Commerce.Impossible)],
            };
        }, player);
        return player.Connection.SendAsync([.. answer]);
    }

    private static List<NetworkMessage> Add(Dofus2Player player, Shop shop, long uid, int quantity, long price)
    {
        if (Dofus2Commerce.InBag(player, uid) is not { } item || !Dofus2Commerce.Sellable(item) || quantity <= 0 || quantity > item.Quantity || price <= 0)
            return [Dofus2Commerce.Error(Dofus2Commerce.SellError)];
        // The same item at the same price joins what is there; at another price it is a ware of its own.
        var ware = shop.Wares.FirstOrDefault(w => w.Price == price && Same(w.Item, item));
        var (stored, _) = Dofus2Items.Receive(Dofus2CommerceStore.ShopOf(shop.Owner), new Dofus2Bag(ware is null ? [] : [ware.Item]), item, quantity);
        if (ware is null)
        {
            shop.Wares.Add(ware = new Ware(stored, price));
            WritePrice(shop, ware);
        }
        return [Dofus2Commerce.TakeFromBag(player, item, quantity), Shown(ware), Dofus2World.WeightOf(player)];
    }

    private static bool Same(Dofus2Item a, Dofus2Item b) => a.Gid == b.Gid && a.Effects.SequenceEqual(b.Effects);

    private static List<NetworkMessage> TakeBack(Dofus2Player player, Shop shop, long uid, long asked)
    {
        if (shop.Wares.FirstOrDefault(w => w.Item.Uid == uid) is not { } ware) return [Dofus2Commerce.Error(Dofus2Commerce.Impossible)];
        int quantity = (int)Math.Min(asked, ware.Item.Quantity);
        if (Dofus2Commerce.Fits(player, ware.Item.Gid, quantity) < quantity) return [Dofus2Commerce.Error(Dofus2Commerce.Overloaded)];
        var got = Dofus2Commerce.PutInBag(player, ware.Item, quantity);
        Take(shop, ware, quantity);
        return [got, Shown(ware), Dofus2World.WeightOf(player)];
    }

    /// <summary>
    /// A ware changed in the window: its price, when one is given, and how many there are -- the new number when it is
    /// positive, how many to take back when it is negative, the same as before when it is zero.
    /// </summary>
    private static List<NetworkMessage> Change(Dofus2Player player, Shop shop, long uid, int quantity, long price)
    {
        if (shop.Wares.FirstOrDefault(w => w.Item.Uid == uid) is not { } ware || price < 0) return [Dofus2Commerce.Error(Dofus2Commerce.SellError)];
        long more = quantity > 0 ? (long)quantity - ware.Item.Quantity : quantity;
        var messages = new List<NetworkMessage>();
        if (more > 0)
        {
            if (player.Inventory.FirstOrDefault(i => i.Position == Dofus2Items.Bag && Same(i, ware.Item)) is not { } item || item.Quantity < more)
                return [Dofus2Commerce.Error(Dofus2Commerce.SellError)];
            Dofus2Items.Receive(Dofus2CommerceStore.ShopOf(shop.Owner), new Dofus2Bag([ware.Item]), item, (int)more);
            messages.Add(Dofus2Commerce.TakeFromBag(player, item, (int)more));
            messages.Add(Dofus2World.WeightOf(player));
        }
        if (price > 0)
        {
            ware.Price = price;
            WritePrice(shop, ware);
        }
        if (more < 0) return TakeBack(player, shop, uid, -more);
        messages.Add(Shown(ware));
        return messages;
    }

    // ----- leaving a merchant ---------------------------------------------------------------------------------

    /// <summary>The tax of a stock: a thousandth of what all of it would sell for.</summary>
    internal static long TaxOf(long worth) => Math.Max(1, worth / TaxDivisor);

    private static long Worth(Shop shop) => shop.Wares.Sum(w => w.Price * w.Item.Quantity);

    public static Task ShowTaxAsync(Dofus2Player player)
    {
        long worth, count;
        lock (Gate)
        {
            var shop = ShopOf(player.Character.Id);
            (worth, count) = (Worth(shop), shop.Wares.Count);
        }
        return player.Connection.SendAsync(count == 0
            ? Dofus2Commerce.Info(1, 23)
            : new ExchangeReplyTaxVendorMessage
            {
                ObjectValue = (uint)Math.Min(worth, int.MaxValue), TotalTaxValue = (uint)Math.Min(TaxOf(worth), int.MaxValue),
            });
    }

    public static async Task StartAsync(Dofus2Player player)
    {
        if (Dofus2Commerce.WindowOf(player) is { Kind: Dofus2Commerce.Kind.Stock }) await Dofus2Commerce.CloseAsync(player);
        if (Dofus2Commerce.Busy(player) || !player.InWorld)
        {
            await player.Connection.SendAsync(Dofus2Commerce.Error(Dofus2Commerce.Occupied));
            return;
        }
        Merchant? merchant = null;
        NetworkMessage answer;
        lock (Gate)
        {
            var shop = ShopOf(player.Character.Id);
            var here = Standing.Values.Where(m => m.Map == player.MapId).ToList();
            long tax = TaxOf(Worth(shop));
            if (shop.Wares.Count == 0) answer = Dofus2Commerce.Info(1, 23);
            else if (!Dofus2Maps.AllowsMerchants(player.MapId)) answer = Dofus2Commerce.Info(1, 13);
            else if (here.Any(m => m.Cell == player.CellId) || Dofus2Npcs.On(player.MapId).Any(n => n.Cell == player.CellId)) answer = Dofus2Commerce.Info(1, 24);
            else if (here.Count >= MaxOnMap) answer = Dofus2Commerce.Info(1, 25, MaxOnMap);
            else if (tax > player.Progress.Kamas) answer = Dofus2Commerce.Info(1, 76);
            else
            {
                var staying = new Merchant(player.Character.Id, player.Connection.AccountId, player.MapId, player.CellId, player.Direction,
                    player.Character.Name, WithBag(Dofus2World.LookOf(player)));
                var colors = player.Character.Colors;
                var skins = player.Inventory.Where(i => i.Position != Dofus2Items.Bag && i.Position != 8)
                    .Select(i => Dofus2Items.SkinOf(i.Gid)).Where(s => s > 0);
                answer = Dofus2Ledger.Together(() =>
                {
                    Dofus2CommerceStore.Run("INSERT OR REPLACE INTO Dofus2Merchants (CharacterId, AccountId, MapId, Cell, Direction, Name, Breed, Sex, " +
                        "Colors, Skins, Kamas) VALUES ($0, $1, $2, $3, $4, $5, $6, $7, $8, $9, 0);",
                        staying.Owner, staying.Account, staying.Map, staying.Cell, staying.Direction, staying.Name, player.Character.Breed,
                        player.Character.Sex, string.Join(',', Enumerable.Range(1, 6).Select(slot => colors[slot] ?? -1)), string.Join(',', skins));
                    return Dofus2Commerce.Pay(player, -tax);
                }, player);
                Standing[staying.Owner] = merchant = staying;
            }
        }
        await player.Connection.SendAsync(answer);
        if (merchant is null) return;
        await Dofus2World.BroadcastAsync(merchant.Map, new GameRolePlayShowActorMessage { Informations = Actor(merchant) }, except: player);
        Dofus2Log.Info(Tag, $"a merchant stays on map {merchant.Map}, cell {merchant.Cell}");
        // The client warned that it would be disconnected, and waits for it.
        player.Connection.Close();
    }

    // ----- buying from a merchant -----------------------------------------------------------------------------

    public static async Task VisitAsync(Dofus2Player player, long actorId)
    {
        NetworkMessage answer;
        if (Dofus2Commerce.Busy(player)) answer = Dofus2Commerce.Error(Dofus2Commerce.Occupied);
        else
        {
            lock (Gate)
            {
                if (Standing.Values.FirstOrDefault(m => m.Map == player.MapId && m.ActorId == actorId) is not { } merchant)
                    answer = Dofus2Commerce.Error(Dofus2Commerce.Impossible);
                else
                {
                    Dofus2Commerce.Open(player, new Dofus2Commerce.Window(Dofus2Commerce.Kind.Vendor) { Merchant = merchant.Owner });
                    answer = new ExchangeStartOkHumanVendorMessage
                    {
                        SellerId = (uint)merchant.ActorId, ObjectsInfos = [.. ShopOf(merchant.Owner).Wares.Select(ForBuyer)],
                    };
                }
            }
        }
        await player.Connection.SendAsync(answer);
    }

    private static ObjectItemToSellInHumanVendorShop ForBuyer(Ware ware)
    {
        var shown = ware.Item.ToObjectItem();
        return new ObjectItemToSellInHumanVendorShop
        {
            ObjectGID = shown.ObjectGID, PowerRate = shown.PowerRate, OverMax = shown.OverMax, Effects = shown.Effects,
            ObjectUID = shown.ObjectUID, Quantity = shown.Quantity, ObjectPrice = (uint)ware.Price, PublicPrice = (uint)ware.Price,
        };
    }

    private static async Task BuyAsync(Dofus2Player player, Dofus2Commerce.Window window, long uid, long quantity)
    {
        var answer = new List<NetworkMessage>();
        Merchant? merchant;
        NetworkMessage? change = null;
        bool soldOut = false;
        lock (Gate)
        {
            merchant = Standing.GetValueOrDefault(window.Merchant);
            var shop = ShopOf(window.Merchant);
            var ware = merchant is null ? null : shop.Wares.FirstOrDefault(w => w.Item.Uid == uid);
            if (ware is null || quantity <= 0 || quantity > ware.Item.Quantity) answer.Add(Dofus2Commerce.Error(Dofus2Commerce.BuyError));
            else if (ware.Price * quantity > player.Progress.Kamas) answer.Add(Dofus2Commerce.Info(1, 71));
            else if (Dofus2Commerce.Fits(player, ware.Item.Gid, (int)quantity) < quantity) answer.Add(Dofus2Commerce.Error(Dofus2Commerce.Overloaded));
            else
            {
                long cost = ware.Price * quantity;
                var (paid, got) = Dofus2Ledger.Together(() =>
                {
                    Keep(shop);
                    KeepStanding();
                    var purse = Dofus2Commerce.Pay(player, -cost);
                    var bag = Dofus2Commerce.PutInBag(player, ware.Item, (int)quantity);
                    Take(shop, ware, (int)quantity);
                    Dofus2CommerceStore.Run("UPDATE Dofus2Merchants SET Kamas = Kamas + $1 WHERE CharacterId = $0;", shop.Owner, cost);
                    Dofus2CommerceStore.PostNews(merchant!.Account, shop.Owner, 226, cost, ware.Item.Gid, ware.Item.Gid, quantity);
                    if (shop.Wares.Count > 0) return (purse, bag);
                    // Nothing left to sell: the merchant goes, and its owner finds the kamas when it comes back.
                    Standing.Remove(shop.Owner);
                    Dofus2CommerceStore.Run("UPDATE Dofus2Merchants SET MapId = 0 WHERE CharacterId = $0;", shop.Owner);
                    return (purse, bag);
                }, player);
                answer.AddRange([paid, got, Dofus2World.WeightOf(player), new ExchangeBuyOkMessage()]);
                change = Shown(ware);
                soldOut = shop.Wares.Count == 0;
            }
        }
        await player.Connection.SendAsync([.. answer]);
        if (change is null) return;
        foreach (var (viewer, _) in Dofus2Commerce.With(w => w.Kind == Dofus2Commerce.Kind.Vendor && w.Merchant == window.Merchant))
            await viewer.Connection.SendAsync(change);
        if (soldOut) await LeaveMapAsync(merchant!);
    }
}
