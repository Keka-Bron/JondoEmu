using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// Adapter for the DOFUS Unity 3.6 generated HaapiDofus BakApi/BakBidApi/
/// BakRateApi/BakSaleApi endpoints. All operations require a launcher-authenticated
/// account; mutations use escrow and receipts in the local world database.
/// </summary>
internal static class BakHttpApi
{
    internal const string Prefix = "/json/Dofus/v3/Bak/";
    internal sealed record Response(int StatusCode, string Json);
    internal static bool Handles(string path) => path.StartsWith(Prefix, StringComparison.Ordinal);

    internal static async Task<Response> RespondAsync(
        string path, string method, string body, NameValueCollection query, long account,
        BakExchangeStore? exchange = null)
    {
        try
        {
            if (method == "OPTIONS") return Json(204, new { });
            if (account <= 0) throw new ShopException(401, "authentication_required");
            if (!Handles(path)) throw new ShopException(404, "route_not_found");
            var route = path[Prefix.Length..].Trim('/');
            using var input = new Input(body, query);
            input.CheckAccount(account);
            var store = exchange ?? BakExchangeStore.Live;
            long server;
            switch (route)
            {
                case "isEligibleAccount":
                    RequireMethod(method, "GET");
                    return Json(200, true);
                case "Server/GetCurrent":
                {
                    RequireMethod(method, "GET");
                    var session = ShopService.ActiveCharacter(account);
                    if (session is null || !session.IsInWorld || session.AccountId != account
                        || session.ServerId <= 0 || !session.HasTransport)
                        throw new ShopException(409, "active_character_required");
                    // Resolve the authenticated in-world character rather than
                    // trust a guessed server ID or client-supplied wallet. The
                    // game session owns the live Kama amount, even before save.
                    return Json(200, new
                    {
                        server_id = session.ServerId,
                        character_kamas = session.State.Kamas
                    });
                }
                case "Rate/GetDirectionsRates":
                {
                    RequireMethod(method, "GET");
                    server = input.Positive("serverId", "server_id", "server");
                    var rates = store.Rates(server);
                    return Json(200, new { rates = new[]
                    {
                        new { type = "OGRINES_FOR_KAMAS", rate = rates.OgrinesForKamas },
                        new { type = "KAMAS_FOR_OGRINES", rate = rates.KamasForOgrines }
                    }});
                }
                case "Rate/GetRateAverage":
                    RequireMethod(method, "GET");
                    server = input.Positive("serverId", "server_id", "server");
                    return Json(200, store.Rates(server).Average);
                case "Rate/GetHistory":
                {
                    RequireMethod(method, "GET");
                    server = input.Positive("serverId", "server_id", "server");
                    long requestedDays = input.OptionalPositive("days") ?? 30;
                    if (requestedDays > 90) throw new ShopException(400, "invalid_days");
                    var rates = store.Rates(server);
                    var days = store.History(server, (int)requestedDays).Select(d => new
                    {
                        date = d.Date, ogrines = d.Ogrines, kamas = d.Kamas,
                        rate = d.Rate, trades = d.Trades
                    });
                    return Json(200, new
                    {
                        server_id = server, ask = rates.OgrinesForKamas,
                        bid = rates.KamasForOgrines, average = rates.Average,
                        days
                    });
                }
                case "Bid/GetOffersKamas":
                case "Bid/GetOffersOgrines":
                case "Bid/GetOffersOgrinesFromServer":
                {
                    RequireMethod(method, "GET");
                    server = input.Positive("serverId", "server_id", "server");
                    bool sellingOgrines = route != "Bid/GetOffersKamas";
                    var offers = store.Offers(server, sellingOgrines)
                        .Select(o => new
                        {
                            ogrine = o.Ogrines, kama = o.Kamas, rate = o.Rate,
                            rate_text = o.Rate.ToString("N0", CultureInfo.GetCultureInfo("fr-FR"))
                        }).ToArray();
                    return Json(200, new { type = sellingOgrines ? "OGRINES" : "KAMAS", offers });
                }
                case "Bid/GetAccountBids":
                {
                    RequireMethod(method, "GET");
                    string? status = input.Optional("status");
                    server = input.OptionalPositive("serverId", "server_id", "server") ?? 0;
                    return Json(200, store.AccountBids(account, status, server).Select(Bid).ToArray());
                }
                case "Bid/CreateBidKamasToOgrines":
                case "Bid/CreateBidOgrinesToKamas":
                {
                    RequireMethod(method, "POST");
                    server = input.Positive("serverId", "server_id", "server");
                    long ogrines = input.Positive("ogrinesQuantity", "ogrines_quantity", "ogrines");
                    long kamas = input.Positive("kamasQuantity", "kamas_quantity", "kamas");
                    long rate = input.Positive("rate");
                    var bid = store.CreateBid(account, server,
                        route == "Bid/CreateBidOgrinesToKamas", ogrines, kamas, rate);
                    return Json(200, Bid(bid));
                }
                case "Bid/CancelBid":
                {
                    RequireMethod(method, "POST");
                    long id = input.Positive("id");
                    string? type = input.Optional("type");
                    bool? sell = type?.ToUpperInvariant() switch
                    {
                        "OGRINES" or "OGRINE" or "OGRINES_FOR_KAMAS" => true,
                        "KAMAS" or "KAMA" or "KAMAS_FOR_OGRINES" => false,
                        _ => null
                    };
                    return Json(200, Bid(store.CancelBid(account, id, sell)));
                }
                case "Sale/BuyOgrines":
                case "Sale/BuyKamas":
                {
                    RequireMethod(method, "POST");
                    server = input.Positive("serverId", "server_id", "server");
                    long ogrines = input.Positive("ogrinesQuantity", "ogrines_quantity", "ogrines");
                    long kamas = input.Positive("kamasQuantity", "kamas_quantity", "kamas");
                    long rate = input.Positive("rate");
                    var sales = store.Buy(account, server, route == "Sale/BuyOgrines", ogrines, kamas, rate);
                    return Json(200, sales.Select(Sale).ToArray());
                }
                case "Sale/GetPurchasesByAccountIdFromServer":
                case "Sale/GetPurchasesDuringTimeFromServer":
                {
                    RequireMethod(method, "GET");
                    server = input.OptionalPositive("serverId", "server_id") ?? 0;
                    return Json(200, store.Purchases(account, server).Select(Sale).ToArray());
                }
                case "BufferKamasList":
                {
                    RequireMethod(method, "GET");
                    server = input.Positive("server", "serverId", "server_id");
                    var buffer = store.Buffer(account, server);
                    return Json(200, buffer.Id == 0 ? Array.Empty<object>()
                        : new[] { Buffer(buffer) });
                }
                case "PushKamasToBuffer":
                {
                    RequireMethod(method, "POST");
                    server = input.Positive("server", "serverId", "server_id");
                    long amount = input.Positive("amount");
                    if (exchange is not null)
                        throw new ShopException(409, "live_character_transfer_required");
                    var buffer = await BakExchangeService.TransferAsync(account, server, amount, deposit: true);
                    return Json(200, buffer.Id);
                }
                case "ConsumeBufferKamas":
                {
                    RequireMethod(method, "POST");
                    long amount = input.Positive("amount");
                    long bufferId = input.Positive("bufferId", "buffer_id");
                    var session = ShopService.ActiveCharacter(account)
                        ?? throw new ShopException(409, "active_character_required");
                    server = session.ServerId;
                    var buffer = store.Buffer(account, server);
                    if (buffer.Id != bufferId)
                        throw new ShopException(403, "buffer_not_owned");
                    if (exchange is not null)
                        throw new ShopException(409, "live_character_transfer_required");
                    // To the bank, as the client's own «Collect» does: its text says the kamas go there.
                    store.CollectToBank(account, checked((int)server), amount);
                    await Handlers.BankHandler.RefreshWindowsAsync(new AccountOnServer(account, (int)server), null);
                    return Json(200, true);
                }
                default: throw new ShopException(404, "route_not_found");
            }
        }
        catch (ShopException ex) { return Json(ex.StatusCode, new { error = ex.Code, message = ex.Code }); }
        catch (Exception ex) when (ex is OverflowException or FormatException or JsonException)
        { return Json(400, new { error = "invalid_request", message = "invalid_request" }); }
    }

