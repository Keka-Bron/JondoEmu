using DofusQoL.Core;

namespace DofusQoL.Modules.TeamHub;

/// <summary>
/// Isolated SQLite persistence for Stage 4 Team Hub preferences (Zaap favorites and per-account
/// post-combat auto-heal toggle) inside mods/data/dofus-qol/dofus_qol.db.
/// Never touches world.db.
/// </summary>
internal sealed class TeamHubRepository
{
    private readonly QoLStorage _storage;
    private readonly object _gate = new();

    public TeamHubRepository(QoLStorage storage)
    {
        _storage = storage;
        _storage.EnsureSchema(@"
            CREATE TABLE IF NOT EXISTS dofus_qol_zaap_favorites (
                AccountId    INTEGER NOT NULL,
                MapId        INTEGER NOT NULL,
                CreatedAtUtc TEXT    NOT NULL,
                PRIMARY KEY (AccountId, MapId)
            );
            CREATE INDEX IF NOT EXISTS idx_dofus_qol_zaap_favorites_account
                ON dofus_qol_zaap_favorites (AccountId);

            CREATE TABLE IF NOT EXISTS dofus_qol_account_prefs (
                AccountId                 INTEGER PRIMARY KEY,
                AutoHealEnabled           INTEGER NOT NULL DEFAULT 1,
                DungeonSkipEnabled        INTEGER NOT NULL DEFAULT 1,
                FreeDungeonEntryEnabled   INTEGER NOT NULL DEFAULT 1,
                UniversalWorkbenchEnabled INTEGER NOT NULL DEFAULT 1,
                AccountWideJobsEnabled    INTEGER NOT NULL DEFAULT 1,
                UpdatedAtUtc              TEXT    NOT NULL
            );
        ");
        EnsureAccountPrefsColumns();
    }

    private void EnsureAccountPrefsColumns()
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            bool hasDungeonSkip = false;
            bool hasFreeDungeonEntry = false;
            bool hasUniversalWorkbench = false;
            bool hasAccountWideJobs = false;
            using (var info = conn.CreateCommand())
            {
                info.CommandText = "PRAGMA table_info(dofus_qol_account_prefs);";
                using var reader = info.ExecuteReader();
                while (reader.Read())
                {
                    string col = reader.GetString(1);
                    if (string.Equals(col, "DungeonSkipEnabled", StringComparison.OrdinalIgnoreCase))
                        hasDungeonSkip = true;
                    else if (string.Equals(col, "FreeDungeonEntryEnabled", StringComparison.OrdinalIgnoreCase))
                        hasFreeDungeonEntry = true;
                    else if (string.Equals(col, "UniversalWorkbenchEnabled", StringComparison.OrdinalIgnoreCase))
                        hasUniversalWorkbench = true;
                    else if (string.Equals(col, "AccountWideJobsEnabled", StringComparison.OrdinalIgnoreCase))
                        hasAccountWideJobs = true;
                }
            }

            if (!hasDungeonSkip)
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE dofus_qol_account_prefs ADD COLUMN DungeonSkipEnabled INTEGER NOT NULL DEFAULT 1;";
                alter.ExecuteNonQuery();
            }

