using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Launcher.UI;
using Microsoft.Data.Sqlite;
using Xunit;
using Client = Jondo.Unity.Launcher.Network;
using Domain = Jondo.Unity.Server.Managers;
using AccountServiceNetwork = global::Jondo.Unity.Server.Network;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>
/// The real desktop form, client JSON serializer, authenticated API and transactional store.
/// The transport calls Respond directly: this does not claim to exercise HTTP or the public proxy.
/// Both SQLite files and every identity are private to this test; no live store or world path is used.
/// </summary>
public sealed class AccountServicesEndToEndTests
{
    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static async Task ClickAsync(AccountServicesWindow window, string name)
    {
        var button = Named<Button>(window, name);
        Assert.True(button.IsEnabled, name + " must be enabled for the real interaction.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.PendingOperation;
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Real_window_through_json_adapter_persists_both_services_and_replays_a_committed_restoration()
    {
        using var fixture = new PrivateFixture();
        var account = new Client.AccountServicesAccount(PrivateFixture.Owner, "Synthetic owner", PrivateFixture.Token);
        var window = new AccountServicesWindow(Language.Fr, [account], selected =>
            new Client.AccountServicesClient(selected, fixture.SendAsync, () => "https://synthetic-services.invalid"));
        window.Show();
        try
        {
            await window.PendingOperation;
            Assert.Equal(8000, fixture.Balance(PrivateFixture.Owner));
            Assert.Equal(15000, fixture.Balance(PrivateFixture.Other));
            Assert.Equal(900001, fixture.ReservedUid());
            Assert.Equal(0, fixture.Count("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
            Assert.Single(Named<ComboBox>(window, "ServiceCurrency").Items); // Offline account: OGR only.
            Assert.Single(Named<ComboBox>(window, "DeletedCharacter").Items);

            Named<TextBox>(window, "ServiceNickname").Text = "Archiveowner";
            Dispatcher.UIThread.RunJobs();
            await ClickAsync(window, "ReviewAccountService");
            var nicknameQuote = Assert.Single(fixture.Quotes);
            Assert.Equal(("nickname", "OGR", 2000L),
                (nicknameQuote.Kind, nicknameQuote.Currency, nicknameQuote.Amount));
            Assert.Null(nicknameQuote.PayerCharacterId);
            Assert.Null(nicknameQuote.PayerCharacterName);
            Assert.Contains("Archiveowner", Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.Contains("Ogrines", Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.Equal(8000, fixture.Balance(PrivateFixture.Owner)); // Reviewing does not charge.
            Assert.Equal(0, fixture.Count("SELECT COUNT(*) FROM AccountServiceReceipts;"));

            await ClickAsync(window, "ConfirmAccountService");
            var nicknameReceipt = window.LastReceipt!;
            Assert.NotNull(nicknameReceipt);
            Assert.Equal(nicknameQuote.Id, nicknameReceipt.QuoteId);
            Assert.Equal("Archiveowner", nicknameReceipt.Nickname);
            Assert.Equal(6000, fixture.Balance(PrivateFixture.Owner));
            Assert.Equal("Archiveowner", fixture.Scalar("SELECT Nickname FROM AccountPublicIdentities WHERE AccountId=41;"));
            Assert.Equal("synthetic-login|synthetic-password|Original|1",
                fixture.Scalar("SELECT Login||'|'||Password||'|'||Nickname||'|'||Role FROM Accounts WHERE Id=41;", auth: true));
            Assert.Equal(1000, fixture.Count("SELECT Quantity FROM CharacterItems WHERE Uid=101;"));
            Assert.Equal("Payer", fixture.Scalar("SELECT Name FROM Characters WHERE Id=501;"));

            Named<ComboBox>(window, "ServiceKind").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.True(Named<TextBox>(window, "RestoredCharacterName").IsEffectivelyVisible);
            Named<TextBox>(window, "RestoredCharacterName").Text = "Returned";
            Dispatcher.UIThread.RunJobs();
            await ClickAsync(window, "ReviewAccountService");
            var restoreQuote = fixture.Quotes.Last();
            Assert.Equal(2, fixture.Quotes.Count);
            Assert.Equal(("restoreCharacter", "OGR", 5000L, (long?)601, "Returned"),
                (restoreQuote.Kind, restoreQuote.Currency, restoreQuote.Amount, restoreQuote.DeletedCharacterId, restoreQuote.RestoredName));
            Assert.Contains("Returned", Named<TextBlock>(window, "ServiceConfirmation").Text);
            Assert.Equal(6000, fixture.Balance(PrivateFixture.Owner));
            Assert.Equal(0, fixture.Count("SELECT COUNT(*) FROM Characters WHERE Id=601;"));

            // The API commits the actual service, then the bridge loses only its response.
            fixture.LoseNextPurchaseResponse = true;
            await ClickAsync(window, "ConfirmAccountService");
            Assert.Equal(1000, fixture.Balance(PrivateFixture.Owner));
            Assert.Equal(2, fixture.Count("SELECT COUNT(*) FROM AccountServiceReceipts;"));
            Assert.Equal("VÉRIFIER CET ACHAT", Named<Button>(window, "ConfirmAccountService").Content);
            Assert.False(Named<ComboBox>(window, "ServiceAccount").IsEnabled);
            Assert.False(Named<Button>(window, "ReviewAccountService").IsEnabled);
            string savedReceipt = (string)fixture.Scalar("SELECT RestorationReceiptId FROM DeletedCharacterArchives WHERE CharacterId=601;")!;

            // Reopen the store/API on the same two private files after the quote has expired.
            fixture.RestartAfterQuoteExpiry();
            await ClickAsync(window, "ConfirmAccountService");
            var restoredReceipt = window.LastReceipt!;
            Assert.Equal(savedReceipt, restoredReceipt.Id);
            Assert.Equal(restoreQuote.Id, restoredReceipt.QuoteId);
            Assert.Equal(601, restoredReceipt.RestoredCharacterId);
            Assert.Equal(1000, fixture.Balance(PrivateFixture.Owner));
            Assert.Equal(15000, fixture.Balance(PrivateFixture.Other));
            Assert.Equal(2, fixture.Count("SELECT COUNT(*) FROM AccountServiceReceipts;"));
            Assert.Equal(2, fixture.Count("SELECT COUNT(*) FROM AccountServiceQuotes WHERE ReceiptId IS NOT NULL;"));
            Assert.Equal(fixture.PurchaseBodies[^2], fixture.PurchaseBodies[^1]);
            Assert.Equal(2, fixture.Quotes.Count); // Retry never creates a new quote.

            Assert.Equal("41|3|Returned|83|8|1|123456789|7654321|112233|equipped-mount",
                fixture.Scalar("SELECT AccountId||'|'||ServerId||'|'||Name||'|'||Level||'|'||Breed||'|'||Sex||'|'||Experience||'|'||Kamas||'|'||Color1||'|'||Mount FROM Characters WHERE Id=601;"));
            Assert.Equal("601|1523|7|63|[[118,42,0,0]]",
                fixture.Scalar("SELECT CharacterId||'|'||Gid||'|'||Quantity||'|'||Position||'|'||Effects FROM CharacterItems WHERE Uid=900001;"));
            Assert.Equal("{\"step\":3,\"done\":true}",
                fixture.Scalar("SELECT Data FROM CharacterQuests WHERE CharacterId=601 AND QuestId=1777;"));
            Assert.Equal("{\"name\":\"Saved\",\"equipment\":[900001]}",
                fixture.Scalar("SELECT Data FROM CharacterPresets WHERE CharacterId=601 AND Id=2;"));
            Assert.Equal(new byte[] { 0, 1, 2, 255 }, (byte[])fixture.Scalar("SELECT Payload FROM CharacterColors WHERE CharacterId=601;")!);
            Assert.Equal("{\"room\":1,\"theme\":53}",
                fixture.Scalar("SELECT Data FROM HavenBagFurniture WHERE CharacterId=601;"));
            Assert.Equal(1, fixture.Count("SELECT COUNT(*) FROM RetiredCharacterIds WHERE Id=601;"));
            Assert.Equal(fixture.ArchiveGeneration, fixture.Scalar("SELECT Generation FROM DeletedCharacterArchives WHERE CharacterId=601;"));
            Assert.Equal(1, fixture.Count("SELECT COUNT(*) FROM DeletedCharacterArchives WHERE CharacterId=601 AND RestoredUtc IS NOT NULL;"));
            Assert.Equal(900001, fixture.ReservedUid());
            Assert.Equal("Remembered", fixture.Scalar("SELECT Name FROM Characters WHERE Id=502;"));
            Assert.Empty(Named<ComboBox>(window, "DeletedCharacter").Items);
            Assert.True(window.Changed);
            Assert.Contains("Service appliqué", Named<TextBlock>(window, "ServiceStatus").Text);
            Assert.DoesNotContain(PrivateFixture.Token, Named<TextBlock>(window, "ServiceConfirmation").Text ?? "");
        }
        finally { window.Close(); }
    }

    private sealed class PrivateBackend(Domain.AccountServicesStore store) : AccountServiceNetwork.IAccountServicesBackend
    {
        public Task<Domain.AccountServicesState> StateAsync(long account) => Task.FromResult(store.State(account));
        public Task<Domain.AccountServiceQuote> QuoteAsync(long account, AccountServiceNetwork.AccountServiceRequest request) =>
            Task.FromResult(store.Quote(account, request.Kind, request.Currency, request.Nickname,
                request.DeletedCharacterId, request.RestoredName));
        public Task<Domain.AccountServiceReceipt> PurchaseAsync(long account, string quoteId, string currency, long amount) =>
            Task.FromResult(store.PaidReceipt(account, quoteId, currency, amount)
                ?? store.Purchase(account, quoteId, currency, amount));
    }

    private sealed class PrivateFixture : IDisposable
    {
        internal const long Owner = 41, Other = 42;
        internal const string Token = "synthetic-account-services-e2e-token";
        private const string Marker = "synthetic-account-services-e2e";
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "jondo-account-services-e2e-" + Guid.NewGuid().ToString("N"));
        private readonly string _world, _auth;
        private readonly Domain.ShopCatalog _catalog;
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        private AccountServiceNetwork.AccountServicesApi _api = null!;
        private static readonly string[] OwnedTables = ["CharacterItems", "CharacterQuests", "CharacterPresets", "CharacterColors", "HavenBagFurniture"];
        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        internal readonly List<Client.AccountServiceQuote> Quotes = [];
        internal readonly List<string> PurchaseBodies = [];
        internal bool LoseNextPurchaseResponse;
        internal string ArchiveGeneration { get; }

        internal PrivateFixture()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, "fixture.marker"), Marker);
            _world = Connection(Path.Combine(_directory, "world.db"));
            _auth = Connection(Path.Combine(_directory, "auth.db"));
            _catalog = Domain.ShopCatalog.Parse(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, version = "synthetic-account-services-e2e", capturedAt = _now,
                categories = new[] { new { id = "1", name = "Synthetic services" } },
                articles = new Domain.ShopArticle[]
                {
                    new() { Id = "9402", Name = "Nickname", CategoryIds = ["1"], Enabled = true,
                        MaxQuantity = 1, PurchaseAlone = true, OfficialEuroPrice = "5.00", OgrinePrice = 2000,
                        Deliveries = [new() { Kind = "accountService", Reference = "nickname", Quantity = 1 }] },
                    new() { Id = "1205", Name = "Restoration", CategoryIds = ["1"], Enabled = true,
                        MaxQuantity = 1, PurchaseAlone = true, OgrinePrice = 5000,
                        Deliveries = [new() { Kind = "accountService", Reference = "restoreCharacter", Quantity = 1 }] }
                }
            }));
            Execute("""
                CREATE TABLE Characters(Id INTEGER PRIMARY KEY,AccountId INTEGER NOT NULL,ServerId INTEGER NOT NULL,
                    Name TEXT NOT NULL UNIQUE,Level INTEGER NOT NULL,Breed INTEGER NOT NULL,Sex INTEGER NOT NULL,
                    Experience INTEGER NOT NULL,Kamas INTEGER NOT NULL,Color1 INTEGER,Mount TEXT);
                CREATE TABLE CharacterItems(Uid INTEGER PRIMARY KEY,CharacterId INTEGER NOT NULL,
                    Gid INTEGER NOT NULL,Quantity INTEGER NOT NULL,Position INTEGER NOT NULL,Effects TEXT);
                CREATE TABLE CharacterQuests(CharacterId INTEGER NOT NULL,QuestId INTEGER NOT NULL,Data TEXT,PRIMARY KEY(CharacterId,QuestId));
                CREATE TABLE CharacterPresets(CharacterId INTEGER NOT NULL,Id INTEGER NOT NULL,Data TEXT,PRIMARY KEY(CharacterId,Id));
                CREATE TABLE CharacterColors(CharacterId INTEGER PRIMARY KEY,Payload BLOB);
                CREATE TABLE HavenBagFurniture(CharacterId INTEGER PRIMARY KEY,Data TEXT);
                CREATE TABLE RetiredCharacterIds(Id INTEGER PRIMARY KEY);
                CREATE TABLE AccountShopWallets(AccountId INTEGER PRIMARY KEY,Ogrines INTEGER NOT NULL);
                INSERT INTO Characters VALUES(501,41,3,'Payer',200,2,0,90000000,1000,123,'other-mount'),
                    (601,41,3,'Remembered',83,8,1,123456789,7654321,112233,'equipped-mount');
                INSERT INTO CharacterItems VALUES(101,501,20440,1000,63,'[]'),
                    (900001,601,1523,7,63,'[[118,42,0,0]]');
                INSERT INTO CharacterQuests VALUES(601,1777,'{"step":3,"done":true}');
                INSERT INTO CharacterPresets VALUES(601,2,'{"name":"Saved","equipment":[900001]}');
                INSERT INTO CharacterColors VALUES(601,x'000102FF');
                INSERT INTO HavenBagFurniture VALUES(601,'{"room":1,"theme":53}');
                INSERT INTO AccountShopWallets VALUES(41,8000),(42,15000);
                """);
            Execute("""
                CREATE TABLE Accounts(Id INTEGER PRIMARY KEY,Login TEXT,Password TEXT,Nickname TEXT,Role INTEGER);
                INSERT INTO Accounts VALUES(41,'synthetic-login','synthetic-password','Original',1),
                    (42,'synthetic-other','synthetic-other-password','Othername',1);
                """, auth: true);
            using (var connection = Open())
            using (var transaction = connection.BeginTransaction())
            {
                Domain.CharacterArchives.Capture(connection, transaction, 601, Owner, OwnedTables, _now);
                foreach (string table in OwnedTables)
                {
                    using var delete = connection.CreateCommand();
                    delete.Transaction = transaction;
                    delete.CommandText = $"DELETE FROM {table} WHERE CharacterId=601;";
                    delete.ExecuteNonQuery();
                }
                using var remove = connection.CreateCommand();
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM Characters WHERE Id=601;INSERT INTO RetiredCharacterIds VALUES(601);";
                remove.ExecuteNonQuery();
                transaction.Commit();
            }
            ArchiveGeneration = (string)Scalar("SELECT Generation FROM DeletedCharacterArchives WHERE CharacterId=601;")!;
            Execute("INSERT INTO Characters VALUES(502,42,3,'Remembered',30,3,0,1234,123,456,'unrelated-mount');");
            RestartApi();
        }

        private static string Connection(string path) => new SqliteConnectionStringBuilder
            { DataSource = path, Pooling = false, DefaultTimeout = 5 }.ToString();
        private SqliteConnection Open(bool auth = false)
        {
            var connection = new SqliteConnection(auth ? _auth : _world);
            connection.Open();
            return connection;
        }
        private void Execute(string sql, bool auth = false)
        {
            using var connection = Open(auth);
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        internal object? Scalar(string sql, bool auth = false)
        {
            using var connection = Open(auth);
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
        internal long Count(string sql) => Convert.ToInt64(Scalar(sql));
        internal long Balance(long account) => Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=" + account + ";");
        internal long ReservedUid()
        {
            using var connection = Open();
            return Domain.CharacterArchives.MaximumReservedUid(connection);
        }
        private void RestartApi()
        {
            var store = new Domain.AccountServicesStore(_world, _auth, () => _catalog, () => _now, () => 8, () => 3);
            _api = new AccountServiceNetwork.AccountServicesApi(new PrivateBackend(store), token => token == Token ? Owner : 0);
        }
        internal void RestartAfterQuoteExpiry()
        {
            _now = _now.AddHours(2);
            RestartApi();
        }
        internal Task<Client.ControlClient.Respuesta> SendAsync(string route, object? body)
        {
            Assert.StartsWith("account-services/", route);
            string request = JsonSerializer.Serialize(body);
            using (var parsed = JsonDocument.Parse(request))
            {
                Assert.Equal(Owner, parsed.RootElement.GetProperty("accountId").GetInt64());
                Assert.Equal(Token, parsed.RootElement.GetProperty("token").GetString());
            }
            string operation = route["account-services/".Length..];
            var response = _api.Respond(operation, "POST", request);
            if (operation == "quote" && response.Codigo == 200)
            {
                using var parsed = JsonDocument.Parse(response.Json);
                Quotes.Add(parsed.RootElement.GetProperty("quote").Deserialize<Client.AccountServiceQuote>(Json)!);
            }
            if (operation == "purchase")
            {
                PurchaseBodies.Add(request);
                if (LoseNextPurchaseResponse)
                {
                    LoseNextPurchaseResponse = false;
                    Assert.Equal(200, response.Codigo);
                    return Task.FromResult(new Client.ControlClient.Respuesta(false, 0, ""));
                }
            }
            return Task.FromResult(new Client.ControlClient.Respuesta(true, response.Codigo, response.Json));
        }

        public void Dispose()
        {
            string marker = Path.Combine(_directory, "fixture.marker");
            if (File.Exists(marker) && File.ReadAllText(marker) == Marker)
                Directory.Delete(_directory, recursive: true);
        }
    }
}
