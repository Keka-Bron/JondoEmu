using System.Text.Json;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal sealed record AccountServiceRequest(string Kind, string Currency, string? Nickname,
    long DeletedCharacterId, string? RestoredName, long ExpectedActiveCharacterId = 0);
internal interface IAccountServicesBackend
{
    Task<AccountServicesState> StateAsync(long account);
    Task<AccountServiceQuote> QuoteAsync(long account, AccountServiceRequest request);
    Task<AccountServiceReceipt> PurchaseAsync(long account, string quoteId, string currency, long amount);
}

/// <summary>Ordinary authenticated account routes; no staff role, URL credential or caller-selected payer.</summary>
internal sealed class AccountServicesApi
{
    internal static readonly AccountServicesApi Live = new(new AccountServicesBackend(),
        token => ClientLaunchRegistry.ResolveToken(token));
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly IAccountServicesBackend _backend;
    private readonly Func<string, long> _resolve;
    internal AccountServicesApi(IAccountServicesBackend backend, Func<string, long> resolve)
    { _backend = backend; _resolve = resolve; }

    internal ControlApi.Respuesta Respond(string operation, string method, string body)
    {
        try
        {
            if (method != "POST") throw new ShopException(405, "method_not_allowed");
            if (operation is not ("state" or "quote" or "purchase")) throw new ShopException(400, "invalid_request");
            if (string.IsNullOrWhiteSpace(body) || body.Length > 16_384) throw new ShopException(400, "invalid_request");
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 4 });
            var data = document.RootElement;
            if (data.ValueKind != JsonValueKind.Object) throw new ShopException(400, "invalid_request");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in data.EnumerateObject())
                if (!keys.Add(property.Name) || property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    throw new ShopException(400, "invalid_request");
            string token = Text(data, "token") ?? "";
            if (token.Length is < 1 or > 4096) throw new ShopException(401, "authentication_required");
            long account = _resolve(token);
            if (account <= 0) throw new ShopException(401, "authentication_required");
            if (data.TryGetProperty("accountId", out var owner) && owner.ValueKind != JsonValueKind.Null
                && Number(data, "accountId") != account) throw new ShopException(403, "account_mismatch");
            object result = operation switch
            {
                "state" => _backend.StateAsync(account).GetAwaiter().GetResult(),
                "quote" => new { ok = true, quote = _backend.QuoteAsync(account, new(
                    Text(data, "kind") ?? "", Text(data, "currency") ?? "", Text(data, "nickname"),
                    Number(data, "deletedCharacterId", optional: true), Text(data, "restoredName"),
                    Number(data, "expectedActiveCharacterId", optional: true))).GetAwaiter().GetResult() },
                _ => new { ok = true, receipt = _backend.PurchaseAsync(account, Text(data, "quoteId") ?? "",
                    Text(data, "currency") ?? "", Number(data, "amount")).GetAwaiter().GetResult() }
            };
            return new(200, JsonSerializer.Serialize(result, Json));
        }
        catch (ShopException ex) { return Error(ex.StatusCode, ex.Code); }
        catch (JsonException) { return Error(400, "invalid_request"); }
        catch (Exception ex)
        {
            // Bodies, tokens, nicknames and database paths never enter a service log.
            Console.WriteLine($"[Account services] Request unavailable ({ex.GetType().Name}).");
            return Error(503, "service_temporarily_unavailable");
        }
    }
    private static ControlApi.Respuesta Error(int status, string code)
        => new(status, JsonSerializer.Serialize(new { ok = false, error = code, message = code }));
    private static string? Text(JsonElement data, string name)
    {
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ShopException(400, "invalid_request");
        return value.GetString();
    }
    private static long Number(JsonElement data, string name, bool optional = false)
    {
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (optional) return 0;
            throw new ShopException(400, "invalid_request");
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) && number >= 0
            ? number : throw new ShopException(400, "invalid_request");
    }
}

