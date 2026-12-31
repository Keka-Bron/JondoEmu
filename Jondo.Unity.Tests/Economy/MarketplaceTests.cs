using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;
using Effect = Jondo.Unity.Server.Managers.Equipment.ItemEffect;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// The marketplaces, against the five captures that open one: equipment (E: open, browse, buy,
    /// sell), runes (R: a lot of each size), creatures, souls and cosmetics. The messages byte for
    /// byte; the rest, what the book of lots, the bags, the kamas and the bank do.
    /// </summary>
    [Collection("forgemagic")]
    public class MarketplaceTests
    {
        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static T Captured<T>(string opcode, string hex) where T : GameEvent
            => Assert.IsType<T>(new Jondo.Unity.Protocol.Game.Wire.GameCodec().Decode(ConnectionProtocol.Push(opcode, Hex(hex))).Content);

        private const int EquipmentHouse = 1262, RuneHouse = 1264;

        /// <summary>The settings of E, frames 8 and 234, after their f1 and f3.</summary>
        private const string EquipmentSettings =
            "08ffffffffffffffffff0110c80118c40520ee092d0000004030a0053d0000803f4a2b0102030405060708090a0b" +
            "8f021011910252920213930294021595021697011797029802d901a901f001725205010a64e807";

        private static Marketplaces.House House(int id)
        {
            Marketplaces.Initialize();
            Assert.True(Marketplaces.TryGet(id, out var house));
            return house;
        }

        // ─── The data ───────────────────────────────────────────────────────────────────────

        [Fact]
        public void The_seven_marketplaces_are_the_clients_and_the_captures()
        {
            Marketplaces.Initialize();
            Assert.Equal(new[] { 1261, 1262, 1263, 1264, 1265, 1266, 1267 }, Marketplaces.All.Select(h => h.Id).OrderBy(i => i));
            Assert.Equal(355, Marketplaces.Skill);

            // The item types of each kdw, in the capture's order.
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 271, 16, 17, 273, 82, 274, 19, 275, 276, 21, 277,
                                 22, 151, 23, 279, 280, 217, 169, 240, 114 }, House(EquipmentHouse).ItemTypes);
            Assert.Equal(new[] { 258, 211, 233, 26, 189, 78 }, House(RuneHouse).ItemTypes);
            Assert.Equal(new[] { 209, 18, 99, 323, 197, 326, 121, 331, 332, 301, 333, 206 }, House(1265).ItemTypes);
            Assert.Equal(new[] { 259, 83, 327, 328 }, House(1266).ItemTypes);
            Assert.Equal(new[] { 113, 324, 246, 247, 199, 248, 249, 250, 251, 299, 252, 300 }, House(1267).ItemTypes);

            // Resources and consumables: no capture, their category's leftovers. None taken twice.
            var all = Marketplaces.All.SelectMany(h => h.ItemTypes).ToList();
            Assert.Equal(all.Count, all.Distinct().Count());
            Assert.Contains(34, House(1261).ItemTypes);     // Cereal
            Assert.Contains(12, House(1263).ItemTypes);     // Pócima
            Assert.False(House(1261).Measured);
            Assert.True(House(EquipmentHouse).Measured);

            // The counters the captures open, each on its own marketplace.
            foreach (var (element, id) in new[] { (522691, 1262), (522693, 1264), (522695, 1265), (522696, 1266), (523752, 1267) })
            {
                Assert.True(Marketplaces.TryGetByElement(element, out var house));
                Assert.Equal(id, house.Id);
            }
            // Every kind has somewhere to be opened, and the three the cities all have, in each.
            foreach (var house in Marketplaces.All)
                Assert.True(Marketplaces.CountersOf(house.Id) > 0, house.Name);
            Assert.Equal(9, Marketplaces.CountersOf(1261));
            Assert.Equal(8, Marketplaces.CountersOf(1262));
            Assert.Equal(8, Marketplaces.CountersOf(1263));
        }

        [Fact]
        public void The_lot_sizes_and_the_tax_are_the_captures()
        {
            var house = House(EquipmentHouse);
            Assert.Equal(new[] { 1, 10, 100, 1000 }, house.Lots);
            Assert.Equal(2, house.LotIndex(100));
            Assert.Equal(-1, house.LotIndex(7));

            // E 253-254: 999 on sale, 66,139,715 kamas before and 66,139,695 after.
            Assert.Equal(66139715 - 66139695, house.Tax(999));
            Assert.Equal(20, house.Tax(1000));
            Assert.Equal(1, house.Tax(1));
            // The client's own reckoning (AuctionHouseSell.UpdateTax): to the nearest, halves to
            // even, never under 1.
            Assert.Equal(435, house.Tax(21760));     // 435.2
            Assert.Equal(20, house.Tax(1025));       // 20.5
            Assert.Equal(22, house.Tax(1075));       // 21.5
            Assert.Equal(1, house.Tax(10));          // 0.2
            // A new price: the whole tax on a dearer one, 1 % on a cheaper or the same one.
            Assert.Equal(20, house.ModificationTax(1000, 2000));   // on the 1000 it goes up by, as the window shows
            Assert.Equal(9, house.ModificationTax(1000, 900));
            Assert.Equal(10, house.ModificationTax(1000, 1000));
            Assert.Equal(672, house.HoursOnSale);
            Assert.Equal(2419200, (long)house.OnSale.TotalSeconds);
        }

        // ─── The messages ───────────────────────────────────────────────────────────────────

        [Fact]
        public void Opening_to_buy_and_to_sell_is_the_capture()
        {
            var house = House(EquipmentHouse);
            Assert.Equal(Hex("0a55" + EquipmentSettings), MarketplaceProtocol.BuildBuyerOpened(house));
            Assert.Equal(Hex("1a55" + EquipmentSettings),
                         MarketplaceProtocol.BuildSellerOpened(house, Array.Empty<(MarketplaceListings.Listing, long)>()));
            // R 6: the runes' counter, the same but for f4 and f9.
            Assert.Equal(Hex("0a3408ffffffffffffffffff0110c80118c40520f0092d0000004030a0053d0000803f4a0a8202d301e9011abd014e5205010a64e807"),
                         MarketplaceProtocol.BuildBuyerOpened(House(RuneHouse)));
        }

        /// <summary>Every opening of the window sends it, with the sources its two buttons add (bank, haven bag).</summary>
        [Fact]
        public async Task The_markets_choice_of_inventories_is_answered_with_the_bag()
        {
            await using var pipe = await ClientPipe.OpenAsync(900001018, 900001018, 212600837);
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            pipe.Session.State.Marketplace = new MarketplaceWindow { House = EquipmentHouse };
            await pipe.DispatchAsync(new InventorySourceSelectionRequest([ObjectStorage.Bank], InventorySourceContext.BidHouse), entry);
            await pipe.NextEvent<InventoryContentEvent>();
        }

        [Fact]
        public async Task Closing_the_marketplace_leaves_the_exchange_before_refreshing_inventory()
        {
            var capture = new EventCapture();
            await MarketplaceHandler.CloseAsync(capture.Session);
            Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), capture.Events[0]);
            Assert.IsType<InventoryContentEvent>(capture.Events[1]);
        }

        [Fact]
        public void Browsing_is_the_capture()
        {
            // E 43 and 41: a type with nothing on sale, and one with two items.
            Assert.Equal(Hex("1072"), MarketplaceProtocol.BuildTypeItems(114, new int[0]));
            Assert.Equal(Hex("0a05d6cc019f0b1015"), MarketplaceProtocol.BuildTypeItems(21, new[] { 26198, 1439 }));

            // E 200: the keh that stops following.
            Assert.Empty(Captured<ExchangeBidHouseItemListEvent>(Op.Kbt, "081010b154").ItemDescriptions);

            // E 205: ring 853, three offers, one per roll.
            var rings = Captured<ExchangeBidHouseItemListEvent>(Op.Kbt,
                "080910d5061a1508f41922042007587b28d5063205d20600000040091a1c08a7fe0822042022587d22042005587b" +
                "28d5063205a71400000040091a1b08f31922042006587b22042002587c28d5063205d00f0000004009");
            Assert.Equal((9, 853), (rings.ObjectType, rings.ObjectGid));
            Assert.Equal(new[] { (3316, 850L), (147239, 2599L), (3315, 2000L) },
                rings.ItemDescriptions.Select(o => (o.ObjectUid, o.Prices[0])));

            // R 49: rune 10057, one offer with a price for every lot size but the last.
            var runes = Captured<ExchangeBidHouseItemListEvent>(Op.Kbt, "084e10c94e1a1b08abb40222052001589b0628c94e3209b620c3df02ffb41800404e");
            Assert.Equal(new long[] { 4150, 44995, 399999, 0 }, Assert.Single(runes.ItemDescriptions).Prices);
        }

        [Fact]
        public void Buying_is_the_capture()
        {
            // E 214-219: the offer's last lot bought.
            Assert.Equal(Hex("08d506100920f419"), MarketplaceProtocol.BuildOfferRemoved(853, 9, 3316));
            Assert.Equal(Hex("08c3ecc41f"), ConnectionProtocol.BuildKamas(66139715));
            Assert.Equal(Hex("10fc01220338353322093533363833373834352201312203383530"),
                         MarketplaceProtocol.BuildPurchaseNotice(853, 536837845, 1, 850));
            Assert.True(Captured<ExchangeBidHouseBuyResultEvent>(Op.Kcx, "10f4192001").Bought);

            // R 79: a lot of one of rune 1523 bought at 198; the next one of one is 199.
            Assert.Equal(Hex("120ac701e61080aa01fba60d18c93222042005587d28f30b304e"),
                         MarketplaceProtocol.BuildOfferUpdated(Offer(6473, 1523, 78, new[] { new Effect(125, 5, 0, 0) }, 199, 2150, 21760, 217979)));
        }

        [Fact]
        public void Selling_is_the_capture()
        {
            // E 255-257: the ring on sale for 999, listing 3,386,955, offer 198,567.
            var listing = new MarketplaceListings.Listing
            {
                Id = 3386955, Gid = 853, ItemType = 9, Quantity = 1, Effects = "[[123,7,0,0]]", Price = 999,
            };
            Assert.Equal(Hex("0a1008cbdcce0112042007587b18d506200110e7072080d49301"),
                         MarketplaceProtocol.BuildListed(listing, 2419200));
            var offer = Offer(198567, 853, 9, new[] { new Effect(123, 7, 0, 0) }, 999, 0, 0, 0);
            Assert.Equal(Hex("0a042007587b100918d5062205e70700000028a78f0c"), MarketplaceProtocol.BuildOfferAdded(offer));
            Assert.Equal(Hex("1205e70700000018a78f0c22042007587b28d5063009"), MarketplaceProtocol.BuildOfferUpdated(offer));

            // E 243: what a seller is told of ring 853 before pricing it.
            var quote = Captured<ExchangeBidPriceForSellerEvent>(Op.Kcq, "18d50620f9022a070a05d00f000000");
            Assert.Equal(377, quote.AveragePrice);
            Assert.Equal(new long[] { 2000, 0, 0, 0 }, quote.BidPriceForSeller!.MinimalPrices);
        }

        private static MarketplaceListings.OfferView Offer(int id, int gid, int type, Effect[] effects, params long[] prices)
            => new MarketplaceListings.OfferView { Id = id, Gid = gid, ItemType = type, Effects = effects, Prices = prices };

        // ─── The logic ──────────────────────────────────────────────────────────────────────

        private sealed class Scene : IDisposable
        {
            // The mod seller has no session, but its unsold lots participate in the same
            // expiry sweep as players' lots. Own it for the full lifetime of the scene.
            public ServerMods.MarketplaceSeller SystemSeller { get; } = new(9_000_000_190, 9_000_000_190);
            private readonly List<(GameSession To, byte[] Packet)> _sent = new();
            private readonly Jondo.Unity.Protocol.Game.Wire.GameCodec _codec = new();
            private readonly List<GameSession> _sessions = new();

            public Scene()
            {
                Marketplaces.Initialize();
                MarketplaceListings.Initialize();
                MarketplaceListings.EraseAccount(SystemSeller.AccountId);
                var now = DateTime.UtcNow;
                MarketplaceHandler.Clock = () => now;
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                DatabaseManager.MoveScrollsOutOfTheBase(connection);
            }

            public GameSession Player(long id, long account, long kamas)
            {
                MarketplaceListings.EraseAccount(account);
                GameSession session = null!;
                session = new GameSession(_codec, packet =>
                {
                    lock (_sent) _sent.Add((session, packet));
                    return Task.CompletedTask;
                });
                session.BindAccount(account, 1);
                session.State.CharacterId = id;
                session.State.MapId = 212600837;
                session.State.Kamas = kamas;
                session.EnterWorld();
                Assert.True(SessionRegistry.Register(session));
                _sessions.Add(session);
                return session;
            }

            public long Give(GameSession session, int gid, int quantity, string? effects = null)
            {
                long uid = DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(uid, session.CharacterId, gid, quantity, Server.Managers.Equipment.Bag, effects));
                Server.Managers.Equipment.Add(session, uid, gid, quantity, Server.Managers.Equipment.Bag, effects);
                return uid;
            }

            public List<(string Opcode, byte[] Body)> To(GameSession session)
            {
                lock (_sent) return _sent.Where(s => s.To == session).Select(s => _codec.ReadEnvelope(s.Packet))
                    .Select(e => (e.Alias, e.Content.Value.ToByteArray())).ToList();
            }

            public List<GameEvent> Events(GameSession session)
            {
                lock (_sent) return _sent.Where(s => s.To == session).Select(s => (GameEvent)_codec.Decode(s.Packet).Content).ToList();
            }

            public void ClearMessages() { lock (_sent) _sent.Clear(); }

            public void AssertLastPacket(GameSession session, GameEvent expected)
            {
                lock (_sent) Assert.Equal(_codec.Encode(new(expected)), _sent.Last(s => s.To == session).Packet);
            }

            public void Dispose()
            {
                MarketplaceHandler.Clock = () => DateTime.UtcNow;
                MarketplaceListings.EraseAccount(SystemSeller.AccountId);
                foreach (var session in _sessions)
                {
                    foreach (var item in Server.Managers.Equipment.All(session).ToList())
                        DatabaseManager.DestroyCharacterItem(session.CharacterId, item.Uid, 0);
                    MarketplaceListings.EraseAccount(session.AccountId);
                    SessionRegistry.Unregister(session);
                }
            }
        }

        private static async Task As(GameSession session, Func<Task> action)
        {
            using (SessionContext.Push(session)) await action();
        }

        private static async Task OpenToSell(GameSession session, int element)
        {
            await MarketplaceHandler.OpenAsync(session, element, Marketplaces.Skill);
            await As(session, async () => Assert.True(await MarketplaceHandler.ModeAsync(session,
                new(MarketplaceProtocol.SellAction, 212600837, (int)MarketplaceProtocol.NoNpc))));
        }

        private static async Task Dispatch(GameSession session, GameRequest request)
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            var result = await GameNodeProxy.DispatchPacketAsync(session, codec.Encode(new(request, 1)),
                new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatch"));
            Assert.Equal(GameEntryResult.Handled, result);
        }

        private static Task Sell(GameSession session, long price, long uid, int lot)
            => Dispatch(session, new ExchangeObjectMovePricedRequest(price, checked((int)uid), lot));

        private static Task Buy(GameSession session, int offer, long price, int lot)
            => Dispatch(session, new ExchangeBidHouseBuyRequest(offer, price, lot));

