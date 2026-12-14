using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>Purchased character slots apply to every server category on the account.</summary>
public static class CharacterSlotEntitlements
{
    internal const int MaximumSlots = 32;

    // Preserve the operator's existing base allowance; buying a slot must never lower it.
    internal static int BaseSlots => Math.Clamp(ServerSettings.Current.CharacterSlots, 1, MaximumSlots);

    public static int LimitFor(long accountId)
    {
        if (accountId <= 0) return BaseSlots;
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        EnsureSchema(connection);
        return LimitFor(connection, null, accountId, BaseSlots);
    }

    internal static void EnsureSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS AccountCharacterSlots (
                AccountId INTEGER PRIMARY KEY,
                ExtraSlots INTEGER NOT NULL CHECK(ExtraSlots >= 0 AND ExtraSlots <= 31)
            );
            """;
        command.ExecuteNonQuery();
    }

    internal static int LimitFor(SqliteConnection connection, SqliteTransaction? transaction,
        long accountId, int baseSlots)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT ExtraSlots FROM AccountCharacterSlots WHERE AccountId = $account;";
        command.Parameters.AddWithValue("$account", accountId);
        long extra = Convert.ToInt64(command.ExecuteScalar() ?? 0L);
        return (int)Math.Min(MaximumSlots, Math.Clamp(baseSlots, 1, MaximumSlots) + Math.Max(0L, extra));
    }

    /// <summary>The shop calls this inside its debit, receipt and delivery transaction.</summary>
    internal static void Grant(SqliteConnection connection, SqliteTransaction transaction,
        long accountId, int quantity)
        => Grant(connection, transaction, accountId, quantity, BaseSlots);

    internal static void Grant(SqliteConnection connection, SqliteTransaction transaction,
        long accountId, int quantity, int baseSlots)
    {
        if (accountId <= 0 || quantity <= 0)
            throw new ShopException(400, "invalid_character_slots");
        int maximumExtra = MaximumSlots - Math.Clamp(baseSlots, 1, MaximumSlots);
        if (quantity > maximumExtra)
            throw new ShopException(409, "character_slot_limit");

        // The conditional UPSERT makes the cap part of the same write as the increment.
        // Another checkout cannot pass a stale read and exceed the purchased allowance.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO AccountCharacterSlots(AccountId, ExtraSlots) VALUES($account, $quantity)
            ON CONFLICT(AccountId) DO UPDATE SET ExtraSlots = ExtraSlots + $quantity
            WHERE ExtraSlots <= $maximum - $quantity;
            """;
        command.Parameters.AddWithValue("$account", accountId);
        command.Parameters.AddWithValue("$quantity", quantity);
        command.Parameters.AddWithValue("$maximum", maximumExtra);
        if (command.ExecuteNonQuery() != 1)
            throw new ShopException(409, "character_slot_limit");
    }
}
