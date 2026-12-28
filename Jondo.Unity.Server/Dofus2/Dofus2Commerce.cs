using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The bank, the bid houses and the characters' own shops. Each one is a window of the 2.07 client that shares the
/// exchange messages with the trades and the NPC shops, so what a character has open says who answers.
/// </summary>
internal sealed partial class Dofus2Commerce : IDofus2System
{
    internal enum Kind { Bank, BidBuy, BidSell, Stock, Vendor }

    /// <summary>What a character has open: the bid house and what it looks at there, or the shop it buys from.</summary>
    internal sealed class Window(Kind kind)
    {
        public Kind Kind { get; } = kind;
        public Dofus2BidHouses.House? House { get; init; }
        /// <summary>The item type and the item listed in the buyer's window, as the client last asked for them.</summary>
        public int Type { get; set; }
        public int Gid { get; set; }
        /// <summary>The character whose shop it buys from.</summary>
        public long Merchant { get; init; }
    }

    /// <summary>DialogTypeEnum.DIALOG_EXCHANGE.</summary>
    private const uint ExchangeDialog = 5;

    internal const int Impossible = 1, Occupied = 2, Overloaded = 5, BuyError = 8, SellError = 9, SearchError = 11;

    private static readonly ConcurrentDictionary<Dofus2Player, Window> Windows = new();

    /// <summary>Characters that came in and have not been told yet what was sold while they were away.</summary>
    private static readonly ConcurrentDictionary<Dofus2Player, bool> Newcomers = new();

    // ----- messages -------------------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message)
    {
        if (player.Fight is not null) return false;
        return message switch
        {
            NpcGenericActionRequestMessage act => Dofus2BidHouses.Counter(player, act) is not null,
            ExchangeRequestOnShopStockMessage or ExchangeShowVendorTaxMessage or ExchangeStartAsVendorMessage
                or ExchangeOnHumanVendorRequestMessage => true,
            ExchangeObjectMoveMessage or ExchangeObjectMoveKamaMessage or ExchangeObjectTransfertAllFromInvMessage
                or ExchangeObjectTransfertAllToInvMessage or ExchangeObjectTransfertExistingFromInvMessage
                or ExchangeObjectTransfertExistingToInvMessage or ExchangeObjectTransfertListFromInvMessage
                or ExchangeObjectTransfertListToInvMessage or ExchangeBidHouseBuyMessage or ExchangeBidHouseListMessage
                or ExchangeBidHousePriceMessage or ExchangeBidHouseSearchMessage or ExchangeBidHouseTypeMessage
                or ExchangeBuyMessage or LeaveDialogRequestMessage => WindowOf(player) is not null,
            _ => false,
        };
    }

    public Task HandleAsync(Dofus2Player player, NetworkMessage message)
    {
        switch (message)
        {
            case NpcGenericActionRequestMessage act: return Dofus2BidHouses.OpenAsync(player, act);
            case ExchangeRequestOnShopStockMessage: return Dofus2Merchants.OpenStockAsync(player);
            case ExchangeShowVendorTaxMessage: return Dofus2Merchants.ShowTaxAsync(player);
            case ExchangeStartAsVendorMessage: return Dofus2Merchants.StartAsync(player);
            case ExchangeOnHumanVendorRequestMessage ask: return Dofus2Merchants.VisitAsync(player, ask.HumanVendorId);
            case LeaveDialogRequestMessage: return CloseAsync(player);
        }
        return WindowOf(player) is not { } window ? Task.CompletedTask : window.Kind switch
        {
            Kind.Bank => Dofus2Bank.HandleAsync(player, message),
            Kind.BidBuy or Kind.BidSell => Dofus2BidHouses.HandleAsync(player, window, message),
            _ => Dofus2Merchants.HandleAsync(player, window, message),
        };
    }

    public async Task EnterAsync(Dofus2Player player)
    {
        await Dofus2Merchants.ComeBackAsync(player);
        await Dofus2BidHouses.ExpireAsync();
        Newcomers[player] = true;
    }

    public async Task MapShownAsync(Dofus2Player player)
    {
        Forget(player);
        if (Newcomers.TryRemove(player, out _))
            await player.Connection.SendAsync([.. Dofus2CommerceStore.TakeNews(player.Connection.AccountId, player.Character.Id)]);
    }

