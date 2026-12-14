using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>All accounts, characters and both databases are invented and private to each test.</summary>
public sealed class ShopAccountServicesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "jondo-account-services-" + Guid.NewGuid().ToString("N"));
    private readonly string _world, _auth;
    private readonly AccountServicesStore _store;
    private ShopCatalog _catalog = Catalog();
    private DateTimeOffset _now = new(2031, 2, 1, 12, 0, 0, TimeSpan.Zero);
    private int _baseSlots = 8;
    private const long Owner = 41, Other = 42, Character = 501, Second = 503, Archived = 601;
    private static readonly string[] Owned = ["CharacterItems", "CharacterQuests", "CharacterPresets", "CharacterColors", "HavenBagFurniture"];

    public ShopAccountServicesTests()
    {
        Directory.CreateDirectory(_root);
        _world = Connection(Path.Combine(_root, "world.db"));
        _auth = Connection(Path.Combine(_root, "auth.db"));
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
            CREATE TABLE GuildMembers(CharacterId INTEGER PRIMARY KEY,GuildId INTEGER NOT NULL);
            INSERT INTO Characters VALUES(501,41,1,'Payer',200,2,0,90000000,1000,123,'mount-data'),
                (502,42,1,'Stranger',100,3,1,10000000,2000,456,'other-mount'),
                (503,41,1,'Second',200,8,1,90000000,3000,789,'second-mount');
            INSERT INTO CharacterItems VALUES(101,501,20440,1000,63,'[]'),(102,502,20440,9000,63,'[]'),
                (103,503,20440,1200,63,'[]');
            INSERT INTO AccountShopWallets VALUES(41,12000),(42,15000);
            """);
        Execute("""
            CREATE TABLE Accounts(Id INTEGER PRIMARY KEY,Login TEXT,Password TEXT,Nickname TEXT,Role INTEGER);
            INSERT INTO Accounts VALUES(41,'synthetic-owner','synthetic-password-hash','Original',1),
                (42,'synthetic-other','other-synthetic-hash','Othername',1);
            """, auth: true);
        _store = new(_world, _auth, () => _catalog, () => _now, () => _baseSlots, () => 1);
    }

    private static string Connection(string file) => new SqliteConnectionStringBuilder
        { DataSource = file, Pooling = false, DefaultTimeout = 10 }.ToString();
    private SqliteConnection Open(bool auth = false)
    {
        var connection = new SqliteConnection(auth ? _auth : _world); connection.Open(); return connection;
    }
    private void Execute(string sql, bool auth = false)
    {
        using var connection = Open(auth); using var command = connection.CreateCommand();
        command.CommandText = sql; command.ExecuteNonQuery();
    }
    private object? Scalar(string sql, bool auth = false)
    {
        using var connection = Open(auth); using var command = connection.CreateCommand();
        command.CommandText = sql; return command.ExecuteScalar();
    }
    private long Number(string sql) => Convert.ToInt64(Scalar(sql) ?? 0);
    private static void Error(string code, Action action)
        => Assert.Equal(code, Assert.Throws<ShopException>(action).Code);
    private static ShopCatalog Catalog(string euro = "5.00") => ShopCatalog.Parse(JsonSerializer.Serialize(new
    {
        schemaVersion = 1, version = "synthetic-account-services", capturedAt = "2026-12-13T00:00:00Z",
        categories = new[] { new { id = "1", name = "Services" } },
        articles = new ShopArticle[] {
            new() { Id = "9402",Name = "Account nickname",CategoryIds = ["1"],OfficialEuroPrice = euro,
                OgrinePrice = 2000,Enabled = true,MaxQuantity = 1,PurchaseAlone = true,
                Deliveries = [new() { Kind = "accountService",Reference = "nickname",Quantity = 1 }] },
            new() { Id = "1205",Name = "Character restoration",CategoryIds = ["1"],
                OgrinePrice = 5000,Enabled = true,MaxQuantity = 1,PurchaseAlone = true,
                Deliveries = [new() { Kind = "accountService",Reference = "restoreCharacter",Quantity = 1 }] }
        }
    }));
    private AccountServiceQuote Rename(string currency = "JC", string name = "Renamed", long account = Owner,
        long character = Character) => _store.Quote(account, "nickname", currency, name, activeCharacter: character);
    private AccountServiceReceipt Buy(AccountServiceQuote quote, long account = Owner, long character = Character)
        => _store.Purchase(account, quote.Id, quote.Currency, quote.Amount, character);
    private void CreateArchive(int level = 200, int server = 1)
    {
        Execute($"INSERT INTO Characters VALUES({Archived},41,{server},'Restorable',{level},8,1,123456789,7654321,112233,'equipped-mount');");
        Execute("""
            INSERT INTO CharacterItems VALUES(900001,601,1523,7,63,'[[118,42,0,0]]');
            INSERT INTO CharacterQuests VALUES(601,1777,'{"step":3,"done":true}');
            INSERT INTO CharacterPresets VALUES(601,2,'{"name":"Saved","equipment":[900001]}');
            INSERT INTO CharacterColors VALUES(601,x'000102FF');
            INSERT INTO HavenBagFurniture VALUES(601,'{"room":1,"theme":53}');
            """);
        ArchiveExisting();
    }
    private void ArchiveExisting()
    {
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        CharacterArchives.Capture(connection, transaction, Archived, Owner, Owned, _now);
        foreach (string table in Owned)
        {
            using var delete = connection.CreateCommand(); delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {table} WHERE CharacterId=601;"; delete.ExecuteNonQuery();
        }
        using var remove = connection.CreateCommand(); remove.Transaction = transaction;
        remove.CommandText = "DELETE FROM Characters WHERE Id=601;INSERT OR IGNORE INTO RetiredCharacterIds VALUES(601);";
        remove.ExecuteNonQuery(); transaction.Commit();
    }
    private AccountServiceQuote Restore(string? name = null) => _store.Quote(Owner, "restoreCharacter", "OGR",
        deletedCharacterId: Archived, restoredName: name);

    [Theory]
    [InlineData("JC", 500, 12000)]
    [InlineData("OGR", 1000, 10000)]
    public void Nickname_payment_is_atomic_and_changes_only_public_identity(string currency, long coins, long ogrines)
    {
        var quote = Rename(currency);
        Assert.Equal(currency == "JC" ? Character : (long?)null, quote.PayerCharacterId);
        Assert.Equal(currency == "JC" ? "Payer" : null, quote.PayerCharacterName);
        var receipt = Buy(quote);
        var state = _store.State(Owner, Character);
        Assert.Equal("Renamed", state.Nickname);
        Assert.InRange(int.Parse(state.Tag), 1000, 9999);
        Assert.Equal(coins, state.JondoCoins);
        Assert.Equal(ogrines, state.Ogrines);
        Assert.Equal(_now.AddDays(30), state.NicknameAvailableAt);
        Assert.Equal(quote.Tag, receipt.Tag);
        Assert.Equal("synthetic-owner|synthetic-password-hash|Original|1",
            Scalar("SELECT Login||'|'||Password||'|'||Nickname||'|'||Role FROM Accounts WHERE Id=41;", auth: true));
        Assert.Equal("Payer", Scalar("SELECT Name FROM Characters WHERE Id=501;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
    }

    [Theory]
    [InlineData("JC")]
    [InlineData("OGR")]
    public void Paid_retry_survives_expiration_catalogue_change_and_disconnected_payer(string currency)
    {
        var quote = Rename(currency); var receipt = Buy(quote);
        _now = _now.AddDays(40); _catalog = Catalog("9.99");
        Assert.Equal(receipt, _store.PaidReceipt(Owner, quote.Id, currency, quote.Amount));
        Assert.Equal(receipt, _store.Purchase(Owner, quote.Id, currency, quote.Amount));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
        Assert.Equal(currency == "JC" ? 500 : 1000, _store.State(Owner, Character).JondoCoins);
        Assert.Equal(currency == "OGR" ? 10000 : 12000, _store.State(Owner).Ogrines);
        Error("quote_not_found", () => Buy(quote, Other, 502));
        Error("quote_changed", () => _store.Purchase(Owner, quote.Id, currency, quote.Amount + 1));
    }

    [Fact]
    public void Nickname_is_reserved_for_one_hour_and_completed_changes_have_a_30_day_cooldown()
    {
        var first = Rename("OGR", "Reserved");
        Error("nickname_reserved", () => Rename("OGR", "Reserved", Other, 502));
        _now = _now.AddHours(1);
        var other = Rename("OGR", "Reserved", Other, 502);
        Error("quote_expired", () => Buy(first));
        Buy(other, Other, 502);
        Error("nickname_taken", () => Rename("OGR", "Reserved"));
        var changed = Rename("OGR"); Buy(changed);
        Error("nickname_cooldown", () => Rename("OGR", "Another"));
        Assert.Equal(10000, _store.State(Owner).Ogrines);
        _now = _now.AddDays(30);
        Assert.NotNull(Rename("OGR", "Another"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("Name#1234")]
    [InlineData("Space Name")]
    [InlineData("Admin")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Invalid_public_names_never_reserve_or_spend(string name)
    {
        Error("nickname_invalid", () => Rename("OGR", name));
        Assert.Equal(12000, _store.State(Owner).Ogrines);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountServiceQuotes;"));
    }

    [Fact]
    public void A_new_own_quote_releases_the_old_reservation_but_does_not_change_the_old_quote()
    {
        var first = Rename("OGR", "Earlier");
        Rename("OGR", "Current");
        Error("quote_expired", () => Buy(first));
        Assert.NotNull(Rename("OGR", "Earlier", Other, 502));
    }

    [Fact]
    public void Changed_payer_catalogue_or_confirmation_is_rejected_before_spending()
    {
        var quote = Rename();
        Error("active_character_changed", () => Buy(quote, character: Second));
        Error("quote_changed", () => _store.Purchase(Owner, quote.Id, "OGR", quote.Amount));
        _catalog = Catalog("6.00");
        Error("price_changed", () => Buy(quote));
        Assert.Equal(1000, _store.State(Owner, Character).JondoCoins);
        Assert.Equal(1200, _store.State(Owner, Second).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
    }

    [Theory]
    [InlineData("JC", "insufficient_jondo_coins")]
    [InlineData("OGR", "insufficient_ogrines")]
    public void Insufficient_funds_preserve_everything(string currency, string error)
    {
        Execute("UPDATE CharacterItems SET Quantity=7 WHERE CharacterId=501;UPDATE AccountShopWallets SET Ogrines=0 WHERE AccountId=41;");
        var quote = Rename(currency);
        Error(error, () => Buy(quote));
        Assert.Equal("Original", _store.State(Owner).Nickname);
        Assert.Equal(7, _store.State(Owner, Character).JondoCoins);
        Assert.Equal(0, _store.State(Owner).Ogrines);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
    }

    [Fact]
    public void Restore_uses_the_original_id_and_preserves_progress_inventory_effects_and_binary_values()
    {
        CreateArchive();
        var state = _store.State(Owner);
        var deleted = Assert.Single(state.DeletedCharacters);
        Assert.True(deleted.Eligible); Assert.False(deleted.NeedsRename);
        Assert.Empty(_store.State(Other).DeletedCharacters);
        var quote = Restore();
        Assert.Null(quote.PayerCharacterId);
        var receipt = _store.Purchase(Owner, quote.Id, "OGR", 5000);
        Assert.Equal(Archived, receipt.RestoredCharacterId);
        Assert.Equal("Restorable|200|8|1|123456789|7654321|112233|equipped-mount",
            Scalar("SELECT Name||'|'||Level||'|'||Breed||'|'||Sex||'|'||Experience||'|'||Kamas||'|'||Color1||'|'||Mount FROM Characters WHERE Id=601;"));
        Assert.Equal("[[118,42,0,0]]", Scalar("SELECT Effects FROM CharacterItems WHERE Uid=900001;"));
        Assert.Equal(7, Number("SELECT Quantity FROM CharacterItems WHERE Uid=900001;"));
        Assert.Equal("{\"step\":3,\"done\":true}", Scalar("SELECT Data FROM CharacterQuests WHERE CharacterId=601;"));
        Assert.Equal("{\"name\":\"Saved\",\"equipment\":[900001]}", Scalar("SELECT Data FROM CharacterPresets WHERE CharacterId=601;"));
        Assert.Equal("000102FF", Scalar("SELECT HEX(Payload) FROM CharacterColors WHERE CharacterId=601;"));
        Assert.Equal("{\"room\":1,\"theme\":53}", Scalar("SELECT Data FROM HavenBagFurniture WHERE CharacterId=601;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM RetiredCharacterIds WHERE Id=601;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM GuildMembers WHERE CharacterId=601;"));
        Assert.Equal(7000, _store.State(Owner).Ogrines);
        Assert.Empty(_store.State(Owner).DeletedCharacters);
        Assert.Equal(receipt, _store.Purchase(Owner, quote.Id, "OGR", 5000));
        using var connection = Open();
        Assert.Equal(900001, CharacterArchives.MaximumReservedUid(connection));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Low_level_archives_are_visible_but_cannot_be_bought(int level)
    {
        CreateArchive(level);
        var option = Assert.Single(_store.State(Owner).DeletedCharacters);
        Assert.False(option.Eligible); Assert.Equal("restoration_level_too_low", option.Reason);
        Error("restoration_level_too_low", () => Restore());
        Assert.Equal(12000, _store.State(Owner).Ogrines);
    }

    [Fact]
    public void Restoration_rechecks_slots_and_owner_in_its_payment_transaction()
    {
        CreateArchive(); var quote = Restore();
        Error("deleted_character_not_found", () => _store.Quote(Other, "restoreCharacter", "OGR", deletedCharacterId: Archived));
        _baseSlots = 2;
        Error("character_slot_limit", () => Buy(quote));
        Assert.Equal(12000, _store.State(Owner).Ogrines);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
        _baseSlots = 3;
        Buy(quote);
        Assert.Equal(3, _store.State(Owner).CharacterCount);
    }

    [Fact]
    public void Only_a_name_collision_allows_the_free_replacement_name_and_the_name_is_rechecked()
    {
        CreateArchive();
        Error("invalid_request", () => Restore("Unnecessary"));
        Execute("INSERT INTO Characters SELECT 602,42,1,Name,1,1,0,0,0,0,NULL FROM (SELECT 'Restorable' Name);");
        Error("restored_name_required", () => Restore());
        Error("character_name_invalid", () => Restore("bad name"));
        var quote = Restore("Restored");
        Execute("INSERT INTO Characters VALUES(603,42,1,'Restored',1,1,0,0,0,0,NULL);");
        Error("character_name_taken", () => Buy(quote));
        Assert.Equal(12000, _store.State(Owner).Ogrines);
        Execute("DELETE FROM Characters WHERE Id=603;");
        Buy(quote);
        Assert.Equal("Restored", Scalar("SELECT Name FROM Characters WHERE Id=601;"));
    }

    [Fact]
    public void Corrupt_archive_and_insert_failure_roll_back_without_charging()
    {
        CreateArchive();
        Execute("UPDATE DeletedCharacterArchives SET Hash='broken' WHERE CharacterId=601;");
        Error("restoration_unavailable", () => Restore());
        Assert.Equal(12000, _store.State(Owner).Ogrines);
    }

    [Fact]
    public void Sql_failure_after_debit_rolls_back_the_debit_and_all_restored_rows()
    {
        CreateArchive(); var quote = Restore();
        Execute("CREATE TRIGGER RejectSyntheticRestore BEFORE INSERT ON CharacterQuests BEGIN SELECT RAISE(ABORT,'synthetic failure'); END;");
        Assert.Throws<SqliteException>(() => Buy(quote));
        Assert.Equal(12000, _store.State(Owner).Ogrines);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=601;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
        Assert.Null(Scalar("SELECT RestoredUtc FROM DeletedCharacterArchives WHERE CharacterId=601;") as long?);
    }

    [Fact]
    public void Redelimited_archive_generation_cannot_be_restored_by_an_earlier_unpaid_quote()
    {
        CreateArchive(); var old = Restore(); var paid = Restore(); Buy(paid);
        ArchiveExisting();
        Error("quote_changed", () => Buy(old));
        Assert.Equal(7000, _store.State(Owner).Ogrines);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
        Assert.Equal(Buy(paid), _store.PaidReceipt(Owner, paid.Id, paid.Currency, paid.Amount));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
    }

    [Fact]
    public async Task Concurrent_confirmations_restore_once_and_return_the_same_receipt()
    {
        CreateArchive(); var quote = Restore();
        var receipts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Buy(quote))));
        Assert.All(receipts, item => Assert.Equal(receipts[0], item));
        Assert.Equal(7000, _store.State(Owner).Ogrines);
        Assert.Equal(1, Number("SELECT COUNT(*) FROM Characters WHERE Id=601;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountServiceReceipts;"));
    }

    [Fact]
    public void State_reads_only_the_latest_500_metadata_rows_and_reports_truncation()
    {
        CreateArchive();
        Execute("""
            WITH RECURSIVE added(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM added WHERE n<501)
            INSERT INTO DeletedCharacterArchives(CharacterId,AccountId,ServerId,Generation,Name,Level,Breed,Sex,
                DeletedUtc,Hash,Payload,MaximumItemUid)
            SELECT 601+n,41,1,'synthetic-'||n,'Archived'||n,200,8,1,1927713600,'unused','invalid-payload-not-read-by-state',0 FROM added;
            """);
        var state = _store.State(Owner);
        Assert.Equal(500, state.DeletedCharacters.Length);
        Assert.True(state.DeletedCharactersTruncated);
        Assert.Empty(_store.State(Other).DeletedCharacters);
        Assert.Equal(502, Number("SELECT COUNT(*) FROM DeletedCharacterArchives;"));
        Assert.All(state.DeletedCharacters, option => Assert.True(option.Eligible));
    }

    [Fact]
    public void Restoration_preserves_its_original_server_and_uses_that_servers_allowance()
    {
        _baseSlots = 2;
        CreateArchive(server: 2);
        Assert.Equal(2, _store.State(Owner).CharacterCount);
        Assert.True(Assert.Single(_store.State(Owner).DeletedCharacters).Eligible);
        Buy(Restore());
        Assert.Equal(2, Number("SELECT ServerId FROM Characters WHERE Id=601;"));
        Assert.Equal(2, _store.State(Owner).CharacterCount);
        Assert.Equal(1, _store.State(Owner, serverId: 2).CharacterCount);
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}
