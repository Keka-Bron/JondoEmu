using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Core;
using Jondo.Unity.Server.Database;
using Microsoft.Data.Sqlite;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers;

internal sealed record AccountServicePrice(string Currency, long Amount);
internal sealed record AccountServiceOffer(string ArticleId, string Kind, string Name, AccountServicePrice[] Prices);
internal sealed record DeletedCharacterOption(long Id, string Name, int Level, int Breed, int Sex, int ServerId,
    DateTimeOffset DeletedAt, bool NeedsRename, bool Eligible, string? Reason);
internal sealed record AccountServicesState(long AccountId, string Nickname, string Tag, DateTimeOffset? NicknameAvailableAt,
    long Ogrines, long? ActiveCharacterId, string? ActiveCharacterName, long JondoCoins,
    AccountServiceOffer[] Offers, DeletedCharacterOption[] DeletedCharacters, int CharacterCount, int CharacterLimit)
{
    public bool Ok => true;
    public bool DeletedCharactersTruncated { get; init; }
}
internal sealed record AccountServiceQuote(string Id, string Kind, string ArticleId, string Currency, long Amount,
    DateTimeOffset ExpiresAt, string Summary, string? Nickname, string? Tag, long? DeletedCharacterId, string? RestoredName,
    long? PayerCharacterId, string? PayerCharacterName);
internal sealed record AccountServiceReceipt(string Id, string QuoteId, string Kind, string Currency, long Amount,
    string Summary, string? Nickname, string? Tag, long? RestoredCharacterId);

/// <summary>Account service effect, wallet debit and immutable receipt share one world transaction.</summary>
internal sealed class AccountServicesStore
{
    private static readonly Lazy<AccountServicesStore> Current = new(() => new(DatabaseManager.WorldConnectionString,
        Paths.AuthConnectionString, () => ShopCatalog.Live, () => DateTimeOffset.UtcNow,
        () => CharacterSlotEntitlements.BaseSlots,
        () => DatabaseManager.GetServers().FirstOrDefault(s => s.IsDefault)?.Id ?? DatabaseManager.DefaultServerId));
    internal static AccountServicesStore Live => Current.Value;
    internal static readonly TimeSpan QuoteLifetime = TimeSpan.FromHours(1);
    internal static readonly TimeSpan NicknameCooldown = TimeSpan.FromDays(30);
    private readonly string _world, _auth;
    private readonly Func<ShopCatalog> _catalog;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<int> _baseSlots, _server;
    private sealed record Parameters(string? Nickname, string? Tag, long? CharacterId, string? RestoredName,
        string? Generation, string? ArchiveHash, string? PayerCharacterName = null);
    private sealed record SavedQuote(AccountServiceQuote View, long AccountId, long PayerCharacterId,
        string Fingerprint, Parameters Parameters, string? ReceiptId);