internal sealed class AccountServicesBackend : IAccountServicesBackend
{
    public async Task<AccountServicesState> StateAsync(long account)
    {
        var session = ShopService.ActiveCharacter(account);
        if (session is null) return AccountServicesStore.Live.State(account);
        using var turn = await session.EnterTurnAsync().ConfigureAwait(false);
        return Current(session, account)
            ? AccountServicesStore.Live.State(account, session.CharacterId, session.ServerId)
            : AccountServicesStore.Live.State(account);
    }

    public async Task<AccountServiceQuote> QuoteAsync(long account, AccountServiceRequest request)
    {
        if (AccountServicesStore.Currency(request.Currency) == ShopCurrency.Ogrines)
            return AccountServicesStore.Live.Quote(account, request.Kind, request.Currency,
                request.Nickname, request.DeletedCharacterId, request.RestoredName);
        var session = ShopService.ActiveCharacter(account) ?? throw new ShopException(409, "active_character_required");
        using var turn = await session.EnterTurnAsync().ConfigureAwait(false);
        if (!Current(session, account)) throw new ShopException(409, "active_character_changed");
        if (request.ExpectedActiveCharacterId <= 0 || request.ExpectedActiveCharacterId != session.CharacterId)
            throw new ShopException(409, "active_character_changed");
        return AccountServicesStore.Live.Quote(account, request.Kind, request.Currency,
            request.Nickname, request.DeletedCharacterId, request.RestoredName, session.CharacterId);
    }

    public async Task<AccountServiceReceipt> PurchaseAsync(long account, string quoteId, string currency, long amount)
    {
        if (AccountServicesStore.Live.PaidReceipt(account, quoteId, currency, amount) is { } paid) return paid;
        if (AccountServicesStore.Currency(currency) == ShopCurrency.Ogrines)
            return AccountServicesStore.Live.Purchase(account, quoteId, currency, amount);
        var session = ShopService.ActiveCharacter(account) ?? throw new ShopException(409, "active_character_required");
        using var turn = await session.EnterTurnAsync().ConfigureAwait(false);
        using var context = SessionContext.Push(session);
        if (!Current(session, account)) throw new ShopException(409, "active_character_changed");
        if (session.State.Trade is not null || session.State.Commission is not null || session.State.Barter is not null)
            throw new ShopException(409, "inventory_busy");
        var before = Equipment.All.Where(i => i.Template == JondoCoin.TemplateId && i.Position == Equipment.Bag)
            .ToDictionary(i => i.Uid, i => i.Quantity);
        var receipt = AccountServicesStore.Live.Purchase(account, quoteId, currency, amount, session.CharacterId);
        try
        {
            var inventory = DatabaseManager.LoadInventory(session.CharacterId);
            GameState.SetInventory(inventory);
            foreach (long uid in before.Keys) Equipment.Remove(uid, 0);
            foreach (var item in inventory.Where(i => i.ItemId == JondoCoin.TemplateId && i.Position == Equipment.Bag))
                Equipment.Add(item.Uid, item.ItemId, item.Quantity, item.Position, item.RawEffects);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Account services] Receipt committed; inventory refresh failed ({ex.GetType().Name}).");
            session.Stream?.Dispose();
            return receipt;
        }
        try
        {
            foreach (var (uid, previous) in before)
            {
                var current = Equipment.ByUid(uid);
                if (current is null) await session.SendAsync(new ObjectDeletedEvent(checked((int)uid))).ConfigureAwait(false);
                else if (current.Quantity != previous)
                    await session.SendAsync(new ObjectQuantityEvent(ObjectOrigin.OriginUndefined,
                        new(checked((int)uid), current.Quantity), [])).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Account services] Receipt committed; inventory notification failed ({ex.GetType().Name}).");
        }
        return receipt;
    }

    private static bool Current(GameSession session, long account) => session.AccountId == account
        && session.IsInWorld && session.HasCharacter && session.HasTransport
        && SessionRegistry.TryGet(session.Id, out var current) && ReferenceEquals(current, session);
}
