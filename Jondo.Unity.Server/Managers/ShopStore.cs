using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

internal sealed record ShopWallet(long JondoCoins, long Ogrines);
internal sealed record ShopCart(string Id, long AccountId, long CharacterId, string CatalogVersion,
    IReadOnlyList<ShopLine> Lines, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string? OrderId);
internal sealed record ShopOrderLine(string ArticleId, string Name, int Quantity, long UnitPrice,
    IReadOnlyList<ShopDelivery> Deliveries);
internal sealed record ShopOrder(string Id, long AccountId, long CharacterId, string CartId,
    ShopCurrency Currency, long Amount, IReadOnlyList<ShopOrderLine> Lines, IReadOnlyList<int> GiftIds,
    long GrantedOgrines, int SubscriptionDays, DateTimeOffset CreatedAt, bool Replayed = false);

/// <summary>One SQLite commit owns payment, receipt, stock/quota consumption and durable delivery.</summary>
internal sealed class ShopStore
{
    private static readonly Lazy<ShopStore> Current = new(() => new(DatabaseManager.WorldConnectionString,
        gid => Forgemagic.TemplateOf(gid) is not null,
        account => DateTimeOffset.TryParse(DatabaseManager.GetRawSubscriptionEnd(account),
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ? end : null));
    internal static ShopStore Live => Current.Value;
    private readonly string _connectionString;
    private readonly Func<int, bool> _itemExists;
    private readonly Func<long, DateTimeOffset?> _baseSubscription;
    private readonly Func<int, bool> _themeExists;
    private readonly object _schemaGate = new();
    private bool _ready;
    internal ShopStore(string connectionString, Func<int, bool> itemExists,
        Func<long, DateTimeOffset?>? baseSubscription = null, Func<int, bool>? themeExists = null)
    {
        _connectionString = connectionString;
        _itemExists = itemExists;
        _baseSubscription = baseSubscription ?? (_ => null);
        _themeExists = themeExists ?? Merkasako.IsTheme;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
    private void EnsureSchema()
    {
        lock (_schemaGate)
        {
            if (_ready) return;
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS AccountShopWallets(
                    AccountId INTEGER PRIMARY KEY,
                    Ogrines INTEGER NOT NULL DEFAULT 0 CHECK(Ogrines >= 0 AND Ogrines <= 1000000000000));
                CREATE TABLE IF NOT EXISTS AccountShopSubscriptions(
                    AccountId INTEGER PRIMARY KEY, EndUtc INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS ShopCarts(
                    Id TEXT PRIMARY KEY, AccountId INTEGER NOT NULL, CharacterId INTEGER NOT NULL,
                    CatalogVersion TEXT NOT NULL, Lines TEXT NOT NULL,
                    CreatedUtc INTEGER NOT NULL, ExpiresUtc INTEGER NOT NULL, OrderId TEXT);
                CREATE INDEX IF NOT EXISTS IX_ShopCarts_Account ON ShopCarts(AccountId,ExpiresUtc);
                CREATE TABLE IF NOT EXISTS ShopOrders(
                    Id TEXT PRIMARY KEY, AccountId INTEGER NOT NULL, CharacterId INTEGER NOT NULL,
                    CartId TEXT NOT NULL, Currency INTEGER NOT NULL, Amount INTEGER NOT NULL CHECK(Amount >= 0),
                    CatalogVersion TEXT NOT NULL, Receipt TEXT NOT NULL, CreatedUtc INTEGER NOT NULL,
                    UNIQUE(AccountId,CartId));
                CREATE TABLE IF NOT EXISTS ShopOrderLines(
                    OrderId TEXT NOT NULL, AccountId INTEGER NOT NULL, ArticleId TEXT NOT NULL,
                    Quantity INTEGER NOT NULL CHECK(Quantity > 0), UnitPrice INTEGER NOT NULL CHECK(UnitPrice >= 0),
                    PRIMARY KEY(OrderId,ArticleId));
                CREATE INDEX IF NOT EXISTS IX_ShopOrderLines_Article ON ShopOrderLines(ArticleId,AccountId);
                CREATE TABLE IF NOT EXISTS AccountGifts(
                    Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL,
                    Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL,
                    Title TEXT NOT NULL, Description TEXT NOT NULL, Created INTEGER NOT NULL);
                """;
            command.ExecuteNonQuery();
            Gifts.EnsureBindingColumns(connection);
            HavenBagAccess.EnsureSchema(connection);
            CharacterSlotEntitlements.EnsureSchema(connection);
            _ready = true;
        }
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Key, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (key, value) in parameters)
            command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        return command;
    }

    private static void Owns(SqliteConnection connection, SqliteTransaction? transaction, long account, long character)
    {
        if (account <= 0 || character <= 0) throw new ShopException(401, "authentication_required");
        using var owns = Command(connection, transaction,
            "SELECT 1 FROM Characters WHERE Id=$character AND AccountId=$account;",
            ("$character", character), ("$account", account));
        if (owns.ExecuteScalar() is null) throw new ShopException(403, "character_not_owned");
    }

    internal ShopWallet GetWallet(long account, long character = 0)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        EnsureSchema();
        using var connection = Open();
        long coins = 0;
        if (character != 0)
        {
            Owns(connection, null, account, character);
            using var coin = Command(connection, null, """
                SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems
                WHERE CharacterId=$character AND Gid=$gid AND Position=$bag AND Quantity>0;
                """, ("$character", character), ("$gid", JondoCoin.TemplateId), ("$bag", Equipment.Bag));
            coins = Convert.ToInt64(coin.ExecuteScalar());
        }
        using var wallet = Command(connection, null,
            "SELECT Ogrines FROM AccountShopWallets WHERE AccountId=$account;", ("$account", account));
        return new(coins, Convert.ToInt64(wallet.ExecuteScalar() ?? 0L));
    }

    internal ShopCart CreateCart(long account, long character, IEnumerable<ShopLine> lines, ShopCatalog? catalog = null)
    {
        catalog ??= ShopCatalog.Live;
        var now = DateTimeOffset.UtcNow;
        var valid = catalog.ValidateLines(lines, now, allowEmpty: true);
        EnsureSchema();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        Owns(connection, transaction, account, character);
        using var count = Command(connection, transaction, """
            SELECT COUNT(*) FROM ShopCarts WHERE AccountId=$account AND OrderId IS NULL AND ExpiresUtc>$now;
            """, ("$account", account), ("$now", now.ToUnixTimeSeconds()));
        if (Convert.ToInt64(count.ExecuteScalar()) >= 20) throw new ShopException(429, "too_many_carts");
        var cart = new ShopCart(Guid.NewGuid().ToString("N"), account, character, catalog.Fingerprint,
            valid, now, now.AddHours(1), null);
        using var insert = Command(connection, transaction, """
            INSERT INTO ShopCarts(Id,AccountId,CharacterId,CatalogVersion,Lines,CreatedUtc,ExpiresUtc)
            VALUES($id,$account,$character,$version,$lines,$created,$expires);
            """, ("$id", cart.Id), ("$account", account), ("$character", character),
            ("$version", cart.CatalogVersion), ("$lines", JsonSerializer.Serialize(cart.Lines)),
            ("$created", now.ToUnixTimeSeconds()), ("$expires", cart.ExpiresAt.ToUnixTimeSeconds()));
        insert.ExecuteNonQuery();
        transaction.Commit();
        return cart;
    }

    internal ShopCart GetCart(long account, string id)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (!ShopCatalog.ValidId(id)) throw new ShopException(404, "cart_not_found");
        EnsureSchema();
        using var connection = Open();
        return ReadCart(connection, null, account, id);
    }

    private static ShopCart ReadCart(SqliteConnection connection, SqliteTransaction? transaction, long account, string id)
    {
        using var read = Command(connection, transaction, """
            SELECT CharacterId,CatalogVersion,Lines,CreatedUtc,ExpiresUtc,OrderId
            FROM ShopCarts WHERE Id=$id AND AccountId=$account;
            """, ("$id", id), ("$account", account));
        using var reader = read.ExecuteReader();
        if (!reader.Read()) throw new ShopException(404, "cart_not_found");
        return new(id, account, reader.GetInt64(0), reader.GetString(1),
            JsonSerializer.Deserialize<ShopLine[]>(reader.GetString(2)) ?? [],
            DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)),
            DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5));
    }

    internal ShopCart UpdateCart(long account, string id, IEnumerable<ShopLine> lines, ShopCatalog? catalog = null)
    {
        catalog ??= ShopCatalog.Live;
        var now = DateTimeOffset.UtcNow;
        var valid = catalog.ValidateLines(lines, now, allowEmpty: true);
        EnsureSchema();
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var cart = ReadCart(connection, transaction, account, id);
        if (cart.OrderId is not null) throw new ShopException(409, "cart_already_ordered");
        if (cart.ExpiresAt <= now) throw new ShopException(410, "cart_expired");
        using var update = Command(connection, transaction, """
            UPDATE ShopCarts SET Lines=$lines,CatalogVersion=$version
            WHERE Id=$id AND AccountId=$account AND OrderId IS NULL;
            """, ("$lines", JsonSerializer.Serialize(valid)), ("$version", catalog.Fingerprint),
            ("$id", id), ("$account", account));
        if (update.ExecuteNonQuery() != 1) throw new ShopException(409, "cart_changed");
        transaction.Commit();
        return cart with { Lines = valid, CatalogVersion = catalog.Fingerprint };
    }

    internal ShopOrder GetOrder(long account, string id)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        EnsureSchema();
        using var connection = Open();
        using var read = Command(connection, null,
            "SELECT Receipt FROM ShopOrders WHERE Id=$id AND AccountId=$account;",
            ("$id", id), ("$account", account));
        return ReadReceipt(read) ?? throw new ShopException(404, "order_not_found");
    }

    private static ShopOrder? ReadReceipt(SqliteCommand command) => command.ExecuteScalar() is string json
        ? JsonSerializer.Deserialize<ShopOrder>(json) ?? throw new InvalidDataException("Invalid stored shop receipt.")
        : null;

    internal ShopOrder Purchase(long account, long character, string cartId, ShopCurrency currency,
        ShopCatalog? catalog = null, ShopCart? expectedCart = null, long? expectedAmount = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (!ShopCatalog.ValidId(cartId) || !Enum.IsDefined(currency))
            throw new ShopException(400, "invalid_order");
        if ((expectedCart is null) != (expectedAmount is null))
            throw new ShopException(400, "invalid_order_quote");
        catalog ??= ShopCatalog.Live;
        EnsureSchema();
        var now = DateTimeOffset.UtcNow;
        // auth.db is read before taking the world write lock; the entitlement itself lives in world.db.
        var baseSubscription = _baseSubscription(account);
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            Owns(connection, transaction, account, character);
            var cart = ReadCart(connection, transaction, account, cartId);
            if (cart.CharacterId != character) throw new ShopException(409, "active_character_changed");
            using (var existing = Command(connection, transaction,
                "SELECT Receipt FROM ShopOrders WHERE AccountId=$account AND CartId=$cart;",
                ("$account", account), ("$cart", cartId)))
            {
                if (ReadReceipt(existing) is { } receipt)
                {
                    if (receipt.Currency != currency) throw new ShopException(409, "order_payment_conflict");
                    if (expectedAmount.HasValue && expectedAmount.Value != receipt.Amount)
                        throw new ShopException(409, "price_changed");
                    return receipt with { Replayed = true };
                }
            }
            if (cart.OrderId is not null) throw new ShopException(409, "cart_already_ordered");
            // HTTP has already checked the buyer's immutable article/quantity confirmation.
            // Compare that server snapshot under the same write transaction as debit/delivery:
            // a concurrent cart edit must not change either the amount or the purchased contents.
            // A committed receipt is recovered above, before consulting an unpaid quote again.
            if (expectedCart is not null && (expectedCart.Id != cart.Id
                || expectedCart.AccountId != account || expectedCart.CharacterId != character
                || expectedCart.CatalogVersion != cart.CatalogVersion
                || !expectedCart.Lines.SequenceEqual(cart.Lines)))
                throw new ShopException(409, "cart_changed");
            if (cart.ExpiresAt <= now) throw new ShopException(410, "cart_expired");
            if (cart.CatalogVersion != catalog.Fingerprint) throw new ShopException(409, "catalogue_changed");
            long total = catalog.Total(cart.Lines, currency, now);
            if (expectedAmount.HasValue && expectedAmount.Value != total)
                throw new ShopException(409, "price_changed");
            var ordered = new List<ShopOrderLine>();
            long ogrines = 0;
            long itemUnits = 0;
            int subscriptionDays = 0;
            foreach (var line in cart.Lines)
            {
                var article = catalog.Find(line.ArticleId)!;
                foreach (var delivery in article.Deliveries)
                {
                    long count = checked(delivery.Quantity * line.Quantity);
                    if (count > ShopCatalog.MaximumAmount) throw new ShopException(400, "delivery_limit");
                    switch (delivery.Kind)
                    {
                        case "item":
                            itemUnits = checked(itemUnits + count);
                            if (itemUnits > 10_000 || !_itemExists(delivery.Gid))
                                throw new ShopException(409, "delivery_unavailable");
                            break;
                        case "ogrines": ogrines = checked(ogrines + count); break;
                        case "subscriptionDays": subscriptionDays = checked(subscriptionDays + (int)count); break;
                        case "havenbagTheme":
                            if (count != 1 || !_themeExists(delivery.Gid)) throw new ShopException(409, "delivery_unavailable");
                            HavenBagAccess.RequireThemeAvailable(connection, transaction, account, delivery.Gid);
                            break;
                        case "havenbagRooms":
                            if (count > HavenBagAccess.MaximumRooms - HavenBagAccess.BaseRooms)
                                throw new ShopException(409, "havenbag_room_limit");
                            break;
                        case "characterSlots":
                            if (count > CharacterSlotEntitlements.MaximumSlots)
                                throw new ShopException(409, "character_slot_limit");
                            break;
                        default: throw new ShopException(409, "delivery_unavailable");
                    }
                }
                CheckAvailability(connection, transaction, account, article, line.Quantity);
                ordered.Add(new(article.Id, article.Name, line.Quantity, article.Price(currency)!.Value,
                    Array.AsReadOnly(article.Deliveries)));
            }
            if (ogrines > ShopCatalog.MaximumAmount) throw new ShopException(400, "delivery_limit");
            if (currency == ShopCurrency.JondoCoins) DebitCoins(connection, transaction, character, total);
            else
            {
                using var debit = Command(connection, transaction, """
                    UPDATE AccountShopWallets SET Ogrines=Ogrines-$amount
                    WHERE AccountId=$account AND Ogrines >= $amount;
                    """, ("$amount", total), ("$account", account));
                if (debit.ExecuteNonQuery() != 1) throw new ShopException(402, "insufficient_ogrines");
            }
            if (ogrines > 0)
            {
                using var credit = Command(connection, transaction, """
                    INSERT INTO AccountShopWallets(AccountId,Ogrines) VALUES($account,$amount)
                    ON CONFLICT(AccountId) DO UPDATE SET Ogrines=AccountShopWallets.Ogrines+excluded.Ogrines
                    WHERE AccountShopWallets.Ogrines <= $maximum-excluded.Ogrines;
                    """, ("$account", account), ("$amount", ogrines), ("$maximum", ShopCatalog.MaximumAmount));
                if (credit.ExecuteNonQuery() != 1) throw new ShopException(409, "wallet_limit");
            }
            if (subscriptionDays > 0)
                ExtendSubscription(connection, transaction, account, subscriptionDays, now, baseSubscription);
            foreach (var line in ordered)
                foreach (var delivery in line.Deliveries)
                {
                    if (delivery.Kind == "havenbagTheme")
                        HavenBagAccess.GrantTheme(connection, transaction, account, delivery.Gid);
                    else if (delivery.Kind == "havenbagRooms")
                        HavenBagAccess.GrantRooms(connection, transaction, account, checked((int)(delivery.Quantity * line.Quantity)));
                    else if (delivery.Kind == "characterSlots")
                        CharacterSlotEntitlements.Grant(connection, transaction, account, checked((int)(delivery.Quantity * line.Quantity)));
                }
            var gifts = new List<int>();
            foreach (var line in ordered)
                foreach (var delivery in line.Deliveries.Where(d => d.Kind == "item"))
                {
                    using var gift = Command(connection, transaction, """
                        INSERT INTO AccountGifts(AccountId,Gid,Quantity,Title,Description,Created,BindingDays,AccountBound)
                        VALUES($account,$gid,$quantity,$title,$description,$created,$binding,$bound);
                        SELECT last_insert_rowid();
                        """, ("$account", account), ("$gid", delivery.Gid),
                        ("$quantity", checked(delivery.Quantity * line.Quantity)),
                        ("$title", delivery.Name ?? line.Name), ("$description", "Dofus Infinite"),
                        ("$created", now.ToUnixTimeSeconds()), ("$binding", delivery.BindingDays),
                        ("$bound", delivery.AccountBound ? 1 : 0));
                    gifts.Add(checked((int)(long)gift.ExecuteScalar()!));
                }
            var order = new ShopOrder(Guid.NewGuid().ToString("N"), account, character, cartId, currency,
                total, ordered.AsReadOnly(), gifts.AsReadOnly(), ogrines, subscriptionDays, now);
            using (var receipt = Command(connection, transaction, """
                INSERT INTO ShopOrders(Id,AccountId,CharacterId,CartId,Currency,Amount,CatalogVersion,Receipt,CreatedUtc)
                VALUES($id,$account,$character,$cart,$currency,$amount,$version,$receipt,$created);
                """, ("$id", order.Id), ("$account", account), ("$character", character), ("$cart", cartId),
                ("$currency", (int)currency), ("$amount", total), ("$version", catalog.Fingerprint),
                ("$receipt", JsonSerializer.Serialize(order)), ("$created", now.ToUnixTimeSeconds())))
                receipt.ExecuteNonQuery();
            foreach (var line in ordered)
            {
                using var record = Command(connection, transaction, """
                    INSERT INTO ShopOrderLines(OrderId,AccountId,ArticleId,Quantity,UnitPrice)
                    VALUES($order,$account,$article,$quantity,$price);
                    """, ("$order", order.Id), ("$account", account), ("$article", line.ArticleId),
                    ("$quantity", line.Quantity), ("$price", line.UnitPrice));
                record.ExecuteNonQuery();
            }
            using (var close = Command(connection, transaction,
                "UPDATE ShopCarts SET OrderId=$order WHERE Id=$cart AND AccountId=$account AND OrderId IS NULL;",
                ("$order", order.Id), ("$cart", cartId), ("$account", account)))
                if (close.ExecuteNonQuery() != 1) throw new ShopException(409, "cart_changed");
            transaction.Commit();
            return order;
        }
        catch (OverflowException) { throw new ShopException(400, "amount_limit"); }
        catch (SqliteException ex)
        {
            Console.WriteLine($"[Shop] Purchase could not commit (SQLite {ex.SqliteErrorCode}).");
            throw new ShopException(503, "storage_unavailable");
        }
    }

    private static void CheckAvailability(SqliteConnection connection, SqliteTransaction transaction,
        long account, ShopArticle article, int quantity)
    {
        if (article.Stock.HasValue)
        {
            using var sold = Command(connection, transaction,
                "SELECT COALESCE(SUM(Quantity),0) FROM ShopOrderLines WHERE ArticleId=$article;",
                ("$article", article.Id));
            if (Convert.ToInt64(sold.ExecuteScalar()) > article.Stock.Value - quantity)
                throw new ShopException(409, "out_of_stock");
        }
        if (article.PerAccountLimit.HasValue)
        {
            using var bought = Command(connection, transaction, """
                SELECT COALESCE(SUM(Quantity),0) FROM ShopOrderLines
                WHERE ArticleId=$article AND AccountId=$account;
                """, ("$article", article.Id), ("$account", account));
            if (Convert.ToInt64(bought.ExecuteScalar()) > article.PerAccountLimit.Value - quantity)
                throw new ShopException(409, "account_purchase_limit");
        }
    }

    private static void DebitCoins(SqliteConnection connection, SqliteTransaction transaction, long character, long amount)
    {
        var stacks = new List<(long Uid, long Quantity)>();
        using (var select = Command(connection, transaction, """
            SELECT Uid,Quantity FROM CharacterItems
            WHERE CharacterId=$character AND Gid=$gid AND Position=$bag AND Quantity>0 ORDER BY Uid;
            """, ("$character", character), ("$gid", JondoCoin.TemplateId), ("$bag", Equipment.Bag)))
        using (var reader = select.ExecuteReader())
            while (reader.Read()) stacks.Add((reader.GetInt64(0), reader.GetInt64(1)));
        if (stacks.Sum(s => s.Quantity) < amount) throw new ShopException(402, "insufficient_jondo_coins");
        long remaining = amount;
        foreach (var stack in stacks)
        {
            if (remaining == 0) break;
            long take = Math.Min(remaining, stack.Quantity);
            using var debit = Command(connection, transaction, """
                UPDATE CharacterItems SET Quantity=Quantity-$amount
                WHERE CharacterId=$character AND Uid=$uid AND Gid=$gid AND Position=$bag AND Quantity=$expected;
                """, ("$amount", take), ("$character", character), ("$uid", stack.Uid),
                ("$gid", JondoCoin.TemplateId), ("$bag", Equipment.Bag), ("$expected", stack.Quantity));
            if (debit.ExecuteNonQuery() != 1) throw new ShopException(409, "inventory_changed");
            using var empty = Command(connection, transaction,
                "DELETE FROM CharacterItems WHERE CharacterId=$character AND Uid=$uid AND Quantity=0;",
                ("$character", character), ("$uid", stack.Uid));
            empty.ExecuteNonQuery();
            remaining -= take;
        }
    }

    private static void ExtendSubscription(SqliteConnection connection, SqliteTransaction transaction,
        long account, int days, DateTimeOffset now, DateTimeOffset? baseline)
    {
        using var read = Command(connection, transaction,
            "SELECT EndUtc FROM AccountShopSubscriptions WHERE AccountId=$account;", ("$account", account));
        long old = Convert.ToInt64(read.ExecuteScalar() ?? 0L);
        long from = Math.Max(now.ToUnixTimeSeconds(), Math.Max(old, baseline?.ToUnixTimeSeconds() ?? 0));
        long end = checked(from + checked((long)days * 86_400));
        if (end > int.MaxValue) throw new ShopException(409, "subscription_limit");
        using var extend = Command(connection, transaction, """
            INSERT INTO AccountShopSubscriptions(AccountId,EndUtc) VALUES($account,$end)
            ON CONFLICT(AccountId) DO UPDATE SET EndUtc=excluded.EndUtc;
            """, ("$account", account), ("$end", end));
        extend.ExecuteNonQuery();
    }

    /// <summary>A read-only overlay; old installations without the shop table keep their existing date.</summary>
    internal string SubscriptionEnd(long account, string baseline)
    {
        if (account <= 0) return baseline;
        try
        {
            using var connection = Open();
            using var exists = Command(connection, null,
                "SELECT 1 FROM sqlite_master WHERE type='table' AND name='AccountShopSubscriptions';");
            if (exists.ExecuteScalar() is null) return baseline;
            using var read = Command(connection, null,
                "SELECT EndUtc FROM AccountShopSubscriptions WHERE AccountId=$account;", ("$account", account));
            if (read.ExecuteScalar() is not long value) return baseline;
            var end = DateTimeOffset.FromUnixTimeSeconds(value);
            if (DateTimeOffset.TryParse(baseline, CultureInfo.InvariantCulture, DateTimeStyles.None, out var previous)
                && previous >= end) return baseline;
            return end.ToString(Network.Subscription.Format, CultureInfo.InvariantCulture);
        }
        catch (SqliteException) { return baseline; }
    }
}
