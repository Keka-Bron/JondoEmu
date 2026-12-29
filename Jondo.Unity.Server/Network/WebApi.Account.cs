using System.Globalization;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>The caller's own account: what it holds, its password and its nickname.</summary>
internal static partial class WebApi
{
    private const string NicknameCurrency = "OGR";

    private static async Task<Reply> AccountAsync(Request request, string[] rest, long account)
    {
        try
        {
            return rest switch
            {
                [] => Details(Only("GET", request), account),
                ["password"] => ChangePassword(Only("POST", request), account),
                ["nickname"] => await QuoteNicknameAsync(Only("POST", request), account),
                ["nickname", "confirm"] => await ConfirmNicknameAsync(Only("POST", request), account),
                _ => throw new Refusal(404, "route"),
            };
        }
        catch (ShopException refused) { throw new Refusal(refused.StatusCode, refused.Code); }
    }

    private static Reply Details(Request request, long id)
        => Ok(DetailsOf(DatabaseManager.GetAccountById(id) ?? throw new Refusal(401, "session")));

    private static object DetailsOf(DatabaseManager.DbAccount account)
    {
        long id = account.Id;
        var state = AccountServicesStore.Live.State(id);
        string end = DatabaseManager.GetSubscriptionEnd(id);
        return new
        {
            login = account.Login, nickname = state.Nickname, tag = state.Tag, ogrines = state.Ogrines,
            subscriptionEnd = DateTimeOffset.TryParse(end, CultureInfo.InvariantCulture, DateTimeStyles.None, out var until) ? until : (DateTimeOffset?)null,
            characters = state.CharacterCount, characterLimit = state.CharacterLimit,
            nicknameAvailableAt = state.NicknameAvailableAt,
            // Absent when the shop does not sell it for ogrines: the site then has nothing to offer.
            nicknamePrice = state.Offers.FirstOrDefault(o => o.Kind == "nickname")?.Prices.FirstOrDefault(p => p.Currency == NicknameCurrency)?.Amount,
            sessions = WebSessionStore.Current.Count(id, DateTimeOffset.UtcNow),
        };
    }

    /// <summary>
    /// The current password is asked again, under the same limit as signing in. Whoever knew the old one is put out:
    /// the other site sessions and the launcher's end, and only the session that asked stays.
    /// </summary>
    private static Reply ChangePassword(Request request, long id)
    {
        var body = BodyOf(request);
        string current = Text(body, "current"), wanted = Text(body, "password").Trim();
        if (!DatabaseManager.ValidPassword(wanted)) throw new Refusal(400, "password-length");
        var account = DatabaseManager.GetAccountById(id) ?? throw new Refusal(401, "session");
        // Not 401, which tells the site that the session itself is over.
        if (!DatabaseManager.ValidateAccountCredentials(account.Login, current, request.Ip, out _, out string error))
            throw error.StartsWith(LoginThrottle.BlockedPrefix, StringComparison.Ordinal)
                ? new Refusal(429, "too-many-attempts") : new Refusal(403, "password");

        int closed = ReplacePassword(id, wanted, keep: request.Token);
        ActivityJournal.Current.Write("web.password", id);
        return Ok(new { ok = true, closed });
    }

    /// <summary>How many site sessions it ended.</summary>
    private static int ReplacePassword(long id, string password, string? keep)
    {
        DatabaseManager.ChangePassword(id, password);
        ClientLaunchRegistry.ForgetTokens(id);
        return WebSessionStore.Current.CloseAll(id, except: keep);
    }

    // The launcher's own service (docs/account-services.md): same price, same rules, same receipts.

    private static async Task<Reply> QuoteNicknameAsync(Request request, long account)
    {
        var quote = await new AccountServicesBackend().QuoteAsync(account,
            new("nickname", NicknameCurrency, Text(BodyOf(request), "nickname"), 0, null));
        return Ok(new { quote = quote.Id, nickname = quote.Nickname, tag = quote.Tag, amount = quote.Amount, expiresAt = quote.ExpiresAt });
    }

    private static async Task<Reply> ConfirmNicknameAsync(Request request, long account)
    {
        var body = BodyOf(request);
        if (body["amount"] is not System.Text.Json.Nodes.JsonValue value || !value.TryGetValue(out long amount)) throw new Refusal(400, "invalid", "amount");
        var receipt = await new AccountServicesBackend().PurchaseAsync(account, Text(body, "quote"), NicknameCurrency, amount);
        ActivityJournal.Current.Write("web.nickname", account);
        return Ok(new { nickname = receipt.Nickname, tag = receipt.Tag });
    }
}
