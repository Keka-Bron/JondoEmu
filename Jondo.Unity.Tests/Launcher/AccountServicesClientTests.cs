using System.Text.Json;
using Jondo.Unity.Launcher.Network;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class AccountServicesClientTests
{
    private static readonly AccountServicesAccount Account = new(188941101, "Service fixture", "synthetic-service-session");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static AccountServicesState State(long accountId = 188941101, bool active = true,
        RestorableCharacter[]? deleted = null) => new(true, accountId, "Before", "1234", null, 15000,
            active ? 188941102 : null, active ? "Servicepayer" : null, active ? 1500 : 0,
            [
                new("9402", "nickname", "Nickname", [new("JC", 500), new("OGR", 2000)]),
                new("1205", "restoreCharacter", "Restore", [new("OGR", 5000)]),
            ], deleted ?? [], 1, 8);

    internal static AccountServiceQuote Quote(string kind = "nickname", string currency = "JC",
        string id = "11111111111111111111111111111111") => new(id, kind,
            kind == "nickname" ? "9402" : "1205", currency,
            kind == "nickname" ? currency == "JC" ? 500 : 2000 : 5000,
            DateTimeOffset.UtcNow.AddMinutes(30), kind == "nickname" ? "Before → After" : "Restore Serviceold",
            kind == "nickname" ? "After" : null, kind == "nickname" ? "1234" : null,
            kind == "nickname" ? null : 188941103, kind == "nickname" ? null : "Serviceold",
            currency == "JC" ? 188941102 : null, currency == "JC" ? "Servicepayer" : null);

    internal static AccountServiceReceipt Receipt(AccountServiceQuote quote) => new(
        "22222222222222222222222222222222", quote.Id, quote.Kind, quote.Currency, quote.Amount,
        quote.Summary, quote.Nickname, quote.Tag, quote.DeletedCharacterId);

    private static ControlClient.Respuesta Reply(object body, int code = 200) =>
        new(true, code, JsonSerializer.Serialize(body, Json));

    [Fact]
    public async Task All_requests_use_the_selected_account_and_replay_the_exact_paid_quote()
    {
        var sent = new List<(string Route, JsonElement Body)>();
        var quote = Quote();
        var client = new AccountServicesClient(Account, (route, body) =>
        {
            sent.Add((route, JsonSerializer.SerializeToElement(body)));
            return Task.FromResult(route.EndsWith("/state") ? Reply(State())
                : route.EndsWith("/quote") ? Reply(new { ok = true, quote })
                : Reply(new { ok = true, receipt = Receipt(quote) }));
        }, () => "https://service-fixture.invalid");
        await client.StateAsync();
        var received = await client.QuoteAsync(new("nickname", "JC", Nickname: "After", ExpectedActiveCharacterId: 188941102));
        await client.PurchaseAsync(received);
        await client.PurchaseAsync(received);
        Assert.Equal(new[] { "account-services/state", "account-services/quote",
            "account-services/purchase", "account-services/purchase" }, sent.Select(x => x.Route));
        foreach (var request in sent)
        {
            Assert.Equal(Account.AccountId, request.Body.GetProperty("accountId").GetInt64());
            Assert.Equal(Account.Token, request.Body.GetProperty("token").GetString());
        }
        Assert.Equal(sent[2].Body.GetRawText(), sent[3].Body.GetRawText());
        Assert.Equal(500, sent[2].Body.GetProperty("amount").GetInt64());
        Assert.DoesNotContain(Account.Token, Account.ToString());
    }

    [Fact]
    public async Task Changing_the_server_invalidates_the_dialog_before_sending_credentials()
    {
        string origin = "https://original.invalid";
        int sent = 0;
        var client = new AccountServicesClient(Account, (_, _) =>
        {
            sent++;
            return Task.FromResult(Reply(State()));
        }, () => origin);
        origin = "https://different.invalid";
        var failure = await Assert.ThrowsAsync<AccountServicesException>(() => client.StateAsync());
        Assert.Equal("server_changed", failure.Code);
        Assert.Equal(0, sent);
    }

    [Fact]
    public async Task A_response_for_another_account_is_rejected()
    {
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(Reply(State(188941199))),
            () => "https://service-fixture.invalid");
        Assert.Equal("account_mismatch",
            (await Assert.ThrowsAsync<AccountServicesException>(() => client.StateAsync())).Code);
    }

    [Fact]
    public async Task Existing_characters_above_a_lowered_operator_limit_can_still_view_services()
    {
        var state = State() with { CharacterCount = 8, CharacterLimit = 5 };
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(Reply(state)),
            () => "https://service-fixture.invalid");
        Assert.Equal(8, (await client.StateAsync()).CharacterCount);
    }

    [Theory]
    [InlineData("nickname", "JC", "1205")]
    [InlineData("nickname", "EUR", "9402")]
    [InlineData("transfer", "JC", "9402")]
    public async Task Unrecognised_or_mismatched_offers_are_not_purchasable(string kind, string currency, string article)
    {
        var state = State() with { Offers = [new(article, kind, "Invalid offer", [new(currency, 500)])] };
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(Reply(state)),
            () => "https://service-fixture.invalid");
        Assert.Equal("invalid_response",
            (await Assert.ThrowsAsync<AccountServicesException>(() => client.StateAsync())).Code);
    }

    [Fact]
    public async Task A_coin_quote_for_another_paying_character_is_rejected_before_confirmation()
    {
        var quote = Quote() with { PayerCharacterId = 188941199, PayerCharacterName = "Differentpayer" };
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(Reply(new { ok = true, quote })),
            () => "https://service-fixture.invalid");
        var error = await Assert.ThrowsAsync<AccountServicesException>(() => client.QuoteAsync(
            new("nickname", "JC", Nickname: "After", ExpectedActiveCharacterId: 188941102)));
        Assert.Equal("invalid_response", error.Code);
    }

    [Fact]
    public async Task The_restore_quote_must_refer_to_the_requested_character()
    {
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(
            Reply(new { ok = true, quote = Quote("restoreCharacter", "OGR") })),
            () => "https://service-fixture.invalid");
        Assert.Equal("invalid_response", (await Assert.ThrowsAsync<AccountServicesException>(() =>
            client.QuoteAsync(new("restoreCharacter", "OGR", DeletedCharacterId: 188941199)))).Code);
    }

    [Theory]
    [InlineData(false, 0, "")]
    [InlineData(true, 503, "{\"ok\":false,\"error\":\"service_temporarily_unavailable\"}")]
    [InlineData(true, 200, "<html>unexpected gateway response</html>")]
    public async Task An_unconfirmed_purchase_preserves_uncertainty_for_idempotent_replay(bool reached, int status, string body)
    {
        var client = new AccountServicesClient(Account, (_, _) =>
            Task.FromResult(new ControlClient.Respuesta(reached, status, body)), () => "https://service-fixture.invalid");
        var failure = await Assert.ThrowsAsync<AccountServicesException>(() => client.PurchaseAsync(Quote()));
        Assert.True(failure.Uncertain);
    }

    [Fact]
    public async Task A_definite_insufficient_balance_error_is_not_reported_as_success_or_uncertain()
    {
        var client = new AccountServicesClient(Account, (_, _) => Task.FromResult(
            Reply(new { ok = false, error = "insufficient_jondo_coins" }, 402)),
            () => "https://service-fixture.invalid");
        var failure = await Assert.ThrowsAsync<AccountServicesException>(() => client.PurchaseAsync(Quote()));
        Assert.Equal("insufficient_jondo_coins", failure.Code);
        Assert.False(failure.Uncertain);
    }

    [Theory]
    [InlineData("other-quote")]
    [InlineData("other-price")]
    [InlineData("other-target")]
    public async Task A_mismatched_receipt_never_confirms_another_purchase(string mismatch)
    {
        var quote = Quote();
        var receipt = Receipt(quote);
        receipt = mismatch switch {
            "other-quote" => receipt with { QuoteId = "33333333333333333333333333333333" },
            "other-price" => receipt with { Amount = 499 },
            _ => receipt with { Nickname = "Unexpected" },
        };
        var client = new AccountServicesClient(Account, (_, _) =>
            Task.FromResult(Reply(new { ok = true, receipt })), () => "https://service-fixture.invalid");
        Assert.True((await Assert.ThrowsAsync<AccountServicesException>(() => client.PurchaseAsync(quote))).Uncertain);
    }
}
