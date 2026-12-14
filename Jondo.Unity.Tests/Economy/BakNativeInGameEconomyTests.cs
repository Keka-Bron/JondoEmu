#if !JONDO_MODERN_PROTOCOL
// The native BaK packets (lrm, lqz, hea, hdy) are 3.6.10.10 messages.
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using Wire = Jondo.Unity.Protocol.Game.Wire.Messages;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// Two actual loopback GameSessions dispatch native lrm messages to the same
/// atomic marketplace. Uses only newly created accounts in isolated QA SQLite.
/// </summary>
[Collection("forgemagic")]
public sealed class BakNativeInGameEconomyTests
{
    private const long SellerAccount = 8_900_012_901, BuyerAccount = 8_900_012_902;
    private const int Server = 1;
    private static readonly long Map = 191105026;
    private const int UnitRate = 500;

    private static byte[] Packet(int action, long ogrines, int rate)
    {
        long kamas = checked(ogrines * rate);
        var request = new Wire.lrm
        {
            Gcuc = kamas,
            Gcud = (Wire.lqz)action,
            Gcue = rate,
            Gcuf = ogrines,
        };
        return new Wire.hea
        {
            Fllm = new Wire.hdy
            {
                Fllg = new Any
                {
                    TypeUrl = "type.ankama.com/lrm",
                    Value = ByteString.CopyFrom(request.ToByteArray())
                },
                Fllh = -1
            }
        }.ToByteArray();
    }

