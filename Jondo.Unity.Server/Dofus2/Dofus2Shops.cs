using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The NPC shops of the 2.x world (content/dofus2/shops.json): what each seller sells, buying from it and selling to
/// it. A shop sells the items of some item types (ItemTypes.d2o), each at the price Items.d2o gives it.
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

    public static void Open()
    {
        var shops = new Dictionary<(long, int), List<int>>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/shops.json"))).RootElement;
            foreach (var shop in root.GetProperty("shops").EnumerateArray())
            {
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
        _shops = shops;
        Dofus2Log.Info(Tag, $"{shops.Count} shops, {shops.Values.Sum(s => s.Count)} items for sale");
    }

    /// <summary>Whether the NPC on that map keeps a shop.</summary>
    public static bool Sells(long map, int npc) => _shops.ContainsKey((map, npc));

    /// <summary>Whether a seller stands on the map.</summary>
    public static bool HasShops(long map) => _shops.Keys.Any(k => k.Item1 == map);

    /// <summary>The shop's price of an item: its Items.d2o price, one kama for those without one.</summary>
    private static int PriceOf(int gid) => Math.Max(1, Dofus2Items.Template(gid)?.Price ?? 1);

    /// <summary>Opens the shop of the NPC the character asked to buy from.</summary>
    public static async Task OpenAsync(Dofus2Player player, Dofus2Npcs.Npc npc)
    {
        if (!_shops.TryGetValue((player.MapId, npc.NpcId), out var items)) return;
        player.Dialog = ShopDialog;
        player.DialogNpc = npc.NpcId;
        await player.Connection.SendAsync(new ExchangeStartOkNpcShopMessage
        {
            NpcSellerId = npc.ActorId,
            TokenId = 0,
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
                ObjectPrice = (uint)PriceOf(gid),
                BuyCriterion = "",
            }).ToList(),
        });
    }

    /// <summary>Buys items of the open shop, if the character has the kamas.</summary>
    public static async Task BuyAsync(Dofus2Player player, int gid, int quantity)
    {
        if (player.Dialog != ShopDialog || !_shops.TryGetValue((player.MapId, player.DialogNpc), out var items)
            || !items.Contains(gid) || quantity <= 0)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BuyError });
            return;
        }
        long cost = (long)PriceOf(gid) * quantity;
        if (cost > player.Progress.Kamas || !await Dofus2Inventory.GiveAsync(player, gid, quantity))
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = BuyError });
            return;
        }
        player.Progress.Kamas -= cost;
        player.Progress.Save();
        await player.Connection.SendAsync(KamasOf(player), new ExchangeBuyOkMessage());
    }

    /// <summary>Sells items of the bag to the open shop, for a tenth of their price.</summary>
    public static async Task SellAsync(Dofus2Player player, long uid, int quantity)
    {
        var item = player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);
        if (player.Dialog != ShopDialog || item is null || quantity <= 0 || quantity > item.Quantity)
        {
            await player.Connection.SendAsync(new ExchangeErrorMessage { ErrorType = SellError });
            return;
        }
        long earned = (long)Math.Max(1, PriceOf(item.Gid) / SellBackDivisor) * quantity;
        await Dofus2Inventory.DestroyAsync(player, uid, quantity);
        player.Progress.Kamas += earned;
        player.Progress.Save();
        await player.Connection.SendAsync(KamasOf(player), new ExchangeSellOkMessage());
    }

    /// <summary>Closes the shop.</summary>
    public static Task LeaveAsync(Dofus2Player player)
    {
        player.Dialog = 0;
        player.DialogNpc = 0;
        return player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ShopDialog, Success = false });
    }

    public static bool InShop(Dofus2Player player) => player.Dialog == ShopDialog;

    private static KamasUpdateMessage KamasOf(Dofus2Player player) =>
        new() { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) };
}
