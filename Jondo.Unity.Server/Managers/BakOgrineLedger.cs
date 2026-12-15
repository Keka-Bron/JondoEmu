using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Ogrines earned on the Kama exchange remain in the account wallet, but are
/// linked and expire after 90 days. All mutations run in the caller's SQLite
/// transaction so the native shop and exchange cannot spend the same coins.
/// Legacy balances with no lots are unlinked; no migration guesses their source.
/// </summary>
internal static class BakOgrineLedger
{
    internal const long MaximumBalance = 180_000;
    internal const int LinkedLifetimeDays = 90;

    internal static void EnsureSchema(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS AccountShopWallets(
                AccountId INTEGER PRIMARY KEY,
                Ogrines INTEGER NOT NULL DEFAULT 0 CHECK(Ogrines>=0 AND Ogrines<=1000000000000));
            CREATE TABLE IF NOT EXISTS BakLinkedOgrineLots(
                Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL,
                Remaining INTEGER NOT NULL CHECK(Remaining>=0),
                CreatedUtc INTEGER NOT NULL, ExpiresUtc INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_BakLinkedOgrines_AccountExpiry
                ON BakLinkedOgrineLots(AccountId,ExpiresUtc);
            """;
        cmd.ExecuteNonQuery();
    }

    private static long Number(SqliteConnection db, SqliteTransaction? tx, string sql,
        params (string Name, object Value)[] parameters)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    internal static long Total(SqliteConnection db, SqliteTransaction? tx, long account)
        => Number(db, tx, "SELECT Ogrines FROM AccountShopWallets WHERE AccountId=$a;",
            ("$a", account));

    internal static long EffectiveBalance(SqliteConnection db, SqliteTransaction? tx, long account, long now)
    {
        long expired = Number(db, tx, """
            SELECT COALESCE(SUM(Remaining),0) FROM BakLinkedOgrineLots
            WHERE AccountId=$a AND ExpiresUtc<=$t;
            """, ("$a", account), ("$t", now));
        return Math.Max(0, Total(db, tx, account) - expired);
    }

    internal static long Linked(SqliteConnection db, SqliteTransaction? tx, long account)
        => Number(db, tx, """
            SELECT COALESCE(SUM(Remaining),0) FROM BakLinkedOgrineLots
            WHERE AccountId=$a AND Remaining>0;
            """, ("$a", account));

    /// <summary>Removes expiry exactly once, including when a client restarts after day 90.</summary>
    internal static void Expire(SqliteConnection db, SqliteTransaction tx, long account, long now)
    {
        long expired = Number(db, tx, """
            SELECT COALESCE(SUM(Remaining),0) FROM BakLinkedOgrineLots
            WHERE AccountId=$a AND ExpiresUtc<=$t;
            """, ("$a", account), ("$t", now));
        if (expired != 0)
        {
            using var debit = db.CreateCommand();
            debit.Transaction = tx;
            debit.CommandText = """
                UPDATE AccountShopWallets
                SET Ogrines=MAX(0,Ogrines-$q)
                WHERE AccountId=$a;
                """;
            debit.Parameters.AddWithValue("$a", account);
            debit.Parameters.AddWithValue("$q", expired);
            debit.ExecuteNonQuery();
        }
        using var cleanup = db.CreateCommand();
        cleanup.Transaction = tx;
        cleanup.CommandText = """
            DELETE FROM BakLinkedOgrineLots
            WHERE AccountId=$a AND (Remaining=0 OR ExpiresUtc<=$t);
            """;
        cleanup.Parameters.AddWithValue("$a", account);
        cleanup.Parameters.AddWithValue("$t", now);
        cleanup.ExecuteNonQuery();
    }

    internal static long Tradeable(SqliteConnection db, SqliteTransaction tx, long account, long now)
    {
        Expire(db, tx, account, now);
        return Math.Max(0, Total(db, tx, account) - Linked(db, tx, account));
    }

    internal static void SpendTradeable(SqliteConnection db, SqliteTransaction tx,
        long account, long amount, long now)
    {
        if (amount < 1 || amount > MaximumBalance)
            throw new ShopException(400, "invalid_ogrine_amount");
        if (Tradeable(db, tx, account, now) < amount)
            throw new ShopException(402, "insufficient_unlinked_ogrines");
        Debit(db, tx, account, amount);
    }

    private static void Debit(SqliteConnection db, SqliteTransaction tx, long account, long amount)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE AccountShopWallets SET Ogrines=Ogrines-$q
            WHERE AccountId=$a AND Ogrines>=$q;
            """;
        cmd.Parameters.AddWithValue("$a", account);
        cmd.Parameters.AddWithValue("$q", amount);
        if (cmd.ExecuteNonQuery() != 1)
            throw new ShopException(402, "insufficient_ogrines");
    }

    /// <summary>Normal shop/services spending uses linked lots first, oldest expiry first.</summary>
    internal static void SpendForShop(SqliteConnection db, SqliteTransaction tx,
        long account, long amount, long now)
    {
        if (amount < 0) throw new ShopException(400, "invalid_ogrine_amount");
        Expire(db, tx, account, now);
        if (Total(db, tx, account) < amount)
            throw new ShopException(402, "insufficient_ogrines");
        long remaining = amount;
        using (var select = db.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = """
                SELECT Id,Remaining FROM BakLinkedOgrineLots
                WHERE AccountId=$a AND Remaining>0 ORDER BY ExpiresUtc,Id;
                """;
            select.Parameters.AddWithValue("$a", account);
            var lots = new List<(long Id, long Amount)>();
            using (var reader = select.ExecuteReader())
                while (reader.Read()) lots.Add((reader.GetInt64(0), reader.GetInt64(1)));
            foreach (var (id, available) in lots)
            {
                if (remaining <= 0) break;
                long take = Math.Min(remaining, available);
                using var change = db.CreateCommand();
                change.Transaction = tx;
                change.CommandText = """
                    UPDATE BakLinkedOgrineLots SET Remaining=Remaining-$q
                    WHERE Id=$id AND AccountId=$a AND Remaining>=$q;
                    """;
                change.Parameters.AddWithValue("$q", take);
                change.Parameters.AddWithValue("$id", id);
                change.Parameters.AddWithValue("$a", account);
                if (change.ExecuteNonQuery() != 1) throw new ShopException(409, "wallet_changed");
                remaining -= take;
            }
        }
        if (amount > 0) Debit(db, tx, account, amount);
    }

    internal static void Credit(SqliteConnection db, SqliteTransaction tx,
        long account, long amount, long now, bool linked)
    {
        if (amount <= 0 || amount > MaximumBalance)
            throw new ShopException(400, "invalid_ogrine_amount");
        Expire(db, tx, account, now);
        using var credit = db.CreateCommand();
        credit.Transaction = tx;
        credit.CommandText = """
            INSERT INTO AccountShopWallets(AccountId,Ogrines)
            VALUES($a,$q)
            ON CONFLICT(AccountId) DO UPDATE SET Ogrines=Ogrines+excluded.Ogrines
            WHERE Ogrines <= $max-excluded.Ogrines;
            """;
        credit.Parameters.AddWithValue("$a", account);
        credit.Parameters.AddWithValue("$q", amount);
        // Canceling an already funded offer must always refund its own escrow,
        // even if a separate shop purchase grew the unrelated unlinked wallet.
        credit.Parameters.AddWithValue("$max", linked ? MaximumBalance : ShopCatalog.MaximumAmount);
        if (credit.ExecuteNonQuery() != 1) throw new ShopException(409, "wallet_limit");
        if (!linked) return;
        using var lot = db.CreateCommand();
        lot.Transaction = tx;
        lot.CommandText = """
            INSERT INTO BakLinkedOgrineLots(AccountId,Remaining,CreatedUtc,ExpiresUtc)
            VALUES($a,$q,$now,$expiry);
            """;
        lot.Parameters.AddWithValue("$a", account);
        lot.Parameters.AddWithValue("$q", amount);
        lot.Parameters.AddWithValue("$now", now);
        lot.Parameters.AddWithValue("$expiry", checked(now + LinkedLifetimeDays * 86400L));
        lot.ExecuteNonQuery();
    }
}
