using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Network;

// A credential belongs to one selected account, never to the launcher's mutable global session.
internal sealed class AccountServicesAccount(long accountId, string displayName, string token)
{
    internal long AccountId { get; } = accountId;
    internal string Token { get; } = token;
    public string DisplayName { get; } = displayName;
    public override string ToString() => DisplayName;
}

internal sealed record AccountServicePrice(string Currency, long Amount);
internal sealed record AccountServiceOffer(string ArticleId, string Kind, string Name, AccountServicePrice[] Prices);
internal sealed record RestorableCharacter(long Id, string Name, int Level, int Breed, int Sex, int ServerId,
    DateTimeOffset DeletedAt, bool NeedsRename, bool Eligible, string? Reason)
{
    public override string ToString() => $"{Name} · {Level}";
}
internal sealed record AccountServicesState(bool Ok, long AccountId, string Nickname, string Tag,
    DateTimeOffset? NicknameAvailableAt, long Ogrines, long? ActiveCharacterId, string? ActiveCharacterName,
    long JondoCoins, AccountServiceOffer[] Offers, RestorableCharacter[] DeletedCharacters,
    int CharacterCount, int CharacterLimit, bool DeletedCharactersTruncated = false);
internal sealed record AccountServiceRequest(string Kind, string Currency, string? Nickname = null,
    long? DeletedCharacterId = null, string? RestoredName = null, long? ExpectedActiveCharacterId = null);
internal sealed record AccountServiceQuote(string Id, string Kind, string ArticleId, string Currency,
    long Amount, DateTimeOffset ExpiresAt, string Summary, string? Nickname, string? Tag,
    long? DeletedCharacterId, string? RestoredName, long? PayerCharacterId = null, string? PayerCharacterName = null);
internal sealed record AccountServiceReceipt(string Id, string QuoteId, string Kind, string Currency,
    long Amount, string Summary, string? Nickname, string? Tag, long? RestoredCharacterId);

internal interface IAccountServicesClient
{
    Task<AccountServicesState> StateAsync();
    Task<AccountServiceQuote> QuoteAsync(AccountServiceRequest request);
    Task<AccountServiceReceipt> PurchaseAsync(AccountServiceQuote quote);
}

internal sealed class AccountServicesException(string code, bool uncertain = false) : Exception(code)
{
    internal string Code { get; } = code;
    internal bool Uncertain { get; } = uncertain;
}

internal sealed class AccountServicesClient : IAccountServicesClient
{
    private readonly AccountServicesAccount _account;
    private readonly Func<string, object?, Task<ControlClient.Respuesta>> _send;
    private readonly Func<string> _currentOrigin;
    private readonly string _origin;
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    internal AccountServicesClient(AccountServicesAccount account)
        : this(account, ControlClient.Base) { }

    private AccountServicesClient(AccountServicesAccount account, string origin)
        : this(account, (verb, body) => Task.Run(() => ControlClient.PedirEn(origin, verb, body)),
            () => ControlClient.Base, origin) { }

    internal AccountServicesClient(AccountServicesAccount account,
        Func<string, object?, Task<ControlClient.Respuesta>> send, Func<string> currentOrigin, string? expectedOrigin = null)
    {
        if (account.AccountId <= 0 || string.IsNullOrWhiteSpace(account.Token))
            throw new AccountServicesException("authentication_required");
        _account = account;
        _send = send;
        _currentOrigin = currentOrigin;
        _origin = expectedOrigin ?? currentOrigin();
    }

    public async Task<AccountServicesState> StateAsync()
    {
        var body = await SendAsync("state", new());
        var state = body.Deserialize<AccountServicesState>(Json)
            ?? throw new AccountServicesException("invalid_response");
        if (state.AccountId != _account.AccountId)
            throw new AccountServicesException("account_mismatch");
        if (state.Ogrines < 0 || state.JondoCoins < 0 || state.Offers is null || state.DeletedCharacters is null
            || state.Offers.Length > 20 || state.DeletedCharacters.Length > 500
            || state.CharacterCount < 0 || state.CharacterLimit < 0 || state.CharacterLimit > 1000
            || string.IsNullOrWhiteSpace(state.Nickname))
            throw new AccountServicesException("invalid_response");
        if (state.Offers.Any(o => !ValidService(o.Kind, o.ArticleId) || o.Prices is null
            || o.Prices.Length is < 1 or > 2 || o.Prices.Any(p => !ValidPrice(p.Currency, p.Amount))
            || o.Prices.Select(p => p.Currency).Distinct(StringComparer.Ordinal).Count() != o.Prices.Length)
            || state.Offers.Select(o => o.Kind).Distinct(StringComparer.Ordinal).Count() != state.Offers.Length)
            throw new AccountServicesException("invalid_response");
        return state;
    }