    private static object Buffer(BakBufferSnapshot buffer) => new
    {
        id = buffer.Id, amount = buffer.Kamas
    };
    private static string Date(long utc) => DateTimeOffset.FromUnixTimeSeconds(utc)
        .UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    private static object Bid(BakBidSnapshot bid) => new
    {
        id = bid.Id, heading_id = bid.SellingOgrines ? 2 : 1,
        account_id = bid.Account, sale_article_id = bid.SellingOgrines ? 2 : 1,
        sale_quantity = bid.SellingOgrines ? bid.OriginalOgrines :
            checked(bid.OriginalOgrines * bid.Rate),
        sale_remaining = bid.SellingOgrines ? bid.RemainingOgrines :
            checked(bid.RemainingOgrines * bid.Rate),
        exchange_article_id = bid.SellingOgrines ? 1 : 2,
        exchange_quantity = bid.SellingOgrines ? checked(bid.OriginalOgrines * bid.Rate)
            : bid.OriginalOgrines,
        rate = bid.Rate, seller_params = "", added_date = Date(bid.CreatedUtc), added_ip = "",
        current_status = bid.Status, current_status_date = Date(bid.UpdatedUtc),
        current_status_account_id = (long?)null
    };
    private static object Sale(BakSaleSnapshot sale) => new
    {
        id = sale.Id, bid = Bid(sale.Bid), buy_amount = sale.BuyAmount,
        paid_amount = sale.PaidAmount, added_date = Date(sale.CreatedUtc),
        added_ip = "", generated_id = sale.Id.ToString(CultureInfo.InvariantCulture)
    };
    private static Response Json(int status, object payload)
        => new(status, JsonSerializer.Serialize(payload));
    private static void RequireMethod(string actual, string required)
    {
        if (actual != required) throw new ShopException(405, "method_not_allowed");
    }