    public Task LeaveMapAsync(Dofus2Player player) => WindowOf(player) is null ? Task.CompletedTask : CloseAsync(player);

    public Task ForgetAsync(Dofus2Player player)
    {
        Forget(player);
        Newcomers.TryRemove(player, out _);
        return Task.CompletedTask;
    }

    public IEnumerable<GameRolePlayActorInformations> ActorsOn(long mapId) => Dofus2Merchants.ActorsOn(mapId);

    // ----- windows --------------------------------------------------------------------------------------------

    internal static Window? WindowOf(Dofus2Player player) =>
        player.Dialog == ExchangeDialog && Windows.TryGetValue(player, out var window) ? window : null;

    /// <summary>The characters with a window like that, with it.</summary>
    internal static List<(Dofus2Player Player, Window Window)> With(Func<Window, bool> which) =>
        [.. Windows.Where(w => WindowOf(w.Key) == w.Value && which(w.Value)).Select(w => (w.Key, w.Value))];

    /// <summary>Whether something else keeps the character from opening a window.</summary>
    internal static bool Busy(Dofus2Player player) =>
        player.Fight is not null || player.Dialog != 0 || Dofus2Trades.Busy(player) || Dofus2Duels.Busy(player);

    internal static void Open(Dofus2Player player, Window window)
    {
        Windows[player] = window;
        player.Dialog = ExchangeDialog;
    }

    private static void Forget(Dofus2Player player)
    {
        if (Windows.TryRemove(player, out _) && player.Dialog == ExchangeDialog) player.Dialog = 0;
    }

    internal static Task CloseAsync(Dofus2Player player)
    {
        Forget(player);
        return player.Connection.SendAsync(new ExchangeLeaveMessage { DialogType = ExchangeDialog, Success = false });
    }

    // ----- the bag and the purse ------------------------------------------------------------------------------

    internal static ExchangeErrorMessage Error(int type) => new() { ErrorType = type };

    internal static TextInformationMessage Info(uint type, uint id, params object[] parameters) =>
        new() { MsgType = type, MsgId = id, Parameters = [.. parameters.Select(p => p.ToString() ?? "")] };

    /// <summary>Kamas in or out of the character's purse.</summary>
    internal static KamasUpdateMessage Pay(Dofus2Player player, long kamas)
    {
        lock (Dofus2Ledger.Gate)
        {
            player.Progress.Kamas += kamas;
            try { player.Progress.Save(); }
            catch
            {
                player.Progress.Kamas -= kamas;
                throw;
            }
        }
        return new KamasUpdateMessage { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) };
    }

    internal static Dofus2Item? InBag(Dofus2Player player, long uid) =>
        player.Inventory.FirstOrDefault(i => i.Uid == uid && i.Position == Dofus2Items.Bag);

    /// <summary>How many of the item still fit in the bag.</summary>
    internal static int Fits(Dofus2Player player, int gid, int quantity)
    {
        int weight = Dofus2Items.Template(gid)?.Weight ?? 0;
        return weight <= 0 ? quantity : Math.Clamp((player.WeightMax - Dofus2Items.Weight(player.Inventory)) / weight, 0, quantity);
    }

    /// <summary>
    /// Takes some of a stack out of what holds it: a bag, a bank or a shop. A write that fails leaves it as it was.
    /// </summary>
    internal static void Take(Dofus2Bag from, Dofus2Item item, int quantity)
    {
        lock (Dofus2Ledger.Gate)
        {
            item.Quantity -= quantity;
            try { Dofus2Items.Update(item); }
            catch
            {
                item.Quantity += quantity;
                throw;
            }
            if (item.Quantity == 0) from.Remove(item);
        }
    }

    internal static NetworkMessage TakeFromBag(Dofus2Player player, Dofus2Item item, int quantity)
    {
        Take(player.Inventory, item, quantity);
        return item.Quantity == 0
            ? new ObjectDeletedMessage { ObjectUID = (uint)item.Uid }
            : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity };
    }

    internal static NetworkMessage PutInBag(Dofus2Player player, Dofus2Item from, int quantity)
    {
        var (item, created) = Dofus2Items.Receive(player.Character.Id, player.Inventory, from, quantity);
        return created
            ? new ObjectAddedMessage { Object = item.ToObjectItem() }
            : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity };
    }

    /// <summary>
    /// Whether the item may be sold to others: the client keeps back the ones linked to somebody (effects 981, 982
    /// and 983), and quest items (super type 14) have no place in a shop.
    /// </summary>
    internal static bool Sellable(Dofus2Item item) =>
        Dofus2Items.Template(item.Gid) is { SuperType: not 14 } && !item.Effects.Any(e => e.EffectId is 981 or 982 or 983);
}

