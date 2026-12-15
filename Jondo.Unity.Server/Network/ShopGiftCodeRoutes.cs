using System.Text.Json;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>Authenticated player redemption and staff-only code creation.</summary>
internal static class ShopGiftCodeRoutes
{
    internal static ControlApi.Respuesta Respond(long account, string method, string body,
        bool issue, ShopGiftCodeStore? store = null)
    {
        try
        {
            if (method != "POST") throw new ShopException(405, "method_not_allowed");
            if (body is null || body.Length is < 2 or > 4096)
                throw new ShopException(400, "invalid_request");
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 3 });
            JsonElement input = doc.RootElement;
            if (input.ValueKind != JsonValueKind.Object)
                throw new ShopException(400, "invalid_request");
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in input.EnumerateObject())
                if (!keys.Add(property.Name) ||
                    property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
                    throw new ShopException(400, "invalid_request");
            if (input.TryGetProperty("accountId", out var owner)
                && Positive(input, "accountId") != account)
                throw new ShopException(403, "account_mismatch");

            store ??= ShopGiftCodeStore.Live;
            if (issue)
            {
                int gid = checked((int)Positive(input, "gid"));
                int quantity = checked((int)Positive(input, "quantity"));
                int max = checked((int)Positive(input, "maxRedemptions"));
                int hours = input.TryGetProperty("expiresInHours", out _)
                    ? checked((int)Positive(input, "expiresInHours")) : 24 * 30;
                if (hours is < 1 or > 24 * 365)
                    throw new ShopException(400, "invalid_gift_code_offer");
                var offer = store.Issue(gid, quantity, max, Text(input, "title"),
                    DateTimeOffset.UtcNow.AddHours(hours));
                return Json(200, new { ok = true, offer });
            }
            var redemption = store.Redeem(account, Text(input, "code"));
            return Json(200, new { ok = true, gift = redemption });
        }
        catch (ShopException ex) { return Json(ex.StatusCode, new { ok = false, error = ex.Code }); }
        catch (Exception ex) when (ex is JsonException or FormatException or OverflowException)
        { return Json(400, new { ok = false, error = "invalid_request" }); }
    }

    private static string? Text(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString()
            : throw new ShopException(400, "invalid_request");
    }
    private static long Positive(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt64(out long number) || number <= 0)
            throw new ShopException(400, "invalid_request");
        return number;
    }
    private static ControlApi.Respuesta Json(int code, object value)
        => new(code, JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
}
