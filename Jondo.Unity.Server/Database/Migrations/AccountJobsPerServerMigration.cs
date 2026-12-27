using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Database.Migrations;

/// <summary>
/// Copies legacy per-character profession progress (<c>CharacterJobs</c>) into the shared
/// account-and-server table (<c>AccountJobs</c>), keeping the highest experience per
/// (AccountId, ServerId, JobId). The legacy table is left intact for safe rollback.
/// </summary>
internal static class AccountJobsPerServerMigration
{
    internal const string Name = "20261227-account-jobs-per-server";

    /// <summary>Applies to an open world connection; false when already recorded.</summary>
    internal static bool Apply(SqliteConnection connection, int defaultServerId)
    {
        if (connection.State != ConnectionState.Open)
            throw new InvalidOperationException("The world database connection must already be open.");

        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS JondoMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS AccountJobs (
                AccountId INTEGER NOT NULL,
                ServerId INTEGER NOT NULL,
                JobId INTEGER NOT NULL,
                Experience INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (AccountId, ServerId, JobId)
            );
            SELECT 1 FROM JondoMigrations WHERE Name = $name;";
        command.Parameters.AddWithValue("$name", Name);
        if (command.ExecuteScalar() != null)
        {
            transaction.Commit();
            return false;
        }

        command.Parameters.Clear();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'CharacterJobs';";
        bool hasLegacy = command.ExecuteScalar() != null;
        if (hasLegacy)
        {
            command.CommandText = @"
                INSERT INTO AccountJobs (AccountId, ServerId, JobId, Experience)
                SELECT c.AccountId, COALESCE(c.ServerId, $defaultServer), j.JobId, MAX(j.Experience)
                FROM CharacterJobs j
                JOIN Characters c ON c.Id = j.CharacterId
                GROUP BY c.AccountId, COALESCE(c.ServerId, $defaultServer), j.JobId
                ON CONFLICT(AccountId, ServerId, JobId) DO UPDATE SET
                    Experience = MAX(AccountJobs.Experience, excluded.Experience);";
            command.Parameters.AddWithValue("$defaultServer", defaultServerId);
            command.ExecuteNonQuery();
        }

        command.Parameters.Clear();
        command.CommandText = "INSERT INTO JondoMigrations (Name, AppliedAt) VALUES ($name, $at);";
        command.Parameters.AddWithValue("$name", Name);
        command.Parameters.AddWithValue("$at", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }
}