            if (!hasFreeDungeonEntry)
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE dofus_qol_account_prefs ADD COLUMN FreeDungeonEntryEnabled INTEGER NOT NULL DEFAULT 1;";
                alter.ExecuteNonQuery();
            }

            if (!hasUniversalWorkbench)
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE dofus_qol_account_prefs ADD COLUMN UniversalWorkbenchEnabled INTEGER NOT NULL DEFAULT 1;";
                alter.ExecuteNonQuery();
            }

            if (!hasAccountWideJobs)
            {
                using var alter = conn.CreateCommand();
                alter.CommandText = "ALTER TABLE dofus_qol_account_prefs ADD COLUMN AccountWideJobsEnabled INTEGER NOT NULL DEFAULT 1;";
                alter.ExecuteNonQuery();
            }
        }
    }

    public HashSet<long> GetFavoriteZaaps(long accountId)
    {
        var result = new HashSet<long>();
        if (accountId <= 0) return result;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT MapId FROM dofus_qol_zaap_favorites WHERE AccountId = $acc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result.Add(reader.GetInt64(0));
        }
        return result;
    }

    public bool ToggleFavoriteZaap(long accountId, long mapId)
    {
        if (accountId <= 0 || mapId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();

            bool exists;
            using (var check = conn.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = "SELECT 1 FROM dofus_qol_zaap_favorites WHERE AccountId = $acc AND MapId = $map LIMIT 1;";
                check.Parameters.AddWithValue("$acc", accountId);
                check.Parameters.AddWithValue("$map", mapId);
                exists = check.ExecuteScalar() != null;
            }

            if (exists)
            {
                using var del = conn.CreateCommand();
                del.Transaction = tx;
                del.CommandText = "DELETE FROM dofus_qol_zaap_favorites WHERE AccountId = $acc AND MapId = $map;";
                del.Parameters.AddWithValue("$acc", accountId);
                del.Parameters.AddWithValue("$map", mapId);
                del.ExecuteNonQuery();
                tx.Commit();
                return false;
            }

            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO dofus_qol_zaap_favorites (AccountId, MapId, CreatedAtUtc) VALUES ($acc, $map, $now);";
            ins.Parameters.AddWithValue("$acc", accountId);
            ins.Parameters.AddWithValue("$map", mapId);
            ins.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            ins.ExecuteNonQuery();
            tx.Commit();
            return true;
        }
    }

    public bool GetAutoHealEnabled(long accountId)
    {
        if (accountId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT AutoHealEnabled FROM dofus_qol_account_prefs WHERE AccountId = $acc LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value) return true;
            return Convert.ToInt64(scalar) != 0;
        }
    }

    public void SetAutoHealEnabled(long accountId, bool enabled)
    {
        if (accountId <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO dofus_qol_account_prefs (AccountId, AutoHealEnabled, DungeonSkipEnabled, FreeDungeonEntryEnabled, UniversalWorkbenchEnabled, AccountWideJobsEnabled, UpdatedAtUtc)
                VALUES ($acc, $val, 1, 1, 1, 1, $now)
                ON CONFLICT(AccountId) DO UPDATE SET
                    AutoHealEnabled = excluded.AutoHealEnabled,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$val", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public bool GetDungeonSkipEnabled(long accountId)
    {
        if (accountId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT DungeonSkipEnabled FROM dofus_qol_account_prefs WHERE AccountId = $acc LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value) return true;
            return Convert.ToInt64(scalar) != 0;
        }
    }

    public void SetDungeonSkipEnabled(long accountId, bool enabled)
    {
        if (accountId <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO dofus_qol_account_prefs (AccountId, AutoHealEnabled, DungeonSkipEnabled, FreeDungeonEntryEnabled, UniversalWorkbenchEnabled, AccountWideJobsEnabled, UpdatedAtUtc)
                VALUES ($acc, 1, $val, 1, 1, 1, $now)
                ON CONFLICT(AccountId) DO UPDATE SET
                    DungeonSkipEnabled = excluded.DungeonSkipEnabled,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$val", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public bool GetFreeDungeonEntryEnabled(long accountId)
    {
        if (accountId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT FreeDungeonEntryEnabled FROM dofus_qol_account_prefs WHERE AccountId = $acc LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value) return true;
            return Convert.ToInt64(scalar) != 0;
        }
    }

    public void SetFreeDungeonEntryEnabled(long accountId, bool enabled)
    {
        if (accountId <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO dofus_qol_account_prefs (AccountId, AutoHealEnabled, DungeonSkipEnabled, FreeDungeonEntryEnabled, UniversalWorkbenchEnabled, AccountWideJobsEnabled, UpdatedAtUtc)
                VALUES ($acc, 1, 1, $val, 1, 1, $now)
                ON CONFLICT(AccountId) DO UPDATE SET
                    FreeDungeonEntryEnabled = excluded.FreeDungeonEntryEnabled,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$val", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public bool GetUniversalWorkbenchEnabled(long accountId)
    {
        if (accountId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT UniversalWorkbenchEnabled FROM dofus_qol_account_prefs WHERE AccountId = $acc LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value) return true;
            return Convert.ToInt64(scalar) != 0;
        }
    }

    public void SetUniversalWorkbenchEnabled(long accountId, bool enabled)
    {
        if (accountId <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO dofus_qol_account_prefs (AccountId, AutoHealEnabled, DungeonSkipEnabled, FreeDungeonEntryEnabled, UniversalWorkbenchEnabled, AccountWideJobsEnabled, UpdatedAtUtc)
                VALUES ($acc, 1, 1, 1, $val, 1, $now)
                ON CONFLICT(AccountId) DO UPDATE SET
                    UniversalWorkbenchEnabled = excluded.UniversalWorkbenchEnabled,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$val", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public bool GetAccountWideJobsEnabled(long accountId)
    {
        if (accountId <= 0) return false;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT AccountWideJobsEnabled FROM dofus_qol_account_prefs WHERE AccountId = $acc LIMIT 1;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            object? scalar = cmd.ExecuteScalar();
            if (scalar == null || scalar == DBNull.Value) return true;
            return Convert.ToInt64(scalar) != 0;
        }
    }

    public void SetAccountWideJobsEnabled(long accountId, bool enabled)
    {
        if (accountId <= 0) return;
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO dofus_qol_account_prefs (AccountId, AutoHealEnabled, DungeonSkipEnabled, FreeDungeonEntryEnabled, UniversalWorkbenchEnabled, AccountWideJobsEnabled, UpdatedAtUtc)
                VALUES ($acc, 1, 1, 1, 1, $val, $now)
                ON CONFLICT(AccountId) DO UPDATE SET
                    AccountWideJobsEnabled = excluded.AccountWideJobsEnabled,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;";
            cmd.Parameters.AddWithValue("$acc", accountId);
            cmd.Parameters.AddWithValue("$val", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public bool GetStoredUniversalWorkbenchDefault()
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using (var countCmd = conn.CreateCommand())
            {
                countCmd.CommandText = "SELECT COUNT(1) FROM dofus_qol_account_prefs;";
                long count = Convert.ToInt64(countCmd.ExecuteScalar() ?? 0L);
                if (count == 0) return true;
            }

            using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT EXISTS(SELECT 1 FROM dofus_qol_account_prefs WHERE UniversalWorkbenchEnabled != 0);";
            return Convert.ToInt64(existsCmd.ExecuteScalar() ?? 0L) != 0;
        }
    }

    public bool GetStoredFreeDungeonEntryDefault()
    {
        lock (_gate)
        {
            using var conn = _storage.OpenConnection();
            using (var countCmd = conn.CreateCommand())
            {
                countCmd.CommandText = "SELECT COUNT(1) FROM dofus_qol_account_prefs;";
                long count = Convert.ToInt64(countCmd.ExecuteScalar() ?? 0L);
                if (count == 0) return true;
            }

            using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT EXISTS(SELECT 1 FROM dofus_qol_account_prefs WHERE FreeDungeonEntryEnabled != 0);";
            return Convert.ToInt64(existsCmd.ExecuteScalar() ?? 0L) != 0;
        }
    }
}
