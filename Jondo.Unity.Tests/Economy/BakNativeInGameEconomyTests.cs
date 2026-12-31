using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// Two actual loopback GameSessions dispatch the native orders to the same
/// atomic marketplace. Each test owns a separate order book and account wallets.
/// </summary>
[Collection("forgemagic")]
public sealed class BakNativeInGameEconomyTests : IDisposable
{
    // Native dispatch uses the world store. A different account alone is insufficient:
    // the matcher can fill an older offer from any account on the same server.
    private readonly int _server = Random.Shared.Next(100_000_000, 200_000_000);
    private long SellerAccount => 10_000_000_000L + 2L * _server;
    private long BuyerAccount => SellerAccount + 1;
    private const long Map = 990_112_901;
    private const int UnitRate = 500;

    private static byte[] Packet(int action, long ogrines, int rate)
        => new GameCodec().Encode(new(new KamaExchangeOrderRequest(checked(ogrines * rate),
            (KamaExchangeAction)action, rate, ogrines), -1));

    public void Dispose()
    {
        // Deleting a character deliberately preserves account balances and trade history.
        // Remove only this fixture's rows, including replay receipts and linked lots.
        _ = BakExchangeStore.Live.Rates(_server);
        Bank.EnsureTables();   // in a world nobody has started yet its table has no server
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM BakBuyReceipts WHERE ServerId=$server AND AccountId IN ($seller,$buyer);
            DELETE FROM BakSales WHERE ServerId=$server AND AccountId IN ($seller,$buyer);
            DELETE FROM BakBids WHERE ServerId=$server AND AccountId IN ($seller,$buyer);
            DELETE FROM BankAccounts WHERE ServerId=$server AND AccountId IN ($seller,$buyer);
            DELETE FROM BakKamaBuffers WHERE ServerId=$server AND AccountId IN ($seller,$buyer);
            DELETE FROM BakLinkedOgrineLots WHERE AccountId IN ($seller,$buyer);
            DELETE FROM AccountShopWallets WHERE AccountId IN ($seller,$buyer);
            """;
        cmd.Parameters.AddWithValue("$server", _server);
        cmd.Parameters.AddWithValue("$seller", SellerAccount);
        cmd.Parameters.AddWithValue("$buyer", BuyerAccount);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private long NewCharacter(long account, string name, long kamas)
    {
        int head = HeadTable.DefaultHeadId(11, 0);
        long charId = DatabaseManager.CreateCharacter(account, _server, name,
            11, 0, head, [-1, -1, -1, -1, -1],
            Map, 50, kamas, 0, Array.Empty<(int, int)>());
        Assert.True(charId > 0);
        return charId;
    }

    private void GiveTradeableOgrines(long account, long amount)
    {
        _ = BakExchangeStore.Live.Rates(_server);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var tx = db.BeginTransaction();
        BakOgrineLedger.Credit(db, tx, account, amount,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), linked: false);
        tx.Commit();
    }

    private static Task DispatchNative(ClientPipe pipe, int action, long ogrines, int rate = UnitRate)
        => Dispatch(pipe, Packet(action, ogrines, rate));

    private static async Task Dispatch(ClientPipe pipe, byte[] packet)
    {
        using var context = SessionContext.Push(pipe.Session);
        var result = await GameNodeProxy.DispatchPacketAsync(pipe.Session, packet,
            new GameEntryService(pipe.Session, new GameEntryBackend()),
            () => throw new InvalidOperationException("Native BaK must never use legacy fallback."));
        Assert.Equal(GameEntryResult.Handled, result);
    }

    [Fact]
    public async Task Game_socket_ogrine_listing_and_two_account_purchase_move_exact_balances()
    {
        long seller = NewCharacter(SellerAccount, "Bak-Seller-Socket", 800_000);
        long buyer = NewCharacter(BuyerAccount, "Bak-Buyer-Socket", 1_000_000);
        try
        {
            GiveTradeableOgrines(SellerAccount, 1000);
            await using var sellerPipe = await ClientPipe.OpenAsync(
                SellerAccount, seller, Map, "Bak-Seller-Socket", serverId: _server);
            await using var buyerPipe = await ClientPipe.OpenAsync(
                BuyerAccount, buyer, Map, "Bak-Buyer-Socket", serverId: _server);
            sellerPipe.Session.State.Kamas = 800_000;
            buyerPipe.Session.State.Kamas = 1_000_000;

            // Action 4: a native Ogrine sell offer is fully escrowed.
            await DispatchNative(sellerPipe, action: 4, ogrines: 1000);
            var offer = Assert.Single(BakExchangeStore.Live.AccountBids(SellerAccount, "ACTIVE"));
            Assert.True(offer.SellingOgrines);
            Assert.Equal(1000, offer.RemainingOgrines);
            Assert.Empty(BakExchangeStore.Live.AccountBids(BuyerAccount, "ACTIVE"));

            // Action 6: the buyer pays Kamas from their LIVE character, not a
            // different account or its BaK Kama buffer.
            await DispatchNative(buyerPipe, action: 6, ogrines: 1000);
            var updated = await buyerPipe.Until<KamasUpdateEvent>();
            Assert.Equal(500_000, updated.Quantity);
            Assert.Equal(500_000, buyerPipe.Session.State.Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(BuyerAccount, _server, buyer));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(BuyerAccount, _server).Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(SellerAccount, _server).Kamas);
            Assert.Equal("SOLD", BakExchangeStore.Live.GetBid(offer.Id).Status);
            Assert.Single(BakExchangeStore.Live.Purchases(BuyerAccount, _server));

            // Network retries may recover a recent receipt but never debit twice.
            await DispatchNative(buyerPipe, action: 6, ogrines: 1000);
            var again = await buyerPipe.Until<KamasUpdateEvent>();
            Assert.Equal(500_000, again.Quantity);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(BuyerAccount, _server, buyer));
            Assert.Single(BakExchangeStore.Live.Purchases(BuyerAccount, _server));
        }
        finally
        {
            DatabaseManager.DeleteCharacter(seller, SellerAccount);
            DatabaseManager.DeleteCharacter(buyer, BuyerAccount);
        }
    }

    [Fact]
    public async Task Two_live_game_sessions_settle_reverse_kama_purchase_without_double_payment()
    {
        long buyerAccount = BuyerAccount, sellerAccount = SellerAccount;
        long buyer = NewCharacter(buyerAccount, "Bak-Reverse-Buyer", 1_000_000);
        long seller = NewCharacter(sellerAccount, "Bak-Reverse-Seller", 200_000);
        try
        {
            GiveTradeableOgrines(sellerAccount, 1000);
            await using var buyerPipe = await ClientPipe.OpenAsync(
                buyerAccount, buyer, Map, "Bak-Reverse-Buyer", serverId: _server);
            await using var sellerPipe = await ClientPipe.OpenAsync(
                sellerAccount, seller, Map, "Bak-Reverse-Seller", serverId: _server);
            buyerPipe.Session.State.Kamas = 1_000_000;
            sellerPipe.Session.State.Kamas = 200_000;
            var serverInfo = await BakHttpApi.RespondAsync(
                BakHttpApi.Prefix + "Server/GetCurrent", "GET", "",
                new System.Collections.Specialized.NameValueCollection(),
                buyerAccount, BakExchangeStore.Live);
            Assert.Equal(200, serverInfo.StatusCode);
            using (var info = System.Text.Json.JsonDocument.Parse(serverInfo.Json))
            {
                Assert.Equal(_server, info.RootElement.GetProperty("server_id").GetInt64());
                Assert.Equal(1_000_000L,
                    info.RootElement.GetProperty("character_kamas").GetInt64());
            }

            // Native action 3 makes a Kama listing, debited from the active
            // character, never from another account's wallet.
            await DispatchNative(buyerPipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, (await buyerPipe.Until<KamasUpdateEvent>()).Quantity);
            var afterEscrow = await BakHttpApi.RespondAsync(
                BakHttpApi.Prefix + "Server/GetCurrent", "GET", "",
                new System.Collections.Specialized.NameValueCollection(),
                buyerAccount, BakExchangeStore.Live);
            Assert.Equal(200, afterEscrow.StatusCode);
            using (var after = System.Text.Json.JsonDocument.Parse(afterEscrow.Json))
                Assert.Equal(500_000L,
                    after.RootElement.GetProperty("character_kamas").GetInt64());
            var bid = Assert.Single(BakExchangeStore.Live.AccountBids(buyerAccount, "ACTIVE", _server));
            Assert.False(bid.SellingOgrines);

            // The opposite client invokes the real authenticated BaK HTTP
            // purchase path; no unverified game-socket action ID is assumed.
            string body = $$"""{"serverId":{{_server}},"ogrinesQuantity":1000,"kamasQuantity":500000,"rate":500}""";
            var paid = await BakHttpApi.RespondAsync(BakHttpApi.Prefix + "Sale/BuyKamas",
                "POST", body, new System.Collections.Specialized.NameValueCollection(),
                sellerAccount, BakExchangeStore.Live);
            Assert.Equal(200, paid.StatusCode);
            Assert.Equal("SOLD", BakExchangeStore.Live.GetBid(bid.Id).Status);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(sellerAccount, _server).Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(buyerAccount, _server, buyer));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(buyerAccount, _server).Kamas);

            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open();
                Assert.Equal(0, BakOgrineLedger.EffectiveBalance(db, null, sellerAccount,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
                Assert.Equal(1000, BakOgrineLedger.EffectiveBalance(db, null, buyerAccount,
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            }

            var replay = await BakHttpApi.RespondAsync(BakHttpApi.Prefix + "Sale/BuyKamas",
                "POST", body, new System.Collections.Specialized.NameValueCollection(),
                sellerAccount, BakExchangeStore.Live);
            Assert.Equal(200, replay.StatusCode);
            Assert.Equal(paid.Json, replay.Json);
            Assert.Single(BakExchangeStore.Live.Purchases(sellerAccount, _server));
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(sellerAccount, _server).Kamas);
        }
        finally
        {
            DatabaseManager.DeleteCharacter(buyer, buyerAccount);
            DatabaseManager.DeleteCharacter(seller, sellerAccount);
        }
    }

    [Fact]
    public async Task Game_socket_kama_listing_escrows_authenticated_character_once()
    {
        long account = BuyerAccount;
        long character = NewCharacter(account, "Bak-Other-Socket", 1_000_000);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(account, character, Map,
                "Bak-Other-Socket", serverId: _server);
            pipe.Session.State.Kamas = 1_000_000;

            await DispatchNative(pipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, (await pipe.NextEvent<KamasUpdateEvent>()).Quantity);
            var offer = Assert.Single(BakExchangeStore.Live.AccountBids(account, "ACTIVE"));
            Assert.False(offer.SellingOgrines);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(account, _server, character));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(account, _server).Kamas);

            // Duplicate listing cannot charge a second 500k.
            await DispatchNative(pipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(account, _server, character));
            var canceled = BakExchangeStore.Live.CancelBid(account, offer.Id);
            Assert.Equal("CANCELED", canceled.Status);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(account, _server).Kamas);
        }
        finally
        {
            DatabaseManager.DeleteCharacter(character, account);
        }
    }

    [Fact]
    public async Task The_kamas_waiting_are_shown_on_opening_and_collected_by_the_button()
    {
        long account = SellerAccount;
        long character = NewCharacter(account, "Bak-Collector", 1_000_000);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(account, character, Map, "Bak-Collector", serverId: _server);
            pipe.Session.State.Kamas = 1_000_000;
            byte[] open = new GameCodec().Encode(new(new KamaExchangeBuffersRequest(), -1));
            byte[] collect = new GameCodec().Encode(new(new KamaExchangeCollectRequest(), -1));

            await Dispatch(pipe, open);
            Assert.Empty((await pipe.NextEvent<KamaExchangeBuffersEvent>()).Buffers);

            // An offer made is told to be made; called off, its kamas wait in the exchange.
            await DispatchNative(pipe, action: 3, ogrines: 1000);
            Assert.Equal(new KamaExchangeResultEvent(KamaExchangeAction.OfferKamas, KamaExchangeResult.Success),
                await pipe.Until<KamaExchangeResultEvent>());
            BakExchangeStore.Live.CancelBid(account, Assert.Single(BakExchangeStore.Live.AccountBids(account, "ACTIVE")).Id);
            await Dispatch(pipe, open);
            Assert.Equal(500_000, Assert.Single((await pipe.NextEvent<KamaExchangeBuffersEvent>()).Buffers).Amount);

            // «... have been transferred to your bank»: the character's own purse does not change.
            var bank = new AccountOnServer(account, _server);
            Assert.Equal(0, Bank.KamasOf(bank));
            await Dispatch(pipe, collect);
            Assert.Equal(new KamaExchangeResultEvent(KamaExchangeAction.CollectKamas, KamaExchangeResult.Success),
                await pipe.NextEvent<KamaExchangeResultEvent>());
            Assert.Empty((await pipe.NextEvent<KamaExchangeBuffersEvent>()).Buffers);
            Assert.Equal(500_000, Bank.KamasOf(bank));
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(account, _server, character));

            // Nothing left: nothing is given twice.
            await Dispatch(pipe, collect);
            Assert.NotEqual(KamaExchangeResult.Success, (await pipe.NextEvent<KamaExchangeResultEvent>()).Result);
            Assert.Equal(500_000, Bank.KamasOf(bank));

            // JondoFix's panel asks for a part of them by HTTP: to the bank as well, and never more than there is.
            var buffer = BakExchangeStore.Live.TransferKamas(account, _server, character, 90_000, deposit: true);
            Task<BakHttpApi.Response> Ask(long amount) => BakHttpApi.RespondAsync(BakHttpApi.Prefix + "ConsumeBufferKamas", "POST",
                $"{{\"bufferId\":{buffer.Id},\"amount\":{amount}}}", new(), account);
            Assert.Equal(200, (await Ask(60_000)).StatusCode);
            Assert.Equal(560_000, Bank.KamasOf(bank));
            Assert.Equal(410_000, BakExchangeStore.Live.CharacterKamas(account, _server, character));
            Assert.Equal(402, (await Ask(60_000)).StatusCode);
            Assert.Equal((560_000, 30_000), (Bank.KamasOf(bank), BakExchangeStore.Live.Buffer(account, _server).Kamas));
        }
        finally { DatabaseManager.DeleteCharacter(character, account); }
    }
}