/// <summary>
/// What the shops and the bank keep in dofus2.db. The items themselves are rows of Dofus2Items, under owners that are
/// no character: an account's bank, a character's shop, and one for every lot of the bid houses.
/// </summary>
internal static class Dofus2CommerceStore
{
    private static readonly object Gate = Dofus2Ledger.Gate;

    public static long BankOf(long accountId) => -1_000_000_000_000 - accountId;

    public static long ShopOf(long characterId) => -2_000_000_000_000 - characterId;

    public const long Lots = -3_000_000_000_000;

    private const string Tables =
            "CREATE TABLE IF NOT EXISTS Dofus2BankKamas (AccountId INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL);" +
            "CREATE TABLE IF NOT EXISTS Dofus2BidLots (Uid INTEGER PRIMARY KEY, House INTEGER NOT NULL, SellerAccount INTEGER NOT NULL, " +
            "Price INTEGER NOT NULL, ListedAt INTEGER NOT NULL);" +
            "CREATE TABLE IF NOT EXISTS Dofus2BidPrices (Gid INTEGER PRIMARY KEY, Quantity INTEGER NOT NULL, Kamas INTEGER NOT NULL);" +
            "CREATE TABLE IF NOT EXISTS Dofus2MerchantStock (Uid INTEGER PRIMARY KEY, CharacterId INTEGER NOT NULL, Price INTEGER NOT NULL);" +
            "CREATE TABLE IF NOT EXISTS Dofus2Merchants (CharacterId INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, MapId INTEGER NOT NULL, " +
            "Cell INTEGER NOT NULL, Direction INTEGER NOT NULL, Name TEXT NOT NULL, Breed INTEGER NOT NULL, Sex INTEGER NOT NULL, " +
            "Colors TEXT NOT NULL, Skins TEXT NOT NULL, Kamas INTEGER NOT NULL);" +
            "CREATE TABLE IF NOT EXISTS Dofus2CommerceNews (Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL, " +
            "CharacterId INTEGER NOT NULL, MsgId INTEGER NOT NULL, Parameters TEXT NOT NULL);";

    private static SqliteConnection Connect() => Dofus2Ledger.Open(Tables);

    /// <summary>Runs a statement whose parameters are $0, $1...</summary>
    public static void Run(string sql, params object[] values)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var command = Command(connection, sql, values);
            command.ExecuteNonQuery();
        }
    }

    public static List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params object[] values)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var command = Command(connection, sql, values);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(row(reader));
            return rows;
        }
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, object[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + i, values[i]);
        return command;
    }

    /// <summary>A line for somebody who is away: a character, or whoever of the account comes first (0).</summary>
    public static void PostNews(long accountId, long characterId, uint message, params object[] parameters) =>
        Run("INSERT INTO Dofus2CommerceNews (AccountId, CharacterId, MsgId, Parameters) VALUES ($0, $1, $2, $3);",
            accountId, characterId, (long)message, string.Join(',', parameters));

    /// <summary>The lines waiting for a character, which are then gone.</summary>
    public static List<NetworkMessage> TakeNews(long accountId, long characterId)
    {
        const string mine = "AccountId = $0 AND CharacterId IN (0, $1)";
        lock (Gate)
        {
            var news = Read($"SELECT MsgId, Parameters FROM Dofus2CommerceNews WHERE {mine} ORDER BY Id;",
                r => (NetworkMessage)Dofus2Commerce.Info(0, (uint)r.GetInt64(0), r.GetString(1).Split(',', StringSplitOptions.RemoveEmptyEntries).ToArray<object>()), accountId, characterId);
            if (news.Count > 0) Run($"DELETE FROM Dofus2CommerceNews WHERE {mine};", accountId, characterId);
            return news;
        }
    }
}
