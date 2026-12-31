using System.Collections.Concurrent;
using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

internal sealed class Checkout(Func<ShopRequest, Task<ShopReply?>>? exchange)
{
    private sealed record Cart(string Key, PreviewCatalog.Offer Offer, DateTime Until)
    {
        public volatile bool Ordered;
    }
    private readonly ConcurrentDictionary<string, Cart> _pending = new();

    public async Task<string?> Handle(string key, string[] route, JsonElement body, string? art, ShopWords? told = null)
    {
        if (exchange == null || !ShopRequest.ValidKey(key)) return null;
        if (route is ["Money", "OgrinsAmount"])
        {
            var wallet = await exchange(new(key));
            return wallet is { Success: true } ? JsonSerializer.Serialize(new { amount = wallet.Amount, currency = "OGR" }) : null;
        }

        if (route is not [_, "shops", _, ..]) return null;
        foreach (var old in _pending)
            if (old.Value.Until <= DateTime.UtcNow) _pending.TryRemove(old.Key, out _);
        object[] empty = [];
        if (route is [_, _, _, "carts"])
        {
            if (_pending.Count >= 128 || body.ValueKind != JsonValueKind.Object ||
                !body.TryGetProperty("cart_details", out var details) || details.ValueKind != JsonValueKind.Array ||
                details.GetArrayLength() != 1 || !details[0].TryGetProperty("cart_detail_classic_request", out var line) ||
                line.GetProperty("quantity").GetInt32() != 1 ||
                PreviewCatalog.ById(line.GetProperty("article_id").GetString()) is not { Ogrines: not null } offer)
                return null;
            string id = Guid.NewGuid().ToString("N");
            _pending[id] = new(key, offer, DateTime.UtcNow.AddMinutes(10));
            return JsonSerializer.Serialize(new
            {
                id, need_carrier = false, need_secure = false, codes = empty, problems = empty,
                cart_details = new[] { new { discriminator = "CartDetailClassic",
                    cart_detail_classic = new { id, quantity = 1, article = PreviewCatalog.Article(offer, art, chosen: true, told: told) } } },
            });
        }
        if (route is [_, _, _, "carts", var ticket, ..] &&
            _pending.TryGetValue(ticket.Split(':')[0], out var cart) && cart.Key == key)
        {
            var amount = cart.Offer.Ogrines!.Value;
            if (route.Length == 5 && ticket.EndsWith(":list-payment-modes", StringComparison.Ordinal))
            {
                object mode = amount == 0 ? new { discriminator = "CartFreePaymentMode" } :
                    new { discriminator = "CartVirtualPaymentMode", cart_virtual_payment_mode = new {
                        payment_mode_id = "OG", recommended = true, title = "Ogrines", description_html = "",
                        price = new { amount, original_amount = amount, currency = "OGR" },
                        options = empty, promotions = empty, is_under_maintenance = false } };
                return JsonSerializer.Serialize(new { count = 1, values = new[] { mode } });
            }
            if (route is [_, _, _, _, _, "orders"] && !ticket.Contains(':'))
            {
                object payment = amount == 0 ? new { discriminator = "FREE", free_payment = new { } } :
                    new { discriminator = "VIRTUAL", virtual_payment = new {
                        amount, original_amount = amount, currency = "OGR", payment_mode_id = "OG" } };
                cart.Ordered = true;
                return JsonSerializer.Serialize(new { id = ticket, type = "CLI", creation_date = DateTimeOffset.UtcNow,
                    codes = empty, payment, order_details = new[] { new { article_id = cart.Offer.Id,
                        article_name = (told ?? ShopWords.French).Name(cart.Offer), quantity = 1, media = empty, amount, original_amount = amount,
                        chosen_references = empty } } });
            }
        }
        if (route is [_, _, _, "payment", "providers", "ankama", "types", var kind] &&
            body.GetProperty("order_id").GetString() is string order &&
            _pending.TryGetValue(order, out var pending) && pending.Ordered && pending.Key == key &&
            kind == (pending.Offer.Ogrines == 0 ? "free:create-payment" : "ogrine:create-payment") &&
            await exchange(new(key, pending.Offer.Key, order)) is { Success: true })
        {
            // The server retains the receipt. Only unfinished carts count toward the session limit.
            _pending.TryRemove(order, out _);
            return pending.Offer.Ogrines == 0 ? JsonSerializer.Serialize(new { order_id = order })
                : JsonSerializer.Serialize(new { order_id = order, payment_id = order });
        }
        return null;
    }
}
