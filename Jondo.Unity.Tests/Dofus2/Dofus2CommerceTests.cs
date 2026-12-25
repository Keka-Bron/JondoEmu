using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

// These tests load the 2.07 tables again and move the bid houses' clock, so they run alone.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Dofus2CommerceCollection
{
    public const string Name = "dofus2 commerce";
}

/// <summary>
/// The bank, the bid houses, the characters' own shops and the trade window of the 2.07 client, played by made-up
/// characters over real connections: what each request answers, and where the items and the kamas end.
/// </summary>
[Collection(Dofus2CommerceCollection.Name)]
public sealed class Dofus2CommerceTests : IDisposable
{
    /// <summary>Amakna's bank, with its banker. Merchants may not stand there.</summary>
    private const long BankMap = 91488270;

    private const int Banker = 100, OpenVault = 259, Buy = 6, Sell = 5;

    private static long _next = 870_000_000_000 + Random.Shared.NextInt64(1_000_000_000);

    private readonly List<Client> _clients = [];
    private readonly List<long> _accounts = [];

    /// <summary>One client: its connection on the server and what comes out at the other end.</summary>
    private sealed class Client : IDisposable
    {
        private readonly TcpClient _far;
        private readonly List<byte> _pending = [];
        public Dofus2Connection Connection { get; }
        public Dofus2Player Player { get; }

        public Client(long account, long character, int level)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _far = new TcpClient();
            _far.Connect((IPEndPoint)listener.LocalEndpoint);
            Connection = new Dofus2Connection(listener.AcceptTcpClient(), "test") { AccountId = account, CharacterId = character };
            listener.Stop();
            Player = Dofus2World.Load(Connection, new DbCharacter
            {
                Id = character, AccountId = account, Name = "Tester" + character % 100000, Breed = 1, Level = level,
                Colors = CharacterColors.FromRgb([1, 2, 3, 4, 5, 6]),
            });
            Connection.Player = Player;
        }

        /// <summary>Everything the client has been sent up to now.</summary>
        public async Task<List<NetworkMessage>> ReceivedAsync()
        {
            await Connection.SendAsync(new BasicPongMessage());
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var messages = new List<NetworkMessage>();
            var buffer = new byte[65536];
            while (true)
            {
                var frames = new List<(ushort Id, byte[] Body)>();
                _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
                messages.AddRange(frames.Select(f => MessageFraming.Read(f.Id, f.Body)).OfType<NetworkMessage>());
                if (messages.Count > 0 && messages[^1] is BasicPongMessage)
                {
                    messages.RemoveAt(messages.Count - 1);
                    return messages;
                }
                int read = await _far.GetStream().ReadAsync(buffer, cts.Token);
                if (read == 0) return messages;
                _pending.AddRange(buffer.AsSpan(0, read).ToArray());
            }
        }

        public async Task<List<NetworkMessage>> DoAsync(NetworkMessage request)
        {
            await Dofus2World.HandleAsync(Connection, request);
            return await ReceivedAsync();
        }

        public async Task<List<NetworkMessage>> StandAsync(long map, int cell)
        {
            Player.MapId = map;
            Player.CellId = cell;
            return await DoAsync(new MapInformationsRequestMessage { MapId = (uint)map });
        }

        public Task<List<NetworkMessage>> AskNpcAsync(int npc, int action) => DoAsync(new NpcGenericActionRequestMessage
        {
            NpcId = Dofus2Npcs.On(Player.MapId).First(n => n.NpcId == npc).ActorId, NpcActionId = (uint)action, NpcMapId = (int)Player.MapId,
        });

        public Dofus2Item Give(int gid, int quantity) => Dofus2Items.Give(Player.Character.Id, Player.Inventory, gid, quantity)!.Value.Item;

        public int Has(int gid) => Player.Inventory.Where(i => i.Gid == gid).Sum(i => i.Quantity);

