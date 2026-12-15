using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Network;

internal sealed record ShopGiftCodeDelivery(int GiftId, string Title, int Gid,
    int Quantity, bool Replayed);

internal interface IShopGiftCodeClient
{
    Task<ShopGiftCodeDelivery> RedeemAsync(string code);
}

internal sealed class ShopGiftCodeException(string code) : Exception(code)
{
    internal string Code { get; } = code;
}

/// <summary>Redeem a free code for the account explicitly selected in the launcher.</summary>
internal sealed class ShopGiftCodeClient : IShopGiftCodeClient
{
    private readonly AccountServicesAccount _account;
    private readonly string _origin;
    private readonly Func<string> _currentOrigin;
    private readonly Func<string, object, Task<ControlClient.Respuesta>> _send;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal ShopGiftCodeClient(AccountServicesAccount account)
        : this(account, ControlClient.Base) { }

    private ShopGiftCodeClient(AccountServicesAccount account, string origin)
        : this(account, (route, body) => Task.Run(() =>
            ControlClient.PedirEn(origin, route, body)), () => ControlClient.Base, origin) { }

    internal ShopGiftCodeClient(AccountServicesAccount account,
        Func<string, object, Task<ControlClient.Respuesta>> send,
        Func<string> origin, string? expectedOrigin = null)
    {
        if (account.AccountId <= 0 || string.IsNullOrWhiteSpace(account.Token))
            throw new ShopGiftCodeException("authentication_required");
        _account = account;
        _send = send;
        _currentOrigin = origin;
        _origin = expectedOrigin ?? origin();
    }

    public async Task<ShopGiftCodeDelivery> RedeemAsync(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 90)
            throw new ShopGiftCodeException("invalid_gift_code");
        if (!string.Equals(_currentOrigin(), _origin, StringComparison.Ordinal))
            throw new ShopGiftCodeException("server_changed");
        ControlClient.Respuesta result;
        try
        {
            result = await _send("shop/gift-code/redeem", new Dictionary<string, object>
            {
                ["token"] = _account.Token,
                ["accountId"] = _account.AccountId,
                ["code"] = code.Trim()
            }).ConfigureAwait(false);
        }
        catch { throw new ShopGiftCodeException("connection_failed"); }
        if (!result.Llego) throw new ShopGiftCodeException("connection_failed");
        if (!string.Equals(_currentOrigin(), _origin, StringComparison.Ordinal))
            throw new ShopGiftCodeException("server_changed");
        try
        {
            using var body = JsonDocument.Parse(result.Json);
            JsonElement root = body.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new ShopGiftCodeException("invalid_response");
            if (result.Codigo != 200)
            {
                string error = root.TryGetProperty("error", out var fault)
                    && fault.ValueKind == JsonValueKind.String
                    ? fault.GetString() ?? "gift_code_unavailable" : "gift_code_unavailable";
                throw new ShopGiftCodeException(error);
            }
            if (!root.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("gift", out var gift) || gift.ValueKind != JsonValueKind.Object)
                throw new ShopGiftCodeException("invalid_response");
            var delivery = gift.Deserialize<ShopGiftCodeDelivery>(Json);
            if (delivery is null || delivery.GiftId <= 0 || delivery.Gid <= 0 ||
                delivery.Quantity is < 1 or > 10000 || string.IsNullOrWhiteSpace(delivery.Title))
                throw new ShopGiftCodeException("invalid_response");
            return delivery;
        }
        catch (JsonException) { throw new ShopGiftCodeException("invalid_response"); }
    }
}
