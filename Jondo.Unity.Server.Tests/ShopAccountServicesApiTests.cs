using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ShopAccountServicesApiTests
{
    private sealed class Backend : IAccountServicesBackend
    {
        internal int Calls;
        internal long Account;
        internal AccountServiceRequest? Request;
        internal Exception? Failure;
        private void Call(long account) { Calls++; Account = account; if (Failure is not null) throw Failure; }
        public Task<AccountServicesState> StateAsync(long account)
        {
            Call(account);
            return Task.FromResult(new AccountServicesState(account, "Synthetic", "1234", null, 5000, 501,
                "Payer", 500, [new("9402", "nickname", "Account nickname", [new("JC", 500)])], [], 1, 8));
        }
        public Task<AccountServiceQuote> QuoteAsync(long account, AccountServiceRequest request)
        {
            Call(account); Request = request;
            return Task.FromResult(new AccountServiceQuote("0123456789abcdef0123456789abcdef", request.Kind,
                "9402", request.Currency, 500, DateTimeOffset.UtcNow.AddHours(1), "Renamed#4321",
                request.Nickname, "4321", null, null, 501, "Payer"));
        }
        public Task<AccountServiceReceipt> PurchaseAsync(long account, string quoteId, string currency, long amount)
        {
            Call(account);
            return Task.FromResult(new AccountServiceReceipt("abcdef0123456789abcdef0123456789", quoteId,
                "nickname", currency, amount, "Renamed#4321", "Renamed", "4321", null));
        }
    }
    private static AccountServicesApi Api(Backend backend)
        => new(backend, token => token == "synthetic-token" ? 41 : 0);

    [Theory]
    [InlineData("GET", "state", "{\"token\":\"synthetic-token\"}", 405, "method_not_allowed")]
    [InlineData("POST", "state", "{}", 401, "authentication_required")]
    [InlineData("POST", "state", "{\"token\":\"foreign-token\"}", 401, "authentication_required")]
    [InlineData("POST", "state", "{\"token\":\"synthetic-token\",\"accountId\":42}", 403, "account_mismatch")]
    [InlineData("POST", "state", "{\"token\":\"synthetic-token\",\"accountId\":41,\"accountId\":42}", 400, "invalid_request")]
    [InlineData("POST", "state", "{\"token\":\"synthetic-token\",\"accountId\":\"41\"}", 400, "invalid_request")]
    [InlineData("POST", "state", "[]", 400, "invalid_request")]
    [InlineData("POST", "state", "{\"token\":\"synthetic-token\",\"nested\":{}}", 400, "invalid_request")]
    [InlineData("POST", "quote", "{\"token\":\"synthetic-token\",\"deletedCharacterId\":-1}", 400, "invalid_request")]
    [InlineData("POST", "purchase", "{\"token\":\"synthetic-token\",\"amount\":-1}", 400, "invalid_request")]
    public void Invalid_or_foreign_requests_never_reach_a_service(string method, string operation, string body, int status, string code)
    {
        var backend = new Backend();
        var reply = Api(backend).Respond(operation, method, body);
        Assert.Equal(status, reply.Codigo);
        using var document = JsonDocument.Parse(reply.Json);
        Assert.False(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(code, document.RootElement.GetProperty("error").GetString());
        Assert.Equal(0, backend.Calls);
        Assert.DoesNotContain("token", reply.Json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void State_is_camel_case_and_uses_only_the_resolved_account()
    {
        var backend = new Backend();
        var reply = Api(backend).Respond("state", "POST", "{\"token\":\"synthetic-token\",\"accountId\":41}");
        Assert.Equal(200, reply.Codigo);
        using var document = JsonDocument.Parse(reply.Json);
        Assert.True(document.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(41, document.RootElement.GetProperty("accountId").GetInt64());
        Assert.Equal("Payer", document.RootElement.GetProperty("activeCharacterName").GetString());
        Assert.Equal(41, backend.Account);
    }

    [Fact]
    public void Expected_payer_is_forwarded_and_quote_returns_the_immutable_payer()
    {
        var backend = new Backend();
        var reply = Api(backend).Respond("quote", "POST",
            "{\"token\":\"synthetic-token\",\"kind\":\"nickname\",\"currency\":\"JC\",\"nickname\":\"Renamed\",\"expectedActiveCharacterId\":501}");
        Assert.Equal(200, reply.Codigo);
        Assert.Equal(501, backend.Request!.ExpectedActiveCharacterId);
        using var document = JsonDocument.Parse(reply.Json);
        Assert.Equal(501, document.RootElement.GetProperty("quote").GetProperty("payerCharacterId").GetInt64());
        Assert.Equal("Payer", document.RootElement.GetProperty("quote").GetProperty("payerCharacterName").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failures_use_stable_codes_and_do_not_echo_internal_details(bool domain)
    {
        var backend = new Backend { Failure = domain ? new ShopException(402, "insufficient_ogrines")
            : new InvalidOperationException("synthetic-private-path-and-credential") };
        var reply = Api(backend).Respond("state", "POST", "{\"token\":\"synthetic-token\"}");
        Assert.Equal(domain ? 402 : 503, reply.Codigo);
        Assert.Contains(domain ? "insufficient_ogrines" : "service_temporarily_unavailable", reply.Json);
        Assert.DoesNotContain("synthetic", reply.Json);
    }
}