#if JONDO_PROTOCOL_DECEMBER
        [Fact]
        public async Task DecemberProtocol_reprices_every_lot_of_its_list()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_186, 9_000_000_186, 1_000);
            long ring = scene.Give(seller, 853, 2, "[[123,7,0,0]]");
            await OpenToSell(seller, 522691);
            await Sell(seller, 999, ring, 1);
            await Sell(seller, 990, ring, 1);
            var lots = MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId);
            Assert.Equal([990L, 999L], lots.Select(x => x.Price).Order());
            // keb: the lots in f1, each with its listing in f2, its size in f3 and the new price in f4.
            var asked = Pb.New();
            foreach (var lot in lots) asked.Msg(1, Pb.New().Var(2, lot.Id).Var(3, 1).Var(4, lot.Price - 190));
            var packet = Pb.New().Msg(2, Pb.New().Var(1, 1).Msg(2, Pb.New().Str(1, "type.ankama.com/keb").Msg(2, asked))).Build();
            await GameNodeProxy.DispatchPacketAsync(seller, packet,
                new(seller, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected legacy dispatcher"));
            Assert.Equal([800L, 809L], MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId).Select(x => x.Price).Order());
        }
#endif

        [Fact]
        public async Task Marketplace_transactions_settle_the_quoted_lot_and_notify_only_its_participants_and_followers()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_181, 9_000_000_181, 1_000);
            var buyer = scene.Player(9_000_000_182, 9_000_000_182, 2_000);
            var observer = scene.Player(9_000_000_183, 9_000_000_183, 0);
            using var wrong = SessionContext.Push(observer);
            long ring = scene.Give(seller, 853, 2, "[[123,7,0,0]]");
            await OpenToSell(seller, 522691);
            await MarketplaceHandler.OpenAsync(buyer, 522691, Marketplaces.Skill);
            await MarketplaceHandler.OpenAsync(observer, 522691, Marketplaces.Skill);
            await Follow(buyer, 853);
            scene.ClearMessages();
            await Sell(seller, 999, ring, 1);
            var listed = Assert.Single(scene.Events(seller).OfType<ExchangeBidHouseItemAddedEvent>());
            Assert.Equal((853, 1, 999L), (listed.Item!.Gid, listed.Item.Quantity, listed.Price));
            var added = Assert.Single(scene.Events(buyer).OfType<ExchangeBidHouseInListAddedEvent>());
            Assert.Equal(999L, added.Prices[0]);
            Assert.Empty(scene.Events(observer));

            await ChangePrice(seller, listed.Item.Uid, 800, 1);
            await Dispatch(seller, new ExchangeBidHousePriceRequest(853));
            scene.AssertLastPacket(seller, new ExchangeBidPriceForSellerEvent(MarketplaceListings.AveragePrice(853), new([800, 0, 0, 0])));
            await Dispatch(buyer, new ExchangeBidHouseTypeRequest(true, 9));
            Assert.Contains(853, Assert.IsType<ExchangeTypesExchangerDescriptionForUserEvent>(scene.Events(buyer).Last()).TypeDescription);
            await Follow(buyer, 853);
            scene.AssertLastPacket(buyer, new ExchangeBidHouseItemListEvent(9, 853,
                [new(added.ObjectUid, listed.Item.Effects, 853, [800, 0, 0, 0])]));
            await Buy(buyer, added.ObjectUid, 999, 1);
            Assert.Equal(InfoMessages.MarketplaceSoldOut, Assert.IsType<TextInformationEvent>(scene.Events(buyer).Last()).MessageId);
            long bank = Bank.KamasOf(AccountOnServer.Main(seller.AccountId));
            scene.ClearMessages();
            await Buy(buyer, added.ObjectUid, 800, 1);
            var receipt = scene.Events(buyer);
            Assert.Equal(added.ObjectUid, Assert.IsType<ExchangeBidHouseInListRemovedEvent>(receipt.First()).ObjectUid);
            Assert.Equal(new ExchangeBidHouseBuyResultEvent(true), Assert.Single(receipt.OfType<ExchangeBidHouseBuyResultEvent>()));
            // And the average prices again, since this sale changed them.
            Assert.IsType<ObjectAveragePricesEvent>(receipt.Last());
            Assert.Equal((853, 1), (Assert.Single(Bag(buyer)).Template, Assert.Single(Bag(buyer)).Quantity));
            Assert.Equal(1200, buyer.State.Kamas);
            Assert.Equal(972, seller.State.Kamas);
            Assert.Equal(bank + 800, Bank.KamasOf(AccountOnServer.Main(seller.AccountId)));
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            Assert.Equal(listed.Item.Uid, Assert.Single(scene.Events(seller).OfType<ExchangeBidHouseItemRemovedEvent>()).SellId);
            var history = Assert.IsType<SalesHistoryEvent>(scene.Events(seller).Last());
            Assert.Equal(800, Assert.Single(history.Entries).Kamas);
            Assert.Empty(scene.Events(observer));
            Assert.Same(observer, SessionContext.Current);
        }

        [Fact]
        public async Task Marketplace_transactions_require_world_entry_a_current_window_and_the_sellers_account()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_184, 9_000_000_184, 1_000);
            var other = scene.Player(9_000_000_185, 9_000_000_185, 1_000);
            using var wrong = SessionContext.Push(other);
            long ring = scene.Give(seller, 853, 1);
            seller.LeaveWorld();
            seller.State.Marketplace = new() { House = EquipmentHouse, Selling = true };
            await Sell(seller, 999, ring, 1);
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            seller.EnterWorld();
            seller.State.MapId++;
            await Sell(seller, 999, ring, 1);
            Assert.Equal(1_000, seller.State.Kamas);
            await MarketplaceHandler.OpenAsync(seller, 522691, Marketplaces.Skill);
            await Sell(seller, 999, ring, 1); // buyer mode
            Assert.Single(Bag(seller));
            await OpenToSell(seller, 522691);
            await Sell(seller, 999, ring, 1);
            var lot = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            await OpenToSell(other, 522691);
            await ChangePrice(other, lot.Id, 100, 1);
            await Dispatch(other, new ExchangeObjectMoveRequest(-1, lot.Id));
            await Dispatch(seller, new ExchangeObjectMoveRequest(1, lot.Id));
            Assert.Equal(999, Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId)).Price);
            await Dispatch(seller, new ExchangeObjectMoveRequest(-1, lot.Id));
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            Assert.Equal(853, Assert.Single(Bag(seller)).Template);
            Assert.Empty(Bag(other));
            Assert.Equal(1000, other.State.Kamas);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Average_prices_reply_uses_the_owners_framed_codec_and_preserves_live_int64_prices(bool fail)
        {
            const int gid = 9_195_001;
            const long account = 8_195_701, price = 8_000_000_003;
            MarketplaceListings.Initialize();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO MarketplaceSales (House, Gid, Quantity, Price, SellerAccountId, BuyerCharacterId, SoldAt) VALUES (1264, $gid, 1, $price, $account, 8195702, 0);";
            insert.Parameters.AddWithValue("$gid", gid);
            insert.Parameters.AddWithValue("$price", price);
            insert.Parameters.AddWithValue("$account", account);
            insert.ExecuteNonQuery();
            try
            {
                var codec = new PriceCodec(fail);
                // A map of its own: it checks that nothing else reached the buyer.
                await using var pipe = await ClientPipe.OpenAsync(account, 8_195_702, 990_100_185, codec: codec);
                var wrong = GameSession.SinSocket();
                using var context = SessionContext.Push(wrong);
                using var turn = await pipe.Session.EnterTurnAsync();

                if (fail) Assert.Same(codec.Failure, await Assert.ThrowsAsync<System.IO.IOException>(() => MarketplaceHandler.AveragePricesAsync(pipe.Session)));
                else
                {
                    await MarketplaceHandler.AveragePricesAsync(pipe.Session).WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(PriceCodec.Token, await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5)));
                }
                var frame = Assert.Single(codec.Frames);
                var prices = Assert.IsType<ObjectAveragePricesEvent>(frame.Content).ObjectsAveragePrices;
                Assert.Equal(new ObjectAveragePrice(gid, price), Assert.Single(prices, entry => entry.ObjectGid == gid));
                Assert.Equal(MarketplaceListings.AveragePrices().Select(row => new ObjectAveragePrice(row.Gid, row.Price)), prices);
                Assert.Null(frame.Uid);
                Assert.Equal(0, codec.Decodes);
                Assert.Same(wrong, SessionContext.Actual);
                Assert.Equal(0, pipe.Session.UnoCadaVez.CurrentCount);
                Assert.False(pipe.FromServer.DataAvailable);
                if (!fail)
                {
                    using var update = connection.CreateCommand();
                    update.CommandText = "UPDATE MarketplaceSales SET Price = $price WHERE SellerAccountId = $account;";
                    update.Parameters.AddWithValue("$price", price + 73);
                    update.Parameters.AddWithValue("$account", account);
                    update.ExecuteNonQuery();
                    await MarketplaceHandler.AveragePricesAsync(pipe.Session);
                    Assert.Equal(PriceCodec.Token, await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5)));
                    var refreshed = Assert.IsType<ObjectAveragePricesEvent>(codec.Frames[1].Content).ObjectsAveragePrices;
                    Assert.Equal(price + 73, Assert.Single(refreshed, entry => entry.ObjectGid == gid).AveragePrice);
                    Assert.Equal(price, Assert.Single(prices, entry => entry.ObjectGid == gid).AveragePrice);
                    Assert.Equal(2, codec.Frames.Count);
                    Assert.Equal(0, codec.Decodes);
                }
            }
            finally
            {
                using var clean = connection.CreateCommand();
                clean.CommandText = "DELETE FROM MarketplaceSales WHERE SellerAccountId = $account;";
                clean.Parameters.AddWithValue("$account", account);
                clean.ExecuteNonQuery();
            }
        }

        [Fact]
        public async Task Average_prices_transport_failure_propagates_without_retry_or_raw_fallback()
        {
            MarketplaceListings.Initialize();
            var codec = new PriceCodec(false);
            var failure = new System.IO.IOException("price transport failed");
            int sends = 0;
            var session = new GameSession(codec, _ => { sends++; return Task.FromException(failure); });

            Assert.Same(failure, await Assert.ThrowsAsync<System.IO.IOException>(() => MarketplaceHandler.AveragePricesAsync(session)));
            Assert.Single(codec.Frames);
            Assert.Equal(1, sends);
            Assert.Equal(0, codec.Decodes);
        }

        private sealed class PriceCodec(bool fail) : IGameCodec
        {
            internal static readonly byte[] Token = [0xC7, 0x64];
            internal readonly List<GameFrame> Frames = [];
            internal readonly System.IO.IOException Failure = new("price encoding failed");
            internal int Decodes;
            public byte[] Encode(GameFrame frame)
            {
                Frames.Add(frame);
                Assert.IsType<ObjectAveragePricesEvent>(frame.Content);
                if (fail) throw Failure;
                return Token;
            }
            public GameFrame Decode(ReadOnlySpan<byte> packet)
            {
                Decodes++;
                throw new InvalidOperationException("Average prices must not decode an intermediate packet.");
            }
        }

        /// <summary>
        /// A seller cannot buy back his own lot: it cost him only the tax, and its sale went into the
        /// averages. It is still in the offer he sees, as the real server sends a seller his own lot (kgp, E 257).
        /// </summary>
        [Fact]
        public async Task A_seller_cannot_buy_his_own_lot_which_stays_in_the_offer()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_176, 9_000_000_176, 5_000);
            long ring = scene.Give(seller, 853, 1, "[[123,71,0,0]]");
            await OpenToSell(seller, 522691);
            await Sell(seller, 997, ring, 1);
            var listing = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            long kamas = seller.State.Kamas, bank = Bank.KamasOf(AccountOnServer.Main(seller.AccountId));

            await As(seller, async () => Assert.True(await MarketplaceHandler.ModeAsync(seller,
                new(MarketplaceProtocol.BuyAction, 212600837, (int)MarketplaceProtocol.NoNpc))));
            await Follow(seller, 853);
            var shown = Assert.IsType<ExchangeBidHouseItemListEvent>(scene.Events(seller).Last());
            var row = Assert.Single(shown.ItemDescriptions, o => o.Prices[0] == 997);

            scene.ClearMessages();
            await Buy(seller, row.ObjectUid, 997, 1);
            var refusal = Assert.IsType<TextInformationEvent>(Assert.Single(scene.Events(seller)));
            Assert.Equal((TextInformationType.TextInformationError, InfoMessages.MarketplaceOwnLot), (refusal.MessageType, refusal.MessageId));
            Assert.Equal((kamas, bank), (seller.State.Kamas, Bank.KamasOf(AccountOnServer.Main(seller.AccountId))));
            Assert.Empty(Bag(seller));
            Assert.Equal(listing.Id, Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId)).Id);
            Assert.Empty(MarketplaceListings.HistoryOf(seller.AccountId, DateTime.UtcNow.AddDays(-1)));
        }

        /// <summary>
        /// The buy window's average prices are the ivi table the client asked for at world entry: sent
        /// again on opening to buy when a sale has changed them since, and to the buyer after a purchase.
        /// </summary>
        [Fact]
        public async Task The_average_prices_are_sent_again_once_a_sale_has_changed_them()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_177, 9_000_000_177, 1_000);
            var buyer = scene.Player(9_000_000_178, 9_000_000_178, 5_000);
            long ring = scene.Give(seller, 853, 1, "[[123,72,0,0]]");

            // A client that never got the table gets it on opening to buy.
            await MarketplaceHandler.OpenAsync(buyer, 522691, Marketplaces.Skill);
            Assert.Single(scene.Events(buyer).OfType<ObjectAveragePricesEvent>());
            Assert.Equal(MarketplaceListings.SalesVersion, buyer.State.AveragePricesVersion);

            // Up to date, opening to buy again sends nothing more (unless a test beside sold something).
            long version = MarketplaceListings.SalesVersion;
            scene.ClearMessages();
            await As(buyer, async () => Assert.True(await MarketplaceHandler.ModeAsync(buyer,
                new(MarketplaceProtocol.BuyAction, 212600837, (int)MarketplaceProtocol.NoNpc))));
            if (MarketplaceListings.SalesVersion == version)
                Assert.Empty(scene.Events(buyer).OfType<ObjectAveragePricesEvent>());

            await OpenToSell(seller, 522691);
            await Sell(seller, 777, ring, 1);
            await Follow(buyer, 853);
            var row = Assert.Single(Assert.IsType<ExchangeBidHouseItemListEvent>(scene.Events(buyer).Last()).ItemDescriptions,
                o => o.Prices[0] == 777);
            scene.ClearMessages();
            await Buy(buyer, row.ObjectUid, 777, 1);
            Assert.True(MarketplaceListings.AveragePrice(853) > 0);
            var after = scene.Events(buyer).SkipWhile(e => e is not ExchangeBidHouseBuyResultEvent).ToList();
            var table = Assert.IsType<ObjectAveragePricesEvent>(Assert.Single(after.OfType<ObjectAveragePricesEvent>()));
            Assert.Contains(new ObjectAveragePrice(853, MarketplaceListings.AveragePrice(853)), table.ObjectsAveragePrices);
            Assert.Equal(MarketplaceListings.SalesVersion, buyer.State.AveragePricesVersion);

            // A sale made while a client was elsewhere: its copy is old, opening to buy refreshes it.
            buyer.State.AveragePricesVersion = MarketplaceListings.SalesVersion - 1;
            scene.ClearMessages();
            await As(buyer, async () => Assert.True(await MarketplaceHandler.ModeAsync(buyer,
                new(MarketplaceProtocol.BuyAction, 212600837, (int)MarketplaceProtocol.NoNpc))));
            Assert.Single(scene.Events(buyer).OfType<ObjectAveragePricesEvent>());
        }

        private static Task Follow(GameSession session, int gid)
            => Dispatch(session, new ExchangeBidHouseSearchRequest(gid, true));

        private static List<Server.Managers.Equipment.Item> Bag(GameSession session)
        {
            return Server.Managers.Equipment.All(session).ToList();
        }

        /// <summary>
        /// A lot goes on sale: out of the bag, the tax paid, kes to the seller. Taken back, it
        /// returns to the bag, the tax does not.
        /// </summary>
        [Fact]
        public async Task A_lot_on_sale_leaves_the_bag_and_comes_back_when_taken_back()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_101, 9_000_000_101, 1_000);
            long ring = scene.Give(seller, 853, 1, "[[123,7,0,0]]");

            await OpenToSell(seller, 522691);
            Assert.True(seller.State.Marketplace!.Selling);
            await Sell(seller, 999, ring, 1);

            Assert.Equal(1_000 - 20, seller.State.Kamas);
            Assert.Empty(Bag(seller));
            Assert.Null(HavenBagStore.FromInventory(seller.CharacterId, ring));
            var listing = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            Assert.Equal((853, 1, 999L), (listing.Gid, listing.Quantity, listing.Price));

            // E 254-259, in its order: ivf with what the tax left, kes with the whole 672 hours,
            // the ium of the stack, iun. Nobody follows the ring, so no kfi or kgp.
            var sold = scene.To(seller).SkipWhile(s => s.Opcode != Op.Ivf).ToList();
            Assert.Equal(new[] { Op.Ivf, Op.Kes, Op.Ium, Op.Iun }, sold.Select(s => s.Opcode));
            Assert.Equal(ConnectionProtocol.BuildKamas(980), sold[0].Body);
            Assert.Equal(MarketplaceProtocol.BuildListed(listing, 2419200), sold[1].Body);
            Assert.Equal(ConnectionProtocol.BuildItemGone(ring), sold[2].Body);

            // Taken back: the kcr the client sends for what it drags out of an exchange.
            await Dispatch(seller, new ExchangeObjectMoveRequest(-1, listing.Id));
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            var back = Assert.Single(Bag(seller));
            Assert.Equal((853, 1), (back.Template, back.Quantity));
            Assert.Equal(new[] { new Effect(123, 7, 0, 0) }.Select(e => (e.Effect, e.Value)), back.Effects.Select(e => (e.Effect, e.Value)));
            Assert.NotNull(HavenBagStore.FromInventory(seller.CharacterId, back.Uid));
            Assert.Equal(980, seller.State.Kamas);
            // And ken, which takes the lot off the seller's list.
            Assert.Equal(MarketplaceProtocol.BuildSellerRemoved(listing.Id), scene.To(seller).Last().Body);
            Assert.Equal(Op.Ken, scene.To(seller).Last().Opcode);
        }

        /// <summary>
        /// A lot of ten runes bought: it lands in the buyer's bag, the kamas leave him and reach the
        /// seller's bank, and the offer's price for ten is the next one.
        /// </summary>
        [Fact]
        public async Task A_lot_bought_goes_to_the_buyer_and_its_price_to_the_sellers_bank()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_111, 9_000_000_111, 100_000);
            var buyer = scene.Player(9_000_000_112, 9_000_000_112, 5_000);
            long runes = scene.Give(seller, 1523, 121, "[[125,5,0,0]]");
            long bankBefore = Bank.KamasOf(AccountOnServer.Main(seller.AccountId));

            await OpenToSell(seller, 522693);
            await Sell(seller, 198, runes, 1);
            await Sell(seller, 2150, runes, 10);
            await Sell(seller, 2200, runes, 10);
            await Sell(seller, 21760, runes, 100);
            Assert.Equal(121 - 121, Bag(seller).Sum(i => i.Quantity));
            Assert.Equal(100_000 - 4 - 43 - 44 - 435, seller.State.Kamas);

            // The buyer sees one offer, the cheapest lot of each size.
            await MarketplaceHandler.OpenAsync(buyer, 522693, Marketplaces.Skill);
            await Follow(buyer, 1523);
            var offers = MarketplaceListings.OffersOf(House(RuneHouse), 1523);
            var offer = Assert.Single(offers);
            Assert.Equal(new long[] { 198, 2150, 21760, 0 }, offer.Prices);
            var shown = Assert.IsType<ExchangeBidHouseItemListEvent>(scene.Events(buyer).Last());
            Assert.Equal((78, 1523), (shown.ObjectType, shown.ObjectGid));
            var row = Assert.Single(shown.ItemDescriptions);
            Assert.Equal(offer.Id, row.ObjectUid);
            Assert.Equal(offer.Prices, row.Prices);

            await Buy(buyer, offer.Id, 2150, 10);

            Assert.Equal(5_000 - 2150, buyer.State.Kamas);
            var got = Assert.Single(Bag(buyer));
            Assert.Equal((1523, 10), (got.Template, got.Quantity));
            Assert.Equal(bankBefore + 2150, Bank.KamasOf(AccountOnServer.Main(seller.AccountId)));
            Assert.Equal(new long[] { 198, 2200, 21760, 0 }, MarketplaceListings.OffersOf(House(RuneHouse), 1523).Single().Prices);

            // What the buyer was told, in the capture's order: kgp, ivf, iua, iun, lqn 252, kcx; then
            // the average prices this sale changed (ivi), which the capture's server does not send.
            var told = scene.To(buyer).SkipWhile(s => s.Opcode != Op.Kgp).Select(s => s.Opcode).ToList();
            Assert.Equal(new[] { Op.Kgp, Op.Ivf, Op.Iua, Op.Iun, Op.Lqn, Op.Kcx, Op.Ivi }, told);
            Assert.Contains(scene.To(buyer), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(MarketplaceProtocol.BuildPurchaseNotice(1523, got.Uid, 10, 2150)));
            // And the seller, who is here, that his bank got it: lqn 65, "venta" a link to the
            // sales history, and the history itself, sold for 2150.
            Assert.Contains(scene.To(seller), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Info, InfoMessages.MarketplaceSoldLinked, "2150", "", "1523", "10")));
            var history = MarketplaceListings.HistoryOf(seller.AccountId, DateTime.UtcNow.AddDays(-1));
            var line = Assert.Single(history);
            Assert.Equal((RuneHouse, 1523, 10, 2150L, true), (line.House, line.Gid, line.Quantity, line.Kamas, line.Sold));
            Assert.Equal(MarketplaceProtocol.BuildSalesHistory(history), scene.To(seller).Last(s => s.Opcode == Op.Las).Body);

            // The second lot of ten is the last one: bought, the price for ten is none.
            await Buy(buyer, offer.Id, 2200, 10);
            Assert.Equal(20, Bag(buyer).Single().Quantity);
            Assert.Equal(new long[] { 198, 0, 21760, 0 }, MarketplaceListings.OffersOf(House(RuneHouse), 1523).Single().Prices);

            // And the item tooltips' average prices (ivi, the answer to ivp) have the rune at
            // what it sells for, as the seller's window does.
            var priceCodec = new PriceCodec(false);
            var priceRecipient = new GameSession(priceCodec, _ => Task.CompletedTask);
            await MarketplaceHandler.AveragePricesAsync(priceRecipient);
            var prices = Assert.IsType<ObjectAveragePricesEvent>(Assert.Single(priceCodec.Frames).Content);
            var rune = Assert.Single(prices.ObjectsAveragePrices, entry => entry.ObjectGid == 1523);
            Assert.Equal(MarketplaceListings.AveragePrice(1523), rune.AveragePrice);
            Assert.True(MarketplaceListings.AveragePrice(1523) > 0);

            // A tax collector's worth is by these averages: three runes are worth three of their
            // average, an item never sold here nothing -- not the NPC shops' one kama.
            Assert.Equal(3 * MarketplaceListings.AveragePrice(1523), TaxCollectorHandler.WorthOf(new[] { (1523, 3) }));
            Assert.Equal(0, MarketplaceListings.AveragePrice(-7));
            Assert.Equal(3 * MarketplaceListings.AveragePrice(1523), TaxCollectorHandler.WorthOf(new[] { (1523, 3), (-7, 50) }));

            // And the «Cours du marché» (itj -> iue): these sales by the hour over 24 hours in f1 and by the day
            // over 30 in f3, each point f1 how many sold, f2 the price of one, f6 when, in ISO 8601.
            var priceHistory = MarketplaceHandler.BuildPriceHistory(1523, DateTime.UtcNow.AddMinutes(1));
            foreach (var list in new[] { priceHistory.HourlyHistory, priceHistory.DailyHistory })
            {
                var point = list.Last();
                Assert.True(point.Quantity >= 20);
                Assert.True(point.AveragePrice > 0);
                Assert.True(DateTimeOffset.TryParse(point.DateIso, out _));
            }
        }

        [Theory]
        [InlineData(-21)]
        [InlineData(0)]
        public async Task Market_history_returns_a_correlated_response_for_an_empty_query(int uid)
        {
            await using var pipe = await ClientPipe.OpenAsync(900001017, 900001017, 212600837);
            await pipe.DispatchAsync(new MarketPriceHistoryRequest(0), new(pipe.Session, new GameEntryBackend()), uid);
            var history = await pipe.NextResponse<MarketPriceHistoryResponse>(uid);
            Assert.Empty(history.HourlyHistory);
            Assert.Empty(history.DailyHistory);
            Assert.Empty(history.YearlyHistory);
        }

        /// <summary>Too few kamas buys nothing, and a price no longer on offer neither.</summary>
        [Fact]
        public async Task Too_few_kamas_or_a_stale_price_buys_nothing()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_121, 9_000_000_121, 10_000);
            var buyer = scene.Player(9_000_000_122, 9_000_000_122, 100);
            long runes = scene.Give(seller, 1525, 1, "[[123,1,0,0]]");
            await OpenToSell(seller, 522693);
            await Sell(seller, 198, runes, 1);
            var offer = MarketplaceListings.OffersOf(House(RuneHouse), 1525).Single();

            await MarketplaceHandler.OpenAsync(buyer, 522693, Marketplaces.Skill);
            await Buy(buyer, offer.Id, 198, 1);
            Assert.Equal(100, buyer.State.Kamas);
            Assert.Empty(Bag(buyer));
            Assert.Single(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));
            Assert.Contains(scene.To(buyer), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.MarketplaceCannotAfford)));

            buyer.State.Kamas = 1_000;
            await Buy(buyer, offer.Id, 150, 1);      // not the price it is on sale for
            Assert.Equal(1_000, buyer.State.Kamas);
            Assert.Single(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));
            Assert.Contains(scene.To(buyer), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.MarketplaceSoldOut)));
        }

        /// <summary>
        /// Only the lot sizes of the marketplace, only from a stack that has them, only of the types
        /// it takes, and only when the tax can be paid.
        /// </summary>
        [Fact]
        public async Task A_lot_is_refused_when_its_size_type_or_tax_is_wrong()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_131, 9_000_000_131, 10);
            long runes = scene.Give(seller, 1523, 5, "[[125,5,0,0]]");

            await OpenToSell(seller, 522693);
            await Sell(seller, 100, runes, 10);    // five in the stack
            await Sell(seller, 100, runes, 3);     // no lot of three
            Assert.Empty(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));

            await Sell(seller, 5_000, runes, 1);   // a tax of 100 with 10 kamas
            Assert.Empty(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));
            Assert.Contains(scene.To(seller), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.MarketplaceCannotPayTax)));

            // A rune at the equipment counter.
            await OpenToSell(seller, 522691);
            await Sell(seller, 100, runes, 1);
            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            Assert.Contains(scene.To(seller), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.MarketplaceWrongCategory)));
            Assert.Equal(5, Bag(seller).Single().Quantity);
            Assert.Equal(10, seller.State.Kamas);
        }

        /// <summary>
        /// Browsing: a type lists the items on sale in it, an item its offers, and the lot is on
        /// sale at every counter of its kind, whatever the city.
        /// </summary>
        [Fact]
        public async Task Browsing_by_type_finds_what_is_on_sale_at_any_counter_of_the_kind()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_141, 9_000_000_141, 10_000);
            var buyer = scene.Player(9_000_000_142, 9_000_000_142, 10_000);
            long ring = scene.Give(seller, 853, 1, "[[123,7,0,0]]");
            await OpenToSell(seller, 522691);          // Bonta's equipment
            await Sell(seller, 999, ring, 1);

            Assert.True(Marketplaces.TryGetByElement(515221, out var astrub));   // Astrub's equipment
            Assert.Equal(EquipmentHouse, astrub.Id);
            await MarketplaceHandler.OpenAsync(buyer, 515221, Marketplaces.Skill);
            await Dispatch(buyer, new ExchangeBidHouseTypeRequest(true, 9));
            var kda = scene.To(buyer).Last(s => s.Opcode == Op.Kda).Body;
            Assert.Contains(853, TypeItems(kda));
            Assert.Contains(853, MarketplaceListings.ItemsOf(EquipmentHouse, 9));
            Assert.DoesNotContain(853, MarketplaceListings.ItemsOf(EquipmentHouse, 16));

            // A type the marketplace does not take is not answered.
            int before = scene.To(buyer).Count;
            await Dispatch(buyer, new ExchangeBidHouseTypeRequest(true, 78));
            Assert.Equal(before, scene.To(buyer).Count);

            // Following, then not: the bare kbt once, however many times the client says it.
            await Follow(buyer, 853);
            var unfollow = new ExchangeBidHouseSearchRequest(853, false);
            await Dispatch(buyer, unfollow);
            await Dispatch(buyer, unfollow);
            Assert.Single(scene.To(buyer), s => s.Opcode == Op.Kbt && s.Body.SequenceEqual(Hex("080910d506")));
        }

        private static List<int> TypeItems(byte[] kda)
        {
            var items = new List<int>();
            foreach (var f in ProtoMessage.Parse(kda).Fields)
            {
                if (f.FieldNumber != 1 || f.WireType != 2) continue;
                int i = 0;
                while (i < f.BytesValue.Length)
                {
                    long v = 0; int shift = 0;
                    byte b;
                    do { b = f.BytesValue[i++]; v |= (long)(b & 0x7f) << shift; shift += 7; } while ((b & 0x80) != 0);
                    items.Add((int)v);
                }
            }
            return items;
        }

        /// <summary>A lot whose 672 hours are up goes off sale and into its seller's bank, as the game sends unsold lots.</summary>
        [Fact]
        public async Task A_lot_out_of_time_goes_back_to_its_seller()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_151, 9_000_000_151, 10_000);
            ClearBank(seller.AccountId);
            long ring = scene.Give(seller, 853, 1, "[[123,7,0,0]]");
            await OpenToSell(seller, 522691);
            await Sell(seller, 999, ring, 1);
            Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));

            var listed = MarketplaceHandler.Clock();
            MarketplaceHandler.Clock = () => listed.AddHours(671);
            Assert.Equal(0, await MarketplaceHandler.SweepExpiredAsync());
            MarketplaceHandler.Clock = () => listed.AddHours(672);
            Assert.Equal(1, await MarketplaceHandler.SweepExpiredAsync());

            Assert.Empty(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            try
            {
                Assert.Empty(Bag(seller));
                var banked = Assert.Single(Bank.ItemsOf(AccountOnServer.Main(seller.AccountId)));
                Assert.Equal(853, banked.Gid);
                Assert.Equal(1, banked.Quantity);
            }
            finally { ClearBank(seller.AccountId); }
        }

        /// <summary>
        /// A new price: the tax of the client's own reckoning paid, the lot the same one at its new
        /// price -- ken then kes to the seller -- and the offer's price for its lot size with it.
        /// </summary>
        [Fact]
        public async Task A_lot_on_sale_changes_price_and_pays_the_clients_tax()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_161, 9_000_000_161, 1_000);
            var buyer = scene.Player(9_000_000_162, 9_000_000_162, 10_000);
            long ring = scene.Give(seller, 853, 1, "[[123,7,0,0]]");
            await OpenToSell(seller, 522691);
            await Sell(seller, 999, ring, 1);
            var listing = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            await MarketplaceHandler.OpenAsync(buyer, 522691, Marketplaces.Skill);
            await Follow(buyer, 853);

            // Cheaper: 1 % of 800.
            await ChangePrice(seller, listing.Id, 800, 1);
            Assert.Equal(1_000 - 20 - 8, seller.State.Kamas);
            var cheaper = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
            Assert.Equal((listing.Id, 800L, listing.ExpiresUtc), (cheaper.Id, cheaper.Price, cheaper.ExpiresUtc));
            var told = scene.To(seller).SkipWhile(s => s.Opcode != Op.Ken).ToList();
            Assert.Equal(new[] { Op.Ken, Op.Kes }, told.Select(s => s.Opcode));
            Assert.Equal(MarketplaceProtocol.BuildSellerRemoved(listing.Id), told[0].Body);
            Assert.Equal(MarketplaceProtocol.BuildListed(cheaper, cheaper.SecondsLeft(MarketplaceHandler.Clock())), told[1].Body);
            Assert.Equal(ConnectionProtocol.BuildKamas(972), scene.To(seller).Last(s => s.Opcode == Op.Ivf).Body);
            var offer = MarketplaceListings.OffersOf(House(EquipmentHouse), 853).Single();
            Assert.Equal(800, offer.Prices[0]);
            Assert.Contains(scene.To(buyer), s => s.Opcode == Op.Kgp && s.Body.SequenceEqual(MarketplaceProtocol.BuildOfferUpdated(offer)));

            // Dearer: the 2 % of the 700 it goes up by.
            await ChangePrice(seller, listing.Id, 1500, 1);
            Assert.Equal(972 - 14, seller.State.Kamas);
            Assert.Equal(1500, MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId).Single().Price);

            // Not with a tax it cannot pay, not the same price, not a lot size it does not have,
            // not somebody else's lot.
            seller.State.Kamas = 10;
            await ChangePrice(seller, listing.Id, 5_000, 1);
            Assert.Contains(scene.To(seller), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Warning, InfoMessages.MarketplaceCannotPayTax)));
            await ChangePrice(seller, listing.Id, 1500, 1);
            await ChangePrice(seller, listing.Id, 900, 10);
            await OpenToSell(buyer, 522691);
            await ChangePrice(buyer, listing.Id, 900, 1);
            Assert.Equal(10, seller.State.Kamas);
            Assert.Equal(10_000, buyer.State.Kamas);
            Assert.Equal(1500, MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId).Single().Price);
        }

        /// <summary>
        /// The sales history: a lot sold and one that came back unsold, as las carries them, sent
        /// to a connected seller as they happen and to whoever opens the window (lar).
        /// </summary>
        [Fact]
        public async Task The_sales_history_has_what_was_sold_and_what_came_back()
        {
            using var scene = new Scene();
            var seller = scene.Player(9_000_000_171, 9_000_000_171, 100_000);
            var buyer = scene.Player(9_000_000_172, 9_000_000_172, 100_000);
            ClearBank(seller.AccountId);
            try
            {
                long runes = scene.Give(seller, 1523, 11, "[[125,5,0,0]]");
                await OpenToSell(seller, 522693);
                await Sell(seller, 2150, runes, 10);
                await Sell(seller, 198, runes, 1);
                var ten = MarketplaceListings.OfAccount(RuneHouse, seller.AccountId).First(l => l.Quantity == 10);
                var one = MarketplaceListings.OfAccount(RuneHouse, seller.AccountId).First(l => l.Quantity == 1);

                // Bought while the seller's window is open: it loses the lot, and the history comes.
                await MarketplaceHandler.OpenAsync(buyer, 522693, Marketplaces.Skill);
                await Buy(buyer, MarketplaceListings.OffersOf(House(RuneHouse), 1523).Single().Id, 2150, 10);
                Assert.Contains(scene.To(seller), s => s.Opcode == Op.Ken && s.Body.SequenceEqual(MarketplaceProtocol.BuildSellerRemoved(ten.Id)));

                // The other one runs out of time.
                var listed = MarketplaceHandler.Clock();
                MarketplaceHandler.Clock = () => listed.AddHours(672);
                Assert.Equal(1, await MarketplaceHandler.SweepExpiredAsync());
                Assert.Contains(scene.To(seller), s => s.Opcode == Op.Ken && s.Body.SequenceEqual(MarketplaceProtocol.BuildSellerRemoved(one.Id)));

                var history = MarketplaceListings.HistoryOf(seller.AccountId, listed.AddDays(-1));
                Assert.Equal(new[] { (1, 198L, false), (10, 2150L, true) }, history.Select(h => (h.Quantity, h.Kamas, h.Sold)));
                byte[] las = MarketplaceProtocol.BuildSalesHistory(history);
                Assert.Equal(las, scene.To(seller).Last(s => s.Opcode == Op.Las).Body);

                // Asked for by the window.
                await Dispatch(seller, new SalesHistoryRequest());
                Assert.Equal(las, scene.To(seller).Last(s => s.Opcode == Op.Las).Body);
                var entry = MarketplaceHandler.SalesHistoryAtEntry(seller.CharacterId, seller.AccountId);
                byte[] entryFrame = new Jondo.Unity.Protocol.Game.Wire.GameCodec().Encode(new(entry!));
                Assert.Equal(las, ConnectionProtocol.ReadPayload(entryFrame, Op.Las));
            }
            finally { ClearBank(seller.AccountId); }
        }

        /// <summary>ken and las as the client's frame reads them.</summary>
        [Fact]
        public void The_seller_messages_are_what_the_client_reads()
        {
            Assert.Equal(Hex("08cbdcce01"), MarketplaceProtocol.BuildSellerRemoved(3386955));

            var at = new DateTime(2026, 9, 27, 8, 30, 0, DateTimeKind.Utc);
            var las = ProtoMessage.Parse(MarketplaceProtocol.BuildSalesHistory(new[]
            {
                new MarketplaceListings.HistoryEntry { House = 1264, Gid = 1523, Quantity = 10, Effects = "[[125,5,0,0]]", Kamas = 2150, Sold = true, AtUtc = at },
                new MarketplaceListings.HistoryEntry { House = 1262, Gid = 853, Quantity = 1, Kamas = 999, Sold = false, AtUtc = at },
            }));
            var lines = las.Fields.Where(f => f.FieldNumber == 3).Select(f => ProtoMessage.Parse(f.BytesValue)).ToList();
            Assert.Equal(2, lines.Count);
            Assert.DoesNotContain(las.Fields, f => f.FieldNumber != 3);

            var sold = lines[0];
            Assert.Equal(2150, sold.Fields.Single(f => f.FieldNumber == 1).VarIntValue);
            Assert.Equal("2026-09-27T08:30:00Z", System.Text.Encoding.UTF8.GetString(sold.Fields.Single(f => f.FieldNumber == 3).BytesValue));
            Assert.DoesNotContain(sold.Fields, f => f.FieldNumber == 4);                  // 0, sold
            Assert.Equal(1264, sold.Fields.Single(f => f.FieldNumber == 6).VarIntValue);
            var item = ProtoMessage.Parse(sold.Fields.Single(f => f.FieldNumber == 5).BytesValue);
            Assert.Equal(1523, item.Fields.Single(f => f.FieldNumber == 1).VarIntValue);
            Assert.Equal(10, item.Fields.Single(f => f.FieldNumber == 2).VarIntValue);
            Assert.Single(item.Fields, f => f.FieldNumber == 4);

            Assert.Equal(1, lines[1].Fields.Single(f => f.FieldNumber == 4).VarIntValue);   // unsold
            Assert.True(DateTime.TryParse("2026-09-27T08:30:00Z", System.Globalization.CultureInfo.GetCultureInfo("es-ES"),
                                          System.Globalization.DateTimeStyles.None, out var parsed));
            Assert.Equal(at, parsed.ToUniversalTime());
        }

        private static Task ChangePrice(GameSession session, int listing, long price, int lot)
            => Dispatch(session, new ExchangeObjectModifyPricedRequest(listing, price, lot));

        // ─── Server mods ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The marketplace service of server mods: a system seller's lots go on sale in one batch with the checks of a
        /// player's sale, come off it destroyed, and a player's lot is bought for the market: the seller paid into the bank,
        /// the item to nobody.
        /// </summary>
        [Fact]
        public async Task A_server_mod_publishes_withdraws_and_buys_for_the_market()
        {
            using var scene = new Scene();
            var world = new Server.Mods.MarketplaceWorld();
            // A system seller's account lives in auth.db, absent from the test databases: a fixed seller stands in.
            var system = scene.SystemSeller;
            ClearBank(system.AccountId);

            var results = world.Publish(system, new ServerMods.MarketplaceNewListing[]
            {
                new(RuneHouse, 1523, 10, 2000),
                new(RuneHouse, 1523, 1, 210, "[[125,5,0,0]]"),
                new(RuneHouse, 853, 1, 999),            // a ring: not a rune marketplace's type
                new(EquipmentHouse, 853, 1, 999),       // a fresh natural roll
                new(RuneHouse, 1523, 7, 1400),          // no lot of seven
            });
            Assert.Equal(new[] { true, true, false, true, false }, results.Select(r => r.Published));
            var mine = world.ListingsOf(system.AccountId);
            Assert.Equal(3, mine.Count);
            Assert.Equal("[[125,5,0,0]]", mine.Single(l => l.Quantity == 1 && l.ItemId == 1523).Effects);
            Assert.NotEqual("", mine.Single(l => l.ItemId == 853).Effects);
            Assert.Contains(world.Listings(RuneHouse), l => l.Id == results[0].ListingId);
            Assert.Equal(new long[] { 210, 2000, 0, 0 }, MarketplaceListings.OffersOf(House(RuneHouse), 1523)
                .Single(o => o.Prices[1] == 2000).Prices);

            var withdrawn = world.Withdraw(system, new[] { results[0].ListingId, results[3].ListingId, 999_999_999 });
            Assert.Equal(new[] { results[0].ListingId, results[3].ListingId }, withdrawn);
            Assert.Single(world.ListingsOf(system.AccountId));

            var seller = scene.Player(9_000_000_191, 9_000_000_191, 10_000);
            long runes = scene.Give(seller, 1523, 10, "[[125,5,0,0]]");
            long bankBefore = Bank.KamasOf(AccountOnServer.Main(seller.AccountId));
            await OpenToSell(seller, 522693);
            await Sell(seller, 1900, runes, 10);
            var lot = Assert.Single(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));

            Assert.Null(world.BuyForMarket(lot.Id, 1800, system));          // not its price
            var bought = world.BuyForMarket(lot.Id, 1900, system);
            Assert.NotNull(bought);
            Assert.Equal((lot.Id, seller.AccountId, 1523, 10, 1900L), (bought!.Id, bought.SellerAccountId, bought.ItemId, bought.Quantity, bought.Price));
            Assert.Empty(MarketplaceListings.OfAccount(RuneHouse, seller.AccountId));
            Assert.Equal(bankBefore + 1900, Bank.KamasOf(AccountOnServer.Main(seller.AccountId)));
            Assert.Contains(scene.To(seller), s => s.Opcode == Op.Lqn
                && s.Body.SequenceEqual(ConnectionProtocol.BuildInfoMessage(InfoMessages.Info, InfoMessages.MarketplaceSoldLinked, "1900", "", "1523", "10")));
            Assert.Empty(Bank.ItemsOf(AccountOnServer.Main(system.AccountId)));
            Assert.Null(world.BuyForMarket(lot.Id, 1900, system));          // gone
            Assert.Null(world.BuyForMarket(world.ListingsOf(system.AccountId).Single().Id, 210, system)); // its own
        }

        /// <summary>
        /// Marketplace hooks hear a player's sale, price change and purchase, after the fact; a failing hook changes
        /// nothing for the player, and the service's own writes raise nothing.
        /// </summary>
        [Fact]
        public async Task Marketplace_hooks_hear_a_players_sale_price_change_and_purchase()
        {
            using var scene = new Scene();
            var heard = new MarketHook();
            var removeFaulty = Server.Mods.ServerModHooks.Register<ServerMods.IMarketplaceEvents>(new FaultyMarketHook());
            var remove = Server.Mods.ServerModHooks.Register<ServerMods.IMarketplaceEvents>(heard);
            try
            {
                var seller = scene.Player(9_000_000_193, 9_000_000_193, 10_000);
                var buyer = scene.Player(9_000_000_194, 9_000_000_194, 10_000);
                long ring = scene.Give(seller, 853, 1, "[[123,7,0,0]]");
                await OpenToSell(seller, 522691);
                await Sell(seller, 999, ring, 1);
                var listing = Assert.Single(MarketplaceListings.OfAccount(EquipmentHouse, seller.AccountId));
                Assert.Equal((listing.Id, seller.AccountId, seller.CharacterId, 853, 1, 999L),
                    (heard.Added.Single().Id, heard.Added[0].SellerAccountId, heard.Added[0].SellerCharacterId, heard.Added[0].ItemId, heard.Added[0].Quantity, heard.Added[0].Price));

                await ChangePrice(seller, listing.Id, 800, 1);
                Assert.Equal((listing.Id, 800L, 999L), (heard.Changed.Single().Listing.Id, heard.Changed[0].Listing.Price, heard.Changed[0].Previous));

                await MarketplaceHandler.OpenAsync(buyer, 522691, Marketplaces.Skill);
                await Follow(buyer, 853);
                var offer = MarketplaceListings.OffersOf(House(EquipmentHouse), 853).Single(o => o.Prices[0] == 800);
                await Buy(buyer, offer.Id, 800, 1);
                Assert.Contains(Bag(buyer), i => i.Template == 853);
                Assert.Equal((listing.Id, buyer.CharacterId), (heard.Bought.Single().Listing.Id, heard.Bought[0].Buyer));

                var world = new Server.Mods.MarketplaceWorld();
                var system = scene.SystemSeller;
                var published = world.Publish(system, new ServerMods.MarketplaceNewListing[] { new(RuneHouse, 1523, 10, 2000) });
                world.Withdraw(system, published.Select(r => r.ListingId).ToArray());
                Assert.Single(heard.Added);
            }
            finally { remove(); removeFaulty(); }
        }

        private sealed class MarketHook : ServerMods.IMarketplaceEvents
        {
            public readonly List<ServerMods.MarketplaceListing> Added = new();
            public readonly List<(ServerMods.MarketplaceListing Listing, long Previous)> Changed = new();
            public readonly List<(ServerMods.MarketplaceListing Listing, long Buyer)> Bought = new();
            public void ListingAdded(ServerMods.MarketplaceListing listing) => Added.Add(listing);
            public void ListingPriceChanged(ServerMods.MarketplaceListing listing, long previousPrice) => Changed.Add((listing, previousPrice));
            public void ListingBought(ServerMods.MarketplaceListing listing, long buyerCharacterId) => Bought.Add((listing, buyerCharacterId));
        }

        private sealed class FaultyMarketHook : ServerMods.IMarketplaceEvents
        {
            public void ListingAdded(ServerMods.MarketplaceListing listing) => throw new InvalidOperationException("faulty");
            public void ListingPriceChanged(ServerMods.MarketplaceListing listing, long previousPrice) => throw new InvalidOperationException("faulty");
            public void ListingBought(ServerMods.MarketplaceListing listing, long buyerCharacterId) => throw new InvalidOperationException("faulty");
        }

        /// <summary>A test account's bank emptied, before and after: a stack left over would be stacked onto.</summary>
        private static void ClearBank(long accountId)
        {
            Bank.Initialize();
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(Jondo.Unity.Server.DatabaseManager.WorldConnectionString);
            connection.Open();
            using var clear = connection.CreateCommand();
            clear.CommandText = "DELETE FROM BankItems WHERE AccountId = $a;";
            clear.Parameters.AddWithValue("$a", accountId);
            clear.ExecuteNonQuery();
        }
    }
}
