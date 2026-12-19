using DofusQoL.Core;

namespace DofusQoL.Modules.CrusherAndVault;

/// <summary>
/// Persists account-shared rune balances in isolated SQLite table dofus_qol_rune_vault.
/// </summary>
internal sealed class RuneVaultRepository
{
    private readonly QoLStorage _storage;
    private readonly object _gate = new();

    public RuneVaultRepository(QoLStorage storage)
    {
        _storage = storage;
        _storage.EnsureSchema(@"
            CREATE TABLE IF NOT EXISTS dofus_qol_rune_vault (
                AccountId    INTEGER NOT NULL,
                RuneGid      INTEGER NOT NULL,
                Quantity     INTEGER NOT NULL,
                UpdatedAtUtc TEXT    NOT NULL,
                PRIMARY KEY (AccountId, RuneGid)
            );
            CREATE INDEX IF NOT EXISTS idx_dofus_qol_rune_vault_account
                ON dofus_qol_rune_vault (AccountId);
        ");
    }

    public Dictionary<int, long> GetAll(long accountId)
    {
        var result = new Dictionary<int, long>();
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT RuneGid, Quantity FROM dofus_qol_rune_vault WHERE AccountId = $acc AND Quantity > 0;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetInt32(0)] = reader.GetInt64(1);
        }
        return result;
    }

    public long GetQuantity(long accountId, int runeGid)
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Quantity FROM dofus_qol_rune_vault WHERE AccountId = $acc AND RuneGid = $gid LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$gid", runeGid);
            object? scalar = cmd.ExecuteScalar();
            return scalar is long qty ? qty : (scalar != null ? Convert.ToInt64(scalar) : 0L);
        }
    }

    public void Add(long accountId, int runeGid, long delta)
    {
        if (delta <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            UpsertDelta(conn, tx, accountId, runeGid, delta, DateTime.UtcNow.ToString("O"));
            tx.Commit();
        }
    }

    public void AddBatch(long accountId, IReadOnlyDictionary<int, int> runes)
    {
        if (runes.Count == 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            string now = DateTime.UtcNow.ToString("O");
            foreach (var (gid, qty) in runes)
            {
                if (qty <= 0) continue;
                UpsertDelta(conn, tx, accountId, gid, qty, now);
            }
            tx.Commit();
        }
    }

    public bool TrySubtract(long accountId, int runeGid, long amount)
    {
        if (amount <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();

            long current = ReadQuantity(conn, tx, accountId, runeGid);
            if (current < amount)
                return false;

            long next = current - amount;
            if (next == 0)
            {
                using var del = conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM dofus_qol_rune_vault WHERE AccountId = $acc AND RuneGid = $gid;";
                del.Parameters.AddWithValue("$acc", accountId);
                del.Parameters.AddWithValue("$gid", runeGid);
                del.ExecuteNonQuery();
            }
            else
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE dofus_qol_rune_vault SET Quantity = $qty, UpdatedAtUtc = $at WHERE AccountId = $acc AND RuneGid = $gid;";
                upd.Parameters.AddWithValue("$qty", next);
                upd.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
                upd.Parameters.AddWithValue("$acc", accountId);
                upd.Parameters.AddWithValue("$gid", runeGid);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
            return true;
        }
    }

    public bool TryFuse(long accountId, int sourceGid, long sourceCost, int resultGid, long resultGain)
    {
        if (sourceCost <= 0 || resultGain <= 0 || sourceGid == resultGid) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();

            long current = ReadQuantity(conn, tx, accountId, sourceGid);
            if (current < sourceCost)
                return false;

            long next = current - sourceCost;
            string now = DateTime.UtcNow.ToString("O");
            if (next == 0)
            {
                using var del = conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM dofus_qol_rune_vault WHERE AccountId = $acc AND RuneGid = $gid;";
                del.Parameters.AddWithValue("$acc", accountId);
                del.Parameters.AddWithValue("$gid", sourceGid);
                del.ExecuteNonQuery();
            }
            else
            {
                using var upd = conn.CreateCommand();
                upd.Transaction = tx;
                upd.CommandText = "UPDATE dofus_qol_rune_vault SET Quantity = $qty, UpdatedAtUtc = $at WHERE AccountId = $acc AND RuneGid = $gid;";
                upd.Parameters.AddWithValue("$qty", next);
                upd.Parameters.AddWithValue("$at", now);
                upd.Parameters.AddWithValue("$acc", accountId);
                upd.Parameters.AddWithValue("$gid", sourceGid);
                upd.ExecuteNonQuery();
            }

            UpsertDelta(conn, tx, accountId, resultGid, resultGain, now);
            tx.Commit();
            return true;
        }
    }

    public (long TotalConsumed, long TotalCreated) TryFuseAll(
        long accountId,
        IReadOnlyDictionary<int, (int ResultGid, int RequiredQty)> fusionMap,
        HashSet<int>? allowedSourceGids = null)
    {
        if (fusionMap.Count == 0) return (0L, 0L);
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();

            var original = new Dictionary<int, long>();
            using (var read = conn.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = "SELECT RuneGid, Quantity FROM dofus_qol_rune_vault WHERE AccountId = $acc AND Quantity > 0;";
                read.Parameters.AddWithValue("$acc", accountId);
                using var reader = read.ExecuteReader();
                while (reader.Read())
                    original[reader.GetInt32(0)] = reader.GetInt64(1);
            }

            if (original.Count == 0)
                return (0L, 0L);

            var balances = new Dictionary<int, long>(original);
            long totalConsumed = 0;
            long totalCreated = 0;

            for (int pass = 0; pass < 16; pass++)
            {
                long passCreated = 0;
                foreach (int gid in balances.Keys.OrderBy(k => k).ToList())
                {
                    if (allowedSourceGids != null && !allowedSourceGids.Contains(gid))
                        continue;
                    if (!balances.TryGetValue(gid, out long qty) || qty <= 0)
                        continue;
                    if (!fusionMap.TryGetValue(gid, out var recipe) || recipe.RequiredQty <= 1 || recipe.ResultGid == gid)
                        continue;
                    if (qty < recipe.RequiredQty)
                        continue;

                    long crafts = qty / recipe.RequiredQty;
                    long consumed = crafts * recipe.RequiredQty;
                    balances[gid] = qty - consumed;
                    balances[recipe.ResultGid] = balances.GetValueOrDefault(recipe.ResultGid) + crafts;
                    totalConsumed += consumed;
                    totalCreated += crafts;
                    passCreated += crafts;
                }
                if (passCreated == 0)
                    break;
            }

            if (totalCreated == 0)
                return (0L, 0L);

            string now = DateTime.UtcNow.ToString("O");
            foreach (var (gid, next) in balances)
            {
                long prev = original.GetValueOrDefault(gid);
                if (next == prev) continue;

                if (next <= 0)
                {
                    using var del = conn.CreateCommand();
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM dofus_qol_rune_vault WHERE AccountId = $acc AND RuneGid = $gid;";
                    del.Parameters.AddWithValue("$acc", accountId);
                    del.Parameters.AddWithValue("$gid", gid);
                    del.ExecuteNonQuery();
                }
                else
                {
                    using var upsert = conn.CreateCommand();
                    upsert.Transaction = tx;
                    upsert.CommandText = @"
                        INSERT INTO dofus_qol_rune_vault (AccountId, RuneGid, Quantity, UpdatedAtUtc)
                        VALUES ($acc, $gid, $qty, $at)
                        ON CONFLICT(AccountId, RuneGid) DO UPDATE SET
                            Quantity = excluded.Quantity,
                            UpdatedAtUtc = excluded.UpdatedAtUtc;";
                    upsert.Parameters.AddWithValue("$acc", accountId);
                    upsert.Parameters.AddWithValue("$gid", gid);
                    upsert.Parameters.AddWithValue("$qty", next);
                    upsert.Parameters.AddWithValue("$at", now);
                    upsert.ExecuteNonQuery();
                }
            }

            tx.Commit();
            return (totalConsumed, totalCreated);
        }
    }

    private static long ReadQuantity(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, long accountId, int runeGid)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Quantity FROM dofus_qol_rune_vault WHERE AccountId = $acc AND RuneGid = $gid LIMIT 1;";
        cmd.Parameters.AddWithValue("$acc", accountId);
        cmd.Parameters.AddWithValue("$gid", runeGid);
        object? scalar = cmd.ExecuteScalar();
        return scalar is long qty ? qty : (scalar != null ? Convert.ToInt64(scalar) : 0L);
    }

    private static void UpsertDelta(Microsoft.Data.Sqlite.SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, long accountId, int runeGid, long delta, string now)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = @"
            INSERT INTO dofus_qol_rune_vault (AccountId, RuneGid, Quantity, UpdatedAtUtc)
            VALUES ($acc, $gid, $qty, $at)
            ON CONFLICT(AccountId, RuneGid) DO UPDATE SET
                Quantity = Quantity + excluded.Quantity,
                UpdatedAtUtc = excluded.UpdatedAtUtc;";
        cmd.Parameters.AddWithValue("$acc", accountId);
        cmd.Parameters.AddWithValue("$gid", runeGid);
        cmd.Parameters.AddWithValue("$qty", delta);
        cmd.Parameters.AddWithValue("$at", now);
        cmd.ExecuteNonQuery();
    }
}
