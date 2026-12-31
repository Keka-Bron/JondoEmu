using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The gifts waiting on an account: what the shop's gifts window lists and hands to one of its
    /// characters (see <see cref="Handlers.GiftHandler"/>).
    /// </summary>
    /// <remarks>
    /// On Ankama's servers they are what the account bought or was given -- the shop, the codes,
    /// the events. Here an administrator grants them from the F10 window. Kept in world.db, in a
    /// table created at first use, one row per gift, gone once it is handed out:
    /// <code>
    ///   AccountGifts (Id, AccountId, Gid, Quantity, Title, Description, Created)
    /// </code>
    /// </remarks>
    public static class Gifts
    {
        public sealed class Gift
        {
            public int Id { get; init; }
            public long AccountId { get; init; }
            public int Gid { get; init; }
            public int Quantity { get; init; }
            public string Title { get; init; } = "";
            public string Description { get; init; } = "";
            public int? BindingDays { get; init; }
            public bool AccountBound { get; init; }
        }

        private static readonly object _gate = new object();
        private static volatile bool _tableReady;

        /// <summary>Puts a gift on an account and returns its id, or 0 if it could not be stored.</summary>
        public static int Grant(long accountId, int gid, int quantity, string title, string description)
        {
            if (accountId <= 0 || gid <= 0 || quantity <= 0) return 0;
            try
            {
                EnsureTable();
                using var connection = Open();
                return Insert(connection, null, accountId, gid, quantity, title, description);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Gifts] Could not give {gid} to account {accountId}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The day the lottery counts by: the server's clock on the game's (Paris) time.</summary>
        internal static DateOnly LotteryDay(DateTimeOffset now)
            => DateOnly.FromDateTime(Jondo.Unity.World.Quests.QuestCriterion.OnParisClock(now.UtcDateTime));

        /// <summary>
        /// Spends the account's draw of the day, for a prize that is no gift. False when it was spent
        /// already: of two clicks at once only one gets it, and it is in the database, so neither
        /// another character, nor logging in again, nor a restart gives it back.
        /// </summary>
        internal static bool ReserveHavenBagLottery(long accountId, DateOnly day)
        {
            if (accountId <= 0) return false;
            try
            {
                EnsureTable();
                using var connection = Open();
                return Reserve(connection, null, accountId, day);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Gifts] Could not write down the lottery draw of account {accountId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Gives the draw of the day back: the machine could not hand its prize out.</summary>
        internal static void ReleaseHavenBagLottery(long accountId, DateOnly day)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM AccountHavenBagLottery WHERE AccountId = $account AND DrawDay = $day;";
                command.Parameters.AddWithValue("$account", accountId);
                command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Gifts] Could not give the lottery draw back to account {accountId}: {ex.Message}");
            }
        }

        private static bool Reserve(SqliteConnection connection, SqliteTransaction? transaction, long accountId, DateOnly day)
        {
            using var reserve = connection.CreateCommand();
            reserve.Transaction = transaction;
            reserve.CommandText = """
                INSERT INTO AccountHavenBagLottery (AccountId, DrawDay) VALUES ($account, $day)
                ON CONFLICT(AccountId) DO UPDATE SET DrawDay = excluded.DrawDay
                WHERE AccountHavenBagLottery.DrawDay < excluded.DrawDay;
                """;
            reserve.Parameters.AddWithValue("$account", accountId);
            reserve.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return reserve.ExecuteNonQuery() == 1;
        }

        /// <summary>Commit the daily draw and its gift together.</summary>
        internal static int GrantHavenBagLottery(long accountId, int gid, DateOnly day)
        {
            if (accountId <= 0 || gid <= 0) return 0;
            try
            {
                EnsureTable();
                using var connection = Open();
                using var transaction = connection.BeginTransaction();
                if (!Reserve(connection, transaction, accountId, day)) return 0;
                int id = Insert(connection, transaction, accountId, gid, 1, "Loterie du Havre-sac", "");
                if (id <= 0) return 0;
                transaction.Commit();
                return id;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Gifts] Could not grant a lottery gift to account {accountId}: {ex.Message}");
                return 0;
            }
        }

        private static int Insert(SqliteConnection connection, SqliteTransaction? transaction, long accountId,
                                  int gid, int quantity, string title, string description)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO AccountGifts (AccountId, Gid, Quantity, Title, Description, Created) " +
                                  "VALUES ($a, $g, $q, $t, $d, $c); SELECT last_insert_rowid();";
            command.Parameters.AddWithValue("$a", accountId);
            command.Parameters.AddWithValue("$g", gid);
            command.Parameters.AddWithValue("$q", quantity);
            command.Parameters.AddWithValue("$t", title ?? "");
            command.Parameters.AddWithValue("$d", description ?? "");
            command.Parameters.AddWithValue("$c", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return command.ExecuteScalar() is long id ? checked((int)id) : 0;
        }

        /// <summary>The account's gifts, oldest first.</summary>
        public static IReadOnlyList<Gift> Of(long accountId)
        {
            var found = new List<Gift>();
            if (accountId <= 0) return found;
            try
            {
                EnsureTable();
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Gid, Quantity, Title, Description, BindingDays, AccountBound FROM AccountGifts WHERE AccountId = $a ORDER BY Id;";
                command.Parameters.AddWithValue("$a", accountId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    found.Add(new Gift
                    {
                        Id = reader.GetInt32(0), AccountId = accountId, Gid = reader.GetInt32(1),
                        Quantity = reader.GetInt32(2), Title = reader.GetString(3), Description = reader.GetString(4),
                        BindingDays = reader.IsDBNull(5) ? null : reader.GetInt32(5), AccountBound = reader.GetInt64(6) != 0,
                    });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Gifts] Could not read the gifts of account {accountId}: {ex.Message}");
            }
            return found;
        }

        /// <summary>Takes one of the account's gifts away to hand it out; null if it has no such gift.</summary>
        public static Gift? Take(long accountId, int giftId)
        {
            lock (_gate)
            {
                Gift? gift = null;
                foreach (var g in Of(accountId))
                    if (g.Id == giftId) gift = g;
                if (gift == null) return null;
                try
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "DELETE FROM AccountGifts WHERE Id = $i AND AccountId = $a;";
                    command.Parameters.AddWithValue("$i", giftId);
                    command.Parameters.AddWithValue("$a", accountId);
                    return command.ExecuteNonQuery() > 0 ? gift : null;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Gifts] Could not take gift {giftId} of account {accountId}: {ex.Message}");
                    return null;
                }
            }
        }


        internal sealed record DeliveredItem(long Uid, int Gid, int Quantity, string Effects);
        internal sealed record Delivery(Gift Gift, long CharacterId, IReadOnlyList<DeliveredItem> Items,
            bool Replayed = false);

        /// <summary>
        /// Inserts every inventory row, records the receipt and consumes the gift in one commit.
        /// Failed storage leaves the gift pending; a retry after a lost response cannot grant it twice.
        /// The caller holds the destination's session turn when that character is online.
        /// </summary>
        internal static Delivery? Claim(long accountId, int giftId, long characterId)
        {
            if (accountId <= 0 || giftId <= 0 || characterId <= 0) return null;
            lock (_gate)
            {
                try
                {
                    EnsureTable();
                    using var connection = Open();
                    using var transaction = connection.BeginTransaction();
                    using (var owns = connection.CreateCommand())
                    {
                        owns.Transaction = transaction;
                        owns.CommandText = "SELECT 1 FROM Characters WHERE Id=$character AND AccountId=$account;";
                        owns.Parameters.AddWithValue("$character", characterId);
                        owns.Parameters.AddWithValue("$account", accountId);
                        if (owns.ExecuteScalar() is null) return null;
                    }
                    using (var receipt = connection.CreateCommand())
                    {
                        receipt.Transaction = transaction;
                        receipt.CommandText = "SELECT Receipt FROM AccountGiftClaims WHERE GiftId=$gift AND AccountId=$account;";
                        receipt.Parameters.AddWithValue("$gift", giftId);
                        receipt.Parameters.AddWithValue("$account", accountId);
                        if (receipt.ExecuteScalar() is string previous)
                            return System.Text.Json.JsonSerializer.Deserialize<Delivery>(previous) is { } known
                                ? known with { Replayed = true } : null;
                    }
                    Gift gift;
                    DateTimeOffset purchasedAt;
                    using (var read = connection.CreateCommand())
                    {
                        read.Transaction = transaction;
                        read.CommandText = "SELECT Gid,Quantity,Title,Description,Created,BindingDays,AccountBound FROM AccountGifts WHERE Id=$gift AND AccountId=$account;";
                        read.Parameters.AddWithValue("$gift", giftId);
                        read.Parameters.AddWithValue("$account", accountId);
                        using var reader = read.ExecuteReader();
                        if (!reader.Read()) return null;
                        gift = new Gift { Id = giftId, AccountId = accountId, Gid = reader.GetInt32(0),
                            Quantity = reader.GetInt32(1), Title = reader.GetString(2), Description = reader.GetString(3),
                            BindingDays = reader.IsDBNull(5) ? null : reader.GetInt32(5), AccountBound = reader.GetInt64(6) != 0 };
                        purchasedAt = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4));
                    }
                    var template = Forgemagic.TemplateOf(gift.Gid);
                    if (template is null || gift.Quantity <= 0) return null;
                    bool stacks = Forgemagic.Stacks(template);
                    if (!stacks && gift.Quantity > 10_000) return null;
                    int rows = stacks ? 1 : gift.Quantity;
                    int each = stacks ? gift.Quantity : 1;
                    var delivered = new List<DeliveredItem>();
                    for (int i = 0; i < rows; i++)
                    {
                        long uid = DatabaseManager.NextItemUid();
                        string effects = ApplyBinding(Forgemagic.Serialize(Forgemagic.Roll(template, Random.Shared)),
                            purchasedAt, gift.BindingDays, gift.AccountBound);
                        using var insert = connection.CreateCommand();
                        insert.Transaction = transaction;
                        insert.CommandText = """
                            INSERT INTO CharacterItems(CharacterId,Uid,Gid,Quantity,Position,Effects)
                            VALUES($character,$uid,$gid,$quantity,$bag,$effects);
                            """;
                        insert.Parameters.AddWithValue("$character", characterId);
                        insert.Parameters.AddWithValue("$uid", uid);
                        insert.Parameters.AddWithValue("$gid", gift.Gid);
                        insert.Parameters.AddWithValue("$quantity", each);
                        insert.Parameters.AddWithValue("$bag", Equipment.Bag);
                        insert.Parameters.AddWithValue("$effects", effects);
                        insert.ExecuteNonQuery();
                        delivered.Add(new(uid, gift.Gid, each, effects));
                    }
                    var result = new Delivery(gift, characterId, delivered.AsReadOnly());
                    using (var receipt = connection.CreateCommand())
                    {
                        receipt.Transaction = transaction;
                        receipt.CommandText = """
                            INSERT INTO AccountGiftClaims(GiftId,AccountId,CharacterId,Receipt,Claimed)
                            VALUES($gift,$account,$character,$receipt,$claimed);
                            """;
                        receipt.Parameters.AddWithValue("$gift", giftId);
                        receipt.Parameters.AddWithValue("$account", accountId);
                        receipt.Parameters.AddWithValue("$character", characterId);
                        receipt.Parameters.AddWithValue("$receipt", System.Text.Json.JsonSerializer.Serialize(result));
                        receipt.Parameters.AddWithValue("$claimed", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                        receipt.ExecuteNonQuery();
                    }
                    using (var consume = connection.CreateCommand())
                    {
                        consume.Transaction = transaction;
                        consume.CommandText = "DELETE FROM AccountGifts WHERE Id=$gift AND AccountId=$account;";
                        consume.Parameters.AddWithValue("$gift", giftId);
                        consume.Parameters.AddWithValue("$account", accountId);
                        if (consume.ExecuteNonQuery() != 1) return null;
                    }
                    transaction.Commit();
                    return result;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Gifts] Claim {giftId} did not commit ({ex.GetType().Name}).");
                    return null;
                }
            }
        }

        internal static string ApplyBinding(string effects, DateTimeOffset purchasedAt, int? bindingDays, bool accountBound)
        {
            effects = ItemBinding.OnPurchase(effects, purchasedAt);
            if (!bindingDays.HasValue && !accountBound) return effects;
            if (bindingDays is <= 0 or > 3_660 || (bindingDays.HasValue && accountBound))
                throw new InvalidDataException("Invalid gift binding.");
            var rows = Equipment.ParseEffects(effects)
                .Where(e => e.Effect is not ItemBinding.Account and not ItemBinding.ExchangeableOn).ToList();
            rows.Add(accountBound ? new Equipment.ItemEffect(ItemBinding.Account, 0, 0, 0)
                : new Equipment.ItemEffect(ItemBinding.ExchangeableOn,
                    purchasedAt.AddDays(bindingDays!.Value).ToUnixTimeSeconds(), 0, 0));
            return Forgemagic.Serialize(rows);
        }

        // Both existing gifts and shop-created gifts use this schema. A shared gate also makes
        // first use from HAAPI and the native game thread safe on an older database.
        internal static void EnsureBindingColumns(SqliteConnection connection)
        {
            lock (_gate)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var read = connection.CreateCommand())
                {
                    read.CommandText = "PRAGMA table_info(AccountGifts);";
                    using var reader = read.ExecuteReader();
                    while (reader.Read()) names.Add(reader.GetString(1));
                }
                foreach (var (name, definition) in new[]
                    { ("BindingDays", "INTEGER"), ("AccountBound", "INTEGER NOT NULL DEFAULT 0") })
                {
                    if (names.Contains(name)) continue;
                    using var add = connection.CreateCommand();
                    add.CommandText = $"ALTER TABLE AccountGifts ADD COLUMN {name} {definition};";
                    add.ExecuteNonQuery();
                }
            }
        }

        private static void EnsureTable()
        {
            if (_tableReady) return;
            lock (_gate)
            {
                if (_tableReady) return;
                using var connection = Open();
                using var create = connection.CreateCommand();
                create.CommandText = @"
                    CREATE TABLE IF NOT EXISTS AccountGifts (
                        Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                        AccountId   INTEGER NOT NULL,
                        Gid         INTEGER NOT NULL,
                        Quantity    INTEGER NOT NULL,
                        Title       TEXT NOT NULL,
                        Description TEXT NOT NULL,
                        Created     INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS AccountHavenBagLottery (
                        AccountId   INTEGER PRIMARY KEY,
                        DrawDay     TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS AccountGiftClaims (
                        GiftId      INTEGER PRIMARY KEY,
                        AccountId   INTEGER NOT NULL,
                        CharacterId INTEGER NOT NULL,
                        Receipt     TEXT NOT NULL,
                        Claimed     INTEGER NOT NULL);";
                create.ExecuteNonQuery();
                EnsureBindingColumns(connection);
                _tableReady = true;
            }
        }

        private static SqliteConnection Open()
        {
            var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            return connection;
        }
    }
}
