using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppCore.UILogic.Components;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// In-client private BaK pages for the native game's two links to dofus.com.
    /// Prices and daily course are read from real local player trade receipts;
    /// no official Ankama exchange is queried and no fake quote is ever shown.
    /// The original BaK tabs, bids, native shop and gift delivery remain intact.
    /// </summary>
    internal static class NativeBakPortal
    {
        private const string CoursePath = "/fr/achat-kamas/cours-kama-ogrines";
        private const string BankPath = "/fr/achat-kamas/banque-ogrines-kamas";
        private static string Endpoint => Jondo.Unity.Launcher.LaunchPorts.Current.HaapiUrl + "/json/Dofus/v3/Bak/";
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler
            { AllowAutoRedirect = false, UseProxy = false })
            { Timeout = TimeSpan.FromSeconds(14) };
        private static readonly Color Ink = new Color(.105f, .115f, .18f, 1f);
        private static readonly Color Panel = new Color(.17f, .195f, .30f, 1f);
        private static readonly Color Gold = new Color(.80f, .74f, .29f, 1f);
        private static readonly Color Muted = new Color(.71f, .76f, .85f, 1f);
        private static readonly Color Surface = new Color(.135f, .15f, .22f, 1f);
        private static readonly Color Accent = new Color(.25f, .60f, .47f, 1f);
        private static VisualElement _host, _portal, _body, _confirmationHost, _confirmation;
        private static int _generation;
        private static bool _pending;
        private static string _screen, _tokenSnapshot;
        private static long _server;

        private static float _marketNextPaint;
        private static float _marketNextQuery;
        private static string _marketToken, _marketRate = "—";
        private static long? _marketKamas, _marketBufferKamas;
        private const string RecoverActionName = "NativeBakPrivateRecoverAction";
        private static bool _recoverAllAfterOpen;
        private static bool _marketQuerying;
        private static int _marketRevision;

        /// <summary>
        /// The unmodified Unity BaK injects a local fallback of 650 K/OG even
        /// when no local player has created any bid. Never display that as a
        /// real private-server quote. Poll the actual account-bound order book
        /// while the game's native BaK tab is visible.
        /// </summary>
        internal static void TickMarketRate()
        {
            if (!JondoFixMod.UseLocalRedirect || Time.unscaledTime < _marketNextPaint) return;
            _marketNextPaint = Time.unscaledTime + 1.5f;
            var bak = FindNativeBak();
            var value = Find(bak, "lbl_marketRateValue", 0)?.TryCast<TextElement>();
            if (value == null) return;
            // The common header is a sibling of bakTab, not inside it.
            // Search the active document, rather than the BaK subtab alone.
            var kamasField = FindVisibleNamed("cf_kamasAmount");
            var kamasText = FirstNumericText(kamasField, 0);
            // The stock BaK sometimes displays an invented "100 000" in
            // this native header even with an empty reserve. Read the actual
            // escrow before exposing the recover action.
            var temporary = FindAnyNamed("ctr_kamasTemporaryAmount");
            // By name and not by the last container seen: two looks at the same element are two
            // wrappers, never equal, and each look added one more button beside the others.
            if (temporary != null && FindAny(temporary, RecoverActionName, 0) == null)
            {
                // The native collect button is disabled by the official
                // client and cannot fire even with extra Clickable handlers.
                // Keep the correct native header layout, replacing only this
                // nonfunctional child with a small private, live action.
                var stockAction = FindAnyNamed("btn_transfer");
                if (stockAction != null)
                    stockAction.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                var action = Button(T("RÉCUPÉRER"), OpenNativeRecover);
                action.name = RecoverActionName;
                action.style.paddingTop = new StyleLength(2f);
                action.style.paddingBottom = new StyleLength(2f);
                action.style.paddingLeft = new StyleLength(8f);
                action.style.paddingRight = new StyleLength(8f);
                action.style.marginRight = new StyleLength(0f);
                action.style.marginLeft = new StyleLength(6f);
                action.style.height = new StyleLength(24f);
                temporary.Add(action);
            }
            string token = NativeShop.LocalToken;
            if (!string.Equals(token, _marketToken, StringComparison.Ordinal))
            {
                _marketToken = token;
                _marketRate = "—";
                _marketKamas = null;
                _marketBufferKamas = null;
                _recoverAllAfterOpen = false;
                _marketNextQuery = 0f;
                _marketQuerying = false;
                _marketRevision++;
            }
            if (!string.Equals(value.text, _marketRate, StringComparison.Ordinal))
                value.text = _marketRate;
            // Native escrow applies an optimistic debit and, on this client,
            // temporarily renders the resulting available balance twice.
            // Reconcile ONLY the displayed private BaK balance against the
            // authenticated, active character's server-side game session.
            if (_marketKamas.HasValue && kamasText != null)
            {
                string correct = Format(_marketKamas.Value);
                if (!string.Equals(kamasText.text, correct, StringComparison.Ordinal))
                    kamasText.text = correct;
            }
            if (temporary != null)
            {
                // Inactive escrow must not advertise a fake recoverable sum.
                long amount = _marketBufferKamas.GetValueOrDefault();
                temporary.style.display = new StyleEnum<DisplayStyle>(
                    _marketBufferKamas.HasValue && amount > 0
                        ? DisplayStyle.Flex : DisplayStyle.None);
                var amountLabel = FindAny(temporary, "lbl_kamasTemporaryAmount", 0)
                    ?.TryCast<TextElement>();
                if (amountLabel != null)
                    amountLabel.text = Format(amount);
            }
            if (_marketQuerying || Time.unscaledTime < _marketNextQuery
                || string.IsNullOrWhiteSpace(token)) return;
            _marketQuerying = true;
            _marketNextQuery = Time.unscaledTime + 10f;
            int revision = ++_marketRevision;
            _ = Task.Run(async () =>
            {
                long ask = 0;
                long? authoritativeKamas = null;
                long? authoritativeBuffer = null;
                try
                {
                    using var session = await RequestAsync("Server/GetCurrent", token);
                    long server = Number(session.RootElement, "server_id");
                    if (session.RootElement.TryGetProperty("character_kamas", out var kamas)
                        && kamas.ValueKind == JsonValueKind.Number &&
                        kamas.TryGetInt64(out long available) && available >= 0)
                        authoritativeKamas = available;
                    if (server <= 0) throw new InvalidOperationException("No active game server.");
                    using (var buffer = await RequestAsync("BufferKamasList?server=" + server, token))
                    {
                        if (buffer.RootElement.ValueKind == JsonValueKind.Array)
                            authoritativeBuffer = buffer.RootElement.GetArrayLength() > 0
                                ? Math.Max(0, Number(buffer.RootElement[0], "amount")) : 0;
                    }
                    using var quote = await RequestAsync(
                        "Rate/GetDirectionsRates?serverId=" + server, token);
                    foreach (var direction in quote.RootElement.GetProperty("rates").EnumerateArray())
                    {
                        if (Text(direction, "type") == "OGRINES_FOR_KAMAS")
                            ask = Math.Max(0, Number(direction, "rate"));
                    }
                }
                catch
                {
                    // An unreachable market is not a justification for a
                    // fabricated exchange rate; do not log the authenticated URL.
                    ask = 0;
                }
                NativeShop.PostOnUnity(() =>
                {
                    if (revision != _marketRevision
                        || !string.Equals(token, NativeShop.LocalToken, StringComparison.Ordinal))
                        return;
                    _marketRate = ask > 0 ? Format(ask) : "—";
                    _marketKamas = authoritativeKamas;
                    _marketBufferKamas = authoritativeBuffer;
                    _marketQuerying = false;
                });
            });
        }

        private static void OpenNativeRecover()
        {
            if (_marketBufferKamas.GetValueOrDefault() <= 0 || _pending) return;
            // OpenLink tears down a previous panel. Arm the confirmation
            // only after it succeeds so a later normal bank visit cannot
            // inherit a stale recover-all request.
            _recoverAllAfterOpen = OpenLink("https://www.dofus.com" + BankPath);
        }

        // CurrencyField is a native composite UI control, not a TextElement.
        // Look only under that specific control, never at the player's other
        // currencies or arbitrary text elsewhere on the screen.
        private static TextElement FirstNumericText(VisualElement node, int depth)
        {
            if (node == null || depth > 12) return null;
            var text = node.TryCast<TextElement>();
            if (text != null && !string.IsNullOrEmpty(text.text)
                && text.text.Any(c => c >= '0' && c <= '9'))
                return text;
            for (int i = 0; i < node.hierarchy.childCount; i++)
            {
                var found = FirstNumericText(node.hierarchy.ElementAt(i), depth + 1);
                if (found != null) return found;
            }
            return null;
        }

        internal static bool OpenLink(string link)
        {
            if (!JondoFixMod.UseLocalRedirect || !Uri.TryCreate(link, UriKind.Absolute, out var url)
                || url.Scheme != Uri.UriSchemeHttps || url.Host != "www.dofus.com"
                || (url.AbsolutePath != CoursePath && url.AbsolutePath != BankPath))
                return false;

            try
            {
            // Do not suppress a link when the player's native BaK is not visible:
            // a global URL patch must not trap an unrelated web action.
            var native = FindNativeBak();
            if (native == null) return false;
            _screen = url.AbsolutePath == CoursePath ? "course" : "bank";
            _server = 0;
            RemovePortal();
            // The previous portal teardown deliberately releases its old parent.
            // Rebind after removal so the new overlay attaches to the live native BaK tab.
            _host = native;
            _portal = new VisualElement { name = "NativeBakPrivatePortal" };
            _portal.style.position = new StyleEnum<Position>(Position.Absolute);
            _portal.style.top = new StyleLength(0f);
            _portal.style.left = new StyleLength(0f);
            _portal.style.right = new StyleLength(0f);
            _portal.style.bottom = new StyleLength(0f);
            _portal.style.paddingLeft = new StyleLength(20f);
            _portal.style.paddingRight = new StyleLength(20f);
            _portal.style.paddingTop = new StyleLength(14f);
            _portal.style.paddingBottom = new StyleLength(14f);
            _portal.style.backgroundColor = new StyleColor(Ink);

            var header = Row();
            header.style.alignItems = new StyleEnum<Align>(Align.Center);
            header.Add(Label(_screen == "course" ? T("COURS DE L'OGRINE") : T("MA BANQUE KAMAS / OGRINES"), true));
            header.Add(Space());
            header.Add(Button(T("ACTUALISER"), Refresh));
            header.Add(Button(T("RETOUR À LA BOURSE"), RemovePortal));
            _portal.Add(header);
            _body = new ScrollView(ScrollViewMode.Vertical) { name = "NativeBakPortalContent" };
            _body.style.flexGrow = new StyleFloat(1);
            _body.style.marginTop = new StyleLength(12f);
            _portal.Add(_body);
            _host.Add(_portal);
            ShowMessage(T("Lecture du marché de notre serveur…"));
            Refresh();
            return true;
            }
            catch (Exception ex)
            {
                // A failed in-client page must not crash the Unity OpenURL callback.
                // Never log a sensitive URL/query, credential or account identifier.
                MelonLogger.Warning("[NativeBakPortal] Unable to open local BaK page: " +
                    ex.GetType().Name);
                RemovePortal();
                return false;
            }
        }

        /// <summary>A text of these panels in the client's language.</summary>
        private static string T(string french, params object[] values) => NativeBakTexts.For(KoliseoUi.Language, french, values);

        private static VisualElement FindNativeBak() => FindVisibleNamed("bakTab");

        private static VisualElement FindAnyNamed(string name)
        {
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root == null || root.panel == null || !NodeShown(root)) continue;
                var found = FindAny(root, name, 0);
                if (found != null) return found;
            }
            return null;
        }

        private static VisualElement FindAny(VisualElement node, string name, int depth)
        {
            if (node == null || depth > 30) return null;
            if (node.name == name) return node;
            for (int i = 0; i < node.hierarchy.childCount; i++)
            {
                var found = FindAny(node.hierarchy.ElementAt(i), name, depth + 1);
                if (found != null) return found;
            }
            return null;
        }

        private static VisualElement FindVisibleNamed(string name)
        {
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root == null || root.panel == null) continue;
                var found = Find(root, name, 0);
                if (found != null && Shown(found)) return found;
            }
            return null;
        }

        private static VisualElement Find(VisualElement node, string name, int depth)
        {
            if (node == null || depth > 30 || !NodeShown(node)) return null;
            if (node.name == name) return node;
            for (int i = 0; i < node.hierarchy.childCount; i++)
            {
                var found = Find(node.hierarchy.ElementAt(i), name, depth + 1);
                if (found != null) return found;
            }
            return null;
        }

        private static bool NodeShown(VisualElement node)
        {
            var style = node.resolvedStyle;
            return style.display != DisplayStyle.None && style.visibility != Visibility.Hidden
                && style.opacity > 0f;
        }
        private static bool Shown(VisualElement node)
        {
            for (var n = node; n != null; n = n.parent)
                if (!NodeShown(n)) return false;
            return node != null;
        }

        private static void RemovePortal()
        {
            _generation++;
            _pending = false;
            _recoverAllAfterOpen = false;
            _confirmationHost = null;
            _confirmation = null;
            try { _portal?.RemoveFromHierarchy(); } catch { }
            _portal = null;
            _body = null;
            _host = null;
        }

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.marginBottom = new StyleLength(10f);
            return row;
        }

        private static VisualElement Space()
        {
            var space = new VisualElement();
            space.style.flexGrow = new StyleFloat(1f);
            return space;
        }

        private static DofusLabel Label(string text, bool bold = false, Color? color = null)
        {
            var label = AdminItemsUi.Label(text, bold);
            label.style.color = new StyleColor(color ?? Color.white);
            label.style.marginRight = new StyleLength(14f);
            return label;
        }

        private static VisualElement Button(string text, Action onClick)
        {
            var button = new VisualElement { name = "NativeBakPortalAction" };
            button.style.paddingTop = new StyleLength(9f);
            button.style.paddingBottom = new StyleLength(9f);
            button.style.paddingLeft = new StyleLength(15f);
            button.style.paddingRight = new StyleLength(15f);
            button.style.marginRight = new StyleLength(8f);
            button.style.backgroundColor = new StyleColor(Panel);
            button.style.borderTopLeftRadius = new StyleLength(5f);
            button.style.borderBottomLeftRadius = new StyleLength(5f);
            button.style.borderTopRightRadius = new StyleLength(5f);
            button.style.borderBottomRightRadius = new StyleLength(5f);
            button.Add(Label(text, true, Gold));
            button.AddManipulator(new Clickable(AdminItemsUi.Do(onClick)).Cast<IManipulator>());
            return button;
        }

        private static VisualElement Card(string title = null)
        {
            var card = new VisualElement { name = "NativeBakPrivateCard" };
            card.style.backgroundColor = new StyleColor(Surface);
            card.style.paddingTop = new StyleLength(14f);
            card.style.paddingBottom = new StyleLength(14f);
            card.style.paddingLeft = new StyleLength(17f);
            card.style.paddingRight = new StyleLength(17f);
            card.style.marginBottom = new StyleLength(14f);
            card.style.borderBottomWidth = new StyleFloat(1f);
            card.style.borderBottomColor = new StyleColor(Panel);
            card.style.borderTopLeftRadius = new StyleLength(5f);
            card.style.borderTopRightRadius = new StyleLength(5f);
            card.style.borderBottomLeftRadius = new StyleLength(5f);
            card.style.borderBottomRightRadius = new StyleLength(5f);
            if (!string.IsNullOrEmpty(title))
            {
                var heading = Label(title, true, Gold);
                heading.style.marginBottom = new StyleLength(10f);
                card.Add(heading);
            }
            return card;
        }

        private static VisualElement Metric(string title, string value, Color? color = null)
        {
            var metric = Card();
            metric.style.flexGrow = new StyleFloat(1f);
            metric.style.marginRight = new StyleLength(10f);
            metric.Add(Label(title, true, Muted));
            var amount = Label(value, true, color ?? Gold);
            amount.style.fontSize = new StyleLength(21f);
            amount.style.marginTop = new StyleLength(7f);
            metric.Add(amount);
            return metric;
        }

        private static void DismissConfirmation()
        {
            try { _confirmation?.RemoveFromHierarchy(); } catch { }
            _confirmation = null;
        }

        private static void Notice(string title, string message)
        {
            DismissConfirmation();
            if (_confirmationHost == null) return;
            var notice = Card(title);
            notice.Add(Label(message, false, Muted));
            _confirmationHost.Add(notice);
            _confirmation = notice;
        }

        private static void AskConfirmation(string explanation, Action action)
        {
            DismissConfirmation();
            if (_confirmationHost == null || _pending) return;
            var card = Card(T("CONFIRMER L'OPÉRATION"));
            card.Add(Label(explanation));
            var actions = Row();
            actions.style.marginTop = new StyleLength(12f);
            actions.Add(Button(T("CONFIRMER"), () =>
            {
                if (_pending || _confirmation != card) return;
                DismissConfirmation();
                action();
            }));
            actions.Add(Button(T("ANNULER"), DismissConfirmation));
            card.Add(actions);
            _confirmationHost.Add(card);
            _confirmation = card;
        }

        private static void ShowMessage(string text)
        {
            if (_body == null) return;
            _body.Clear();
            _body.Add(Label(text, false, Muted));
        }

        private static void Refresh()
        {
            if (_portal == null || _pending) return;
            DismissConfirmation();
            string token = NativeShop.LocalToken;
            if (string.IsNullOrWhiteSpace(token))
            {
                ShowMessage(T("Votre session a expiré. Reconnectez-vous au serveur privé."));
                return;
            }
            int generation = ++_generation;
            _pending = true;
            _tokenSnapshot = token;
            ShowMessage(T("Actualisation des données de notre serveur…"));
            string screen = _screen;
            _ = Task.Run(async () =>
            {
                try
                {
                    // Resolve the player's actual connected server. Reading a
                    // hardcoded server ID showed empty or foreign market data.
                    using var session = await RequestAsync("Server/GetCurrent", token);
                    long server = Number(session.RootElement, "server_id");
                    if (server <= 0 || server > 100000)
                        throw new InvalidOperationException("The private server ID is unavailable.");
                    if (screen == "course")
                    {
                        using var data = await RequestAsync("Rate/GetHistory?serverId=" + server + "&days=30", token);
                        var course = ParseCourse(data.RootElement);
                        NativeShop.PostOnUnity(() => Finish(generation, token, () =>
                        {
                            _server = server;
                            RenderCourse(course);
                        }));
                    }
                    else
                    {
                        using var offers = await RequestAsync("Bid/GetAccountBids?serverId=" + server, token);
                        using var buffer = await RequestAsync("BufferKamasList?server=" + server, token);
                        var bank = ParseBank(offers.RootElement, buffer.RootElement,
                            Number(session.RootElement, "character_kamas"));
                        NativeShop.PostOnUnity(() => Finish(generation, token, () =>
                        {
                            _server = server;
                            RenderBank(bank);
                            if (_recoverAllAfterOpen)
                            {
                                _recoverAllAfterOpen = false;
                                if (bank.BufferId > 0 && bank.BufferKamas > 0)
                                {
                                    AskConfirmation(T("Transférer {0} kamas de la réserve dans votre banque ?", Format(bank.BufferKamas)),
                                        () => ExecuteTransferKamas(bank.BufferKamas, bank.BufferId, false));
                                }
                            }
                        }));
                    }
                }
                catch (Exception ex)
                {
                    // Error types only: never print query strings, response bodies or credentials.
                    string error = ex is UnauthorizedAccessException
                        ? T("Session boutique expirée. Reconnectez-vous.")
                        : ex is HttpRequestException { StatusCode: HttpStatusCode.Conflict }
                            ? T("Connectez-vous avec un personnage actif sur votre serveur privé pour utiliser la Bourse.")
                            : T("Impossible de charger les données du serveur privé ({0}).", ex.GetType().Name);
                    NativeShop.PostOnUnity(() => Finish(generation, token, () => ShowMessage(error)));
                }
            });
        }

        private static void Finish(int generation, string token, Action render)
        {
            if (generation != _generation || _portal == null) return;
            _pending = false;
            if (!string.Equals(token, NativeShop.LocalToken, StringComparison.Ordinal))
            {
                RemovePortal();
                return;
            }
            try { render(); }
            catch (Exception ex)
            {
                ShowMessage(T("Données de la Bourse indisponibles ({0}).", ex.GetType().Name));
            }
        }

        private static async Task<JsonDocument> RequestAsync(string route, string token, object payload = null)
        {
            if (string.IsNullOrWhiteSpace(token))
                throw new UnauthorizedAccessException();
            using var request = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post,
                Endpoint + route);
            request.Headers.TryAddWithoutValidation("apikey", token);
            if (payload != null)
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(14));
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new UnauthorizedAccessException();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException("Native BaK returned an unsuccessful status.",
                    null, response.StatusCode);
            if (response.Content.Headers.ContentLength > 1_048_576)
                throw new InvalidOperationException("Response limit exceeded.");
            string data = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
            if (data.Length > 1_048_576) throw new InvalidOperationException("Response limit exceeded.");
            return JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 12 });
        }

        private static long Number(JsonElement item, string field)
            => item.TryGetProperty(field, out var number) && number.ValueKind == JsonValueKind.Number
                ? number.GetInt64() : 0;
        private static string Text(JsonElement item, string field)
            => item.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : "";

        private sealed class Course
        {
            public long Ask, Bid, Average;
            public readonly List<(string Date, long Rate, long Trades, long Ogrines)> Days = new();
        }

        private static Course ParseCourse(JsonElement root)
        {
            var result = new Course
            {
                Ask = Number(root, "ask"), Bid = Number(root, "bid"), Average = Number(root, "average")
            };
            foreach (var day in root.GetProperty("days").EnumerateArray())
            {
                if (result.Days.Count >= 90) break;
                result.Days.Add((Text(day, "date"), Number(day, "rate"),
                    Number(day, "trades"), Number(day, "ogrines")));
            }
            return result;
        }

        // Unity's bundled runtime may run with invariant globalization, where
        // CultureInfo.GetCultureInfo("fr-FR") throws CultureNotFoundException.
        private static string Format(long number) =>
            number.ToString("N0", CultureInfo.InvariantCulture).Replace(",", " ");

        private static string Rate(long price) => price > 0
            ? Format(price) + " K/OG" : "—";

        private static void RenderCourse(Course course)
        {
            if (_body == null) return;
            _body.Clear();
            var intro = Card();
            intro.Add(Label(T("Le cours dépend des offres déposées par les joueurs du serveur."),
                false, Muted));
            intro.Add(Label(T("Les montants ci-dessous proviennent exclusivement du marché local."),
                false, Muted));
            _body.Add(intro);

            var figures = Row();
            figures.Add(Metric(T("ACHETER DES OGRINES"), Rate(course.Ask)));
            figures.Add(Metric(T("VENDRE DES OGRINES"), Rate(course.Bid), Color.white));
            figures.Add(Metric(T("COURS MOYEN"), Rate(course.Average), Accent));
            _body.Add(figures);

            var history = Card(T("COURS DE L'OGRINE • 30 DERNIERS JOURS"));
            long max = 1;
            foreach (var day in course.Days)
                if (day.Trades > 0) max = Math.Max(max, day.Rate);
            int traded = 0;
            foreach (var day in course.Days)
            {
                if (day.Trades <= 0 || day.Rate <= 0) continue;
                traded++;
                var row = Row();
                row.Add(Label(day.Date, false, Muted));
                var track = new VisualElement();
                track.style.width = new StyleLength(230f);
                track.style.height = new StyleLength(12f);
                track.style.marginRight = new StyleLength(18f);
                track.style.backgroundColor = new StyleColor(Panel);
                var bar = new VisualElement { name = "NativeBakCourseBar" };
                bar.style.height = new StyleLength(12f);
                bar.style.width = new StyleLength(12f + (float)(day.Rate / (double)max * 218f));
                bar.style.backgroundColor = new StyleColor(Gold);
                track.Add(bar);
                row.Add(track);
                row.Add(Label(T("{0} • {1} échange(s) • {2} OG", Rate(day.Rate), Format(day.Trades), Format(day.Ogrines))));
                history.Add(row);
            }
            if (traded == 0)
                history.Add(Label(T("Aucun échange sur cette période. Il n'existe pas encore de cours historique."),
                    false, Muted));
            _body.Add(history);
            _body.Add(Label(T("Les taux varient selon les offres disponibles. Aucun cours fictif n'est injecté."),
                false, Muted));
        }

        private sealed class Bank
        {
            public long BufferId, BufferKamas, CharacterKamas;
            public readonly List<(long Id, string Status, string Side, long Rate, long Remaining)> Offers = new();
        }

        private static Bank ParseBank(JsonElement bids, JsonElement buffer, long characterKamas)
        {
            var result = new Bank { CharacterKamas = Math.Max(0, characterKamas) };
            if (buffer.ValueKind == JsonValueKind.Array && buffer.GetArrayLength() > 0)
            {
                result.BufferId = Number(buffer[0], "id");
                result.BufferKamas = Number(buffer[0], "amount");
            }
            if (bids.ValueKind == JsonValueKind.Array)
                foreach (var bid in bids.EnumerateArray())
                {
                    if (result.Offers.Count >= 200) break;
                    result.Offers.Add((Number(bid, "id"), Text(bid, "current_status"),
                        Number(bid, "sale_article_id") == 2 ? "Ogrines" : "Kamas",
                        Number(bid, "rate"), Number(bid, "sale_remaining")));
                }
            return result;
        }

        private static void OfferRow(VisualElement owner,
            (long Id, string Status, string Side, long Rate, long Remaining) offer)
        {
            var row = Row();
            row.style.paddingTop = new StyleLength(7f);
            row.style.paddingBottom = new StyleLength(7f);
            var details = new VisualElement();
            details.style.flexGrow = new StyleFloat(1f);
            details.Add(Label(T(offer.Side == "Kamas" ? "OFFRE N°{0} • VENTE DE KAMAS" : "OFFRE N°{0} • VENTE D'OGRINES", offer.Id),
                true));
            details.Add(Label(T(offer.Side == "Kamas" ? "{0} kamas restants • {1}" : "{0} ogrines restantes • {1}",
                Format(offer.Remaining), Rate(offer.Rate)), false, Muted));
            row.Add(details);
            string state = offer.Status == "ACTIVE" ? T("EN COURS") :
                offer.Status == "SOLD" ? T("TERMINÉE") : T("ANNULÉE");
            row.Add(Label(state, true, offer.Status == "ACTIVE" ? Accent : Muted));
            if (offer.Status == "ACTIVE")
            {
                long id = offer.Id;
                row.Add(Button(T("ANNULER L'OFFRE"), () => Cancel(id)));
            }
            owner.Add(row);
        }

        private static void RenderBank(Bank bank)
        {
            if (_body == null) return;
            DismissConfirmation();
            _body.Clear();
            var explanation = Card();
            explanation.Add(Label(T("MA BANQUE DOFUS"), true, Gold));
            explanation.Add(Label(T("Soldes et offres de votre compte sur le serveur connecté uniquement."),
                false, Muted));
            explanation.Add(Label(T("Les Kamas obtenus à la Bourse sont à récupérer avant de pouvoir les jouer."),
                false, Muted));
            _body.Add(explanation);

            var balances = Row();
            balances.Add(Metric(T("KAMAS À ENVOYER EN JEU"), Format(bank.BufferKamas) + " K"));
            balances.Add(Metric(T("KAMAS SUR LE PERSONNAGE"), Format(bank.CharacterKamas) + " K",
                Color.white));
            _body.Add(balances);

            var transfers = Card(T("GÉRER MES KAMAS"));
            transfers.Add(Label(T("Transférez les kamas de la réserve dans votre banque, ou ajoutez des fonds à votre réserve de Bourse."), false, Muted));
            var amountRow = Row();
            amountRow.style.marginTop = new StyleLength(10f);
            var amountInput = new TextField { name = "NativeBakPrivateKamaAmount" };
            amountInput.style.width = new StyleLength(190f);
            amountInput.style.height = new StyleLength(40f);
            amountInput.style.marginRight = new StyleLength(10f);
            amountInput.style.backgroundColor = new StyleColor(Panel);
            amountInput.style.color = new StyleColor(Color.white);
            amountInput.style.borderTopWidth = new StyleFloat(1f);
            amountInput.style.borderRightWidth = new StyleFloat(1f);
            amountInput.style.borderBottomWidth = new StyleFloat(1f);
            amountInput.style.borderLeftWidth = new StyleFloat(1f);
            amountInput.style.borderTopColor = new StyleColor(Muted);
            amountInput.style.borderRightColor = new StyleColor(Muted);
            amountInput.style.borderBottomColor = new StyleColor(Muted);
            amountInput.style.borderLeftColor = new StyleColor(Muted);
            amountRow.Add(Label(T("MONTANT EN KAMAS"), true, Muted));
            amountRow.Add(amountInput);
            amountRow.Add(Button(T("VERS LA BANQUE"), () =>
                TransferKamas(amountInput.value, bank, false)));
            amountRow.Add(Button(T("DÉPOSER À LA BOURSE"), () =>
                TransferKamas(amountInput.value, bank, true)));
            transfers.Add(amountRow);
            _confirmationHost = new VisualElement { name = "NativeBakConfirmationHost" };
            transfers.Add(_confirmationHost);
            transfers.Add(Label(T("Chaque mouvement nécessite une confirmation distincte. Si la réponse est interrompue, actualisez les soldes avant de recommencer."),
                false, Muted));
            _body.Add(transfers);

            var offers = Card(T("MES OFFRES EN COURS"));
            var history = Card(T("HISTORIQUE DE MES OFFRES"));
            int active = 0, finished = 0;
            foreach (var offer in bank.Offers)
            {
                if (offer.Status == "ACTIVE")
                {
                    active++;
                    OfferRow(offers, offer);
                }
                else
                {
                    finished++;
                    OfferRow(history, offer);
                }
            }
            if (active == 0)
                offers.Add(Label(T("Vous n'avez aucune offre en cours. Créez-en une dans l'onglet Bourse."),
                    false, Muted));
            if (finished == 0)
                history.Add(Label(T("Aucun échange ou annulation enregistré pour ce compte."),
                    false, Muted));
            _body.Add(offers);
            _body.Add(history);
            _body.Add(Label(T("Une offre annulée restitue les fonds qui n'ont pas été échangés."),
                false, Muted));
        }

        private static void TransferKamas(string amountText, Bank bank, bool deposit)
        {
            if (_pending || _portal == null || _body == null) return;
            string normalized = (amountText ?? "").Trim().Replace(" ", "")
                .Replace("\u00a0", "").Replace("\u202f", "");
            if (!long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture,
                    out long amount) || amount <= 0 || amount > 1_000_000_000_000)
            {
                Notice(T("MONTANT INCORRECT"), T("Saisissez un montant valide et positif, en Kamas."));
                return;
            }
            if (deposit && amount > bank.CharacterKamas)
            {
                Notice(T("SOLDE INSUFFISANT"), T("Vous n'avez pas autant de Kamas sur votre personnage."));
                return;
            }
            if (!deposit && (bank.BufferId <= 0 || amount > bank.BufferKamas))
            {
                Notice(T("RÉSERVE INSUFFISANTE"), T("La réserve contient moins que ce que vous demandez."));
                return;
            }
            // A visible confirmation prevents an accidental one-click debit.
            // The server rechecks availability when the operation is committed.
            string explanation = T(deposit ? "Déposer {0} kamas ? Le montant sera retiré du personnage et ajouté à la réserve de Bourse."
                : "Transférer {0} kamas ? Le montant sera retiré de la réserve de Bourse et ajouté à votre banque.", Format(amount));
            AskConfirmation(explanation, () => ExecuteTransferKamas(amount, bank.BufferId, deposit));
        }

        private static void ExecuteTransferKamas(long amount, long bufferId, bool deposit)
        {
            if (_pending || _portal == null || _server <= 0) return;
            string token = NativeShop.LocalToken;
            if (string.IsNullOrWhiteSpace(token))
            {
                ShowMessage(T("Votre session a expiré. Reconnectez-vous."));
                return;
            }
            int generation = ++_generation;
            _pending = true;
            ShowMessage(T("Transfert en cours, vérification du reçu…"));
            string route = deposit ? "PushKamasToBuffer" : "ConsumeBufferKamas";
            object payload = deposit ? (object)new { server = _server, amount }
                : new { bufferId, amount };
            _ = Task.Run(async () =>
            {
                try
                {
                    using var response = await RequestAsync(route, token, payload);
                    bool confirmed = deposit
                        ? response.RootElement.ValueKind == JsonValueKind.Number &&
                          response.RootElement.GetInt64() > 0
                        : response.RootElement.ValueKind == JsonValueKind.True;
                    if (!confirmed) throw new InvalidOperationException("Unexpected transfer receipt.");
                    NativeShop.PostOnUnity(() => Finish(generation, token, () =>
                    {
                        // A successful transfer changes the connected wallet now.
                        // Reconcile the native BaK header without waiting for its
                        // normal 10-second market-data polling interval.
                        _marketNextQuery = 0f;
                        Refresh();
                    }));
                }
                catch (Exception ex)
                {
                    // A timed-out HTTP response is NOT proof the debit was rolled back.
                    // Refresh first; never automatically retry a monetary operation.
                    string error = ex is UnauthorizedAccessException
                        ? T("Session expirée : reconnectez-vous.")
                        : ex is HttpRequestException { StatusCode: HttpStatusCode.PaymentRequired }
                            ? T("Solde insuffisant pour le transfert. Actualisez la banque.")
                            : T("Transfert non confirmé ({0}). Actualisez le solde avant toute nouvelle tentative.", ex.GetType().Name);
                    NativeShop.PostOnUnity(() => Finish(generation, token, () => ShowMessage(error)));
                }
            });
        }

        private static void Cancel(long bidId)
        {
            if (bidId <= 0 || _pending || _confirmationHost == null) return;
            AskConfirmation(T("Annuler l'offre n°{0} ? La partie non échangée sera restituée à votre réserve.", bidId),
                () => ExecuteCancel(bidId));
        }

        private static void ExecuteCancel(long bidId)
        {
            if (bidId <= 0 || _pending || _portal == null) return;
            string token = NativeShop.LocalToken;
            if (string.IsNullOrWhiteSpace(token))
            {
                ShowMessage(T("Votre session a expiré. Reconnectez-vous."));
                return;
            }
            int generation = ++_generation;
            _pending = true;
            ShowMessage(T("Annulation de l'offre en cours…"));
            _ = Task.Run(async () =>
            {
                try
                {
                    using var response = await RequestAsync("Bid/CancelBid", token, new { id = bidId });
                    if (Number(response.RootElement, "id") != bidId)
                        throw new InvalidOperationException("Unexpected offer receipt.");
                    NativeShop.PostOnUnity(() => Finish(generation, token, Refresh));
                }
                catch (Exception ex)
                {
                    string message = T("Annulation non confirmée ({0}). Actualisez pour vérifier l'état de votre offre.", ex.GetType().Name);
                    NativeShop.PostOnUnity(() => Finish(generation, token, () => ShowMessage(message)));
                }
            });
        }

    }

    [HarmonyPatch(typeof(UnityEngine.Application), nameof(UnityEngine.Application.OpenURL), typeof(string))]
    internal static class NativeBakInGameLinks
    {
        // The global test browser blocker must not consume the two known private
        // Bourse links before they reach our in-client overlay.
        [HarmonyPriority(Priority.First + 100)]
        private static bool Prefix(string __0) => !NativeBakPortal.OpenLink(__0);
    }
}