    /// <summary>Native SDKs send either URL-query or form/json parameters.</summary>
    private sealed class Input : IDisposable
    {
        private readonly JsonDocument? _json;
        private readonly NameValueCollection _query;
        private readonly Dictionary<string, string> _form = new(StringComparer.OrdinalIgnoreCase);
        internal Input(string body, NameValueCollection query)
        {
            _query = query;
            if (string.IsNullOrWhiteSpace(body)) return;
            if (body.TrimStart().StartsWith('{'))
            {
                _json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 4 });
                if (_json.RootElement.ValueKind != JsonValueKind.Object)
                    throw new ShopException(400, "invalid_request");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in _json.RootElement.EnumerateObject())
                    if (!names.Add(prop.Name)) throw new ShopException(400, "invalid_request");
            }
            else
            {
                foreach (var field in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var pair = field.Split('=', 2);
                    string name = Uri.UnescapeDataString(pair[0].Replace('+', ' '));
                    string value = Uri.UnescapeDataString((pair.Length > 1 ? pair[1] : "").Replace('+', ' '));
                    if (!_form.TryAdd(name, value)) throw new ShopException(400, "invalid_request");
                }
            }
        }
        internal string? Optional(params string[] names)
        {
            foreach (var name in names)
            {
                string? q = _query[name];
                if (q is not null) return q;
                if (_form.TryGetValue(name, out string? f)) return f;
                if (_json != null)
                    foreach (var prop in _json.RootElement.EnumerateObject())
                        if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                            return prop.Value.ValueKind switch
                            {
                                JsonValueKind.String => prop.Value.GetString(),
                                JsonValueKind.Number => prop.Value.GetRawText(),
                                _ => throw new ShopException(400, "invalid_request")
                            };
            }
            return null;
        }
        internal long Positive(params string[] names) => OptionalPositive(names)
            ?? throw new ShopException(400, "missing_parameter");
        internal long? OptionalPositive(params string[] names)
        {
            var raw = Optional(names);
            if (raw is null) return null;
            if (!long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
                || value <= 0) throw new ShopException(400, "invalid_parameter");
            return value;
        }
        internal void CheckAccount(long authenticatedAccount)
        {
            long? supplied = OptionalPositive("accountId", "account_id", "account");
            if (supplied.HasValue && supplied.Value != authenticatedAccount)
                throw new ShopException(403, "account_mismatch");
        }
        public void Dispose() => _json?.Dispose();
    }
}