    public async Task<AccountServiceQuote> QuoteAsync(AccountServiceRequest request)
    {
        if (request.Kind is not ("nickname" or "restoreCharacter") || request.Currency is not ("JC" or "OGR"))
            throw new AccountServicesException("invalid_request");
        var fields = new Dictionary<string, object?> { ["kind"] = request.Kind, ["currency"] = request.Currency };
        if (request.Nickname is not null) fields["nickname"] = request.Nickname;
        if (request.DeletedCharacterId is not null) fields["deletedCharacterId"] = request.DeletedCharacterId.Value;
        if (request.RestoredName is not null) fields["restoredName"] = request.RestoredName;
        if (request.Currency == "JC")
        {
            if (request.ExpectedActiveCharacterId is not > 0)
                throw new AccountServicesException("active_character_required");
            fields["expectedActiveCharacterId"] = request.ExpectedActiveCharacterId.Value;
        }
        var body = await SendAsync("quote", fields);
        var quote = Required<AccountServiceQuote>(body, "quote");
        if (!ValidId(quote.Id) || quote.Kind != request.Kind || !ValidService(quote.Kind, quote.ArticleId)
            || quote.Currency != request.Currency || !ValidPrice(quote.Currency, quote.Amount)
            || quote.ExpiresAt <= DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(quote.Summary)
            || (quote.Currency == "JC" && (quote.PayerCharacterId != request.ExpectedActiveCharacterId
                || string.IsNullOrWhiteSpace(quote.PayerCharacterName)))
            || (quote.Currency == "OGR" && quote.PayerCharacterId is not null)
            || (quote.Kind == "nickname" && string.IsNullOrWhiteSpace(quote.Nickname))
            || (quote.Kind == "restoreCharacter" && (quote.DeletedCharacterId != request.DeletedCharacterId
                || string.IsNullOrWhiteSpace(quote.RestoredName))))
            throw new AccountServicesException("invalid_response");
        return quote;
    }

    public async Task<AccountServiceReceipt> PurchaseAsync(AccountServiceQuote quote)
    {
        if (!ValidId(quote.Id) || !ValidService(quote.Kind, quote.ArticleId)
            || !ValidPrice(quote.Currency, quote.Amount))
            throw new AccountServicesException("invalid_request");
        var fields = new Dictionary<string, object?> {
            ["quoteId"] = quote.Id, ["currency"] = quote.Currency, ["amount"] = quote.Amount
        };
        var body = await SendAsync("purchase", fields, purchasing: true);
        AccountServiceReceipt receipt;
        try { receipt = Required<AccountServiceReceipt>(body, "receipt"); }
        catch (AccountServicesException) { throw new AccountServicesException("invalid_response", true); }
        if (!ValidId(receipt.Id) || receipt.QuoteId != quote.Id || receipt.Kind != quote.Kind
            || receipt.Currency != quote.Currency || receipt.Amount != quote.Amount
            || string.IsNullOrWhiteSpace(receipt.Summary)
            || (quote.Kind == "nickname" && (receipt.Nickname != quote.Nickname || receipt.Tag != quote.Tag))
            || (quote.Kind == "restoreCharacter" && receipt.RestoredCharacterId != quote.DeletedCharacterId))
            throw new AccountServicesException("invalid_response", true);
        return receipt;
    }

    private async Task<JsonElement> SendAsync(string action, Dictionary<string, object?> fields, bool purchasing = false)
    {
        if (!string.Equals(_origin, _currentOrigin(), StringComparison.Ordinal))
            throw new AccountServicesException("server_changed");
        fields["token"] = _account.Token;
        fields["accountId"] = _account.AccountId;
        ControlClient.Respuesta response;
        try { response = await _send("account-services/" + action, fields).ConfigureAwait(false); }
        catch { throw new AccountServicesException("connection_failed", purchasing); }
        if (!response.Llego) throw new AccountServicesException("connection_failed", purchasing);
        JsonElement body;
        try
        {
            using var document = JsonDocument.Parse(response.Json);
            body = document.RootElement.Clone();
        }
        catch { throw new AccountServicesException("invalid_response", purchasing); }
        if (body.ValueKind != JsonValueKind.Object)
            throw new AccountServicesException("invalid_response", purchasing);
        if (response.Codigo != 200 || !body.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            string code = body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString() ?? "service_unavailable" : "service_unavailable";
            // Treat a server failure as uncertain after sending payment, preserving the same quote for replay.
            throw new AccountServicesException(code, purchasing && response.Codigo >= 500);
        }
        if (!string.Equals(_origin, _currentOrigin(), StringComparison.Ordinal))
            throw new AccountServicesException("server_changed", purchasing);
        return body;
    }

    private static T Required<T>(JsonElement body, string key) where T : class
    {
        try
        {
            if (body.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Object
                && value.Deserialize<T>(Json) is T parsed) return parsed;
        }
        catch (JsonException) { }
        throw new AccountServicesException("invalid_response");
    }

    private static bool ValidService(string kind, string articleId) =>
        (kind, articleId) is ("nickname", "9402") or ("restoreCharacter", "1205");
    private static bool ValidPrice(string currency, long amount) =>
        (currency is "JC" or "OGR") && amount is > 0 and <= 1_000_000_000_000;
    private static bool ValidId(string? value) => value is { Length: 32 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