    private static long NewCharacter(long account, string name, long kamas)
    {
        int head = HeadTable.DefaultHeadId(11, 0);
        long charId = DatabaseManager.CreateCharacter(account, Server, name,
            11, 0, head, [-1, -1, -1, -1, -1],
            Map, 50, 0, 0, Array.Empty<(int, int)>());
        Assert.True(charId > 0);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            UPDATE Characters SET Kamas=$amount
            WHERE Id=$id AND AccountId=$account AND ServerId=$server;
            """;
        cmd.Parameters.AddWithValue("$amount", kamas);
        cmd.Parameters.AddWithValue("$id", charId);
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$server", Server);
        Assert.Equal(1, cmd.ExecuteNonQuery());
        return charId;
    }

    private static void GiveTradeableOgrines(long account, long amount)
    {
        // This method is deliberately test-only. It runs under a fresh QA root;
        // real game users must get their Ogrines from the shop or an exchange.
        _ = BakExchangeStore.Live.Rates(Server);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var tx = db.BeginTransaction();
        BakOgrineLedger.Credit(db, tx, account, amount,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), linked: false);
        tx.Commit();
    }

    private static async Task DispatchNative(ClientPipe pipe, int action, long ogrines, int rate = UnitRate)
    {
        using var context = SessionContext.Push(pipe.Session);
        var result = await GameNodeProxy.DispatchPacketAsync(pipe.Session,
            Packet(action, ogrines, rate),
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
                SellerAccount, seller, Map, "Bak-Seller-Socket");
            await using var buyerPipe = await ClientPipe.OpenAsync(
                BuyerAccount, buyer, Map, "Bak-Buyer-Socket");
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
            var updated = await buyerPipe.NextEvent<KamasUpdateEvent>();
            Assert.Equal(500_000, updated.Quantity);
            Assert.Equal(500_000, buyerPipe.Session.State.Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(BuyerAccount, Server, buyer));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(BuyerAccount, Server).Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(SellerAccount, Server).Kamas);
            Assert.Equal("SOLD", BakExchangeStore.Live.GetBid(offer.Id).Status);
            Assert.Single(BakExchangeStore.Live.Purchases(BuyerAccount, Server));

            // Network retries may recover a recent receipt but never debit twice.
            await DispatchNative(buyerPipe, action: 6, ogrines: 1000);
            var again = await buyerPipe.NextEvent<KamasUpdateEvent>();
            Assert.Equal(500_000, again.Quantity);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(BuyerAccount, Server, buyer));
            Assert.Single(BakExchangeStore.Live.Purchases(BuyerAccount, Server));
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
        const long buyerAccount = 8_900_012_904, sellerAccount = 8_900_012_905;
        long buyer = NewCharacter(buyerAccount, "Bak-Reverse-Buyer", 1_000_000);
        long seller = NewCharacter(sellerAccount, "Bak-Reverse-Seller", 200_000);
        try
        {
            GiveTradeableOgrines(sellerAccount, 1000);
            await using var buyerPipe = await ClientPipe.OpenAsync(
                buyerAccount, buyer, Map, "Bak-Reverse-Buyer");
            await using var sellerPipe = await ClientPipe.OpenAsync(
                sellerAccount, seller, Map, "Bak-Reverse-Seller");
            buyerPipe.Session.State.Kamas = 1_000_000;
            sellerPipe.Session.State.Kamas = 200_000;
            var serverInfo = await BakHttpApi.RespondAsync(
                BakHttpApi.Prefix + "Server/GetCurrent", "GET", "",
                new System.Collections.Specialized.NameValueCollection(),
                buyerAccount, BakExchangeStore.Live);
            Assert.Equal(200, serverInfo.StatusCode);
            using (var info = System.Text.Json.JsonDocument.Parse(serverInfo.Json))
            {
                Assert.Equal(Server, info.RootElement.GetProperty("server_id").GetInt64());
                Assert.Equal(1_000_000L,
                    info.RootElement.GetProperty("character_kamas").GetInt64());
            }

            // Native action 3 makes a Kama listing, debited from the active
            // character, never from another account's wallet.
            await DispatchNative(buyerPipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, (await buyerPipe.NextEvent<KamasUpdateEvent>()).Quantity);
            var afterEscrow = await BakHttpApi.RespondAsync(
                BakHttpApi.Prefix + "Server/GetCurrent", "GET", "",
                new System.Collections.Specialized.NameValueCollection(),
                buyerAccount, BakExchangeStore.Live);
            Assert.Equal(200, afterEscrow.StatusCode);
            using (var after = System.Text.Json.JsonDocument.Parse(afterEscrow.Json))
                Assert.Equal(500_000L,
                    after.RootElement.GetProperty("character_kamas").GetInt64());
            var bid = Assert.Single(BakExchangeStore.Live.AccountBids(buyerAccount, "ACTIVE", Server));
            Assert.False(bid.SellingOgrines);

            // The opposite client invokes the real authenticated BaK HTTP
            // purchase path; no unverified game-socket action ID is assumed.
            const string body = "{\"serverId\":1,\"ogrinesQuantity\":1000,\"kamasQuantity\":500000,\"rate\":500}";
            var paid = await BakHttpApi.RespondAsync(BakHttpApi.Prefix + "Sale/BuyKamas",
                "POST", body, new System.Collections.Specialized.NameValueCollection(),
                sellerAccount, BakExchangeStore.Live);
            Assert.Equal(200, paid.StatusCode);
            Assert.Equal("SOLD", BakExchangeStore.Live.GetBid(bid.Id).Status);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(sellerAccount, Server).Kamas);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(buyerAccount, Server, buyer));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(buyerAccount, Server).Kamas);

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
            Assert.Single(BakExchangeStore.Live.Purchases(sellerAccount, Server));
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(sellerAccount, Server).Kamas);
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
        const long account = 8_900_012_903;
        long character = NewCharacter(account, "Bak-Other-Socket", 1_000_000);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(account, character, Map,
                "Bak-Other-Socket");
            pipe.Session.State.Kamas = 1_000_000;

            await DispatchNative(pipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, (await pipe.NextEvent<KamasUpdateEvent>()).Quantity);
            var offer = Assert.Single(BakExchangeStore.Live.AccountBids(account, "ACTIVE"));
            Assert.False(offer.SellingOgrines);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(account, Server, character));
            Assert.Equal(0, BakExchangeStore.Live.Buffer(account, Server).Kamas);

            // Duplicate listing cannot charge a second 500k.
            await DispatchNative(pipe, action: 3, ogrines: 1000);
            Assert.Equal(500_000, BakExchangeStore.Live.CharacterKamas(account, Server, character));
            var canceled = BakExchangeStore.Live.CancelBid(account, offer.Id);
            Assert.Equal("CANCELED", canceled.Status);
            Assert.Equal(500_000, BakExchangeStore.Live.Buffer(account, Server).Kamas);
        }
        finally
        {
            DatabaseManager.DeleteCharacter(character, account);
        }
    }
}
#endif
