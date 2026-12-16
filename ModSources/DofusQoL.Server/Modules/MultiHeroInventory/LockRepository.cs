using DofusQoL.Core;

namespace DofusQoL.Modules.MultiHeroInventory;

/// <summary>
/// Persists locked ObjectUIDs in SQLite table dofus_qol_locked_items.
/// </summary>
internal sealed class LockRepository
{
    private readonly QoLStorage _storage;
    private readonly object _gate = new();

    public LockRepository(QoLStorage storage)
    {
        _storage = storage;
        _storage.EnsureSchema(@"
            CREATE TABLE IF NOT EXISTS dofus_qol_locked_items (
                AccountId   INTEGER NOT NULL,
                CharacterId INTEGER NOT NULL,
                ObjectUID   INTEGER NOT NULL,
                LockedAtUtc TEXT    NOT NULL,
                PRIMARY KEY (AccountId, CharacterId, ObjectUID)
            );
            CREATE INDEX IF NOT EXISTS idx_dofus_qol_locked_account_char
                ON dofus_qol_locked_items (AccountId, CharacterId);
        ");
    }

    public HashSet<long> GetLockedUids(long accountId, long characterId)
    {
        var result = new HashSet<long>();
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT ObjectUID FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$char", characterId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(reader.GetInt64(0));
        }
        return result;
    }

    public bool IsLocked(long accountId, long characterId, long objectUid)
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char AND ObjectUID = $uid LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$char", characterId);
            cmd.Parameters.AddWithValue("$uid", objectUid);
            return cmd.ExecuteScalar() != null;
        }
    }

    public bool ToggleLock(long accountId, long characterId, long objectUid)
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var check = conn.CreateCommand();
            check.CommandText = "SELECT 1 FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char AND ObjectUID = $uid LIMIT 1;";
            check.Parameters.AddWithValue("$acc", accountId);
            check.Parameters.AddWithValue("$char", characterId);
            check.Parameters.AddWithValue("$uid", objectUid);

            bool exists = check.ExecuteScalar() != null;
            if (exists)
            {
                using var del = conn.CreateCommand();
                del.CommandText = "DELETE FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char AND ObjectUID = $uid;";
                del.Parameters.AddWithValue("$acc", accountId);
                del.Parameters.AddWithValue("$char", characterId);
                del.Parameters.AddWithValue("$uid", objectUid);
                del.ExecuteNonQuery();
                return false;
            }

            using var ins = conn.CreateCommand();
            ins.CommandText = @"
                INSERT OR REPLACE INTO dofus_qol_locked_items (AccountId, CharacterId, ObjectUID, LockedAtUtc)
                VALUES ($acc, $char, $uid, $at);";
            ins.Parameters.AddWithValue("$acc", accountId);
            ins.Parameters.AddWithValue("$char", characterId);
            ins.Parameters.AddWithValue("$uid", objectUid);
            ins.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O"));
            ins.ExecuteNonQuery();
            return true;
        }
    }

    public void PruneMissing(long accountId, long characterId, HashSet<long> liveUids)
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var read = conn.CreateCommand();
            read.CommandText = "SELECT ObjectUID FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char;";
            read.Parameters.AddWithValue("$acc", accountId);
            read.Parameters.AddWithValue("$char", characterId);

            var stale = new List<long>();
            using (var reader = read.ExecuteReader())
            {
                while (reader.Read())
                {
                    long uid = reader.GetInt64(0);
                    if (!liveUids.Contains(uid))
                        stale.Add(uid);
                }
            }

            if (stale.Count == 0) return;

            using var tx = conn.BeginTransaction();
            foreach (long uid in stale)
            {
                using var del = conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM dofus_qol_locked_items WHERE AccountId = $acc AND CharacterId = $char AND ObjectUID = $uid;";
                del.Parameters.AddWithValue("$acc", accountId);
                del.Parameters.AddWithValue("$char", characterId);
                del.Parameters.AddWithValue("$uid", uid);
                del.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
}
