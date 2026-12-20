using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What each NPC sells.
    ///
    /// It is not invented: it comes from the fifty-six catalogues the tournament server sent
    /// in the capture, pairing each `kbd` with the `iov` that asked for it and taking the
    /// NPC's template from that map's `jss`. They are fifty-one sellers and 5,508 distinct items, and the
    /// split is by item type and level bracket: "Armas 1 - 49", "Capas 200", "Escudos"...
    ///
    /// The prices are NOT the measured ones. The tournament server puts almost everything at one kama,
    /// the mounts at zero and leaves four exceptions with their catalogue price: a test server's special
    /// case, not the live game, where a vendor charges the item template's price. Taken as it was, the one
    /// kama was a kamas fountain: bought at 1, sold back at a tenth of the template (a level 49 cape at 490).
    /// So the file keeps only its 317 explicit prices (the zeros and the four), and every other item costs
    /// its template's price; only an item whose template has no price stays at <see cref="DefaultPrice"/>.
    ///
    /// tools/extraer_tiendas.py generates it.
    /// </summary>
    public static class NpcShops
    {
        /// <summary>
        /// What an item costs when neither the catalogue nor its template prices it: one kama and not
        /// zero, giving things away is worse than charging little for them.
        /// </summary>
        public const long DefaultPrice = 1;

        /// <summary>The hand-written catalogues, relative to the content root.</summary>
        public const string AuthoredFile = "npcs/shops.json";

        private sealed record PurchaseRule(string Criterion, int MinimumSubscriptionDays, bool Single);

        /// <summary>
        /// The shops as one set: <see cref="Initialize"/> fills a new one and publishes it whole, so
        /// whoever reads meanwhile -- a player opening a shop during a content reload, or a test
        /// running beside -- sees the old catalogues or the new ones. They used to be emptied and
        /// filled again in place, and a reader in between found a seller with nothing to sell.
        /// </summary>
        private sealed class Tables
        {
            public readonly Dictionary<int, int[]> ByNpc = new();
            public readonly Dictionary<int, long> Prices = new();
            public readonly Dictionary<int, Dictionary<int, PurchaseRule>> Rules = new();
            public readonly Dictionary<int, TokenShops.Shop> PricedCatalogues = new();
            public readonly Dictionary<int, List<(int Id, int DiceNum, int DiceSide, int Value, int Category)>> Effects = new();
            public int Items;
        }

        private static volatile Tables _published = new();
        [ThreadStatic] private static Tables? _building;
        private static Tables Current => _building ?? _published;

        private static Dictionary<int, int[]> _byNpc => Current.ByNpc;
        private static Dictionary<int, long> _prices => Current.Prices;
        private static Dictionary<int, Dictionary<int, PurchaseRule>> _rules => Current.Rules;
        private static Dictionary<int, TokenShops.Shop> _pricedCatalogues => Current.PricedCatalogues;
        private static Dictionary<int, List<(int Id, int DiceNum, int DiceSide, int Value, int Category)>> _effects => Current.Effects;

        public static int Count => _byNpc.Count;

        public static int Items => Current.Items;

        public static void Initialize()
        {
            var fresh = new Tables();
            _building = fresh;
            try
            {
                Fill();
            }
            finally
            {
                _building = null;
            }
            _published = fresh;
        }

        /// <summary>The reading proper, into the set being built (<see cref="Tables"/>).</summary>
        private static void Fill()
        {
            string path = Paths.NpcShopsJson;
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Shops] {Path.GetFileName(path)} is missing; the NPCs will sell nothing. " +
                                  "Generate it with tools/extraer_tiendas.py.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;

                if (root.TryGetProperty("npcs", out var npcs))
                {
                    foreach (var entry in npcs.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, out int npcId)) continue;

                        var gids = new List<int>();
                        foreach (var gid in entry.Value.EnumerateArray())
                        {
                            if (gid.ValueKind == JsonValueKind.Number) gids.Add(gid.GetInt32());
                        }
                        _byNpc[npcId] = gids.ToArray();
                    }
                }

                if (root.TryGetProperty("precios", out var prices))
                {
                    foreach (var entry in prices.EnumerateObject())
                    {
                        if (int.TryParse(entry.Name, out int gid) && entry.Value.ValueKind == JsonValueKind.Number)
                        {
                            _prices[gid] = entry.Value.GetInt64();
                        }
                    }
                }

                JuntarVendedores();
                ApplyAuthored(Paths.ContentFile(AuthoredFile));
                KeepKnown(KnownItems());

                var distinct = new HashSet<int>();
                foreach (var gids in _byNpc.Values) distinct.UnionWith(gids);
                Current.Items = distinct.Count;

                LoadEffects(distinct);

                int fromTemplate = distinct.Count(gid => !_prices.ContainsKey(gid) && TemplatePriceOf(gid) > 0);
                int atDefault = distinct.Count(gid => !_prices.ContainsKey(gid) && TemplatePriceOf(gid) <= 0);
                Console.WriteLine($"[Shops] {_byNpc.Count} vendors, {Items} distinct items, " +
                                  $"{_effects.Count} with effects; {fromTemplate} priced from their template, " +
                                  $"{atDefault} at {DefaultPrice} kama (no price anywhere).");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Shops] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        /// <summary>
        /// Merges into one the sellers Ankama splits by level brackets.
        ///
        /// The catalogue of the one kept becomes its own plus that of all it absorbs, with no
        /// duplicates and keeping the order: first its own and then the others' in the order
        /// they are written. The order matters because it is the one the player sees in the list.
        ///
        /// And a warning is given if any catalogue goes over 444 entries, which is the biggest kbd the
        /// real server sends —26,902 bytes— and therefore the only thing we know the client digests.
        /// The message is not paginated and there is not a single case in the captures of two kbd for one
        /// same shop, so above that figure we are on unmeasured ground.
        /// </summary>
        private static void JuntarVendedores()
        {
            if (Managers.Vendors.Count == 0) return;

            foreach (var merge in Managers.Vendors.All)
            {
                var juntos = new List<int>();
                var vistos = new HashSet<int>();

                if (_byNpc.TryGetValue(merge.Keeps, out var suyos))
                    foreach (int gid in suyos) if (vistos.Add(gid)) juntos.Add(gid);

                foreach (int otro in merge.Absorbs)
                {
                    if (!_byNpc.TryGetValue(otro, out var deOtro)) continue;
                    foreach (int gid in deOtro) if (vistos.Add(gid)) juntos.Add(gid);
                    _byNpc.Remove(otro);
                }

                if (juntos.Count == 0) continue;
                _byNpc[merge.Keeps] = juntos.ToArray();

                string aviso = juntos.Count > CatalogoMedidoMayor
                    ? $"  <-- ABOVE THE {CatalogoMedidoMayor} MEASURED"
                    : "";
                Console.WriteLine($"[Vendors] «{merge.Name}» ({merge.Keeps}): {juntos.Count} " +
                                  $"items from {merge.Absorbs.Count + 1} vendor(s).{aviso}");
            }
        }

        /// <summary>
        /// The biggest catalogue the real server sends, in entries: 444, and 26,902 bytes.
        /// Above that there is no measurement to back it.
        /// </summary>
        private const int CatalogoMedidoMayor = 444;

        /// <summary>
        /// The effects of each item sold, in the shape
        /// <see cref="Equipment.ParseEffects"/> understands.
        ///
        /// They are all loaded at once and not item by item: a catalogue is up to 444 entries and
        /// each one has its effects, so going to the database for each one would be thousands of queries
        /// every time someone opens a shop. Here it is two whole reads and then memory.
        ///
        /// The rows are kept as the template has them and made into a brand-new item's at the sale
        /// (DatabaseManager.FreshEffect), the same as every other item born from its template: the
        /// top of the die, a weapon's damage as its range, «Recibido el» the moment it is bought.
        /// Rolled here on their own, every weapon sold came out with its damage as a lone number.
        /// </summary>
        private static void LoadEffects(HashSet<int> gids)
        {
            _effects.Clear();

            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();

            // Rid -> the row with its effect's category, in a single pass over ItemEffects.
            var byRid = new Dictionary<long, (int, int, int, int, int)>();
            var effects = connection.CreateCommand();
            effects.CommandText = "SELECT ie.Rid, ie.EffectId, ie.DiceNum, ie.DiceSide, ie.Value, " +
                                  "COALESCE(e.Category, 0) FROM ItemEffects ie " +
                                  "LEFT JOIN Effects e ON e.Id = ie.EffectId;";
            using (var reader = effects.ExecuteReader())
            {
                while (reader.Read())
                {
                    int id = reader.GetInt32(1);
                    if (id == 0) continue;
                    byRid[reader.GetInt64(0)] = (id, reader.GetInt32(2), reader.GetInt32(3),
                                                 reader.GetInt32(4), reader.GetInt32(5));
                }
            }

            var templates = connection.CreateCommand();
            templates.CommandText = "SELECT Id, Data FROM ItemTemplates;";
            using var rows = templates.ExecuteReader();
            while (rows.Read())
            {
                int gid = rows.GetInt32(0);
                if (!gids.Contains(gid) || rows.IsDBNull(1)) continue;

                try
                {
                    using var doc = JsonDocument.Parse(rows.GetString(1));
                    // The template's price in the same pass: the catalogue falls back to it (PriceOf),
                    // and a shop of 444 items would otherwise be 444 queries the first time it opens.
                    _templatePrices[gid] = TemplatePriceIn(doc.RootElement);
                    if (!doc.RootElement.TryGetProperty("possibleEffects", out var possible)) continue;
                    if (!possible.TryGetProperty("Array", out var list)) continue;
                    if (list.ValueKind != JsonValueKind.Array) continue;

                    var pieces = new List<(int, int, int, int, int)>();
                    foreach (var entry in list.EnumerateArray())
                    {
                        if (!entry.TryGetProperty("rid", out var rid)) continue;
                        if (byRid.TryGetValue(rid.GetInt64(), out var piece)) pieces.Add(piece);
                    }

                    if (pieces.Count > 0) _effects[gid] = pieces;
                }
                catch { }
            }
        }

        /// <summary>
        /// The hand-written sellers, on top of the measured ones.
        /// </summary>
        /// <remarks>
        /// datos/npc_shops.json is remade by a tool, so a seller added there is
        /// lost on the next pass without a word; ours lives in content/npcs/shops.json
        /// and is laid on top at start. If a catalogue declares a currency (0 means kamas),
        /// prices are specific to that seller. Older catalogues keep global item prices.
        /// One with "extends": true goes after the seller's measured catalogue instead of in its
        /// place: the Dofus seller's 54 measured items and, after them, the Dofus of client 3.8.
        /// </remarks>
        internal static void ApplyAuthored(string path)
        {
            if (!File.Exists(path)) return;

            int vendors = 0;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("shops", out var shops)) return;

                foreach (var shop in shops.EnumerateArray())
                {
                    if (!shop.TryGetProperty("npc", out var npc) || !shop.TryGetProperty("items", out var items)) continue;

                    var gids = new List<int>();
                    var rules = new Dictionary<int, PurchaseRule>();
                    TokenShops.Shop? local = shop.TryGetProperty("currency", out var currency)
                        ? new() { TokenGid = currency.GetInt32() }
                        : null;
                    if (local is { TokenGid: < 0 }) continue;
                    bool extends = shop.TryGetProperty("extends", out var after) && after.ValueKind == JsonValueKind.True;
                    foreach (var item in items.EnumerateArray())
                    {
                        if (!item.TryGetProperty("gid", out var gid)) continue;
                        int id = gid.GetInt32();
                        if (id <= 0 || gids.Contains(id)) continue;
                        bool hasPrice = item.TryGetProperty("price", out var price);
                        if (local != null)
                        {
                            if (!hasPrice || !price.TryGetInt64(out long cost) || cost <= 0) continue;
                            local.Prices[id] = cost;
                        }
                        else if (hasPrice) _prices[id] = price.GetInt64();
                        gids.Add(id);
                        string criterion = item.TryGetProperty("criterion", out var condition)
                            ? condition.GetString() ?? "" : "";
                        int subscription = item.TryGetProperty("minimumSubscriptionDays", out var days)
                            ? days.GetInt32() : 0;
                        bool single = item.TryGetProperty("single", out var max) && max.GetBoolean();
                        if (criterion.Length > 0 || subscription != 0 || single)
                            rules[id] = new(criterion, subscription, single);
                    }

                    if (gids.Count == 0) continue;
                    void Register(int seller)
                    {
                        if (extends && _byNpc.TryGetValue(seller, out var measured))
                        {
                            _byNpc[seller] = measured.Concat(gids.Where(gid => !measured.Contains(gid))).ToArray();
                            if (_rules.TryGetValue(seller, out var had))
                                foreach (var (gid, rule) in had) rules.TryAdd(gid, rule);
                        }
                        else _byNpc[seller] = gids.ToArray();
                        _rules[seller] = rules;
                        if (local == null) _pricedCatalogues.Remove(seller);
                        else _pricedCatalogues[seller] = local;
                        vendors++;
                    }
                    Register(npc.GetInt32());

                    // The same catalogue for other vendors, written once: "alsoSoldBy": [2142].
                    if (shop.TryGetProperty("alsoSoldBy", out var others))
                    {
                        foreach (var other in others.EnumerateArray())
                        {
                            Register(other.GetInt32());
                        }
                    }
                }

                if (vendors > 0) Console.WriteLine($"[Shops] {vendors} vendor(s) written by hand, from {AuthoredFile}.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Shops] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        /// <summary>For the tests: an in-memory catalogue without going through the file.</summary>
        /// <summary>
        /// Takes out of every catalogue what the running client's items do not have: the content is
        /// the same for every version, and the Dofus of client 3.8 is no item of client 3.6.
        /// </summary>
        internal static void KeepKnown(IReadOnlySet<int> known)
        {
            if (known.Count == 0) return;
            foreach (var (seller, gids) in _byNpc.ToList())
            {
                var kept = gids.Where(known.Contains).ToArray();
                if (kept.Length != gids.Length) _byNpc[seller] = kept;
            }
        }

        private static HashSet<int> KnownItems()
        {
            var known = new HashSet<int>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM ItemTemplates;";
            using var rows = command.ExecuteReader();
            while (rows.Read()) known.Add(rows.GetInt32(0));
            return known;
        }

        internal static void Forget() => _published = new Tables();

        /// <summary>The factory effects of an item sold now, or "[]" if it has none.</summary>
        public static string EffectsOf(int gid)
            => _effects.TryGetValue(gid, out var rows)
                ? "[" + string.Join(",", rows.Select(r => DatabaseManager.FreshEffect(r.Id, r.DiceNum, r.DiceSide, r.Value, r.Category))) + "]"
                : "[]";

        internal static string PurchasedEffects(int npcId, int gid, DateTimeOffset boughtAt)
            => _pricedCatalogues.ContainsKey(npcId)
                ? ItemBinding.OnPurchase(EffectsOf(gid), boughtAt)
                : EffectsOf(gid);

        internal static TokenShops.Shop? AuthoredPricingOf(int npcId)
            => _pricedCatalogues.GetValueOrDefault(npcId);

        /// <summary>What that NPC has for sale, in the order the real server sent it.</summary>
        public static IReadOnlyList<int> CatalogueOf(int npcId)
            => _byNpc.TryGetValue(npcId, out var gids) ? gids : (IReadOnlyList<int>)Array.Empty<int>();

        /// <summary>The items this character may buy from this vendor.</summary>
        public static IReadOnlyList<int> CatalogueFor(int npcId, Func<string, bool> meets,
                                                      Func<double>? subscribedDays = null)
            => CatalogueOf(npcId).Where(gid => MeetsRules(npcId, gid, meets, subscribedDays, 1)).ToArray();

        /// <summary>Check the catalogue and its purchase condition again when buying.</summary>
        public static bool CanBuy(int npcId, int gid, Func<string, bool> meets,
                                  Func<double>? subscribedDays = null, long quantity = 1)
            => CatalogueOf(npcId).Contains(gid) && MeetsRules(npcId, gid, meets, subscribedDays, quantity);

        private static bool MeetsRules(int npcId, int gid, Func<string, bool> meets,
                                       Func<double>? subscribedDays, long quantity)
            => !_rules.TryGetValue(npcId, out var rules) || !rules.TryGetValue(gid, out var rule)
            || ((!rule.Single || quantity == 1)
                && (rule.MinimumSubscriptionDays == 0
                    || (rule.MinimumSubscriptionDays > 0 && subscribedDays?.Invoke() >= rule.MinimumSubscriptionDays))
                && (string.IsNullOrWhiteSpace(rule.Criterion) || meets(rule.Criterion)));

        public static bool Sells(int npcId) => _byNpc.ContainsKey(npcId);

        /// <summary>
        /// What it costs in kamas: the price the catalogues write for it (the file's 317 -- 313 of them
        /// at zero, which are the mounts, the harnesses and a hat -- and the hand-written ones), else
        /// the item template's price, else <see cref="DefaultPrice"/>. Never the tournament server's
        /// blanket one kama: that is what the other 5,191 items of the file were left at.
        /// </summary>
        public static long PriceOf(int gid)
            => _prices.TryGetValue(gid, out long price) ? price : TemplateOrDefaultPriceOf(gid);

        public static long PriceOf(int npcId, int gid)
            => CataloguePriceOf(npcId, gid) ?? TemplateOrDefaultPriceOf(gid);

        /// <summary>The price a catalogue writes for the item at that vendor, or null when none does.</summary>
        internal static long? CataloguePriceOf(int npcId, int gid)
            => _pricedCatalogues.TryGetValue(npcId, out var shop) && shop.TokenGid == 0
                && shop.Prices.TryGetValue(gid, out long local) ? local
                : _prices.TryGetValue(gid, out long price) ? price : null;

        private static long TemplateOrDefaultPriceOf(int gid)
        {
            long template = TemplatePriceOf(gid);
            return template > 0 ? template : DefaultPrice;
        }

        /// <summary>A vendor buys back at a tenth of the item's own price: «se vend à 30 000k à un PNJ […] 1/10 du prix».</summary>
        public const int BuyBackDivisor = 10;

        /// <summary>
        /// What a vendor pays for <paramref name="quantity"/> of an item: a tenth of the template's
        /// price a unit, rounded up. The client's shop shows the same: the Casque Dragoeuf (12900) at
        /// 1290 a unit, the Fée d'artifice (1) at 1 and the Blé (0) at 0.
        ///
        /// And never more a unit than the cheapest vendor charges for it in kamas
        /// (<see cref="CheapestKamaPriceOf"/>): a hand-written price below a tenth of the template
        /// would otherwise be a loop that pays on every turn, as the old one-kama catalogue was.
        /// </summary>
        public static long BuyBackOf(int gid, int quantity)
            => UnitBuyBackOf(gid) * quantity;

        /// <summary>What a vendor pays for one unit of the item (<see cref="BuyBackOf"/>).</summary>
        public static long UnitBuyBackOf(int gid)
        {
            long tenth = (TemplatePriceOf(gid) + BuyBackDivisor - 1) / BuyBackDivisor;
            return CheapestKamaPriceOf(gid) is long cheapest ? Math.Min(tenth, cheapest) : tenth;
        }

        /// <summary>
        /// The lowest price in kamas any vendor asks for the item, or null when no vendor sells it for
        /// kamas (a token shop's price is no kamas, and a vendor buys back from any shop).
        /// </summary>
        public static long? CheapestKamaPriceOf(int gid)
        {
            long? cheapest = null;
            foreach (var (npcId, gids) in _byNpc)
            {
                if (Array.IndexOf(gids, gid) < 0 || TokenShops.Of(npcId) != null) continue;
                long price = PriceOf(npcId, gid);
                if (cheapest is not long low || price < low) cheapest = price;
            }
            return cheapest;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, long> _templatePrices = new();

        /// <summary>The item template's price (ItemTemplates' «price»), zero when it has none.</summary>
        internal static long TemplatePriceOf(int gid)
        {
            if (_templatePrices.TryGetValue(gid, out long known)) return known;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $gid;";
                command.Parameters.AddWithValue("$gid", gid);
                long price = 0;
                if (command.ExecuteScalar() is string data)
                {
                    using var doc = JsonDocument.Parse(data);
                    price = TemplatePriceIn(doc.RootElement);
                }
                return _templatePrices[gid] = price;
            }
            catch (Exception)
            {
                // Not remembered: a base that could not be read now must not leave the item unpriced for good.
                return 0;
            }
        }

        private static long TemplatePriceIn(JsonElement template)
            => template.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Number
                ? Math.Max(0, (long)price.GetDouble()) : 0;
    }
}
