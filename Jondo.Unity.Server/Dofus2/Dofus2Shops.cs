using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The NPC shops of the 2.x world (content/dofus2/shops.json): what each seller sells, buying from it and selling to
/// it. A shop sells the items of some item types (ItemTypes.d2o), each at the price Items.d2o gives it, or a list of
/// items, at that price too or at one in another item (the doploons of the temples).
/// </summary>
internal static class Dofus2Shops
{
    private const string Tag = "shops";

    /// <summary>The NPC action "buy / sell" (NpcActions.d2o).</summary>
    public const int BuySellAction = 1;

    /// <summary>The dialog the client is in while a shop is open (the client closes it on ExchangeLeaveMessage).</summary>
    private const uint ShopDialog = 2;

    /// <summary>A shop's buying price for what a character sells back: a tenth of the item's price (at least 1).</summary>
    private const int SellBackDivisor = 10;

    private const int BuyError = 8, SellError = 9;

    private static Dictionary<(long Map, int Npc), List<int>> _shops = [];

    /// <summary>The shops paid with an item: which, and the price of each thing.</summary>
    private static Dictionary<(long Map, int Npc), (int Token, Dictionary<int, int> Prices)> _tokenShops = [];

    /// <summary>The map with most sellers and how many, where ".shop" takes: the one where every item is for sale. Null without shops.</summary>
    public static (long Map, int Sellers)? Market =>
        _shops.Keys.GroupBy(k => k.Map).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => ((long, int)?)(g.Key, g.Count())).FirstOrDefault();

    public static void Open()
    {
        var shops = new Dictionary<(long, int), List<int>>();
        var tokenShops = new Dictionary<(long, int), (int, Dictionary<int, int>)>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/shops.json"))).RootElement;
            foreach (var shop in root.GetProperty("shops").EnumerateArray())
            {
                if (shop.TryGetProperty("token", out var token))
                {
                    var prices = shop.GetProperty("prices").EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => p.Value.GetInt32());
                    foreach (var map in shop.GetProperty("maps").EnumerateArray())
                    {
                        var key = (map.GetInt64(), shop.GetProperty("npc").GetInt32());
                        shops[key] = prices.Keys.Where(g => Dofus2Items.Template(g) is not null).ToList();
                        tokenShops[key] = (token.GetInt32(), prices);
                    }
                    continue;
                }
                if (shop.TryGetProperty("items", out var listed))
                {
                    shops[(shop.GetProperty("map").GetInt64(), shop.GetProperty("npc").GetInt32())] =
                        listed.EnumerateArray().Select(i => i.GetInt32()).Where(g => Dofus2Items.Template(g) is not null).ToList();
                    continue;
                }
                var types = shop.GetProperty("itemTypes").EnumerateArray().Select(t => t.GetInt32()).ToHashSet();
                var items = Dofus2Items.All.Where(i => types.Contains(i.TypeId)).OrderBy(i => i.TypeId).ThenBy(i => i.Level).ThenBy(i => i.Id)
                    .Select(i => i.Id).ToList();
                // A big catalogue is split among several sellers of the same type list ("part" and "parts").
                int parts = shop.TryGetProperty("parts", out var p) ? Math.Max(1, p.GetInt32()) : 1;
                int part = shop.TryGetProperty("part", out var q) ? Math.Clamp(q.GetInt32(), 1, parts) : 1;
                int size = (items.Count + parts - 1) / parts;
                shops[(shop.GetProperty("map").GetInt64(), shop.GetProperty("npc").GetInt32())] =
                    items.Skip((part - 1) * size).Take(size).ToList();
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the shops could not be read: {ex.Message}");
        }
        (_shops, _tokenShops) = (shops, tokenShops);
        Dofus2Log.Info(Tag, $"{shops.Count} shops, {shops.Values.Sum(s => s.Count)} items for sale");
    }

    /// <summary>Whether the NPC on that map keeps a shop.</summary>
    public static bool Sells(long map, int npc) => _shops.ContainsKey((map, npc));

    /// <summary>Whether some shop has the item, those of one map aside.</summary>
    internal static bool SellsAnywhere(int item, long but) => _shops.Any(s => s.Key.Map != but && s.Value.Contains(item));

    /// <summary>Whether the map is a market, with several sellers: no monster roams there.</summary>
    public static bool HasShops(long map) => _shops.Keys.Count(k => k.Map == map) > 1;

    /// <summary>The shop's price of an item: its Items.d2o price, one kama for those without one.</summary>
    private static int PriceOf(int gid) => Math.Max(1, Dofus2Items.Template(gid)?.Price ?? 1);

    /// <summary>What the open shop is paid with; null for kamas.</summary>
    private static (int Token, Dictionary<int, int> Prices)? TokensOf(Dofus2Player player) =>
        _tokenShops.TryGetValue((player.MapId, player.DialogNpc), out var shop) ? shop : null;

    /// <summary>Opens the shop of the NPC the character asked to buy from.</summary>
    public static async Task OpenAsync(Dofus2Player player, Dofus2Npcs.Npc npc)
    {
        if (!_shops.TryGetValue((player.MapId, npc.NpcId), out var items)) return;
        player.Dialog = ShopDialog;
        player.DialogNpc = npc.NpcId;
        var tokens = TokensOf(player);
        await player.Connection.SendAsync(new ExchangeStartOkNpcShopMessage
        {
            NpcSellerId = npc.ActorId,
            TokenId = (uint)(tokens?.Token ?? 0),
            ObjectsInfos = items.Select(gid => new ObjectItemToSellInNpcShop
            {
                ObjectGID = (uint)gid,
                PowerRate = 0,
                OverMax = false,
                Effects = Dofus2Items.Template(gid)!.Effects
                    .Select(e => (ObjectEffect)new ObjectEffectDice
                    {
                        ActionId = (uint)e.EffectId, DiceNum = (uint)Math.Max(0, e.Min), DiceSide = (uint)Math.Max(0, e.Max), DiceConst = 0,
                    }).ToList(),
                ObjectPrice = (uint)(tokens?.Prices[gid] ?? PriceOf(gid)),
                BuyCriterion = "",
            }).ToList(),
        });
    }

    /// <summary>Buys items of the open shop, if the character has the kamas or the tokens.</summary>
    public static async Task BuyAsync(Dofus2Player player, int gid, int quantity)
    {
        if (player.Dialog != ShopDialog || !_shops.TryGetValue((player.MapId, player.DialogNpc), out var items)
            || !items.Contains(gid) || quantity <= 0)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BuyError });
            return;
        }
        if (TokensOf(player) is { } tokens)
        {
            await BuyWithAsync(player, tokens.Token, (long)tokens.Prices[gid] * quantity, gid, quantity);
            return;
        }
        long cost = (long)PriceOf(gid) * quantity;
        var messages = new List<NetworkMessage>();
        var paid = Dofus2Ledger.Together(() =>
            cost > player.Progress.Kamas || !Dofus2Inventory.Give(player, gid, quantity, messages) ? null : Dofus2Commerce.Pay(player, -cost), player);
        if (paid is null)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BuyError });
            return;
        }
        await Dofus2Inventory.GivenAsync(player, gid, messages);
        await player.Connection.SendAsync(paid, new ExchangeBuyOkMessage());
    }

    private static async Task BuyWithAsync(Dofus2Player player, int token, long cost, int gid, int quantity)
    {
        var (given, taken) = (new List<NetworkMessage>(), new List<NetworkMessage>());
        bool bought = Dofus2Ledger.Together(() =>
        {
            var stacks = player.Inventory.Where(i => i.Gid == token && i.Position == Dofus2Items.Bag).ToList();
            if (stacks.Sum(i => (long)i.Quantity) < cost || !Dofus2Inventory.Give(player, gid, quantity, given)) return false;
            foreach (var stack in stacks)
            {
                int paid = (int)Math.Min(cost, stack.Quantity);
                if (paid > 0) Dofus2Inventory.Take(player, stack, paid, taken);
                cost -= paid;
            }
            return true;
        }, player);
        if (!bought)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BuyError });
            return;
        }
        await Dofus2Inventory.GivenAsync(player, gid, given);
        await player.Connection.SendAsync([.. taken, new ExchangeBuyOkMessage()]);
    }

    /// <summary>Sells items of the bag to the open shop, for a tenth of their price.</summary>
    public static async Task SellAsync(Dofus2Player player, long uid, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
        if (player.Dialog != ShopDialog || TokensOf(player) is not null || item is null || quantity <= 0 || quantity > item.Quantity)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = SellError });
            return;
        }
        long earned = (long)Math.Max(1, PriceOf(item.Gid) / SellBackDivisor) * quantity;
        var messages = new List<NetworkMessage>();
        var paid = Dofus2Ledger.Together(() =>
        {
            if (quantity > item.Quantity || !player.Inventory.Contains(item)) return null;
            Dofus2Inventory.Take(player, item, quantity, messages);
            return Dofus2Commerce.Pay(player, earned);
        }, player);
        if (paid is null)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = SellError });
            return;
        }
        await Dofus2Inventory.LostAsync(player, item, false, default, messages);
        await player.Connection.SendAsync(paid, new ExchangeSellOkMessage());
    }

    /// <summary>Closes the shop.</summary>
    public static Task LeaveAsync(Dofus2Player player)
    {
        player.Dialog = 0;
        player.DialogNpc = 0;
        return player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ShopDialog, Success = false });
    }

    public static bool InShop(Dofus2Player player) => player.Dialog == ShopDialog;

}
