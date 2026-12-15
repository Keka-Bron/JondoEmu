using System.Text.Json;
using Jondo.Unity.Launcher.Network;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class ShopGiftCodeClientTests
{
    private static readonly AccountServicesAccount Account = new(188941101,
        "Fixture", "test-token");

    [Fact]
    public async Task Redemption_targets_selected_account_and_preserves_receipt_replay()
    {
        var requests = new List<(string Route, JsonElement Body)>();
        var client = new ShopGiftCodeClient(Account, (route, body) =>
        {
            requests.Add((route, JsonSerializer.SerializeToElement(body)));
            string receipt = """
                {"ok":true,"gift":{"giftId":321,"title":"Reward","gid":1523,
                "quantity":2,"replayed":false}}
                """;
            return Task.FromResult(new ControlClient.Respuesta(true, 200, receipt));
        }, () => "https://private-fixture.invalid");
        var gift = await client.RedeemAsync("DIF-123");
        Assert.Equal(321, gift.GiftId);
        Assert.Equal(1523, gift.Gid);
        Assert.Equal("shop/gift-code/redeem", Assert.Single(requests).Route);
        var body = requests.Single().Body;
        Assert.Equal(Account.AccountId, body.GetProperty("accountId").GetInt64());
        Assert.Equal(Account.Token, body.GetProperty("token").GetString());
        Assert.Equal("DIF-123", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Changed_server_never_receives_old_authentication_token()
    {
        string origin = "https://one.invalid";
        int calls = 0;
        var client = new ShopGiftCodeClient(Account, (_, _) =>
        {
            calls++;
            return Task.FromResult(new ControlClient.Respuesta(false, 0, ""));
        }, () => origin);
        origin = "https://two.invalid";
        var failure = await Assert.ThrowsAsync<ShopGiftCodeException>(
            () => client.RedeemAsync("DIF-123"));
        Assert.Equal("server_changed", failure.Code);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(409, "{\"ok\":false,\"error\":\"gift_code_unavailable\"}", "gift_code_unavailable")]
    [InlineData(200, "<html>gateway broke</html>", "invalid_response")]
    public async Task Bad_or_unavailable_server_reply_cannot_claim_success(int status, string body, string expected)
    {
        var client = new ShopGiftCodeClient(Account, (_, _) =>
            Task.FromResult(new ControlClient.Respuesta(true, status, body)),
            () => "https://private-fixture.invalid");
        var failure = await Assert.ThrowsAsync<ShopGiftCodeException>(
            () => client.RedeemAsync("DIF-123"));
        Assert.Equal(expected, failure.Code);
    }
}