        public void Dispose()
        {
            Dofus2World.Leave(Connection);
            Connection.Close();
            _far.Dispose();
        }
    }

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Log.Verbose = false;
        Dofus2Log.WarningSink = null; // the output of a test that is over would throw
        Dofus2Maps.Open(client);
        Dofus2Items.Open(client);
        Dofus2Interactives.Open(client);
        Dofus2Quests.Open(client);
        Dofus2Npcs.Open(client);
        Dofus2Shops.Open();
        Dofus2BidHouses.Open();
        return true;
    }

    private static IEnumerable<IReadOnlyDictionary<string, object?>> Table(string name) =>
        D2oFile.Open(Path.Combine(Dofus2Maps.FindClient()!, "data", "common", name + ".d2o")).ReadAll();

    private long NewAccount()
    {
        _accounts.Add(Interlocked.Increment(ref _next));
        return _accounts[^1];
    }

    private Client Enter(long? account = null, long kamas = 0, int level = 50, long? character = null)
    {
        var client = new Client(account ?? NewAccount(), character ?? Interlocked.Increment(ref _next), level);
        client.Player.Progress.Kamas = kamas;
        _clients.Add(client);
        return client;
    }

    public void Dispose()
    {
        Dofus2BidHouses.Now = () => DateTimeOffset.UtcNow;
        var characters = _clients.Select(c => c.Player.Character.Id).ToList();
        foreach (var client in _clients) client.Dispose();
        if (characters.Count == 0) return;
        string who = string.Join(',', characters), accounts = string.Join(',', _accounts);
        string owners = string.Join(',', characters.Concat(characters.Select(Dofus2CommerceStore.ShopOf)).Concat(_accounts.Select(Dofus2CommerceStore.BankOf)));
        foreach (var sql in new[]
        {
            $"DELETE FROM Dofus2Items WHERE CharacterId IN ({owners}) OR Uid IN (SELECT Uid FROM Dofus2BidLots WHERE SellerAccount IN ({accounts}))",
            $"DELETE FROM Dofus2BidLots WHERE SellerAccount IN ({accounts})",
            $"DELETE FROM Dofus2BankKamas WHERE AccountId IN ({accounts})",
            $"DELETE FROM Dofus2CommerceNews WHERE AccountId IN ({accounts})",
            $"DELETE FROM Dofus2MerchantStock WHERE CharacterId IN ({who})",
            $"DELETE FROM Dofus2Merchants WHERE CharacterId IN ({who})",
            $"DELETE FROM Dofus2Progress WHERE CharacterId IN ({who})",
            $"DELETE FROM Dofus2Characters WHERE CharacterId IN ({who})",
        })
        {
            // A test that never came to use one of the tables leaves nothing in it.
            try { Dofus2CommerceStore.Run(sql); }
            catch (SqliteException) { }
        }
        Dofus2BidHouses.Reload();
        Dofus2Merchants.Reload();
    }

    /// <summary>A plain item of a type: no effects, so all of them stack.</summary>
    private static Dofus2ItemTemplate Plain(int type, int skip = 0) => Dofus2Items.All
        .Where(t => t.TypeId == type && t.Weight is > 0 and <= 5 && t.Level <= 200 && !t.Effects.Any(e => Dofus2Stats.IsCharacteristic(e.EffectId)))
        .OrderBy(t => t.Id).Skip(skip).First();

    private static T One<T>(List<NetworkMessage> messages) where T : NetworkMessage => Assert.Single(messages.OfType<T>());

    private static void Told(List<NetworkMessage> messages, uint type, uint id) =>
        Assert.Contains(messages.OfType<TextInformationMessage>(), m => m.MsgType == type && m.MsgId == id);

    // ----- the bank -------------------------------------------------------------------------------------------

    private static async Task<List<NetworkMessage>> OpenBankAsync(Client client)
    {
        await client.StandAsync(BankMap, 328);
        await client.AskNpcAsync(Banker, 3);
        return await client.DoAsync(new NpcDialogReplyMessage { ReplyId = OpenVault });
    }

    [Fact]
    public async Task The_banker_opens_the_vault_and_things_go_in_and_out()
    {
        if (!Ready()) return;
        var a = Enter(kamas: 1000);
        var (corn, wood) = (Plain(34), Plain(38));
        long uid = a.Give(corn.Id, 30).Uid;
        a.Give(wood.Id, 5);

        var opened = await OpenBankAsync(a);
        Assert.Equal(5, One<ExchangeStartedWithStorageMessage>(opened).ExchangeType);
        Assert.Empty(One<StorageInventoryContentMessage>(opened).Objects);
        Assert.True(opened.FindIndex(m => m is LeaveDialogMessage) < opened.FindIndex(m => m is ExchangeStartedWithStorageMessage));
        Assert.Equal(1000, a.Player.Progress.Kamas);

        var put = await a.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)uid, Quantity = 10 });
        Assert.Equal(20u, One<ObjectQuantityMessage>(put).Quantity);
        var stored = One<StorageObjectUpdateMessage>(put).Object;
        Assert.Equal(10u, stored.Quantity);
        One<InventoryWeightMessage>(put);

        var taken = await a.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = stored.ObjectUID, Quantity = -4 });
        Assert.Equal(24u, One<ObjectQuantityMessage>(taken).Quantity);
        Assert.Equal(6u, One<StorageObjectUpdateMessage>(taken).Object.Quantity);

        var kamas = await a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = 5000 });
        Assert.Equal(0, One<KamasUpdateMessage>(kamas).KamasTotal);
        Assert.Equal(1000, One<StorageKamasUpdateMessage>(kamas).KamasTotal);
        kamas = await a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = -300 });
        Assert.Equal(300, One<KamasUpdateMessage>(kamas).KamasTotal);
        Assert.Equal(700, One<StorageKamasUpdateMessage>(kamas).KamasTotal);

        // What the vault has already, then all, then the whole vault back.
        var some = await a.DoAsync(new ExchangeObjectTransfertExistingFromInvMessage());
        Assert.Equal([(uint)uid], One<ObjectsDeletedMessage>(some).ObjectUID);
        Assert.Equal((0, 5), (a.Has(corn.Id), a.Has(wood.Id)));
        await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage());
        Assert.Equal(0, a.Has(wood.Id));
        var all = await a.DoAsync(new ExchangeObjectTransfertAllToInvMessage());
        Assert.Equal(2, One<ObjectsAddedMessage>(all).Object.Count);
        Assert.Equal(2, One<StorageObjectsRemoveMessage>(all).ObjectUIDList.Count);
        Assert.Equal((30, 5), (a.Has(corn.Id), a.Has(wood.Id)));

        // Only the ones chosen, and only what the bag has some of.
        var chosen = a.Player.Inventory.First(i => i.Gid == wood.Id);
        await a.DoAsync(new ExchangeObjectTransfertListFromInvMessage { Ids = [(uint)chosen.Uid] });
        Assert.Equal((30, 0), (a.Has(corn.Id), a.Has(wood.Id)));
        await a.DoAsync(new ExchangeObjectTransfertExistingToInvMessage());
        Assert.Equal(0, a.Has(wood.Id));

        One<ExchangeLeaveMessage>(await a.DoAsync(new LeaveDialogRequestMessage()));
        Assert.Equal(0u, a.Player.Dialog);
        Assert.Empty(await a.DoAsync(new ExchangeObjectTransfertAllToInvMessage()));
    }

    [Fact]
    public async Task The_vault_is_the_accounts_and_costs_a_kama_for_each_stack()
    {
        if (!Ready()) return;
        var a = Enter(kamas: 10);
        a.Give(Plain(34).Id, 3);
        a.Give(Plain(38).Id, 3);
        await OpenBankAsync(a);
        await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage());

        var b = Enter(account: a.Connection.AccountId, kamas: 2);
        await b.StandAsync(BankMap, 328);
        Assert.Equal("2", Assert.Single(One<NpcDialogQuestionMessage>(await b.AskNpcAsync(Banker, 3)).DialogParams));
        var opened = await b.DoAsync(new NpcDialogReplyMessage { ReplyId = OpenVault });
        Assert.Equal(0, One<KamasUpdateMessage>(opened).KamasTotal);
        Told(opened, 0, 20);
        Assert.Equal(2, One<StorageInventoryContentMessage>(opened).Objects.Count);
        await b.DoAsync(new LeaveDialogRequestMessage());

        // With nothing to pay it with, it stays shut.
        await b.AskNpcAsync(Banker, 3);
        var shut = await b.DoAsync(new NpcDialogReplyMessage { ReplyId = OpenVault });
        Told(shut, 4, 10);
        Assert.Empty(shut.OfType<ExchangeStartedWithStorageMessage>());
        Assert.Equal(0u, b.Player.Dialog);

        // Somebody else's vault is another one, and a beginner gets none.
        var c = Enter(level: 9);
        await c.StandAsync(BankMap, 328);
        var refused = One<NpcDialogQuestionMessage>(await c.AskNpcAsync(Banker, 3));
        Assert.Equal((6205u, 0), (refused.MessageIdValue, refused.VisibleReplies.Count));
        Assert.Empty(One<StorageInventoryContentMessage>(await OpenBankAsync(Enter())).Objects);
    }

    [Fact]
    public async Task What_does_not_fit_in_the_bag_stays_in_the_vault()
    {
        if (!Ready()) return;
        var a = Enter();
        var heavy = Plain(34);
        int max = a.Player.WeightMax / heavy.Weight;
        a.Give(heavy.Id, max);
        await OpenBankAsync(a);
        await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage());
        a.Give(heavy.Id, 10);
        var messages = await a.DoAsync(new ExchangeObjectTransfertAllToInvMessage());
        Told(messages, 1, 266);
        Assert.Equal(max, a.Has(heavy.Id));
        var left = One<StorageObjectsUpdateMessage>(messages).ObjectList.Single();
        Assert.Equal(10u, left.Quantity);
        Told(await a.DoAsync(new ExchangeObjectTransfertAllToInvMessage()), 1, 267);
        Assert.Equal(5, One<ExchangeErrorMessage>(await a.DoAsync(
            new ExchangeObjectMoveMessage { ObjectUID = left.ObjectUID, Quantity = -1 })).ErrorType);
    }

    // ----- the bid houses -------------------------------------------------------------------------------------

    /// <summary>A keeper of the farmers' bid house, and where it stands.</summary>
    private static (int Npc, long Map, int Cell, Dofus2BidHouses.House House) Farmers()
    {
        var house = Dofus2BidHouses.Houses.First(h => h.Rules.Accepts(34));
        var spawn = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement.GetProperty("spawns")
            .EnumerateArray().First(s => house.Npcs.Contains(s.GetProperty("npc").GetInt32()));
        return (spawn.GetProperty("npc").GetInt32(), spawn.GetProperty("map").GetInt64(), spawn.GetProperty("cell").GetInt32(), house);
    }

    private static NetworkMessage Offer(Dofus2Item item, int size, int price) =>
        new ExchangeObjectMovePricedMessage { ObjectUID = (uint)item.Uid, Quantity = size, Price = price };

    [Fact]
    public async Task A_lot_goes_on_sale_is_found_and_bought_and_its_kamas_go_to_the_bank()
    {
        if (!Ready()) return;
        var (npc, map, cell, house) = Farmers();
        var corn = Plain(34, skip: 3);
        var seller = Enter(kamas: 5000);
        var buyer = Enter(kamas: 5000);
        var item = seller.Give(corn.Id, 25);
        await seller.StandAsync(map, cell);
        await buyer.StandAsync(map, cell);

        var window = One<ExchangeStartedBidSellerMessage>(await seller.AskNpcAsync(npc, Sell));
        Assert.Equal([1u, 10u, 100u], window.SellerDescriptor.Quantities);
        Assert.Contains(34u, window.SellerDescriptor.Types);
        Assert.Empty(window.ObjectsInfos);

        var looking = One<ExchangeStartedBidBuyerMessage>(await buyer.AskNpcAsync(npc, Buy));
        Assert.Equal(house.Rules.MaxItemLevel, (int)looking.BuyerDescriptor.MaxItemLevel);
        Assert.DoesNotContain((uint)corn.Id, One<ExchangeTypesExchangerDescriptionForUserMessage>(
            await buyer.DoAsync(new ExchangeBidHouseTypeMessage { Type = 34 })).TypeDescription);
        Assert.Equal(11, One<ExchangeErrorMessage>(await buyer.DoAsync(
            new ExchangeBidHouseSearchMessage { Type = 34, GenId = (uint)corn.Id })).ErrorType);
        await buyer.DoAsync(new ExchangeBidHouseTypeMessage { Type = 34 });

        var listed = await seller.DoAsync(Offer(item, 10, 1000));
        long tax = house.Rules.Tax(1000);
        Assert.True(tax > 0);
        Assert.Equal(5000 - tax, One<KamasUpdateMessage>(listed).KamasTotal);
        var lot = One<ExchangeBidHouseItemAddOkMessage>(listed).ItemInfo;
        Assert.Equal((10u, 1000u, 672u), (lot.Quantity, lot.ObjectPrice, lot.UnsoldDelay));
        Assert.Equal(corn.Id, One<ExchangeBidHouseGenericItemAddedMessage>(await buyer.ReceivedAsync()).ObjGenericId);
        await seller.DoAsync(Offer(item, 10, 900));

        // The buyer sees the cheapest lot of each size, and pays that one.
        await buyer.DoAsync(new ExchangeBidHouseListMessage { Id = (uint)corn.Id });
        var found = await buyer.DoAsync(new ExchangeBidHouseSearchMessage { Type = 34, GenId = (uint)corn.Id });
        One<ExchangeBidSearchOkMessage>(found);
        var line = One<ExchangeTypesItemsExchangerDescriptionForUserMessage>(found).ItemTypeDescriptions.Single();
        Assert.Equal([0u, 900u, 0u], line.Prices);
        Assert.Equal(8, One<ExchangeErrorMessage>(await buyer.DoAsync(
            new ExchangeBidHouseBuyMessage { Uid = line.ObjectUID, Qty = 10, Price = 800 })).ErrorType);
        var bought = await buyer.DoAsync(new ExchangeBidHouseBuyMessage { Uid = line.ObjectUID, Qty = 10, Price = 900 });
        Assert.Equal(4100, One<KamasUpdateMessage>(bought).KamasTotal);
        Assert.Equal(10u, One<ObjectAddedMessage>(bought).Object.Quantity);
        Told(bought, 0, 68);
        Assert.Equal([0u, 1000u, 0u], One<ExchangeTypesItemsExchangerDescriptionForUserMessage>(bought).ItemTypeDescriptions.Single().Prices);
        Assert.Equal(90u, One<ExchangeBidPriceMessage>(await buyer.DoAsync(
            new ExchangeBidHousePriceMessage { GenId = (uint)corn.Id })).AveragePrice);

        var sold = await seller.ReceivedAsync();
        Told(sold, 0, 65);
        One<ExchangeBidHouseItemRemoveOkMessage>(sold);
        await seller.DoAsync(new LeaveDialogRequestMessage());
        Assert.Equal(900u, One<StorageInventoryContentMessage>(await OpenBankAsync(seller)).Kamas);
        Dofus2CommerceStore.Run("DELETE FROM Dofus2BidPrices WHERE Gid = $0;", corn.Id);
    }

    [Fact]
    public async Task A_lot_changes_its_price_comes_back_or_runs_out_of_time()
    {
        if (!Ready()) return;
        var (npc, map, cell, house) = Farmers();
        var corn = Plain(34, skip: 4);
        var seller = Enter(kamas: 1000);
        var item = seller.Give(corn.Id, 12);
        await seller.StandAsync(map, cell);
        await seller.AskNpcAsync(npc, Sell);
        uint uid = One<ExchangeBidHouseItemAddOkMessage>(await seller.DoAsync(Offer(item, 1, 100))).ItemInfo.ObjectUID;
        long before = seller.Player.Progress.Kamas;

        var changed = await seller.DoAsync(new ExchangeObjectModifyPricedMessage { ObjectUID = uid, Quantity = 1, Price = 500 });
        Assert.Equal(before - house.Rules.ModificationTax(100, 500), One<KamasUpdateMessage>(changed).KamasTotal);
        Assert.Equal((int)uid, One<ExchangeBidHouseItemRemoveOkMessage>(changed).SellerId);
        Assert.Equal(500u, One<ExchangeBidHouseItemAddOkMessage>(changed).ItemInfo.ObjectPrice);

        // The lots outlive the server.
        Dofus2BidHouses.Reload();
        await seller.DoAsync(new LeaveDialogRequestMessage());
        Assert.Equal(uid, Assert.Single(One<ExchangeStartedBidSellerMessage>(await seller.AskNpcAsync(npc, Sell)).ObjectsInfos).ObjectUID);

        One<ExchangeBidHouseItemRemoveOkMessage>(await seller.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = uid, Quantity = -1 }));
        Assert.Equal(12, seller.Has(corn.Id));

        await seller.DoAsync(Offer(seller.Player.Inventory.First(i => i.Gid == corn.Id), 10, 100));
        Dofus2BidHouses.Now = () => DateTimeOffset.UtcNow.AddHours(house.Rules.HoursOnSale + 1);
        await seller.DoAsync(new LeaveDialogRequestMessage());
        var again = await seller.AskNpcAsync(npc, Sell);
        Told(again, 0, 67);
        Assert.Empty(One<ExchangeStartedBidSellerMessage>(again).ObjectsInfos);
        Dofus2BidHouses.Now = () => DateTimeOffset.UtcNow;
        await seller.DoAsync(new LeaveDialogRequestMessage());
        Assert.Equal(10u, One<StorageInventoryContentMessage>(await OpenBankAsync(seller)).Objects.Single().Quantity);
    }

    [Fact]
    public async Task What_a_bid_house_does_not_take_is_refused()
    {
        if (!Ready()) return;
        var (npc, map, cell, _) = Farmers();
        var seller = Enter(kamas: 0);
        var corn = seller.Give(Plain(34, skip: 5).Id, 30);
        var wood = seller.Give(Plain(38).Id, 1);
        await seller.StandAsync(map, cell);
        await seller.AskNpcAsync(npc, Sell);
        Told(await seller.DoAsync(Offer(wood, 1, 100)), 1, 64);
        Assert.Equal(9, One<ExchangeErrorMessage>(await seller.DoAsync(Offer(corn, 7, 100))).ErrorType);
        Assert.Equal(9, One<ExchangeErrorMessage>(await seller.DoAsync(Offer(corn, 100, 100))).ErrorType);
        Assert.Equal(9, One<ExchangeErrorMessage>(await seller.DoAsync(Offer(corn, 10, 0))).ErrorType);
        Told(await seller.DoAsync(Offer(corn, 10, 100_000)), 1, 65);
        Assert.Equal(30, seller.Has(corn.Gid));

        // From one window to the other with no goodbye in between, which would close both.
        var switched = await seller.AskNpcAsync(npc, Buy);
        One<ExchangeStartedBidBuyerMessage>(switched);
        Assert.Empty(switched.OfType<ExchangeLeaveMessage>());
    }

    [Fact]
    public async Task A_seller_who_is_away_hears_of_the_sale_when_it_comes_back()
    {
        if (!Ready()) return;
        var (npc, map, cell, _) = Farmers();
        var corn = Plain(34, skip: 6);
        var seller = Enter(kamas: 1000);
        var item = seller.Give(corn.Id, 1);
        await seller.StandAsync(map, cell);
        await seller.AskNpcAsync(npc, Sell);
        uint uid = One<ExchangeBidHouseItemAddOkMessage>(await seller.DoAsync(Offer(item, 1, 50))).ItemInfo.ObjectUID;
        seller.Dispose();

        var buyer = Enter(kamas: 100);
        await buyer.StandAsync(map, cell);
        await buyer.AskNpcAsync(npc, Buy);
        Told(await buyer.DoAsync(new ExchangeBidHouseBuyMessage { Uid = uid, Qty = 1, Price = 50 }), 0, 68);

        var back = Enter(account: seller.Connection.AccountId);
        await new Dofus2Commerce().EnterAsync(back.Player);
        var told = (await back.StandAsync(map, cell)).OfType<TextInformationMessage>().Single(m => m.MsgId == 73);
        Assert.Equal(["50", corn.Id.ToString(), corn.Id.ToString(), "1"], told.Parameters);
        Assert.DoesNotContain(await back.StandAsync(map, cell), m => m is TextInformationMessage { MsgId: 73 });
        Dofus2CommerceStore.Run("DELETE FROM Dofus2BidPrices WHERE Gid = $0;", corn.Id);
    }

    // ----- the characters' own shops --------------------------------------------------------------------------

    /// <summary>A map where the client lets merchants stand and nobody is in the way, and two cells of it.</summary>
    private static (long Map, int Cell, int Other) Street()
    {
        long map = Table("MapPositions").Select(m => Convert.ToInt64(m["id"])).Where(Dofus2Maps.AllowsMerchants).OrderBy(m => m)
            .First(m => Dofus2Npcs.On(m).Count == 0 && Dofus2Maps.Reachable(m, Dofus2Maps.NearestWalkable(m, 300)).Count > 40);
        int cell = Dofus2Maps.NearestWalkable(map, 300);
        return (map, cell, Dofus2Maps.Reachable(map, cell).First(c => c != cell));
    }

    [Fact]
    public async Task A_merchant_stays_sells_and_its_owner_finds_the_kamas()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        var corn = Plain(34);
        var owner = Enter(kamas: 100);
        var item = owner.Give(corn.Id, 20);
        await owner.StandAsync(map, cell);

        Told(await owner.DoAsync(new ExchangeShowVendorTaxMessage()), 1, 23);
        Assert.Empty(One<ExchangeShopStockStartedMessage>(await owner.DoAsync(new ExchangeRequestOnShopStockMessage())).ObjectsInfos);
        var ware = One<ExchangeShopStockMovementUpdatedMessage>(await owner.DoAsync(Offer(item, 5, 1000))).ObjectInfo;
        Assert.Equal((5u, 1000u), (ware.Quantity, ware.ObjectPrice));
        // The same at the same price is one ware; at another price it is another.
        Assert.Equal(8u, One<ExchangeShopStockMovementUpdatedMessage>(await owner.DoAsync(Offer(item, 3, 1000))).ObjectInfo.Quantity);
        var second = One<ExchangeShopStockMovementUpdatedMessage>(await owner.DoAsync(Offer(item, 2, 700))).ObjectInfo;
        Assert.NotEqual(ware.ObjectUID, second.ObjectUID);
        Assert.Equal(10, owner.Has(corn.Id));
        // Another price, another quantity, and back in the bag.
        var changed = One<ExchangeShopStockMovementUpdatedMessage>(await owner.DoAsync(
            new ExchangeObjectModifyPricedMessage { ObjectUID = ware.ObjectUID, Quantity = 10, Price = 2000 })).ObjectInfo;
        Assert.Equal((10u, 2000u, 8), (changed.Quantity, changed.ObjectPrice, owner.Has(corn.Id)));
        Assert.Equal(second.ObjectUID, One<ExchangeShopStockMovementRemovedMessage>(await owner.DoAsync(
            new ExchangeObjectMoveMessage { ObjectUID = second.ObjectUID, Quantity = -2 })).ObjectId);
        Assert.Equal(10, owner.Has(corn.Id));
        await owner.DoAsync(new LeaveDialogRequestMessage());

        var tax = One<ExchangeReplyTaxVendorMessage>(await owner.DoAsync(new ExchangeShowVendorTaxMessage()));
        Assert.Equal((20_000u, 20u), (tax.ObjectValue, tax.TotalTaxValue));

        var buyer = Enter(kamas: 30_000);
        await buyer.StandAsync(map, other);
        await owner.DoAsync(new ExchangeStartAsVendorMessage());
        Assert.True(owner.Connection.Closed);
        Assert.Equal(80, owner.Player.Progress.Kamas);
        var merchant = Assert.IsType<GameRolePlayMerchantInformations>(One<GameRolePlayShowActorMessage>(await buyer.ReceivedAsync()).Informations);
        Assert.Equal((cell, owner.Player.Character.Name), (merchant.Disposition.CellId, merchant.Name));
        Assert.Contains(merchant.Look.Subentities, s => s.BindingPointCategory == 5 && s.SubEntityLook.BonesId == 237); // Its bag.
        owner.Dispose();
        // Whoever comes later finds it on the map too.
        Assert.Contains(One<MapComplementaryInformationsDataMessage>(await buyer.StandAsync(map, other)).Actors,
            m => m is GameRolePlayMerchantInformations && m.ContextualId == merchant.ContextualId);

        var shop = One<ExchangeStartOkHumanVendorMessage>(await buyer.DoAsync(
            new ExchangeOnHumanVendorRequestMessage { HumanVendorId = (uint)merchant.ContextualId, HumanVendorCell = (uint)cell }));
        var good = Assert.Single(shop.ObjectsInfos);
        Assert.Equal((10u, 2000u), (good.Quantity, good.ObjectPrice));
        Assert.Equal(8, One<ExchangeErrorMessage>(await buyer.DoAsync(new ExchangeBuyMessage { ObjectToBuyId = good.ObjectUID, Quantity = 11 })).ErrorType);
        var bought = await buyer.DoAsync(new ExchangeBuyMessage { ObjectToBuyId = good.ObjectUID, Quantity = 4 });
        One<ExchangeBuyOkMessage>(bought);
        Assert.Equal(22_000, One<KamasUpdateMessage>(bought).KamasTotal);
        Assert.Equal(6u, One<ExchangeShopStockMovementUpdatedMessage>(bought).ObjectInfo.Quantity);
        Assert.Equal(4, buyer.Has(corn.Id));

        // The owner is back: the merchant leaves, the shop closes and the kamas and the rest are there.
        var back = Enter(account: owner.Connection.AccountId, kamas: 80, character: owner.Player.Character.Id);
        await new Dofus2Commerce().EnterAsync(back.Player);
        Assert.Equal(8080, One<KamasUpdateMessage>(await back.ReceivedAsync()).KamasTotal);
        var seen = await buyer.ReceivedAsync();
        One<ExchangeLeaveMessage>(seen);
        Assert.Contains(seen.OfType<GameContextRemoveElementMessage>(), m => m.Id == merchant.ContextualId);
        Told(await back.StandAsync(map, cell), 0, 226);
        Dofus2Merchants.Reload();
        Assert.Equal(6u, Assert.Single(One<ExchangeShopStockStartedMessage>(await back.DoAsync(new ExchangeRequestOnShopStockMessage())).ObjectsInfos).Quantity);
    }

    [Fact]
    public async Task A_merchant_needs_the_right_map_a_free_cell_and_its_tax()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        async Task<Client> Loaded(long where, int at, long kamas)
        {
            var client = Enter(kamas: kamas);
            var item = client.Give(Plain(34).Id, 1);
            await client.StandAsync(where, at);
            await client.DoAsync(new ExchangeRequestOnShopStockMessage());
            await client.DoAsync(Offer(item, 1, 5000));
            await client.DoAsync(new LeaveDialogRequestMessage());
            return client;
        }
        Assert.False(Dofus2Maps.AllowsMerchants(BankMap));
        Told(await (await Loaded(BankMap, 328, 100)).DoAsync(new ExchangeStartAsVendorMessage()), 1, 13);
        Told(await (await Loaded(map, cell, 4)).DoAsync(new ExchangeStartAsVendorMessage()), 1, 76);

        var first = await Loaded(map, cell, 100);
        await first.DoAsync(new ExchangeStartAsVendorMessage());
        Assert.True(first.Connection.Closed);
        Told(await (await Loaded(map, cell, 100)).DoAsync(new ExchangeStartAsVendorMessage()), 1, 24);

        // Sold out, it goes away by itself.
        var buyer = Enter(kamas: 5000);
        var there = One<MapComplementaryInformationsDataMessage>(await buyer.StandAsync(map, other)).Actors.OfType<GameRolePlayMerchantInformations>().Single();
        var good = One<ExchangeStartOkHumanVendorMessage>(await buyer.DoAsync(
            new ExchangeOnHumanVendorRequestMessage { HumanVendorId = (uint)there.ContextualId })).ObjectsInfos.Single();
        var last = await buyer.DoAsync(new ExchangeBuyMessage { ObjectToBuyId = good.ObjectUID, Quantity = 1 });
        One<ExchangeShopStockMovementRemovedMessage>(last);
        One<ExchangeLeaveMessage>(last);
        Assert.Contains(last.OfType<GameContextRemoveElementMessage>(), m => m.Id == there.ContextualId);
        Assert.Empty(Dofus2Merchants.ActorsOn(map));
    }

    // ----- when the database fails half way -------------------------------------------------------------------

    /// <summary>Makes the database refuse one kind of write while it lasts.</summary>
    private sealed class Refusal : IDisposable
    {
        public Refusal(string write, string when) => Dofus2CommerceStore.Run(
            $"CREATE TRIGGER GoodsRefused BEFORE {write} WHEN {when} BEGIN SELECT RAISE(ABORT, 'refused by the test'); END;");

        public void Dispose() => Dofus2CommerceStore.Run("DROP TRIGGER GoodsRefused;");
    }

    /// <summary>What a character has in memory, which must be what the database says too.</summary>
    private static (string Bag, long Kamas) Goods(Client client)
    {
        static string Of(IEnumerable<Dofus2Item> items) =>
            string.Join(' ', items.OrderBy(i => i.Uid).Select(i => $"{i.Uid}:{i.Gid}x{i.Quantity}@{i.Position}"));
        long id = client.Player.Character.Id;
        string bag = Of(client.Player.Inventory);
        Assert.Equal(Of(Dofus2Items.Load(id)), bag);
        long kamas = client.Player.Progress.Kamas;
        Assert.Equal([kamas], Dofus2CommerceStore.Read("SELECT Kamas FROM Dofus2Progress WHERE CharacterId = $0;", r => r.GetInt64(0), id));
        return (bag, kamas);
    }

    private static string Vault(long account) => string.Join(' ', Dofus2Items.Load(Dofus2CommerceStore.BankOf(account)).Select(i => $"{i.Gid}x{i.Quantity}"));

    [Fact]
    public async Task What_the_bank_cannot_write_stays_where_it_was()
    {
        if (!Ready()) return;
        var a = Enter(kamas: 1000);
        var corn = Plain(34);
        var item = a.Give(corn.Id, 30);
        a.Player.Progress.Save();
        await OpenBankAsync(a);
        await a.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = 10 });
        long account = a.Connection.AccountId;
        var before = Goods(a);
        Assert.Equal($"{corn.Id}x10", Vault(account));

        // In the vault already when the bag cannot be written.
        using (new Refusal("UPDATE ON Dofus2Items", $"NEW.CharacterId = {a.Player.Character.Id}"))
            await Assert.ThrowsAsync<SqliteException>(() => a.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = 5 }));
        Assert.Equal(before, Goods(a));
        Assert.Equal($"{corn.Id}x10", Vault(account));
        // Paid already when the vault cannot be written.
        using (new Refusal("INSERT ON Dofus2BankKamas", $"NEW.AccountId = {account}"))
            await Assert.ThrowsAsync<SqliteException>(() => a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = 400 }));
        Assert.Equal(before, Goods(a));

        // The vault in memory did not keep any of it either.
        var stored = One<StorageObjectUpdateMessage>(await a.DoAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = 5 }));
        Assert.Equal(15u, stored.Object.Quantity);
        Assert.Equal(400, One<StorageKamasUpdateMessage>(await a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = 400 })).KamasTotal);
        Assert.Equal((15, 600L), (a.Has(corn.Id), Goods(a).Kamas));
    }

    [Fact]
    public async Task A_purchase_that_cannot_be_written_leaves_the_lot_on_sale_and_the_kamas_where_they_were()
    {
        if (!Ready()) return;
        var (npc, map, cell, _) = Farmers();
        var corn = Plain(34, skip: 4);
        var (seller, buyer) = (Enter(kamas: 5000), Enter(kamas: 5000));
        var item = seller.Give(corn.Id, 10);
        buyer.Player.Progress.Save();
        await seller.StandAsync(map, cell);
        await buyer.StandAsync(map, cell);
        await seller.AskNpcAsync(npc, Sell);
        await seller.DoAsync(Offer(item, 10, 900));
        await seller.DoAsync(new LeaveDialogRequestMessage());
        await buyer.AskNpcAsync(npc, Buy);
        async Task<uint> OnSale()
        {
            await buyer.DoAsync(new ExchangeBidHouseTypeMessage { Type = 34 });
            var found = await buyer.DoAsync(new ExchangeBidHouseSearchMessage { Type = 34, GenId = (uint)corn.Id });
            return One<ExchangeTypesItemsExchangerDescriptionForUserMessage>(found).ItemTypeDescriptions.Single().ObjectUID;
        }
        uint lot = await OnSale();
        var before = Goods(buyer);

        // The last thing written: the lot is gone, paid and in the bag by then.
        using (new Refusal("INSERT ON Dofus2BidPrices", $"NEW.Gid = {corn.Id}"))
            await Assert.ThrowsAsync<SqliteException>(() => buyer.DoAsync(new ExchangeBidHouseBuyMessage { Uid = lot, Qty = 10, Price = 900 }));
        Assert.Equal(before, Goods(buyer));
        Assert.Equal(lot, await OnSale());
        Dofus2BidHouses.Reload();
        Assert.Equal(lot, await OnSale());

        await buyer.DoAsync(new ExchangeBidHouseBuyMessage { Uid = lot, Qty = 10, Price = 900 });
        Assert.Equal((10, 4100L), (buyer.Has(corn.Id), Goods(buyer).Kamas));
        // Paid once, not twice.
        Assert.Equal(900u, One<StorageInventoryContentMessage>(await OpenBankAsync(seller)).Kamas);
        Dofus2CommerceStore.Run("DELETE FROM Dofus2BidPrices WHERE Gid = $0;", corn.Id);
    }

    [Fact]
    public async Task A_trade_that_cannot_be_written_changes_nothing_over_and_both_are_told()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        var (corn, wood) = (Plain(34), Plain(38));
        var (a, b) = (Enter(kamas: 500), Enter(kamas: 50));
        a.Give(corn.Id, 5);
        b.Give(wood.Id, 7);
        a.Player.Progress.Save();
        b.Player.Progress.Save();
        var before = (Goods(a), Goods(b));
        async Task<(List<NetworkMessage> A, List<NetworkMessage> B)> Trade()
        {
            await a.StandAsync(map, cell);
            await b.StandAsync(map, other);
            await a.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)b.Player.ActorId });
            await b.DoAsync(new ExchangeAcceptMessage());
            await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage());
            await a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = 200 });
            await b.DoAsync(new ExchangeObjectTransfertAllFromInvMessage());
            await b.DoAsync(new ExchangeReadyMessage { Ready = true, Step = 3 });
            return (await a.DoAsync(new ExchangeReadyMessage { Ready = true, Step = 3 }), await b.ReceivedAsync());
        }

        using (new Refusal("UPDATE ON Dofus2Progress", $"NEW.CharacterId = {b.Player.Character.Id}"))
        {
            var (toA, toB) = await Trade();
            Assert.False(One<ExchangeLeaveMessage>(toA).Success);
            Assert.False(One<ExchangeLeaveMessage>(toB).Success);
            One<ExchangeErrorMessage>(toB);
        }
        Assert.Equal(before, (Goods(a), Goods(b)));

        Assert.True(One<ExchangeLeaveMessage>((await Trade()).A).Success);
        Assert.Equal((0, 7, 300L), (a.Has(corn.Id), a.Has(wood.Id), Goods(a).Kamas));
        Assert.Equal((5, 0, 250L), (b.Has(corn.Id), b.Has(wood.Id), Goods(b).Kamas));
    }

    [Fact]
    public async Task Many_hands_on_the_same_goods_at_once_neither_lock_up_nor_make_nor_lose_any()
    {
        if (!Ready()) return;
        const int each = 60, rounds = 30;
        var corn = Plain(34, skip: 5);
        var first = Enter(kamas: 1000);
        var second = Enter(account: first.Connection.AccountId, kamas: 1000);
        foreach (var client in new[] { first, second })
        {
            client.Give(corn.Id, each);
            client.Player.Progress.Save();
            await OpenBankAsync(client);
        }
        // Two characters of one account at the same vault: what one puts in, the other may take out.
        async Task Shuffle(Client client, int seed)
        {
            var random = new Random(seed);
            for (int i = 0; i < rounds; i++)
            {
                if (client.Player.Inventory.FirstOrDefault(x => x.Gid == corn.Id) is { } mine)
                    await Dofus2World.HandleAsync(client.Connection, new ExchangeObjectMoveMessage { ObjectUID = (uint)mine.Uid, Quantity = random.Next(1, 10) });
                await Dofus2World.HandleAsync(client.Connection, new ExchangeObjectMoveKamaMessage { Quantity = random.Next(-50, 50) });
                await Dofus2World.HandleAsync(client.Connection, i % 5 == 4
                    ? new ExchangeObjectTransfertAllToInvMessage() : new ExchangeObjectTransfertExistingFromInvMessage());
            }
        }
        using var over = new CancellationTokenSource();
        var looking = Task.Run(() =>
        {
            while (!over.IsCancellationRequested)
                foreach (var client in new[] { first, second }) Assert.True(Dofus2Items.Weight(client.Player.Inventory) >= 0);
        });
        await Task.WhenAll(Task.Run(() => Shuffle(first, 1)), Task.Run(() => Shuffle(second, 2))).WaitAsync(TimeSpan.FromSeconds(120));
        over.Cancel();
        await looking;

        await first.ReceivedAsync();
        await second.ReceivedAsync();
        await first.DoAsync(new ExchangeObjectTransfertAllToInvMessage());
        await first.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = -100000 });
        Assert.Equal(2 * each, first.Has(corn.Id) + second.Has(corn.Id));
        Assert.Equal(2000, Goods(first).Kamas + Goods(second).Kamas);
        Assert.Equal("", Vault(first.Connection.AccountId));
    }

    // ----- the trade window -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_trade_does_not_open_when_one_of_them_went_elsewhere_or_began_something_else()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        var (a, b) = (Enter(), Enter());
        async Task Refused(Action meanwhile, int why)
        {
            await a.StandAsync(map, cell);
            await b.StandAsync(map, other);
            await a.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)b.Player.ActorId });
            meanwhile();
            var answer = await b.DoAsync(new ExchangeAcceptMessage());
            Assert.Empty(answer.OfType<ExchangeStartedWithPodsMessage>());
            Assert.Equal(why, One<ExchangeErrorMessage>(answer).ErrorType);
            Assert.False(One<ExchangeLeaveMessage>(answer).Success);
            a.Player.Dialog = 0;
            Assert.False(Dofus2Trades.Busy(a.Player) || Dofus2Trades.Busy(b.Player));
        }
        await Refused(() => a.Player.Dialog = 1, Dofus2Commerce.Occupied);
        await Refused(() => a.Player.MapId = BankMap, Dofus2Commerce.Impossible);
    }

    [Fact]
    public async Task A_trade_moves_many_stacks_at_once_and_a_late_ready_does_not_count()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        var (corn, wood) = (Plain(34), Plain(38));
        var (a, b) = (Enter(kamas: 500), Enter());
        a.Give(corn.Id, 5);
        a.Give(wood.Id, 7);
        await a.StandAsync(map, cell);
        await b.StandAsync(map, other);
        await a.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)b.Player.ActorId });
        await b.DoAsync(new ExchangeAcceptMessage());
        One<ExchangeStartedWithPodsMessage>(await a.ReceivedAsync());

        Assert.Equal(2, (await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage())).OfType<ExchangeObjectAddedMessage>().Count());
        Assert.Equal(2, (await a.DoAsync(new ExchangeObjectTransfertAllToInvMessage())).OfType<ExchangeObjectRemovedMessage>().Count());
        uint uid = (uint)a.Player.Inventory.First(i => i.Gid == wood.Id).Uid;
        Assert.Equal(7u, One<ExchangeObjectAddedMessage>(await a.DoAsync(new ExchangeObjectTransfertListFromInvMessage { Ids = [uid] })).Object.Quantity);
        One<ExchangeKamaModifiedMessage>(await a.DoAsync(new ExchangeObjectMoveKamaMessage { Quantity = 200 }));
        Assert.Equal(6, (await b.ReceivedAsync()).Count(m => m is ExchangeObjectAddedMessage or ExchangeObjectRemovedMessage or ExchangeKamaModifiedMessage));

        // Six changes: a "ready" that saw five does not count, and only its sender hears of it.
        var late = One<ExchangeIsReadyMessage>(await b.DoAsync(new ExchangeReadyMessage { Ready = true, Step = 5 }));
        Assert.Equal(((uint)b.Player.ActorId, false), (late.Id, late.Ready));
        Assert.Empty(await a.ReceivedAsync());
        await b.DoAsync(new ExchangeReadyMessage { Ready = true, Step = 6 });
        Assert.True(One<ExchangeLeaveMessage>(await a.DoAsync(new ExchangeReadyMessage { Ready = true, Step = 6 })).Success);
        Assert.Equal((7, 200L), (b.Has(wood.Id), b.Player.Progress.Kamas));
        Assert.Equal((5, 0, 300L), (a.Has(corn.Id), a.Has(wood.Id), a.Player.Progress.Kamas));
    }

    [Fact]
    public async Task A_trade_refuses_what_is_bound_and_keeps_what_lies_on_the_table_as_it_was_shown()
    {
        if (!Ready()) return;
        const int livingHat = 9234, notExchangeable = 982;
        var (map, cell, other) = Street();
        var (a, b) = (Enter(), Enter());
        var bound = a.Give(Plain(34).Id, 5);
        bound.Effects.Add((notExchangeable, 0));
        var hat = a.Give(Plain(16).Id, 1);
        hat.Effects.Add((Dofus2ItemEffects.LivingGid, livingHat));
        hat.Effects.Add((Dofus2ItemEffects.LivingExperience, 100));
        await a.StandAsync(map, cell);
        await b.StandAsync(map, other);
        await a.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)b.Player.ActorId });
        await b.DoAsync(new ExchangeAcceptMessage());
        await a.ReceivedAsync();

        var shown = Assert.Single((await a.DoAsync(new ExchangeObjectTransfertAllFromInvMessage())).OfType<ExchangeObjectAddedMessage>());
        Assert.Equal((uint)hat.Uid, shown.Object.ObjectUID);
        await a.DoAsync(new LivingObjectDissociateMessage { LivingUID = (uint)hat.Uid });
        Assert.Equal(livingHat, Dofus2LivingObjects.LivingOn(hat));
        await a.DoAsync(new LeaveDialogRequestMessage());
        await a.DoAsync(new LivingObjectDissociateMessage { LivingUID = (uint)hat.Uid });
        Assert.Equal((0, 1), (Dofus2LivingObjects.LivingOn(hat), a.Has(livingHat)));
    }

    [Fact]
    public async Task Nobody_chooses_a_character_again_from_inside_the_world()
    {
        if (!Ready()) return;
        var a = Enter();
        var player = a.Connection.Player;
        await Dofus2Game.HandleAsync(a.Connection, new CharacterSelectionMessage { Id = player!.ActorId });
        Assert.IsType<BasicNoOperationMessage>(Assert.Single(await a.ReceivedAsync()));
        Assert.Same(player, a.Connection.Player);
    }

    [Fact]
    public async Task An_open_exchange_keeps_the_other_windows_shut()
    {
        if (!Ready()) return;
        var a = Enter();
        await a.StandAsync(BankMap, 300);
        a.Player.Dialog = 5;
        One<NpcGenericActionFailureMessage>(await a.AskNpcAsync(Banker, 3));
        a.Player.Dialog = 0;
        One<NpcDialogQuestionMessage>(await a.AskNpcAsync(Banker, 3));
    }

    [Fact]
    public async Task A_fight_ends_the_trade_and_the_windows_it_finds_open()
    {
        if (!Ready()) return;
        var (map, cell, other) = Street();
        var (a, b) = (Enter(), Enter());
        await a.StandAsync(map, cell);
        await b.StandAsync(map, other);
        await a.DoAsync(new ExchangePlayerRequestMessage { ExchangeType = 1, Target = (uint)b.Player.ActorId });
        await b.DoAsync(new ExchangeAcceptMessage());
        Assert.True(Dofus2Trades.Busy(a.Player) && Dofus2Trades.Busy(b.Player));
        b.Player.Dialog = 5;
        await Dofus2Fight.StartDuelAsync(a.Player, b.Player);
        Assert.False(Dofus2Trades.Busy(a.Player) || Dofus2Trades.Busy(b.Player));
        Assert.Equal(0u, b.Player.Dialog);
    }

    // ----- content --------------------------------------------------------------------------------------------

    /// <summary>
    /// Every bid house keeper can be bought from and sold at in the client, stands somewhere, and is alone in its
    /// kind; every item type is taken by one bid house at most.
    /// </summary>
    [Fact]
    public void The_bid_houses_have_keepers_the_client_can_use()
    {
        if (!Ready()) return;
        var npcs = Table("Npcs").ToDictionary(n => Convert.ToInt32(n["id"]));
        var spawns = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement.GetProperty("spawns")
            .EnumerateArray().Select(s => s.GetProperty("npc").GetInt32()).ToHashSet();
        Assert.Equal(22, Dofus2BidHouses.Houses.Count);
        foreach (var house in Dofus2BidHouses.Houses)
        {
            Assert.NotEmpty(house.Rules.ItemTypes);
            Assert.All(house.Rules.ItemTypes, t => Assert.Contains(Dofus2Items.All, i => i.TypeId == t && i.SuperType != 14));
            foreach (int npc in house.Npcs)
            {
                var actions = ((IList)npcs[npc]["actions"]!).Cast<object>().Select(Convert.ToInt32).ToList();
                Assert.True(actions.Contains(Buy) && actions.Contains(Sell), $"npc {npc}");
                Assert.Contains(npc, spawns);
            }
        }
        var types = Dofus2BidHouses.Houses.SelectMany(h => h.Rules.ItemTypes).ToList();
        Assert.Equal(types.Count, types.Distinct().Count());
        var keepers = Dofus2BidHouses.Houses.SelectMany(h => h.Npcs).ToList();
        Assert.Equal(keepers.Count, keepers.Distinct().Count());
    }

    [Fact]
    public void The_merchants_tax_is_a_thousandth_of_the_stock()
    {
        Assert.Equal((1L, 1L, 20L), (Dofus2Merchants.TaxOf(5), Dofus2Merchants.TaxOf(1999), Dofus2Merchants.TaxOf(20_999)));
    }
}
