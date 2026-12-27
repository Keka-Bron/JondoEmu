using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Il2CppCom.Ankama.Shopi.Client;
using Il2CppCom.Ankama.Shopi.Model;
using Il2CppCore.UILogic.Web.Shop;
using Il2CppCore.UILogic.Web.Shop.Data;
using Il2CppCore.UILogic.Web.Shop.ShopNew;
using MelonLoader;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// Keeps the native catalogue, previews and confirmation windows. GO is the local Jondo Coin
    /// tender and OG remains Ogrines. The client has only one virtual-price column, so GO receives
    /// a display-only projection into its second price column. That projection never reaches a
    /// payment provider: every confirmed purchase goes to the authenticated local GO/OG cashier.
    /// </summary>
    internal static class NativeShop
    {
        private static string Endpoint => Jondo.Unity.Launcher.LaunchPorts.Current.HaapiUrl + "/json/Shop/v1/fr/shops/DOFUS_UNITY_INGAME/";
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly ConcurrentQueue<Action> ToUnity = new ConcurrentQueue<Action>();
        private static readonly Dictionary<string, Attempt> Attempts = new Dictionary<string, Attempt>();
        private static readonly Dictionary<string, Queue<PaidReceipt>> PaidReceipts = new Dictionary<string, Queue<PaidReceipt>>();
        private static long? _jondoCoins;
        private static long? _ogrines;
        private static bool _loadingWallet;
        private static string _sessionToken;
        private static long? _accountId;
        private static long _sessionRevision;
        private static WebShopiHandler _walletHandler;
        private static IntPtr _confirmationUi;
        private static Attempt _confirmationAttempt;
        [ThreadStatic] private static Attempt _confirmedDispatch;
        private static uint CoinBalance => (uint)Math.Clamp(_jondoCoins.GetValueOrDefault(), 0, uint.MaxValue);
        [ThreadStatic] private static bool _openingCoinConfirmation;

        private const string AccountServiceGuidance = "Configurez ce service dans le launcher → Services du compte. Choisissez le compte concerné, puis vérifiez le devis avant de confirmer.";

        private static bool NeedsAccountConfiguration(BaseShopArticleData article)
            => article != null && (article.id == 9402 || article.id == 1205);

        internal static bool GuideAccountService(ShopUi ui)
        {
            if (!JondoFixMod.UseLocalRedirect || ui == null || !NeedsAccountConfiguration(ui.m_displayedArticle)) return false;
            ui.Bus().Notify(new NoticeAction(AccountServiceGuidance));
            return true;
        }

        internal static bool GuideAccountService(ShopArticle tile)
        {
            if (!JondoFixMod.UseLocalRedirect || tile == null || !NeedsAccountConfiguration(tile.data)) return false;
            tile.m_bus.Notify(new NoticeAction(AccountServiceGuidance));
            return true;
        }

        internal static void OpenCoinConfirmation(ShopUi ui) => OpenCoinConfirmation(ui.OnBuyWithOgrins);
        internal static void OpenCoinConfirmation(ShopArticle tile) => OpenCoinConfirmation(tile.OnBuyWithOgrins);

        private static void OpenCoinConfirmation(Action nativeOgrineButton)
        {
            // Let the game allocate and dispatch its own confirmation. Its receiver may defer
            // popup creation while assets load, so rewrite the message before that handoff.
            bool previous = _openingCoinConfirmation;
            _openingCoinConfirmation = true;
            try { nativeOgrineButton(); }
            finally { _openingCoinConfirmation = previous; }
        }

        internal static void RewriteNativeConfirmation(ShopConfirmation message)
        {
            if (!JondoFixMod.UseLocalRedirect || message == null) return;
            if (_openingCoinConfirmation)
            {
                message.SetBalance(CoinBalance);
                message.SetInOgrines(false);
            }
            else if (message.InOgrines() && _ogrines.HasValue)
            {
                // The authenticated local wallet is also authoritative for the native OG popup.
                message.SetBalance((uint)Math.Clamp(_ogrines.Value, 0, uint.MaxValue));
            }
        }

        private sealed class Attempt
        {
            internal string Key;
            internal string ArticleId;
            internal string Currency;
            internal string Mode;
            internal long Amount;
            internal string CartId;
            internal long AccountId;
            internal string Token;
            internal bool Busy;
            internal bool Submitted;
            internal bool Finished;
        }

        internal sealed class PaidReceipt
        {
            internal long AccountId;
            internal string ArticleId;
            internal string Name;
            internal string Mode;
            internal long Amount;
        }

        internal static void Tick()
        {
            EnsureSession();
            while (ToUnity.TryDequeue(out var action))
                try { action(); }
                catch (Exception ex) { MelonLogger.Warning("[NativeShop] UI refresh: " + ex.GetType().Name); }
            // Correct the stock Unity BaK's fabricated 650 K/OG fallback using
            // only offers on this server; never affect the player's PTS client.
            try { NativeBakPortal.TickMarketRate(); }
            catch (Exception ex) { MelonLogger.Warning("[NativeBaK] Rate UI refresh: " + ex.GetType().Name); }
        }

        private static string Token => Environment.GetEnvironmentVariable("JONDO_PLAYER_TOKEN")
            ?? Environment.GetEnvironmentVariable("JONDO_CONTROL_TOKEN");

        // Re-use the account's existing local-only launcher credentials and Unity dispatch;
        // the BaK course/bank portal must not create an alternate authentication system.
        internal static string LocalToken => Token;
        internal static void PostOnUnity(Action action) => ToUnity.Enqueue(action);

        private static void EnsureSession()
        {
            var token = Token;
            if (string.Equals(token, _sessionToken, StringComparison.Ordinal)) return;
            _sessionToken = token;
            _sessionRevision++;
            _accountId = null;
            _jondoCoins = null;
            _ogrines = null;
            _loadingWallet = false;
            _confirmationAttempt = null;
            _confirmationUi = IntPtr.Zero;
            PaidReceipts.Clear();
            // Old responses cannot paint another account's balance. Attempts are keyed by the
            // authenticated account, so refreshing a token for the same account keeps its cart.
            if (_walletHandler != null && !string.IsNullOrWhiteSpace(token)) RefreshWallet(_walletHandler);
        }

        private static string AttemptKey(int articleId, bool ogrines)
        {
            EnsureSession();
            return _accountId.HasValue ? _accountId.Value.ToString(CultureInfo.InvariantCulture) + ":"
                + articleId.ToString(CultureInfo.InvariantCulture) + (ogrines ? ":OG" : ":GO") : null;
        }

        internal static void Authenticate(Il2CppSystem.Net.Http.HttpRequestMessage request)
        {
            if (!JondoFixMod.UseLocalRedirect || request?.RequestUri == null) return;
            var uri = request.RequestUri;
            // Do not attach account credentials to images, arbitrary links or any remote host.
            if (!uri.IsAbsoluteUri || uri.Scheme != "http" || uri.Host != "127.0.0.1" || uri.Port != Jondo.Unity.Launcher.LaunchPorts.Current.Haapi) return;
            if (!uri.AbsolutePath.StartsWith("/json/Shop/v1/", StringComparison.Ordinal)
                // The native BaK uses a separate generated HaapiDofus client. Its
                // account-bound order book needs the same local-only credentials.
                && !uri.AbsolutePath.StartsWith("/json/Dofus/v3/Bak/", StringComparison.Ordinal)
                && uri.AbsolutePath != "/json/Ankama/v5/Money/OgrinsAccount"
                && uri.AbsolutePath != "/json/Ankama/v5/Money/OgrinsAmount"
                && uri.AbsolutePath != "/json/Ankama/v5/Account/GetAccessTokenFromAnkamaApiKey") return;
            var token = Token;
            if (string.IsNullOrWhiteSpace(token)) return;
            request.Headers.Remove("Authorization");
            request.Headers.Remove("apikey");
            request.Headers.TryAddWithoutValidation("apikey", token);
        }

        internal static void ProjectPrices(BaseShopArticleData article)
        {
            if (!JondoFixMod.UseLocalRedirect || article?.prices == null) return;
            var prices = article.prices;
            for (int i = 0; i < prices.Count; i++)
            {
                var mode = prices[i];
                var coin = mode.ArticleVirtualPaymentMode;
                if (coin == null || coin.PaymentModeId != VirtualPaymentModeId.GO
                    || coin.Price == null || coin.Price.Currency != "JC") continue;
                // OC is only the native view-model's two-column discriminator. Its original
                // checkout is intercepted below; the server rejects every NON_VIRTUAL request.
                prices[i] = new ArticlePaymentModeOneOf(
                    ArticlePaymentModeOneOf.DiscriminatorEnum.ArticleNonVirtualPaymentMode,
                    null, new ArticleNonVirtualPaymentMode(NonVirtualPaymentModeId.OC,
                        coin.PromotionIds, coin.Price), null);
            }
        }

        private static Price GetPrice(BaseShopArticleData article, bool ogrines)
        {
            if (article?.prices == null) return null;
            foreach (var mode in article.prices)
            {
                if (ogrines && mode.ArticleVirtualPaymentMode?.PaymentModeId == VirtualPaymentModeId.OG)
                    return mode.ArticleVirtualPaymentMode.Price;
                if (!ogrines && mode.ArticleNonVirtualPaymentMode?.Price?.Currency == "JC")
                    return mode.ArticleNonVirtualPaymentMode.Price;
            }
            return null;
        }

        private static string Amount(double value) => value.ToString("0", CultureInfo.InvariantCulture);
        internal static void TilePrices(ShopArticle tile, BaseShopArticleData article)
        {
            if (!JondoFixMod.UseLocalRedirect || tile == null) return;
            if (GetPrice(article, false) is { } price)
            {
                tile.m_binding.lbl_realPriceValue.text = Amount(price.Amount);
                tile.m_binding.lbl_deviseValue.text = "JC";
                tile.m_binding.ctr_realPrice.tooltip = "Jondo Coins";
            }
        }

        internal static void DetailPrices(ShopUi ui, ShopArticleData article)
        {
            if (!JondoFixMod.UseLocalRedirect || ui == null) return;
            // In 3.6.10.11 DofusButtonCustom.set_text can throw from
            // UpdateContent when the generated binding is not initialized.
            // Avoid re-running the native button lifecycle: only change the
            // existing visible price label when it is actually present.
            var coinButton = FindNode(ui.Root(), "btn_nonVirtualPrice", 0);
            if (GetPrice(article, false) is { } coins)
            {
                var priceLabel = FindDescendantCurrencyLabel(coinButton, "JC", 0);
                if (priceLabel != null)
                    priceLabel.text = Amount(coins.Amount) + " JC";
            }
            // The native virtual-currency button already formats the Ogrine
            // amount with its icon. Do not write to its fragile custom setter.
        }

        internal static void PrepareConfirmation(ShopArticleConfirmPurchaseUi ui, ShopArticleData article, bool ogrines)
        {
            if (!JondoFixMod.UseLocalRedirect) return;
            _confirmationAttempt = null;
            _confirmationUi = ui.Pointer;
            if (NeedsAccountConfiguration(article)) return;
            var key = AttemptKey(article.id, ogrines);
            if (key == null) return;
            // A response lost after commit must retry the same cart. Only a completed receipt
            // permits a fresh purchase when the player opens another confirmation window.
            if (Attempts.TryGetValue(key, out var previous) && !previous.Finished)
            {
                if (!previous.Busy)
                {
                    previous.Submitted = false;
                    previous.Token = _sessionToken;
                }
                if (!RestoreQuotedPrice(ui, previous)) return;
                _confirmationAttempt = previous;
                return;
            }
            var price = GetPrice(article, ogrines);
            if (price == null || !double.IsFinite(price.Amount) || price.Amount < 0
                || price.Amount != Math.Truncate(price.Amount) || price.Amount > 1_000_000_000_000d) return;
            Attempts[key] = new Attempt { Key = key, ArticleId = article.id.ToString(CultureInfo.InvariantCulture),
                Currency = ogrines ? "OGR" : "JC", Mode = ogrines ? "OG" : "GO",
                Amount = checked((long)price.Amount), AccountId = _accountId.Value, Token = _sessionToken };
            _confirmationAttempt = Attempts[key];
        }

        private static bool RestoreQuotedPrice(ShopArticleConfirmPurchaseUi ui, Attempt attempt)
        {
            // Address the actual named UI node. The generated value-type binding can expose
            // shifted cached fields in this client build; normal labels stay entirely native.
            var price = FindNode(ui.Root(), "lbl_price", 0)?.TryCast<TextElement>();
            if (price == null) return false;
            price.text = Amount(attempt.Amount) + (attempt.Mode == "OG" ? " Ogrines" : " JC");
            return true;
        }

        private static TextElement FindDescendantCurrencyLabel(VisualElement node,
            string currency, int depth)
        {
            if (node == null || depth > 16) return null;
            var text = node.TryCast<TextElement>();
            if (text != null && !string.IsNullOrEmpty(text.text) &&
                text.text.Contains(currency, StringComparison.OrdinalIgnoreCase))
                return text;
            for (int i = 0; i < node.childCount; i++)
            {
                var result = FindDescendantCurrencyLabel(node.ElementAt(i), currency, depth + 1);
                if (result != null) return result;
            }
            return null;
        }

        private static VisualElement FindNode(VisualElement node, string name, int depth)
        {
            if (node == null || depth > 16) return null;
            if (node.name == name) return node;
            for (int i = 0; i < node.childCount; i++)
            {
                var found = FindNode(node.ElementAt(i), name, depth + 1);
                if (found != null) return found;
            }
            return null;
        }

        internal static PaidReceipt TakePaidReceipt(ShopArticleData article, ref bool ogrines)
        {
            if (!JondoFixMod.UseLocalRedirect || article == null || !_accountId.HasValue) return null;
            string key = _accountId.Value.ToString(CultureInfo.InvariantCulture) + ":"
                + article.id.ToString(CultureInfo.InvariantCulture);
            if (!PaidReceipts.TryGetValue(key, out var queue) || queue.Count == 0) return null;
            var receipt = queue.Dequeue();
            if (queue.Count == 0) PaidReceipts.Remove(key);
            ogrines = receipt.Mode == "OG";
            return receipt;
        }

        internal static void ShowPaidReceipt(ShopArticleBoughtUi ui, PaidReceipt receipt)
        {
            if (receipt == null || receipt.AccountId != _accountId) return;
            // The success screen must describe the committed receipt, including a recovered
            // order whose catalogue entry was changed after payment.
            var price = FindNode(ui.Root(), "lbl_price", 0)?.TryCast<TextElement>();
            var name = FindNode(ui.Root(), "lbl_itemName", 0)?.TryCast<TextElement>();
            if (price != null) price.text = Amount(receipt.Amount) + (receipt.Mode == "OG" ? " Ogrines" : " JC");
            if (name != null) name.text = receipt.Name;
        }

        internal static void BeginConfirmedDispatch(ShopArticleConfirmPurchaseUi ui, ShopArticleData article)
        {
            _confirmedDispatch = null;
            EnsureSession();
            if (ui == null || article == null || ui.Pointer != _confirmationUi || _confirmationAttempt == null
                || _confirmationAttempt.AccountId != _accountId
                || _confirmationAttempt.ArticleId != article.id.ToString(CultureInfo.InvariantCulture)) return;
            _confirmedDispatch = _confirmationAttempt;
        }

        internal static void EndConfirmedDispatch() => _confirmedDispatch = null;

        internal static bool Purchase(WebShopiHandler handler, ShopPurchase message)
        {
            if (!JondoFixMod.UseLocalRedirect) return false;
            if (handler == null || message?.Article() == null) return true;
            var article = message.Article();
            // djg's boolean selects the original web-payment path; it is NOT the tender.
            // Bind the payment to the actual final confirmation callback and its saved quote.
            var attempt = _confirmedDispatch;
            _confirmedDispatch = null;
            if (NeedsAccountConfiguration(article))
            {
                ShowError(handler, AccountServiceGuidance);
                return true;
            }
            if (attempt == null || attempt.AccountId != _accountId
                || attempt.ArticleId != article.id.ToString(CultureInfo.InvariantCulture))
            {
                // A direct/free action must not silently bypass the final native amount confirmation.
                ShowError(handler, "Confirmez le montant dans la boutique.");
                return true;
            }
            // Native confirmation callbacks can arrive twice in the same frame.
            if (attempt.Busy || attempt.Submitted || attempt.Finished) return true;
            bool ogrines = attempt.Mode == "OG";
            if (attempt.CartId == null)
            {
                var price = GetPrice(article, ogrines);
                if (article.hasExpired || price == null || !double.IsFinite(price.Amount) || price.Amount < 0
                    || price.Amount != Math.Truncate(price.Amount) || price.Amount > 1_000_000_000_000d)
                {
                    ShowError(handler, "Cet article est indisponible.");
                    return true;
                }
            }
            // An existing cart may already be paid. The server recovers its immutable receipt
            // before checking today's catalogue, without creating another payment.
            attempt.Busy = true;
            attempt.Submitted = true;
            _ = Task.Run(() => SubmitAsync(attempt, handler, message));
            return true;
        }

        private sealed class ShopFailure : Exception
        {
            internal readonly int Status;
            internal readonly string Code;
            internal ShopFailure(int status, string code) : base(code) { Status = status; Code = code; }
        }

        private static async Task<JsonDocument> RequestAsync(string route, string token, object body = null)
        {
            if (string.IsNullOrWhiteSpace(token)) throw new ShopFailure(401, "authentication_required");
            using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, Endpoint + route);
            request.Headers.TryAddWithoutValidation("apikey", token);
            if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            // ResponseHeadersRead ends HttpClient.Timeout at the headers. Bound the body too,
            // so a stalled tunnel releases Busy and can safely replay the same confirmed cart.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            if (response.Content.Headers.ContentLength > 1_048_576) throw new ShopFailure(502, "invalid_response");
            var text = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
            if (text.Length > 1_048_576) throw new ShopFailure(502, "invalid_response");
            var document = JsonDocument.Parse(text);
            if (!response.IsSuccessStatusCode)
            {
                string code = document.RootElement.TryGetProperty("error", out var error)
                    && error.ValueKind == JsonValueKind.String ? error.GetString() : "request_failed";
                document.Dispose();
                throw new ShopFailure((int)response.StatusCode, code);
            }
            return document;
        }

        private static async Task SubmitAsync(Attempt attempt, WebShopiHandler handler, ShopPurchase message)
        {
            try
            {
                if (attempt.CartId == null)
                {
                    using var cart = await RequestAsync("carts", attempt.Token, new { cart_details = new[] { new {
                        discriminator = "CartDetailClassicRequest", cart_detail_classic_request = new {
                            article_id = attempt.ArticleId, quantity = 1, chosen_references = Array.Empty<object>() } } } });
                    attempt.CartId = cart.RootElement.GetProperty("id").GetString();
                    if (!Guid.TryParse(attempt.CartId, out _)) throw new ShopFailure(502, "invalid_response");
                }
                using var order = await RequestAsync("carts/" + attempt.CartId + "/orders", attempt.Token, new {
                    payment = new { discriminator = "VIRTUAL", virtual_payment_request = new {
                        payment_mode_id = attempt.Mode, amount = attempt.Amount, currency = attempt.Currency } },
                    confirmed_lines = new[] { new { article_id = attempt.ArticleId, quantity = 1 } },
                    options = Array.Empty<object>() });
                string orderId = order.RootElement.GetProperty("id").GetString();
                var payment = order.RootElement.GetProperty("payment").GetProperty("virtual_payment");
                var details = order.RootElement.GetProperty("order_details");
                if (string.IsNullOrEmpty(orderId) || details.GetArrayLength() != 1
                    || details[0].GetProperty("article_id").GetString() != attempt.ArticleId
                    || details[0].GetProperty("quantity").GetInt32() != 1
                    || payment.GetProperty("payment_mode_id").GetString() != attempt.Mode
                    || payment.GetProperty("currency").GetString() != attempt.Currency
                    || payment.GetProperty("amount").GetInt64() != attempt.Amount)
                    throw new ShopFailure(502, "invalid_response");
                var paidReceipt = new PaidReceipt { AccountId = attempt.AccountId,
                    ArticleId = details[0].GetProperty("article_id").GetString(),
                    Name = details[0].GetProperty("article_name").GetString(),
                    Amount = payment.GetProperty("amount").GetInt64(),
                    Mode = payment.GetProperty("payment_mode_id").GetString() };
                ToUnity.Enqueue(() =>
                {
                    attempt.Busy = false;
                    attempt.Finished = true;
                    if (_accountId != attempt.AccountId) return;
                    // Reuse the game's native success and gift UI. The callback does not perform
                    // a payment; it consumes the already committed receipt from the local cashier.
                    string receiptKey = paidReceipt.AccountId.ToString(CultureInfo.InvariantCulture) + ":" + paidReceipt.ArticleId;
                    if (!PaidReceipts.TryGetValue(receiptKey, out var receipts))
                        PaidReceipts[receiptKey] = receipts = new Queue<PaidReceipt>();
                    receipts.Enqueue(paidReceipt);
                    handler.OnPayOrderOgrinesRequestSuccess(new AnkamaOgrinePayment(orderId, orderId), message);
                    RefreshWallet(handler);
                    MelonLogger.Msg("[NativeShop] Confirmed " + attempt.ArticleId + " (" + attempt.Mode + ").");
                });
            }
            catch (Exception ex)
            {
                int status = ex is ShopFailure failure ? failure.Status : 503;
                string code = ex is ShopFailure shop ? shop.Code : "response_unconfirmed";
                ToUnity.Enqueue(() =>
                {
                    attempt.Busy = false;
                    if (code is "price_changed" or "catalogue_changed" or "cart_expired" or "article_unavailable"
                        or "active_character_changed" or "cart_not_found" or "cart_changed"
                        or "account_service_parameters_required")
                        attempt.Finished = true; // Definitively unpaid: a refreshed offer needs a fresh quote.
                    if (_accountId != attempt.AccountId) return;
                    // The cart remains available for a safe retry. Reopening its confirmation
                    // clears Submitted; a duplicate callback from the same window cannot pay twice.
                    ShowError(handler, Explain(code));
                    MelonLogger.Warning("[NativeShop] Purchase: " + code + " (" + status + ").");
                });
            }
        }

        internal static void RefreshWallet(WebShopiHandler handler)
        {
            if (!JondoFixMod.UseLocalRedirect) return;
            EnsureSession();
            if (_loadingWallet || string.IsNullOrWhiteSpace(_sessionToken)) return;
            _walletHandler = handler;
            _loadingWallet = true;
            var token = _sessionToken;
            long revision = _sessionRevision;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var wallet = await RequestAsync("wallet", token);
                    if (!long.TryParse(wallet.RootElement.GetProperty("account_id").GetString(),
                        NumberStyles.None, CultureInfo.InvariantCulture, out long accountId) || accountId <= 0)
                        throw new ShopFailure(502, "invalid_response");
                    long jc = wallet.RootElement.GetProperty("jondo_coins").GetInt64();
                    long og = wallet.RootElement.GetProperty("ogrines").GetInt64();
                    ToUnity.Enqueue(() =>
                    {
                        if (revision != _sessionRevision) return;
                        _loadingWallet = false;
                        _accountId = accountId;
                        _jondoCoins = jc;
                        _ogrines = og;
                        if (handler == null) return;
                        // Linked lots do not update the total. Ask the native HAAPI handler to
                        // refresh its shared OG balance and the visible shop header as well.
                        handler.m_bus.Send(new RefreshOgrinesAction());
                    });
                }
                catch
                {
                    ToUnity.Enqueue(() =>
                    {
                        if (revision != _sessionRevision) return;
                        _loadingWallet = false; _accountId = null; _jondoCoins = null; _ogrines = null;
                    });
                }
            });
        }

        // The shop error callback discards ApiException.Message and displays a timeout.
        // Use the same native generic popup action with the actual local cashier explanation.
        private static void ShowError(WebShopiHandler handler, string message)
            => handler.m_bus.Notify(new NoticeAction(message));

        private static string Explain(string code) => code switch
        {
            "account_service_parameters_required" => AccountServiceGuidance,
            "insufficient_funds" or "insufficient_jondo_coins" or "insufficient_ogrines" => "Solde insuffisant pour cet achat.",
            "price_changed" or "catalogue_changed" => "Le prix a changé. Actualisez la boutique avant de confirmer.",
            "article_unavailable" => "Cet article est actuellement indisponible.",
            "cart_changed" => "Le contenu du panier a changé. Ouvrez à nouveau l’article pour confirmer votre achat.",
            "account_limit" or "purchase_limit" or "account_purchase_limit" => "La limite d'achat de cet article est atteinte pour votre compte.",
            "already_owned" => "Votre compte possède déjà ce contenu.",
            "havenbag_room_limit" => "Votre Havre-Sac possède déjà le nombre maximum de pièces.",
            "character_slot_limit" => "Votre compte possède déjà le nombre maximum d'emplacements de personnage.",
            "quantity_limit" => "La quantité demandée dépasse la limite de cet article.",
            "cart_expired" or "cart_not_found" => "Ce panier a expiré. Ouvrez à nouveau l'article pour confirmer un nouvel achat.",
            "out_of_stock" => "Cet article est épuisé.",
            "active_character_required" => "Connectez votre personnage pour acheter.",
            "active_character_changed" => "Le personnage actif a changé. Confirmez à nouveau l'achat avec ce personnage.",
            "inventory_busy" => "Terminez votre échange avant de confirmer l'achat.",
            "authentication_required" => "Votre session boutique a expiré. Reconnectez-vous.",
            "response_unconfirmed" => "Réponse non reçue. Réessayez le même achat : le paiement ne sera pas doublé.",
            _ => "L'achat n'a pas pu être confirmé. Réessayez dans quelques instants."
        };
    }

    [HarmonyPatch(typeof(Il2CppCom.Ankama.Shopi.Client.ApiClient), "NewRequest")]
    internal static class ShopRequestAuthentication
    {
        private static void Postfix(Il2CppSystem.Net.Http.HttpRequestMessage __result) => NativeShop.Authenticate(__result);
    }

    [HarmonyPatch(typeof(Il2CppCom.Ankama.HaapiAnkama.Client.ApiClient), "NewRequest")]
    internal static class ShopWalletAuthentication
    {
        private static void Postfix(Il2CppSystem.Net.Http.HttpRequestMessage __result) => NativeShop.Authenticate(__result);
    }

    [HarmonyPatch(typeof(Il2CppCom.Ankama.HaapiDofus.Client.ApiClient), "NewRequest")]
    internal static class BakRequestAuthentication
    {
        // The private BaK uses a separate generated HAAPI client from Shopi.
        // Authenticate only the strict local Bak/ prefix, never remote endpoints.
        private static void Postfix(Il2CppSystem.Net.Http.HttpRequestMessage __result)
            => NativeShop.Authenticate(__result);
    }

    [HarmonyPatch(typeof(ShopArticleData), nameof(ShopArticleData.GetCurrency))]
    internal static class ShopCoinCurrencyLabel
    {
        private static bool Prefix(string __0, ref string __result)
        {
            if (!JondoFixMod.UseLocalRedirect || __0 != "JC") return true;
            __result = "JC";
            return false;
        }
    }

    [HarmonyPatch(typeof(ShopArticle), nameof(ShopArticle.SetPrices))]
    internal static class ShopTileCoinLabel
    {
        private static void Prefix(BaseShopArticleData __0) => NativeShop.ProjectPrices(__0);
        private static void Postfix(ShopArticle __instance, BaseShopArticleData __0) => NativeShop.TilePrices(__instance, __0);
    }

    [HarmonyPatch(typeof(ShopUi), nameof(ShopUi.SetPrices))]
    internal static class ShopDetailCoinLabel
    {
        private static void Prefix(ShopArticleData __0) => NativeShop.ProjectPrices(__0);
        private static void Postfix(ShopUi __instance, ShopArticleData __0) => NativeShop.DetailPrices(__instance, __0);
    }

    /// <summary>The client has the receiver of a confirmation more than once, as it does with many methods: all are hooked.</summary>
    [HarmonyPatch]
    internal static class ShopCoinConfirmationReceiver
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(ShopConfirmationReceiver)))
            {
                var takes = method.GetParameters();
                if (takes.Length == 1 && takes[0].ParameterType == typeof(ShopConfirmation)) yield return method;
            }
        }

        private static void Prefix(ShopConfirmation __0) => NativeShop.RewriteNativeConfirmation(__0);
    }

    [HarmonyPatch(typeof(ShopArticleConfirmPurchaseUi), nameof(ShopArticleConfirmPurchaseUi.SetupUi))]
    internal static class ShopPrepareConfirmation
    {
        private static void Postfix(ShopArticleConfirmPurchaseUi __instance, ShopArticleData __0, bool __3)
            => NativeShop.PrepareConfirmation(__instance, __0, __3);
    }

    [HarmonyPatch(typeof(ShopArticleBoughtUi), nameof(ShopArticleBoughtUi.SetupUi))]
    internal static class ShopPaidReceipt
    {
        private static void Prefix(ShopArticleData __0, ref bool __3, out NativeShop.PaidReceipt __state)
            => __state = NativeShop.TakePaidReceipt(__0, ref __3);
        private static void Postfix(ShopArticleBoughtUi __instance, NativeShop.PaidReceipt __state)
            => NativeShop.ShowPaidReceipt(__instance, __state);
    }

    [HarmonyPatch(typeof(ShopArticleConfirmPurchaseUi.__c__DisplayClass1_1), "_SetupUi_b__1")]
    internal static class ShopConfirmedTender
    {
        private static void Prefix(ShopArticleConfirmPurchaseUi.__c__DisplayClass1_1 __instance)
            => NativeShop.BeginConfirmedDispatch(__instance.field_Public___c__DisplayClass1_0_0.__4__this,
                __instance.dofusShopArticle);
        private static void Postfix() => NativeShop.EndConfirmedDispatch();
        private static Exception Finalizer(Exception __exception)
        {
            NativeShop.EndConfirmedDispatch();
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ShopUi), nameof(ShopUi.OnBuyWithMoney))]
    internal static class ShopDetailCoinConfirmation
    {
        private static bool Prefix(ShopUi __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            if (NativeShop.GuideAccountService(__instance)) return false;
            NativeShop.OpenCoinConfirmation(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShopArticle), nameof(ShopArticle.OnBuyWithMoney))]
    internal static class ShopTileCoinConfirmation
    {
        private static bool Prefix(ShopArticle __instance)
        {
            if (!JondoFixMod.UseLocalRedirect) return true;
            if (NativeShop.GuideAccountService(__instance)) return false;
            NativeShop.OpenCoinConfirmation(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShopUi), nameof(ShopUi.OnBuyWithOgrins))]
    internal static class ShopDetailAccountConfiguration
    {
        private static bool Prefix(ShopUi __instance) => !NativeShop.GuideAccountService(__instance);
    }

    [HarmonyPatch(typeof(ShopArticle), nameof(ShopArticle.OnBuyWithOgrins))]
    internal static class ShopTileAccountConfiguration
    {
        private static bool Prefix(ShopArticle __instance) => !NativeShop.GuideAccountService(__instance);
    }

    [HarmonyPatch(typeof(WebShopiHandler), "OnShopArticleCreateCartRequestAction")]
    internal static class ShopLocalCheckout
    {
        private static bool Prefix(WebShopiHandler __instance, ShopPurchase __0, ref bool __result)
        {
            if (!NativeShop.Purchase(__instance, __0)) return true;
            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(WebShopiHandler), "OnRequestShopInitAction")]
    internal static class ShopNativeWalletRefresh
    {
        private static void Postfix(WebShopiHandler __instance) => NativeShop.RefreshWallet(__instance);
    }
}
