using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

internal sealed record ShopGiftCodeIssue(string Code, string Title, int Gid, int Quantity,
    int MaxRedemptions, DateTimeOffset ExpiresAt);
internal sealed record ShopGiftCodeReceipt(int GiftId, string Title, int Gid, int Quantity,
    bool Replayed);

/// <summary>
/// Server-generated high-entropy gift codes. The plaintext code is only returned
/// once to the authenticated admin; durable storage keeps its SHA-256 digest.
/// Redemption and gift enqueue share a SQLite write transaction.
/// </summary>
internal sealed class ShopGiftCodeStore
{
    private static readonly Lazy<ShopGiftCodeStore> Current =
        new(() => new(DatabaseManager.WorldConnectionString,
            id => Forgemagic.TemplateOf(id) is not null));
    internal static ShopGiftCodeStore Live => Current.Value;
    private readonly string _connectionString;
    private readonly Func<int, bool> _itemExists;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _schemaLock = new();
    private bool _ready;

    internal ShopGiftCodeStore(string connectionString, Func<int, bool> itemExists,
        Func<DateTimeOffset>? clock = null)
    {
        _connectionString = connectionString;
        _itemExists = itemExists;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void EnsureSchema()
    {
        lock (_schemaLock)
        {
            if (_ready) return;
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS AccountGifts(
                    Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL,
                    Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL,
                    Title TEXT NOT NULL, Description TEXT NOT NULL, Created INTEGER NOT NULL,
                    BindingDays INTEGER, AccountBound INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE IF NOT EXISTS ShopGiftCodes(
                    Digest TEXT PRIMARY KEY, Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL,
                    Title TEXT NOT NULL, ExpiresUtc INTEGER NOT NULL,
                    MaxRedemptions INTEGER NOT NULL, RedeemedCount INTEGER NOT NULL DEFAULT 0,
                    CreatedUtc INTEGER NOT NULL,
                    CHECK(Quantity BETWEEN 1 AND 10000),
                    CHECK(MaxRedemptions BETWEEN 1 AND 100000),
                    CHECK(RedeemedCount BETWEEN 0 AND MaxRedemptions));
                CREATE TABLE IF NOT EXISTS ShopGiftCodeClaims(
                    Digest TEXT NOT NULL, AccountId INTEGER NOT NULL,
                    GiftId INTEGER NOT NULL, ClaimedUtc INTEGER NOT NULL,
                    PRIMARY KEY(Digest,AccountId), FOREIGN KEY(Digest) REFERENCES ShopGiftCodes(Digest));
                CREATE INDEX IF NOT EXISTS IX_ShopGiftCodeClaims_Account ON ShopGiftCodeClaims(AccountId);
                """;
            cmd.ExecuteNonQuery();
            // The same gift rows are used by F10, events and purchases. Old
            // installations may have their seven-column version of this table.
            Gifts.EnsureBindingColumns(db);
            _ready = true;
        }
    }

    private static SqliteCommand Sql(SqliteConnection db, SqliteTransaction? tx, string query,
        params (string Name, object Value)[] parameters)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = query;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    private static string Canonical(string? code)
    {
        if (code is null || code.Length > 90) throw new ShopException(400, "invalid_gift_code");
        var normalized = code.Trim().Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        if (normalized.Length != 39 || !normalized.StartsWith("DIF", StringComparison.Ordinal)
            || normalized.AsSpan(3).IndexOfAnyExcept("0123456789ABCDEF") >= 0)
            throw new ShopException(400, "invalid_gift_code");
        return normalized;
    }

    private static string Digest(string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(Canonical(code))));

    internal ShopGiftCodeIssue Issue(int gid, int quantity, int maxRedemptions, string? title,
        DateTimeOffset expiresAt)
    {
        var now = _clock();
        if (gid <= 0 || quantity is < 1 or > 10000 || maxRedemptions is < 1 or > 100000
            || expiresAt <= now || expiresAt > now.AddYears(1)
            || string.IsNullOrWhiteSpace(title) || title.Length > 80)
            throw new ShopException(400, "invalid_gift_code_offer");
        if (!_itemExists(gid)) throw new ShopException(409, "delivery_unavailable");
        EnsureSchema();
        using var db = Open();
        // 144 independent random bits; no user-chosen weak promo secrets.
        for (int attempts = 0; attempts < 3; attempts++)
        {
            string code = "DIF-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
            try
            {
                using var cmd = Sql(db, null, """
                    INSERT INTO ShopGiftCodes(Digest,Gid,Quantity,Title,ExpiresUtc,
                        MaxRedemptions,RedeemedCount,CreatedUtc)
                    VALUES($digest,$gid,$quantity,$title,$expires,$max,0,$created);
                    """, ("$digest", Digest(code)), ("$gid", gid),
                    ("$quantity", quantity), ("$title", title.Trim()),
                    ("$expires", expiresAt.ToUnixTimeSeconds()), ("$max", maxRedemptions),
                    ("$created", now.ToUnixTimeSeconds()));
                cmd.ExecuteNonQuery();
                return new(code, title.Trim(), gid, quantity, maxRedemptions, expiresAt);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                // Improbable digest collision; the code has never been exposed.
            }
        }
        throw new ShopException(503, "gift_code_unavailable");
    }

    internal ShopGiftCodeReceipt Redeem(long account, string? submitted)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        string digest = Digest(submitted ?? "");
        EnsureSchema();
        long now = _clock().ToUnixTimeSeconds();
        try
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            // Replaying the same code must return the original gift even if
            // its redemption allowance has since expired or reached zero.
            using (var existing = Sql(db, tx, """
                SELECT c.GiftId, p.Title, p.Gid, p.Quantity
                FROM ShopGiftCodeClaims c JOIN ShopGiftCodes p ON p.Digest=c.Digest
                WHERE c.Digest=$digest AND c.AccountId=$account;
                """, ("$digest", digest), ("$account", account)))
            using (var reader = existing.ExecuteReader())
                if (reader.Read()) return new(reader.GetInt32(0), reader.GetString(1),
                    reader.GetInt32(2), reader.GetInt32(3), Replayed: true);

            int gid, quantity; string title;
            using (var check = Sql(db, tx, """
                SELECT Gid,Quantity,Title FROM ShopGiftCodes
                WHERE Digest=$digest AND ExpiresUtc>$now AND RedeemedCount<MaxRedemptions;
                """, ("$digest", digest), ("$now", now)))
            using (var reader = check.ExecuteReader())
            {
                if (!reader.Read()) throw new ShopException(409, "gift_code_unavailable");
                gid = reader.GetInt32(0);
                quantity = reader.GetInt32(1);
                title = reader.GetString(2);
            }
            if (!_itemExists(gid)) throw new ShopException(409, "delivery_unavailable");
            using (var reserve = Sql(db, tx, """
                UPDATE ShopGiftCodes SET RedeemedCount=RedeemedCount+1 WHERE Digest=$digest
                AND RedeemedCount<MaxRedemptions AND ExpiresUtc>$now;
                """, ("$digest", digest), ("$now", now)))
                if (reserve.ExecuteNonQuery() != 1)
                    throw new ShopException(409, "gift_code_unavailable");

            int gift;
            using (var insert = Sql(db, tx, """
                INSERT INTO AccountGifts(AccountId,Gid,Quantity,Title,Description,Created)
                VALUES($account,$gid,$quantity,$title,'Dofus Infinite - code cadeau',$now);
                SELECT last_insert_rowid();
                """, ("$account", account), ("$gid", gid), ("$quantity", quantity),
                ("$title", title), ("$now", now)))
                gift = checked((int)(long)insert.ExecuteScalar()!);
            using (var receipt = Sql(db, tx, """
                INSERT INTO ShopGiftCodeClaims(Digest,AccountId,GiftId,ClaimedUtc)
                VALUES($digest,$account,$gift,$now);
                """, ("$digest", digest), ("$account", account), ("$gift", gift),
                ("$now", now)))
                receipt.ExecuteNonQuery();
            tx.Commit();
            return new(gift, title, gid, quantity, Replayed: false);
        }
        catch (SqliteException ex)
        {
            Console.WriteLine("[Shop gifts] Redemption could not commit (SQLite " + ex.SqliteErrorCode + ").");
            throw new ShopException(503, "gift_code_storage_unavailable");
        }
    }
}