    internal AccountServicesStore(string world, string auth, Func<ShopCatalog> catalog,
        Func<DateTimeOffset>? clock = null, Func<int>? baseSlots = null, Func<int>? serverId = null)
    {
        _world = world; _auth = auth; _catalog = catalog;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _baseSlots = baseSlots ?? (() => CharacterSlotEntitlements.BaseSlots);
        _server = serverId ?? (() => DatabaseManager.DefaultServerId);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_world).WithNames();
        try
        {
            connection.Open();
            AccountPublicIdentity.EnsureSchema(connection);
            CharacterArchives.EnsureSchema(connection);
            CharacterSlotEntitlements.EnsureSchema(connection);
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS AccountShopWallets(
                    AccountId INTEGER PRIMARY KEY,Ogrines INTEGER NOT NULL DEFAULT 0
                    CHECK(Ogrines>=0 AND Ogrines<=1000000000000));
                CREATE TABLE IF NOT EXISTS AccountServiceQuotes(
                    Id TEXT PRIMARY KEY,AccountId INTEGER NOT NULL,Kind TEXT NOT NULL,ArticleId TEXT NOT NULL,
                    Currency TEXT NOT NULL,Amount INTEGER NOT NULL,CreatedUtc INTEGER NOT NULL,ExpiresUtc INTEGER NOT NULL,
                    PayerCharacterId INTEGER NOT NULL,Parameters TEXT NOT NULL,Fingerprint TEXT NOT NULL,
                    ReservedName TEXT,ReceiptId TEXT);
                CREATE INDEX IF NOT EXISTS IX_AccountServiceQuotes_Reservation
                    ON AccountServiceQuotes(ReservedName,ExpiresUtc);
                CREATE TABLE IF NOT EXISTS AccountServiceReceipts(
                    Id TEXT PRIMARY KEY,QuoteId TEXT NOT NULL UNIQUE,AccountId INTEGER NOT NULL,
                    CreatedUtc INTEGER NOT NULL,Body TEXT NOT NULL);
                """;
            command.ExecuteNonQuery();
            BakOgrineLedger.EnsureSchema(connection);
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    internal AccountServicesState State(long account, long activeCharacter = 0, int serverId = 0)
    {
        lock (AccountPublicIdentity.Gate)
        {
            using var connection = Open();
            if (serverId <= 0) serverId = _server();
            string legacy = AccountName(account);
            var identity = AccountPublicIdentity.Read(connection, null, account);
            var now = _clock();
            DateTimeOffset? available = identity is null ? null
                : DateTimeOffset.FromUnixTimeSeconds(identity.ChangedUtc).Add(NicknameCooldown);
            if (available <= now) available = null;
            string? activeName = activeCharacter > 0 ? OwnedCharacterName(connection, null, account, activeCharacter) : null;
            if (activeName is null) activeCharacter = 0;
            int limit = CharacterSlotEntitlements.LimitFor(connection, null, account, _baseSlots());
            var deleted = new List<DeletedCharacterOption>();
            var archives = CharacterArchives.ListMetadata(connection, null, account);
            var serverCounts = new Dictionary<int, int>();
            foreach (var archive in archives.Take(CharacterArchives.MaximumListed))
            {
                bool rename = NameTaken(connection, null, archive.Name);
                if (!serverCounts.TryGetValue(archive.ServerId, out int count))
                    serverCounts[archive.ServerId] = count = CharacterCount(connection, null, account, archive.ServerId);
                // This list is a bounded preview. The complete snapshot is read and checked only at quote/payment.
                string? reason = archive.Level <= 20 ? "restoration_level_too_low"
                    : archive.ServerId <= 0 ? "restoration_unavailable"
                    : count >= limit ? "character_slot_limit" : null;
                deleted.Add(new(archive.CharacterId, archive.Name, archive.Level, archive.Breed, archive.Sex,
                    archive.ServerId, DateTimeOffset.FromUnixTimeSeconds(archive.DeletedUtc), rename, reason is null, reason));
            }
            var offers = new List<AccountServiceOffer>();
            foreach (string kind in new[] { "nickname", "restoreCharacter" })
            {
                try
                {
                    var article = Offer(kind, now);
                    var prices = new List<AccountServicePrice>();
                    if (article.Price(ShopCurrency.JondoCoins) is long jc) prices.Add(new("JC", jc));
                    if (article.Price(ShopCurrency.Ogrines) is long og) prices.Add(new("OGR", og));
                    offers.Add(new(article.Id, kind, article.Name, prices.ToArray()));
                }
                catch (ShopException) { }
            }
            return new(account, identity?.Nickname ?? legacy, identity?.Tag ?? LegacyTag(account), available,
                Ogrines(connection, null, account), activeCharacter > 0 ? activeCharacter : null, activeName,
                activeCharacter > 0 ? Coins(connection, null, activeCharacter) : 0, offers.ToArray(), deleted.ToArray(),
                CharacterCount(connection, null, account, serverId), limit)
                { DeletedCharactersTruncated = archives.Count > CharacterArchives.MaximumListed };
        }
    }

    internal AccountServiceQuote Quote(long account, string kind, string currency, string? nickname = null,
        long deletedCharacterId = 0, string? restoredName = null, long activeCharacter = 0)
    {
        lock (AccountPublicIdentity.Gate)
        {
            string legacy = AccountName(account);
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            var now = _clock();
            var article = Offer(kind, now);
            ShopCurrency tender = Currency(currency);
            long amount = article.Price(tender) ?? throw new ShopException(400, "currency_unavailable");
            if (amount <= 0) throw new ShopException(409, "service_unavailable");
            long payer = 0;
            if (tender == ShopCurrency.JondoCoins)
            {
                if (activeCharacter <= 0 || OwnedCharacterName(connection, transaction, account, activeCharacter) is null)
                    throw new ShopException(409, "active_character_required");
                payer = activeCharacter;
            }
            Parameters parameters;
            string? reservation = null;
            if (kind == "nickname")
            {
                nickname = (nickname ?? "").Trim().Normalize(NormalizationForm.FormC);
                ValidateNickname(connection, transaction, account, legacy, nickname, now);
                parameters = new(nickname, RandomNumberGenerator.GetInt32(1000, 10000).ToString(CultureInfo.InvariantCulture),
                    null, null, null, null);
                reservation = AccountPublicIdentity.Normalize(nickname);
                using var expire = connection.CreateCommand();
                expire.Transaction = transaction;
                expire.CommandText = "UPDATE AccountServiceQuotes SET ExpiresUtc=$now WHERE AccountId=$account "
                    + "AND Kind='nickname' AND ReceiptId IS NULL;";
                expire.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
                expire.Parameters.AddWithValue("$account", account);
                expire.ExecuteNonQuery();
            }
            else
            {
                var archive = CharacterArchives.Read(connection, transaction, account, deletedCharacterId);
                CharacterArchives.Validate(connection, transaction, archive);
                EnsureSlots(connection, transaction, account, archive.ServerId);
                string name = RestorationName(connection, transaction, archive.Name, restoredName);
                parameters = new(null, null, archive.CharacterId, name, archive.Generation, archive.Hash);
            }
            if (payer > 0) parameters = parameters with { PayerCharacterName = OwnedCharacterName(connection, transaction, account, payer) };
            string id = Guid.NewGuid().ToString("N");
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AccountServiceQuotes(Id,AccountId,Kind,ArticleId,Currency,Amount,CreatedUtc,ExpiresUtc,
                    PayerCharacterId,Parameters,Fingerprint,ReservedName)
                VALUES($id,$account,$kind,$article,$currency,$amount,$created,$expires,$payer,$parameters,$fingerprint,$reserved);
                """;
            insert.Parameters.AddWithValue("$id", id);
            insert.Parameters.AddWithValue("$account", account);
            insert.Parameters.AddWithValue("$kind", kind);
            insert.Parameters.AddWithValue("$article", article.Id);
            insert.Parameters.AddWithValue("$currency", currency);
            insert.Parameters.AddWithValue("$amount", amount);
            insert.Parameters.AddWithValue("$created", now.ToUnixTimeSeconds());
            insert.Parameters.AddWithValue("$expires", now.Add(QuoteLifetime).ToUnixTimeSeconds());
            insert.Parameters.AddWithValue("$payer", payer);
            insert.Parameters.AddWithValue("$parameters", JsonSerializer.Serialize(parameters));
            insert.Parameters.AddWithValue("$fingerprint", _catalog().Fingerprint);
            insert.Parameters.AddWithValue("$reserved", (object?)reservation ?? DBNull.Value);
            insert.ExecuteNonQuery();
            transaction.Commit();
            return View(id, kind, article.Id, currency, amount, now.Add(QuoteLifetime), parameters, payer);
        }
    }

    /// <summary>A paid replay does not require a connected payer, an unexpired quote or the current catalogue.</summary>
    internal AccountServiceReceipt? PaidReceipt(long account, string quoteId, string currency, long amount)
    {
        ValidateQuoteId(quoteId);
        lock (AccountPublicIdentity.Gate)
        {
            AccountName(account);
            using var connection = Open();
            var saved = ReadQuote(connection, null, account, quoteId);
            Confirm(saved, currency, amount);
            return saved.ReceiptId is null ? null : Receipt(connection, null, account, saved.ReceiptId);
        }
    }

    internal AccountServiceReceipt Purchase(long account, string quoteId, string currency, long amount,
        long activeCharacter = 0)
    {
        ValidateQuoteId(quoteId);
        lock (AccountPublicIdentity.Gate)
        {
            string legacy = AccountName(account);
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            var saved = ReadQuote(connection, transaction, account, quoteId);
            Confirm(saved, currency, amount);
            if (saved.ReceiptId is not null) return Receipt(connection, transaction, account, saved.ReceiptId);
            var now = _clock();
            if (now >= saved.View.ExpiresAt) throw new ShopException(409, "quote_expired");
            var article = Offer(saved.View.Kind, now);
            ShopCurrency tender = Currency(currency);
            if (saved.Fingerprint != _catalog().Fingerprint || article.Id != saved.View.ArticleId
                || article.Price(tender) != amount) throw new ShopException(409, "price_changed");
            if (tender == ShopCurrency.JondoCoins && (activeCharacter <= 0
                || activeCharacter != saved.PayerCharacterId
                || OwnedCharacterName(connection, transaction, account, activeCharacter) is null))
                throw new ShopException(409, "active_character_changed");
            CharacterArchives.Archive? archive = null;
            CharacterArchives.Snapshot? snapshot = null;
            if (saved.View.Kind == "nickname")
            {
                ValidateNickname(connection, transaction, account, legacy, saved.Parameters.Nickname!, now);
            }
            else
            {
                archive = CharacterArchives.Read(connection, transaction, account, saved.Parameters.CharacterId ?? 0);
                if (archive.Generation != saved.Parameters.Generation || archive.Hash != saved.Parameters.ArchiveHash)
                    throw new ShopException(409, "quote_changed");
                snapshot = CharacterArchives.Validate(connection, transaction, archive);
                EnsureSlots(connection, transaction, account, archive.ServerId);
                if (NameTaken(connection, transaction, saved.Parameters.RestoredName!))
                    throw new ShopException(409, "character_name_taken");
            }
            Spend(connection, transaction, account, activeCharacter, tender, amount);
            string receiptId = Guid.NewGuid().ToString("N");
            if (archive is not null)
                CharacterArchives.Restore(connection, transaction, archive, snapshot!,
                    saved.Parameters.RestoredName!, receiptId, now);
            else
                AccountPublicIdentity.Apply(connection, transaction, account, saved.Parameters.Nickname!,
                    saved.Parameters.Tag!, now.ToUnixTimeSeconds());
            var receipt = new AccountServiceReceipt(receiptId, quoteId, saved.View.Kind, currency, amount,
                saved.View.Summary, saved.Parameters.Nickname, saved.Parameters.Tag, saved.Parameters.CharacterId);
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO AccountServiceReceipts(Id,QuoteId,AccountId,CreatedUtc,Body) VALUES($id,$quote,$account,$now,$body);
                UPDATE AccountServiceQuotes SET ReceiptId=$id WHERE Id=$quote AND AccountId=$account AND ReceiptId IS NULL;
                """;
            insert.Parameters.AddWithValue("$id", receiptId);
            insert.Parameters.AddWithValue("$quote", quoteId);
            insert.Parameters.AddWithValue("$account", account);
            insert.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            insert.Parameters.AddWithValue("$body", JsonSerializer.Serialize(receipt));
            insert.ExecuteNonQuery();
            transaction.Commit();
            return receipt;
        }
    }

    /// <summary>
    /// An administrator's change: free, and at any time, but with the same names refused. The owner's own delay
    /// stays what it was.
    /// </summary>
    internal AccountPublicIdentity.Identity Rename(long account, string nickname)
    {
        lock (AccountPublicIdentity.Gate)
        {
            string legacy = AccountName(account);
            nickname = nickname.Trim().Normalize(NormalizationForm.FormC);
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            ValidateNickname(connection, transaction, account, legacy, nickname, _clock(), cooldown: false);
            var before = AccountPublicIdentity.Read(connection, transaction, account);
            var after = new AccountPublicIdentity.Identity(account, nickname, before?.Tag ?? LegacyTag(account), before?.ChangedUtc ?? 0);
            AccountPublicIdentity.Apply(connection, transaction, account, after.Nickname, after.Tag, after.ChangedUtc);
            transaction.Commit();
            return after;
        }
    }

    private ShopArticle Offer(string kind, DateTimeOffset now)
    {
        string id = kind switch { "nickname" => "9402", "restoreCharacter" => "1205",
            _ => throw new ShopException(400, "invalid_request") };
        var article = _catalog().Find(id);
        if (article is null || !article.Available(now) || article.MaxQuantity != 1 || !article.PurchaseAlone
            || article.Deliveries.Length != 1 || article.Deliveries[0] is not { Kind: "accountService", Gid: 0, Quantity: 1 }
            || article.Deliveries[0].Reference != kind)
            throw new ShopException(409, "service_unavailable");
        return article;
    }

    private string AccountName(long account)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        var builder = new SqliteConnectionStringBuilder(_auth) { Mode = SqliteOpenMode.ReadOnly };
        using var connection = new SqliteConnection(builder.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Nickname FROM Accounts WHERE Id=$id;";
        command.Parameters.AddWithValue("$id", account);
        return command.ExecuteScalar() as string ?? throw new ShopException(401, "authentication_required");
    }

    private void ValidateNickname(SqliteConnection connection, SqliteTransaction transaction, long account,
        string legacy, string nickname, DateTimeOffset now, bool cooldown = true)
    {
        if (!AccountPublicIdentity.ValidName(nickname)) throw new ShopException(400, "nickname_invalid");
        var identity = AccountPublicIdentity.Read(connection, transaction, account);
        string normalized = AccountPublicIdentity.Normalize(nickname);
        if (normalized == AccountPublicIdentity.Normalize(identity?.Nickname ?? legacy))
            throw new ShopException(409, "nickname_unchanged");
        if (cooldown && identity is not null && now.ToUnixTimeSeconds() < identity.ChangedUtc + (long)NicknameCooldown.TotalSeconds)
            throw new ShopException(409, "nickname_cooldown");
        using (var taken = connection.CreateCommand())
        {
            taken.Transaction = transaction;
            taken.CommandText = "SELECT 1 FROM AccountPublicIdentities WHERE (NormalizedName=$name OR name_look(Nickname)=name_look($nickname)) AND AccountId<>$account;";
            taken.Parameters.AddWithValue("$name", normalized);
            taken.Parameters.AddWithValue("$nickname", nickname);
            taken.Parameters.AddWithValue("$account", account);
            if (taken.ExecuteScalar() is not null) throw new ShopException(409, "nickname_taken");
        }
        var builder = new SqliteConnectionStringBuilder(_auth) { Mode = SqliteOpenMode.ReadOnly };
        using (var auth = new SqliteConnection(builder.ToString()))
        {
            auth.Open();
            using var names = auth.CreateCommand();
            names.CommandText = "SELECT Id,Nickname FROM Accounts WHERE Id<>$account;";
            names.Parameters.AddWithValue("$account", account);
            using var reader = names.ExecuteReader();
            while (reader.Read())
            {
                long other = reader.GetInt64(0);
                string current = AccountPublicIdentity.Read(connection, transaction, other)?.Nickname ?? reader.GetString(1);
                if (NameLetters.IsAlike(current, nickname)) throw new ShopException(409, "nickname_taken");
            }
        }
        using var reserved = connection.CreateCommand();
        reserved.Transaction = transaction;
        reserved.CommandText = "SELECT 1 FROM AccountServiceQuotes WHERE name_look(ReservedName)=name_look($name) AND AccountId<>$account "
            + "AND ReceiptId IS NULL AND ExpiresUtc>$now LIMIT 1;";
        reserved.Parameters.AddWithValue("$name", normalized);
        reserved.Parameters.AddWithValue("$account", account);
        reserved.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        if (reserved.ExecuteScalar() is not null) throw new ShopException(409, "nickname_reserved");
    }

    private void EnsureSlots(SqliteConnection connection, SqliteTransaction? transaction, long account, int server)
    {
        int limit = CharacterSlotEntitlements.LimitFor(connection, transaction, account, _baseSlots());
        if (CharacterCount(connection, transaction, account, server) >= limit)
            throw new ShopException(409, "character_slot_limit");
    }
    private static int CharacterCount(SqliteConnection connection, SqliteTransaction? transaction, long account, int server)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM Characters WHERE AccountId=$account AND ServerId=$server;";
        command.Parameters.AddWithValue("$account", account); command.Parameters.AddWithValue("$server", server);
        return Convert.ToInt32(command.ExecuteScalar());
    }
    private static string? OwnedCharacterName(SqliteConnection connection, SqliteTransaction? transaction, long account, long character)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT Name FROM Characters WHERE AccountId=$account AND Id=$id;";
        command.Parameters.AddWithValue("$account", account); command.Parameters.AddWithValue("$id", character);
        return command.ExecuteScalar() as string;
    }
    private static bool NameTaken(SqliteConnection connection, SqliteTransaction? transaction, string name)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM Characters WHERE {NameFunctions.Alike} LIMIT 1;";
        command.Parameters.AddWithValue("$name", name); return command.ExecuteScalar() is not null;
    }
    private static string RestorationName(SqliteConnection connection, SqliteTransaction transaction, string original, string? requested)
    {
        if (!NameTaken(connection, transaction, original))
        {
            if (!string.IsNullOrWhiteSpace(requested) && requested.Trim() != original)
                throw new ShopException(400, "invalid_request");
            return original;
        }
        if (string.IsNullOrWhiteSpace(requested)) throw new ShopException(400, "restored_name_required");
        string name = requested.Trim();
        if (!CharacterNames.IsValid(name)) throw new ShopException(400, "character_name_invalid");
        if (NameTaken(connection, transaction, name)) throw new ShopException(409, "character_name_taken");
        return name;
    }
    private static long Ogrines(SqliteConnection connection, SqliteTransaction? transaction, long account)
        => BakOgrineLedger.EffectiveBalance(connection, transaction, account,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private static long Coins(SqliteConnection connection, SqliteTransaction? transaction, long character)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems "
            + "WHERE CharacterId=$character AND Gid=$gid AND Position=$bag AND Quantity>0;";
        command.Parameters.AddWithValue("$character", character);
        command.Parameters.AddWithValue("$gid", JondoCoin.TemplateId);
        command.Parameters.AddWithValue("$bag", Equipment.Bag);
        return Convert.ToInt64(command.ExecuteScalar());
    }
    private static void Spend(SqliteConnection connection, SqliteTransaction transaction, long account, long character,
        ShopCurrency currency, long amount)
    {
        if (currency == ShopCurrency.Ogrines)
        {
            BakOgrineLedger.SpendForShop(connection, transaction, account, amount,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return;
        }
        if (Coins(connection, transaction, character) < amount) throw new ShopException(402, "insufficient_jondo_coins");
        var stacks = new List<(long Uid, long Quantity)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT Uid,Quantity FROM CharacterItems WHERE CharacterId=$character AND Gid=$gid "
                + "AND Position=$bag AND Quantity>0 ORDER BY Uid;";
            command.Parameters.AddWithValue("$character", character);
            command.Parameters.AddWithValue("$gid", JondoCoin.TemplateId); command.Parameters.AddWithValue("$bag", Equipment.Bag);
            using var reader = command.ExecuteReader();
            while (reader.Read()) stacks.Add((reader.GetInt64(0), reader.GetInt64(1)));
        }
        long left = amount;
        foreach (var stack in stacks)
        {
            long take = Math.Min(left, stack.Quantity);
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = take == stack.Quantity
                ? "DELETE FROM CharacterItems WHERE CharacterId=$character AND Uid=$uid;"
                : "UPDATE CharacterItems SET Quantity=Quantity-$take WHERE CharacterId=$character AND Uid=$uid;";
            command.Parameters.AddWithValue("$character", character); command.Parameters.AddWithValue("$uid", stack.Uid);
            if (take != stack.Quantity) command.Parameters.AddWithValue("$take", take);
            if (command.ExecuteNonQuery() != 1) throw new ShopException(409, "inventory_busy");
            left -= take;
            if (left == 0) break;
        }
        if (left != 0) throw new ShopException(409, "inventory_busy");
    }
    private static SavedQuote ReadQuote(SqliteConnection connection, SqliteTransaction? transaction, long account, string id)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT AccountId,Kind,ArticleId,Currency,Amount,ExpiresUtc,PayerCharacterId,Parameters,Fingerprint,ReceiptId "
            + "FROM AccountServiceQuotes WHERE Id=$id AND AccountId=$account;";
        command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$account", account);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new ShopException(404, "quote_not_found");
        var parameters = JsonSerializer.Deserialize<Parameters>(reader.GetString(7))
            ?? throw new ShopException(409, "quote_changed");
        return new(View(id, reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4),
            DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(5)), parameters, reader.GetInt64(6)), reader.GetInt64(0), reader.GetInt64(6),
            reader.GetString(8), parameters, reader.IsDBNull(9) ? null : reader.GetString(9));
    }
    private static AccountServiceReceipt Receipt(SqliteConnection connection, SqliteTransaction? transaction, long account, string id)
    {
        using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT Body FROM AccountServiceReceipts WHERE Id=$id AND AccountId=$account;";
        command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$account", account);
        return command.ExecuteScalar() is string body ? JsonSerializer.Deserialize<AccountServiceReceipt>(body)
            ?? throw new ShopException(409, "quote_changed") : throw new ShopException(409, "quote_changed");
    }
    private static AccountServiceQuote View(string id, string kind, string article, string currency, long amount,
        DateTimeOffset expires, Parameters parameters, long payer = 0) => new(id, kind, article, currency, amount, expires,
            kind == "nickname" ? $"{parameters.Nickname}#{parameters.Tag}" : parameters.RestoredName ?? "",
            parameters.Nickname, parameters.Tag, parameters.CharacterId, parameters.RestoredName,
            payer > 0 ? payer : null, parameters.PayerCharacterName);
    private static void Confirm(SavedQuote quote, string currency, long amount)
    {
        Currency(currency);
        if (amount != quote.View.Amount || currency != quote.View.Currency) throw new ShopException(409, "quote_changed");
    }
    internal static ShopCurrency Currency(string currency) => currency switch
    {
        "JC" => ShopCurrency.JondoCoins, "OGR" => ShopCurrency.Ogrines,
        _ => throw new ShopException(400, "currency_unavailable")
    };
    private static void ValidateQuoteId(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new ShopException(400, "invalid_request");
    }
    private static string LegacyTag(long account) => (account % 10000).ToString("D4", CultureInfo.InvariantCulture);
}
