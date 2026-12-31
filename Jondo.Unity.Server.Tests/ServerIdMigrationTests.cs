using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ServerIdMigrationTests
{
    [Theory]
    [InlineData(50, "fr", "Ombre")]
    [InlineData(50, "en", "Shadow")]
    [InlineData(50, "es", "Sombra")]
    [InlineData(50, "de", "Schatten")]
    [InlineData(99, "pt", "Torneios")]
    [InlineData(99, "ru", "Турниры")]
    [InlineData(501, "en", "Kideebom")]
    [InlineData(800, "fr", "Shukrute")]
    [InlineData(800, "pt", "[!] Shukrute")]
    [InlineData(915, "de", "[!] Speed Rush 7")]
    [InlineData(918, "fr", "Speed Rush 10")]
    public void Names_match_the_client_language(int id, string language, string expected)
        => Assert.Equal(expected, ServerNames.Name(id, language));

    [Fact]
    public void Migration_moves_characters_exchange_archives_and_pending_quotes_atomically()
    {
        using var db = CreateWorld();
        Execute(db, """
            INSERT INTO Characters VALUES (1, 10, 'Existing', 30, 1, 0, 290);
            INSERT INTO Characters VALUES (2, 11, 'Deleted', 45, 1, 0, 290);
            INSERT INTO BakKamaBuffers VALUES (290);
            INSERT INTO BakBids VALUES (290);
            INSERT INTO BakSales VALUES (290);
            """);
        CharacterArchives.EnsureSchema(db);
        using (var transaction = db.BeginTransaction())
        {
            CharacterArchives.Capture(db, transaction, 2, 11, [], DateTimeOffset.UtcNow);
            transaction.Commit();
        }
        Execute(db, "DELETE FROM Characters WHERE Id=2;");
        var archive = CharacterArchives.Read(db, null, 11, 2);
        CharacterArchives.Validate(db, null, archive);

        using (var command = db.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO AccountServiceQuotes VALUES (11, 'restoreCharacter', NULL, $parameters);
                INSERT INTO BakBuyReceipts VALUES (290, $receipt);
                """;
            command.Parameters.AddWithValue("$parameters", JsonSerializer.Serialize(new
            {
                CharacterId = 2, archive.Generation, ArchiveHash = archive.Hash
            }));
            var bid = new BakBidSnapshot(4, 10, 290, true, 10, 5, 100, "ACTIVE", 1, 2);
            command.Parameters.AddWithValue("$receipt", JsonSerializer.Serialize(new[]
            {
                new BakSaleSnapshot(5, bid, 5, 500, 2)
            }));
            command.ExecuteNonQuery();
        }

        DatabaseManager.SeedServers(db, 291);
        Assert.Equal(291L, Scalar(db, "SELECT ServerId FROM Characters WHERE Id=1;"));
        foreach (string table in new[] { "BakKamaBuffers", "BakBids", "BakSales", "BakBuyReceipts" })
            Assert.Equal(291L, Scalar(db, $"SELECT ServerId FROM {table};"));
        Assert.Equal(291L, Scalar(db, "SELECT json_extract(Receipt, '$[0].Bid.Server') FROM BakBuyReceipts;"));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291 AND Joinable=1 AND IsDefault=1 AND Status=3;"));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=290 AND Joinable=0 AND IsDefault=0 AND Status=4;"));
        var migrated = CharacterArchives.Read(db, null, 11, 2);
        var snapshot = CharacterArchives.Validate(db, null, migrated);
        Assert.Equal(291, migrated.ServerId);
        Assert.Equal(291, snapshot.ServerId);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(migrated.Payload))), migrated.Hash);
        Assert.Equal(migrated.Hash, Scalar(db, "SELECT json_extract(Parameters, '$.ArchiveHash') FROM AccountServiceQuotes;"));

        DatabaseManager.SeedServers(db, 291);
        DatabaseManager.SeedServers(db, 290);
        Assert.Equal(290L, Scalar(db, "SELECT ServerId FROM Characters WHERE Id=1;"));
        Assert.Equal(290, CharacterArchives.Validate(db, null, CharacterArchives.Read(db, null, 11, 2)).ServerId);
    }

    [Fact]
    public void Migration_moves_the_jobs_and_the_bank_of_an_account()
    {
        using var db = CreateWorld();
        // The tables as Bank and AccountJobsPerServerMigration create them. The rows of a third server stay there.
        Execute(db, """
            CREATE TABLE AccountJobs(AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL, JobId INTEGER NOT NULL,
                Experience INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (AccountId, ServerId, JobId));
            CREATE TABLE BankAccounts(AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL,
                Kamas INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (AccountId, ServerId));
            CREATE TABLE BankItems(Uid INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL DEFAULT 0,
                Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL DEFAULT 1, Effects TEXT);
            INSERT INTO AccountJobs VALUES (10, 290, 26, 500), (10, 290, 27, 60), (10, 1, 26, 7);
            INSERT INTO BankAccounts VALUES (10, 290, 9000), (10, 1, 5);
            INSERT INTO BankItems VALUES (1, 10, 290, 44, 3, NULL), (2, 10, 1, 45, 1, NULL);
            """);

        DatabaseManager.SeedServers(db, 50, epic: true);

        Assert.Equal("26:500,27:60", Scalar(db, "SELECT group_concat(JobId || ':' || Experience) FROM (SELECT * FROM AccountJobs WHERE AccountId=10 AND ServerId=50 ORDER BY JobId);"));
        Assert.Equal(9000L, Scalar(db, "SELECT Kamas FROM BankAccounts WHERE AccountId=10 AND ServerId=50;"));
        Assert.Equal(3L, Scalar(db, "SELECT Quantity FROM BankItems WHERE Uid=1 AND ServerId=50;"));
        foreach (string table in new[] { "AccountJobs", "BankAccounts", "BankItems" })
        {
            Assert.Equal(0L, Scalar(db, $"SELECT COUNT(*) FROM {table} WHERE ServerId=290;"));
            Assert.Equal(1L, Scalar(db, $"SELECT COUNT(*) FROM {table} WHERE ServerId=1;"));
        }
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=50 AND Joinable=1 AND Type=5;"));
    }

    [Fact]
    public void Multiple_active_servers_abort_without_changes()
    {
        using var db = CreateWorld();
        Execute(db, "INSERT INTO Servers VALUES (292, 'Other', 1, 3, 1, 0);");
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.SeedServers(db, 291));
        Assert.Equal(2L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Joinable=1;"));
        Assert.Equal(0L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291;"));
    }

    [Theory]
    [InlineData("Characters", "ServerId")]
    [InlineData("BakKamaBuffers", "ServerId")]
    [InlineData("ExternalData", "server_id")]
    public void Destination_data_aborts_without_changing_the_database(string table, string column)
    {
        using var db = CreateWorld();
        if (table == "Characters")
            Execute(db, "INSERT INTO Characters VALUES (1, 10, 'Existing', 30, 1, 0, 291);");
        else
            Execute(db, $"INSERT INTO {table} ({column}) VALUES (291);");
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.SeedServers(db, 291));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=290 AND Joinable=1;"));
        Assert.Equal(0L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291;"));
    }

    [Fact]
    public void Unknown_server_scoped_data_and_corrupt_archives_abort_without_partial_migration()
    {
        using var db = CreateWorld();
        Execute(db, "INSERT INTO ExternalData VALUES (290);");
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.SeedServers(db, 291));
        Execute(db, "DELETE FROM ExternalData; INSERT INTO Characters VALUES (2, 11, 'Deleted', 45, 1, 0, 290);");
        CharacterArchives.EnsureSchema(db);
        using (var transaction = db.BeginTransaction())
        {
            CharacterArchives.Capture(db, transaction, 2, 11, [], DateTimeOffset.UtcNow);
            transaction.Commit();
        }
        Execute(db, "DELETE FROM Characters WHERE Id=2; UPDATE DeletedCharacterArchives SET Hash='BAD';");
        Assert.Throws<InvalidDataException>(() => DatabaseManager.SeedServers(db, 291));
        Assert.Equal(290L, Scalar(db, "SELECT ServerId FROM DeletedCharacterArchives;"));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=290 AND Joinable=1;"));
        Assert.Equal(0L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291;"));
    }

    [Fact]
    public void Corrupt_receipt_rolls_back_preceding_archive_changes()
    {
        using var db = CreateWorld();
        Execute(db, "INSERT INTO Characters VALUES (2, 11, 'Deleted', 45, 1, 0, 290);");
        CharacterArchives.EnsureSchema(db);
        using (var transaction = db.BeginTransaction())
        {
            CharacterArchives.Capture(db, transaction, 2, 11, [], DateTimeOffset.UtcNow);
            transaction.Commit();
        }
        Execute(db, "DELETE FROM Characters WHERE Id=2; INSERT INTO BakBuyReceipts VALUES (290, '[{\"Bid\":{\"Server\":999}}]');");
        var archive = CharacterArchives.Read(db, null, 11, 2);
        Assert.Throws<InvalidDataException>(() => DatabaseManager.SeedServers(db, 291));
        var after = CharacterArchives.Read(db, null, 11, 2);
        Assert.Equal(archive.Payload, after.Payload);
        Assert.Equal(archive.Hash, after.Hash);
        Assert.Equal(290, after.ServerId);
        Assert.Equal(0L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291;"));
    }

    [Fact]
    public void Empty_server_table_migrates_legacy_characters_from_290()
    {
        using var db = CreateWorld();
        Execute(db, "DELETE FROM Servers; INSERT INTO Characters VALUES (1, 10, 'Legacy', 30, 1, 0, 290);");
        DatabaseManager.SeedServers(db, 291);
        Assert.Equal(291L, Scalar(db, "SELECT ServerId FROM Characters;"));
        Assert.Equal(1L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291 AND Joinable=1;"));
    }

    [Fact]
    public void No_active_server_with_other_data_requires_manual_resolution()
    {
        using var db = CreateWorld();
        Execute(db, "UPDATE Servers SET Joinable=0; INSERT INTO Characters VALUES (1, 10, 'Legacy', 30, 1, 0, 290);");
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.SeedServers(db, 291));
        Assert.Equal(290L, Scalar(db, "SELECT ServerId FROM Characters;"));
        Assert.Equal(0L, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Id=291;"));
    }

    private static SqliteConnection CreateWorld()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Execute(db, """
            CREATE TABLE Servers(Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Type INTEGER NOT NULL,
                Status INTEGER NOT NULL, Joinable INTEGER NOT NULL, IsDefault INTEGER NOT NULL);
            INSERT INTO Servers VALUES (290, 'Tal Kasha', 1, 3, 1, 1);
            CREATE TABLE Characters(Id INTEGER PRIMARY KEY, AccountId INTEGER, Name TEXT, Level INTEGER,
                Breed INTEGER, Sex INTEGER, ServerId INTEGER);
            CREATE TABLE BakKamaBuffers(ServerId INTEGER);
            CREATE TABLE BakBids(ServerId INTEGER);
            CREATE TABLE BakSales(ServerId INTEGER);
            CREATE TABLE BakBuyReceipts(ServerId INTEGER, Receipt TEXT);
            CREATE TABLE AccountServiceQuotes(AccountId INTEGER, Kind TEXT, ReceiptId TEXT, Parameters TEXT);
            CREATE TABLE ExternalData(server_id INTEGER);
            """);
        return db;
    }

    private static void Execute(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object Scalar(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar()!;
    }
}
