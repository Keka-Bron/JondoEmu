using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>What one character has open at a marketplace: which one, how, and what it follows.</summary>
    public sealed class MarketplaceWindow
    {
        private readonly object _gate = new object();
        private readonly HashSet<int> _types = new HashSet<int>();
        private readonly HashSet<int> _items = new HashSet<int>();

        public int House { get; init; }
        public int ElementId { get; init; }

        /// <summary>Open to sell (kby) rather than to buy (kdw).</summary>
        public bool Selling { get; set; }

        public bool FollowType(int type) { lock (_gate) return _types.Add(type); }
        public bool UnfollowType(int type) { lock (_gate) return _types.Remove(type); }
        public bool FollowItem(int gid) { lock (_gate) return _items.Add(gid); }
        public bool UnfollowItem(int gid) { lock (_gate) return _items.Remove(gid); }
        public bool Follows(int gid) { lock (_gate) return _items.Contains(gid); }

        /// <summary>A change of mode starts over: the client follows again what it wants.</summary>
        public void Forget() { lock (_gate) { _types.Clear(); _items.Clear(); } }
    }

    /// <summary>
    /// The marketplaces: opening one at its counter, browsing, buying a lot, putting one on sale,
    /// changing its price, taking it back, the seller being paid into the bank, and the seller's
    /// sales history.
    /// </summary>
    /// <remarks>
    /// ─── What is measured ─────────────────────────────────────────────────────────────────
    ///
    /// Five captures open one: Interactivos varios/ "abrir mercadillo equipables-navegar items-
    /// comprar-poner en venta" (E), "abrir mercadillo de runas y comprar-lote 1-lote 10-lote 100-
    /// lote 1000" (R), "abrir mercadillo de criaturas" (C), "zaapi ... mercadillo almas-abrir
    /// mercadillo almas-comprar piedra" (S), and Apariencias/ "entrar a mercadillo cosmeticos-
    /// comprar anillo objevivo" (K). Frame numbers are hilo.tramas'.
    ///
    ///   open     C iwo { instance, element }        S iwn { 1, element, 355, who } (to the map),
    ///                                                 kdw { settings }, ivx, hlm {}       E 6-10
    ///   type     C kdk { f2: 1, f4: type }           S kda { f1: items, f2: type }       E 16-17
    ///            C kdk { f4: type }                  (nothing)                           E 336
    ///   item     C keh { f1: item, f2: 1 }           S kbt { type, item, offers }        E 193-194
    ///            C keh { f1: item } twice            S kbt { type, item } once           E 198-200
    ///   buy      C kbm { offer, price, lot }         S kgv (offer gone) or kgp (offer left), ivf,
    ///                                                 iua or ivj, iun, lqn 252, kcx     E 213-219,
    ///                                                                                    R 78-174
    ///   to sell  C iov { 5, map, -1 }                S khd { f3: 11 }, ivx, hlm, kby { f3:
    ///                                                 settings }, ivx, hlm                E 228-236
    ///   price    C kbz { item }                      S kcq { item, average, lowest }     E 241-243
    ///   sell     C kge { price, uid, lot }           S ivf (the tax), kes, kfi, kgp, ium, iun
    ///                                                                                    E 253-259
    ///   to buy   C iov { 6, map, -1 }                S khd, ivx, hlm, kdw, ivx, hlm      E 270-276
    ///   close    C kla                               S khd { f3: 11 }, ivx, hlm          R 308-311
    ///
    /// The ring of E sells for 999 and costs 20 in tax: 66,139,715 kamas before, 66,139,695 after.
    ///
    /// ─── What is not, and is inferred ─────────────────────────────────────────────────────
    ///
    /// No capture takes a lot back, sells one of the player's, lets one run out of time, lists a
    /// seller's lots in kby, changes a price, shows a sales history, or refuses anything. What
    /// follows is read off the client's own code (tools/cliente: the handlers of its marketplace
    /// frame, emz, and the windows that raise its requests) or inferred, and says which:
    ///
    ///   * Taking back: kcr { f1: -n, f2: the listing } in sell mode, the move the client makes
    ///     for everything it drags out of an exchange (its sender, eoy, is the one that sends kge).
    ///     The lot returns to the bag, and ken { f1: the listing } takes it off the seller's list:
    ///     the frame removes from that list the lot whose id is ken's f1 and redraws it.
    ///   * A new price: kch { f1: the listing, f2: price, f3: how many }, raised by the sell
    ///     window's OnConfirmModifyObject, one per lot. Its tax is the window's own reckoning (see
    ///     <see cref="Marketplaces.House.ModificationTax"/>); the answer is ivf, then ken and kes,
    ///     since the frame appends whatever a kes brings and never replaces a lot in place.
    ///   * A sale: the price goes to the seller's bank, connected or not, and a connected seller
    ///     reads lqn 65 "Banco: + {0} kamas ({{salesHistory::venta}}: {3} {2})", whose "venta"
    ///     opens the sales history; an open sell window loses the lot with a ken.
    ///   * The sales history: las { f3: a laq per lot sold or come back unsold }, the whole of it
    ///     every time -- the frame rebuilds the window's lists from each las. Sent at world entry,
    ///     to a connected seller after each of his lots is sold or runs out, and in answer to lar,
    ///     the empty request the window sends when it opens. How far back it goes is INFERRED.
    ///   * Time: after the marketplace's 672 hours a lot goes back to its seller's bank, as the
    ///     real game sends unsold lots there (text 67), and into his sales history as unsold.
    ///   * Refusals: the client's own texts, lqn type 1 (see <see cref="InfoMessages"/>).
    ///   * The items of a type appearing or going away are not pushed to whoever follows it: no
    ///     capture shows a kda after the first; a new kdk gets the list as it is.
    /// </remarks>
    public static class MarketplaceHandler
    {
        /// <summary>For tests: what "now" is.</summary>
        internal static Func<DateTime> Clock = () => DateTime.UtcNow;

        public static bool IsOpen => SessionContext.State.Marketplace != null;

        private static Task WeightAsync(GameSession session) => session.SendAsync(new Game.InventoryWeightEvent(
            checked((int)ConnectionProtocol.Carried(session.State)), checked((int)ConnectionProtocol.Capacity(session.State))));

        private static Task WarningAsync(GameSession session, int message) => session.SendAsync(new Game.TextInformationEvent(
            Game.TextInformationType.TextInformationError, message, []));

        private static IReadOnlyList<Game.ObjectEffect> Effects(IEnumerable<Equipment.ItemEffect> effects, int gid) =>
            ItemEffectMessages.FromCatalogue.Effects(effects, itemId: gid);

        private static Game.BidItem ListedItem(MarketplaceListings.Listing listing) =>
            new(listing.Id, Effects(Equipment.ParseEffects(listing.Effects), listing.Gid), listing.Gid, listing.Quantity);

        private static MarketplaceWindow? WindowOf(GameSession session, out Marketplaces.House house)
        {
            house = null!;
            var window = session.State.Marketplace;
            if (window == null || !Marketplaces.TryGet(window.House, out house)) return null;
            return window;
        }

        // ─── Opening and closing ────────────────────────────────────────────────────────────

        /// <summary>A counter clicked: the marketplace opens to buy.</summary>
        public static async Task OpenAsync(GameSession me, int elementId, int skillId)
        {
            if (!Marketplaces.TryGetByElement(elementId, out var house))
            {
                Console.WriteLine($"[Marketplaces] Element {elementId} is no counter.");
                return;
            }
            if (me.State.Trade != null || me.State.Commission != null || me.State.IsInFight)
            {
                Console.WriteLine($"[Marketplaces] {me.CharacterId} is busy; {house.Name} not opened.");
                return;
            }

            await SweepExpiredAsync();

            me.State.Marketplace = new MarketplaceWindow { House = house.Id, ElementId = elementId };
            await me.Map.SendAsync(InteractiveUseMessages.Started(me, elementId, skillId));
            await me.SendAsync(new Game.ExchangeBidBuyerStartedEvent(Conditions(house)));
            await InventoryAsync(me);
            await RefreshAveragePricesAsync(me);
            Console.WriteLine($"[Marketplaces] {me.CharacterId} opens {house.Name} ({house.Id}) at element {elementId}.");
        }

        /// <summary>
        /// iov with no NPC and a marketplace open: its "Vender" (5) or "Comprar" (6) button.
        /// </summary>
        /// <returns>False when it is some NPC's action and not this.</returns>
        public static async Task<bool> ModeAsync(GameSession me, Game.NpcGenericActionRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null) return false;
            int action = request.NpcActionId, npc = request.NpcId;
            if (npc != MarketplaceProtocol.NoNpc) return false;
            if (action != MarketplaceProtocol.SellAction && action != MarketplaceProtocol.BuyAction) return false;

            await SwitchAsync(me, window, house, action == MarketplaceProtocol.SellAction);
            return true;
        }

        /// <summary>khd, ivx, hlm, then the window in its new mode, ivx, hlm: E 228-236 and 270-276.</summary>
        private static async Task SwitchAsync(GameSession me, MarketplaceWindow window, Marketplaces.House house, bool selling)
        {
            window.Forget();
            window.Selling = selling;
            await me.SendAsync(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange));
            await InventoryAsync(me);
            if (selling) await me.SendAsync(SellerWindow(me, house));
            else await me.SendAsync(new Game.ExchangeBidBuyerStartedEvent(Conditions(house)));
            await InventoryAsync(me);
            if (!selling) await RefreshAveragePricesAsync(me);
            Console.WriteLine($"[Marketplaces] {me.CharacterId} switches {house.Name} to {(selling ? "selling" : "buying")}.");
        }

        private static Game.SellingConditions Conditions(Marketplaces.House house) => new(house.NpcContextualId,
            house.MaxItemLevel, house.MaxListings, house.Id, house.TaxPercentage, house.HoursOnSale,
            house.TaxModificationPercentage, house.ItemTypes, house.Lots);

        private static Game.ExchangeBidSellerStartedEvent SellerWindow(GameSession me, Marketplaces.House house)
        {
            var now = Clock();
            var mine = MarketplaceListings.OfAccount(house.Id, AccountOf(me))
                .Select(l => new Game.ItemToSellInBid(ListedItem(l),
                    l.Price, checked((int)l.SecondsLeft(now)))).ToArray();
            return new(mine, Conditions(house));
        }

        /// <summary>kla with a marketplace open: khd, ivx, hlm (R 308-311).</summary>
        public static async Task CloseAsync(GameSession me)
        {
            me.State.Marketplace = null;
            await me.SendAsync(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange));
            await InventoryAsync(me);
        }

        /// <summary>Nothing stays open across a map change.</summary>
        public static void Forget() => SessionContext.State.Marketplace = null;

        private static Task InventoryAsync(GameSession me) => WorkshopStock.ShowAsync(me);

        // ─── Browsing ───────────────────────────────────────────────────────────────────────

        /// <summary>kdk: follow an item type, answered with what is on sale of it; or stop, unanswered.</summary>
        public static async Task TypeAsync(GameSession me, Game.ExchangeBidHouseTypeRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null) return;
            int type = request.TypeId;
            if (!request.Follow)
            {
                window.UnfollowType(type);
                return;
            }
            if (!house.Accepts(type)) return;
            window.FollowType(type);
            await me.SendAsync(new Game.ExchangeTypesExchangerDescriptionForUserEvent(MarketplaceListings.ItemsOf(house.Id, type).ToArray(), type));
        }

        /// <summary>
        /// keh: follow an item, answered with its offers. Stopping is answered with a bare kbt
        /// only when the item was followed: the client sends it twice and E 198-200 answers once.
        /// </summary>
        public static async Task ItemAsync(GameSession me, Game.ExchangeBidHouseSearchRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null) return;
            int gid = request.ObjectGid;
            int type = Forgemagic.TemplateOf(gid)?.Type ?? 0;
            if (!request.Follow)
            {
                if (window.UnfollowItem(gid))
                    await me.SendAsync(new Game.ExchangeBidHouseItemListEvent(type, gid, []));
                return;
            }
            window.FollowItem(gid);
            // Nothing past its time is shown: a lot can run out while the window is open.
            await SweepExpiredAsync();
            var offers = MarketplaceListings.OffersOf(house, gid);
            await me.SendAsync(ItemOffers(type, gid, offers));
        }

        internal static Game.ExchangeBidHouseItemListEvent ItemOffers(int type, int gid, IEnumerable<MarketplaceListings.OfferView> offers)
            => new(type, gid, offers.Select(o => new Game.BidExchangerObject(o.Id, Effects(o.Effects, o.Gid), o.Gid, o.Prices)).ToArray());

        /// <summary>kbz: an item's prices for whoever is about to sell it (kcq).</summary>
        public static async Task PriceAsync(GameSession me, Game.ExchangeBidHousePriceRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null) return;
            int gid = request.ObjectGid;
            var average = MarketplaceEvents.WithReference(gid, MarketplaceListings.AveragePrice(gid));
            var lowest = MarketplaceListings.LowestPrices(house, gid);
            await me.SendAsync(new Game.ExchangeBidPriceForSellerEvent(average, new(lowest)));
        }

        /// <summary>
        /// ivp: the average prices the item tooltips show, asked on entering the world and again
        /// when the client's copy is old. ivi { f2 [ { 1 item, 2 average } ] } -- the real
        /// server's answer to every one of the captures' 140 ivp. The client replaces its whole
        /// table with it (elx), so an item missing from it reads «average price unavailable».
        /// </summary>
        public static async Task AveragePricesAsync(GameSession session)
        {
            // Read before the prices: a sale in between leaves this copy marked old, not the reverse.
            long version = MarketplaceListings.SalesVersion;
            await session.SendAsync(new Game.ObjectAveragePricesEvent(
                MarketplaceEvents.WithReferences(MarketplaceListings.AveragePrices())
                    .Select(row => new Game.ObjectAveragePrice(row.Gid, row.Price))
                    .ToArray()));
            session.State.AveragePricesVersion = version;
        }

        /// <summary>
        /// The ivi table again, unasked, if a sale has changed the averages since this client got it.
        /// </summary>
        /// <remarks>
        /// The client asks ivp on entering the world and again only now and then (the captures' 140
        /// come at world entry and after fights, never around a marketplace), and
        /// the buy window's «Precio medio» column and detail are read off that table, so after a sale
        /// they showed the old figure (or none) while the sell window's kcq had the new one. The real
        /// server sends no ivi on opening the window (E 270-276) nor after a purchase (E 213-219): its
        /// averages are its own statistic and need not move with each sale, where ours do. So it is
        /// INFERRED, and sent only when the copy is out of date: on opening the marketplace to buy, on
        /// switching it to buy, and to the buyer after a purchase. The client replaces its whole table
        /// with every ivi (elx), asked for or not.
        /// </remarks>
        internal static Task RefreshAveragePricesAsync(GameSession session)
            => session.State.AveragePricesVersion == MarketplaceListings.SalesVersion
                ? Task.CompletedTask
                : AveragePricesAsync(session);

        /// <summary>
        /// The «Cours du marché» window (MarketPrice) asks for an item's price history with itj
        /// { f2 the item } and draws the iue it is answered with; nothing answered, it stayed empty.
        /// </summary>
        /// <remarks>
        /// Read off the 3.6.10.11 client (Cpp2IL): emz.gxk(iue) turns each list into the window's
        /// HistoryAveragePriceEntry -- an iuc's f1 the quantity sold, f2 the average price of one, f6 the
        /// moment in ISO 8601 (DateTimeOffset.Parse) -- and hands MarketPrice the f3 for its 7- and 30-day
        /// tabs (mkx, mky) and the f1 for its 24-hour tab and its «Dernier achat» (mkw, mkq). The mean and
        /// the median are the client's own. Here the f1 goes by the hour over the last 24 hours and the f3
        /// by the day over the last 30, from every sale recorded (MarketplaceSales).
        /// </remarks>
        internal static Task PriceHistoryAsync(GameSession session, Game.MarketPriceHistoryRequest request, int uid)
            => session.SendAsync(BuildPriceHistory(request.ObjectGid, Clock()), uid);

        internal static Game.MarketPriceHistoryResponse BuildPriceHistory(int gid, DateTime nowUtc)
        {
            if (gid <= 0) return new([], [], []);
            var sales = MarketplaceListings.SalesOf(gid, nowUtc.AddDays(-30));
            long hourAgo = new DateTimeOffset(nowUtc.AddHours(-24)).ToUnixTimeSeconds();
            static Game.MarketPriceHistoryEntry Point(IGrouping<long, (long At, int Quantity, long Price)> group)
            {
                long quantity = group.Sum(s => (long)s.Quantity), kamas = group.Sum(s => s.Price);
                return new(checked((int)quantity), quantity > 0 ? kamas / quantity : 0,
                    DateTimeOffset.FromUnixTimeSeconds(group.Key).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            }
            return new(sales.Where(s => s.At >= hourAgo).GroupBy(s => s.At - s.At % 3600).Select(Point).ToArray(),
                sales.GroupBy(s => s.At - s.At % 86400).Select(Point).ToArray(), []);
        }

        // ─── Buying ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// kbm: the cheapest lot of that size in that offer, if its price is still the one shown.
        /// The kamas leave the buyer, the lot goes into his bag, and its price into the seller's
        /// bank.
        /// </summary>
        public static async Task BuyAsync(GameSession me, Game.ExchangeBidHouseBuyRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null || window.Selling) return;
            var (offerId, price, lot) = request;
            if (price <= 0 || house.LotIndex(lot) < 0) return;

            if (me.State.Kamas < price)
            {
                await WarningAsync(me, InfoMessages.MarketplaceCannotAfford);
                return;
            }

            var now = Clock();
            var bought = MarketplaceListings.Buy(house, offerId, lot, price, me.CharacterId, AccountOf(me), now, out var refusal);
            if (bought == null)
            {
                Console.WriteLine($"[Marketplaces] {me.CharacterId} cannot buy offer {offerId} x{lot} at {price}: {refusal}.");
                await WarningAsync(me, refusal == MarketplaceListings.Refusal.OwnLot
                    ? InfoMessages.MarketplaceOwnLot : InfoMessages.MarketplaceSoldOut);
                return;
            }
            var (listing, offer) = bought.Value;

            using var actor = SessionContext.Push(me); // Character persistence and the bag mirror.
            me.State.Kamas -= listing.Price;
            DatabaseManager.SaveCurrentCharacter();
            var received = TradeHandler.Receive(me, listing.Gid, listing.Quantity, MarketplaceEvents.PurchasedEffects(listing));
            if (received == null)
            {
                me.State.Kamas += listing.Price;
                DatabaseManager.SaveCurrentCharacter();
                MarketplaceListings.Restore(listing, me.CharacterId);
                Console.WriteLine($"[Marketplaces] Listing {listing.Id} could not reach {me.CharacterId}'s bag; back on sale.");
                return;
            }

            // The seller's credit must not depend on a buyer or follower still having a working socket.
            bool paid = await Bank.AddKamasAsync(listing.SellerBank, listing.Price);
            if (!paid) Console.WriteLine($"[Marketplaces] The bank of account {listing.SellerAccountId} refused the {listing.Price} kamas of listing {listing.Id}.");
            await OfferChangedAsync(house, offer, added: false);
            await me.SendAsync(new Game.KamasUpdateEvent(me.State.Kamas));
            await me.SendAsync(received.Value.Update);
            await WorkshopStock.ShowAgainAsync(me);
            await WeightAsync(me);
            await me.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, InfoMessages.Purchase,
                [listing.Gid.ToString(), received.Value.Uid.ToString(), listing.Quantity.ToString(), listing.Price.ToString()]));
            await me.SendAsync(new Game.ExchangeBidHouseBuyResultEvent(true));
            await RefreshAveragePricesAsync(me);
            if (paid) await NotifySellerPaidAsync(listing);
            CharacterStatistics.Write(me.CharacterId, new CharacterStatistics.Change[]
                { new(CharacterStatistics.Purchases, 0, 1), new(CharacterStatistics.PurchasesKamas, 0, listing.Price) });
            if (paid)
                CharacterStatistics.Write(listing.SellerCharacterId, new CharacterStatistics.Change[]
                    { new(CharacterStatistics.Sales, 0, 1), new(CharacterStatistics.SalesKamas, 0, listing.Price) });
            MarketplaceEvents.Bought(listing, me.CharacterId);
            Console.WriteLine($"[Marketplaces] {me.CharacterId} buys {listing.Gid} x{listing.Quantity} for " +
                              $"{listing.Price} from account {listing.SellerAccountId} (listing {listing.Id}).");
        }

        /// <summary>A connected seller learns that the sale proceeds reached the account bank.</summary>
        internal static async Task NotifySellerPaidAsync(MarketplaceListings.Listing listing)
        {
            var seller = SessionRegistry.FindByCharacter(listing.SellerCharacterId);
            if (seller == null || !seller.IsInWorld) return;
            await seller.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, InfoMessages.MarketplaceSoldLinked,
                [listing.Price.ToString(), "", listing.Gid.ToString(), listing.Quantity.ToString()]));
            await TellSellerAsync(listing);
        }

        // ─── Selling ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// kge: a lot of a stack in the bag goes on sale. The tax is paid now; the lot leaves the
        /// bag and lives in the marketplace until someone buys it or its seller takes it back.
        /// </summary>
        /// <remarks>
        /// With the bank or the haven bag switched on, the stack is the whole entry the window shows
        /// (<see cref="WorkshopStock"/>), and what the bag lacks of the lot is brought into it once
        /// everything else about the sale is known to hold.
        /// </remarks>
        public static async Task SellAsync(GameSession me, Game.ExchangeObjectMovePricedRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null || !window.Selling) return;
            var (price, uid, lot) = request;
            using var actor = SessionContext.Push(me); // Character persistence.

            var sources = WorkshopStock.SourcesOf(me);
            var entry = sources.Count == 0 ? null : WorkshopStock.Of(me, sources).FirstOrDefault(e => e.Whole.Uid == uid);
            var item = entry?.Whole ?? Equipment.ByUid(me, uid);
            if (item == null || item.Position != Equipment.Bag || price <= 0 || house.LotIndex(lot) < 0
                || item.Quantity < lot || ItemBinding.BlocksTransfer(item.Effects, DateTimeOffset.UtcNow))
            {
                Console.WriteLine($"[Marketplaces] {me.CharacterId} cannot put {uid} x{lot} on sale at {price}.");
                return;
            }

            var template = Forgemagic.TemplateOf(item.Template);
            if (template == null || !house.Accepts(template.Type))
            {
                await WarningAsync(me, InfoMessages.MarketplaceWrongCategory);
                return;
            }
            if (house.MaxItemLevel > 0 && template.Level > house.MaxItemLevel)
            {
                Console.WriteLine($"[Marketplaces] {item.Template} is level {template.Level}, over {house.Name}'s {house.MaxItemLevel}.");
                return;
            }

            long account = AccountOf(me);
            if (house.MaxListings > 0 && MarketplaceListings.OfAccount(house.Id, account).Count >= house.MaxListings)
            {
                await WarningAsync(me, InfoMessages.MarketplaceTooManyListings);
                return;
            }

            long tax = house.Tax(price);
            if (me.State.Kamas < tax)
            {
                await WarningAsync(me, InfoMessages.MarketplaceCannotPayTax);
                return;
            }

            List<TradeHandler.GivenStack>? given;
            if (entry != null) given = await WorkshopStock.LotAsync(me, sources, entry, lot);
            else given = TradeHandler.Give(me, uid, lot) is { } own ? [own with { Units = lot }] : null;
            if (given == null)
            {
                await WorkshopStock.ShowAgainAsync(me);
                return;
            }
            var added = MarketplaceListings.Add(house, me.CharacterId, account, given[0].Gid, template.Type,
                                                lot, Forgemagic.ListedEffects(given[0].Effects), price, Clock());
            if (added == null)
            {
                // Could not be written: the lot goes back to the bag.
                var back = WorkshopStock.GiveBack(me, given);
                if (entry == null)
                {
                    await me.SendAsync(given[0].Update);
                    foreach (var stack in back) await me.SendAsync(stack.Update);
                }
                await WorkshopStock.ShowAgainAsync(me);
                await WeightAsync(me);
                return;
            }
            var (listing, offer, isNew) = added.Value;

            me.State.Kamas -= tax;
            DatabaseManager.SaveCurrentCharacter();

            await me.SendAsync(new Game.KamasUpdateEvent(me.State.Kamas));
            await me.SendAsync(new Game.ExchangeBidHouseItemAddedEvent(ListedItem(listing), listing.Price, listing.SecondsLeft(Clock())));
            await OfferChangedAsync(house, offer, added: isNew);
            if (entry == null) await me.SendAsync(given[0].Update);
            else
            {
                // The card of the item on sale goes by its uid: drawn again with what is left of the
                // entry, closed when nothing goes by it any more. Then what every place holds.
                me.State.SetInventory(DatabaseManager.LoadInventory(me.CharacterId));
                var left = WorkshopStock.Of(me, sources).FirstOrDefault(e => e.Whole.Uid == uid);
                await me.SendAsync(left == null ? new Game.ObjectDeletedEvent(uid)
                    : new Game.ObjectQuantityEvent(Game.ObjectOrigin.OriginUndefined, new(uid, left.Whole.Quantity), left.Shares));
                await InventoryAsync(me);
            }
            await WeightAsync(me);
            MarketplaceEvents.Added(listing);
            Console.WriteLine($"[Marketplaces] {me.CharacterId} puts {listing.Gid} x{lot} on sale in {house.Name} " +
                              $"for {price} (tax {tax}), listing {listing.Id}.");
        }

        /// <summary>
        /// kcr in sell mode on one of the account's listings: the lot comes back to the bag.
        /// INFERRED, see the remarks.
        /// </summary>
        public static async Task WithdrawAsync(GameSession me, Game.ExchangeObjectMoveRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null || !window.Selling || request.Quantity >= 0 || request.ObjectUid <= 0) return;
            int id = request.ObjectUid;

            var taken = MarketplaceListings.Withdraw(house, AccountOf(me), id);
            if (taken == null)
            {
                Console.WriteLine($"[Marketplaces] {me.CharacterId} cannot take back listing {id}.");
                return;
            }
            var (listing, offer) = taken.Value;

            var received = TradeHandler.Receive(me, listing.Gid, listing.Quantity, listing.Effects);
            if (received == null)
            {
                Console.WriteLine($"[Marketplaces] Listing {listing.Id} could not reach {me.CharacterId}'s bag.");
                await ReturnAsync(listing);
            }
            else
            {
                await me.SendAsync(received.Value.Update);
                await WorkshopStock.ShowAgainAsync(me);
                await WeightAsync(me);
            }
            await OfferChangedAsync(house, offer, added: false);
            await me.SendAsync(new Game.ExchangeBidHouseItemRemovedEvent(listing.Id));
            Console.WriteLine($"[Marketplaces] {me.CharacterId} takes back listing {listing.Id} ({listing.Gid} x{listing.Quantity}).");
        }

        /// <summary>
        /// kch: a new price for one of the seller's lots, the tax paid now. See the remarks: read
        /// off the client, no capture changes a price.
        /// </summary>
        public static async Task ChangePriceAsync(GameSession me, Game.ExchangeObjectModifyPricedRequest request)
        {
            var window = WindowOf(me, out var house);
            if (window == null || !window.Selling) return;
            var (id, price, lot) = request;
            if (id <= 0 || price <= 0) return;

            long account = AccountOf(me);
            var listing = MarketplaceListings.OfAccount(house.Id, account).FirstOrDefault(l => l.Id == id);
            if (listing == null || (lot > 0 && lot != listing.Quantity) || listing.Price == price)
            {
                Console.WriteLine($"[Marketplaces] {me.CharacterId} cannot price listing {id} x{lot} at {price}.");
                return;
            }

            long tax = house.ModificationTax(listing.Price, price);
            if (me.State.Kamas < tax)
            {
                await WarningAsync(me, InfoMessages.MarketplaceCannotPayTax);
                return;
            }

            var changed = MarketplaceListings.ChangePrice(house, account, listing.Id, price);
            if (changed == null) return;
            var (before, after, offer) = changed.Value;

            me.State.Kamas -= tax;
            using (SessionContext.Push(me)) DatabaseManager.SaveCurrentCharacter();

            await me.SendAsync(new Game.KamasUpdateEvent(me.State.Kamas));
            await me.SendAsync(new Game.ExchangeBidHouseItemRemovedEvent(after.Id));
            await me.SendAsync(new Game.ExchangeBidHouseItemAddedEvent(ListedItem(after), after.Price, after.SecondsLeft(Clock())));
            await OfferChangedAsync(house, offer, added: false);
            MarketplaceEvents.PriceChanged(after, before.Price);
            Console.WriteLine($"[Marketplaces] {me.CharacterId} prices listing {after.Id} ({after.Gid} x{after.Quantity}) " +
                              $"at {price}, was {before.Price} (tax {tax}).");
        }

        // ─── The sales history ──────────────────────────────────────────────────────────────

        /// <summary>lar: the sales history window opened, and gets the account's history.</summary>
        public static Task SalesHistoryAsync(GameSession me) => me.SendAsync(SalesHistoryOf(AccountOf(me)));

        /// <summary>An account's sales history as las carries it, as far back as it is kept.</summary>
        private static Game.SalesHistoryEvent SalesHistoryOf(long accountId)
            => MarketplaceProtocol.SalesHistory(
                MarketplaceListings.HistoryOf(accountId, Clock() - MarketplaceListings.HistoryDepth), ItemEffectMessages.FromCatalogue);

        /// <summary>The las a character is given at world entry: null when there is nothing in it.</summary>
        public static Jondo.Unity.Protocol.Game.SalesHistoryEvent? SalesHistoryAtEntry(long characterId, long sessionAccountId)
        {
            long account = DatabaseManager.AccountIdOfCharacter(characterId);
            if (account <= 0) account = sessionAccountId;
            var lines = MarketplaceListings.HistoryOf(account, Clock() - MarketplaceListings.HistoryDepth);
            return lines.Count == 0 ? null : MarketplaceProtocol.SalesHistory(lines, ItemEffectMessages.FromCatalogue);
        }

        /// <summary>
        /// One of a seller's lots left the book while he is here: an open sell window of that
        /// marketplace loses it (ken), and his sales history is sent again.
        /// </summary>
        private static async Task TellSellerAsync(MarketplaceListings.Listing listing)
        {
            var seller = SessionRegistry.FindByCharacter(listing.SellerCharacterId);
            if (seller == null || !seller.IsInWorld) return;
            using var viewer = SessionContext.Push(seller);
            var window = seller.State.Marketplace;
            if (window != null && window.Selling && window.House == listing.House)
                await seller.SendAsync(new Game.ExchangeBidHouseItemRemovedEvent(listing.Id));
            await seller.SendAsync(SalesHistoryOf(listing.SellerAccountId));
        }

        // ─── Everybody else ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// An offer changed: whoever follows its item in that marketplace is told -- kgv when it is
        /// gone, kfi when it is new, and kgp with its prices otherwise and after a kfi (E 256-257).
        /// </summary>
        internal static async Task OfferChangedAsync(Marketplaces.House house, MarketplaceListings.OfferView offer, bool added)
        {
            foreach (var session in SessionRegistry.InWorld())
            {
                var window = session.State.Marketplace;
                if (window == null || window.House != house.Id || !window.Follows(offer.Gid)) continue;
                using var viewer = SessionContext.Push(session);
                if (offer.Gone)
                {
                    await session.SendAsync(new Game.ExchangeBidHouseInListRemovedEvent(offer.Gid, offer.ItemType, offer.Id));
                    continue;
                }
                var effects = Effects(offer.Effects, offer.Gid);
                if (added) await session.SendAsync(new Game.ExchangeBidHouseInListAddedEvent(effects, offer.ItemType, offer.Gid, offer.Prices, offer.Id));
                await session.SendAsync(new Game.ExchangeBidHouseInListUpdatedEvent(offer.Prices, offer.Id, effects, offer.Gid, offer.ItemType));
            }
        }

        /// <summary>
        /// The lots whose time on sale is over go back to their sellers, into the account's bank, as
        /// the game sends unsold lots there; to the bag only if the bank cannot take them.
        /// </summary>
        public static async Task<int> SweepExpiredAsync()
        {
            var expired = MarketplaceListings.TakeExpired(Clock());
            foreach (var (listing, offer) in expired)
            {
                await ReturnAsync(listing);
                if (Marketplaces.TryGet(listing.House, out var house)) await OfferChangedAsync(house, offer, added: false);
                await TellSellerAsync(listing);
                Console.WriteLine($"[Marketplaces] Listing {listing.Id} ({listing.Gid} x{listing.Quantity}) ran out of " +
                                  $"time; back to the bank of account {listing.SellerAccountId}.");
            }
            return expired.Count;
        }

        /// <summary>A lot back to its seller, whether he is connected or not: his bank first.</summary>
        private static async Task ReturnAsync(MarketplaceListings.Listing listing)
        {
            if (await Bank.AddItemAsync(listing.SellerBank, listing.Gid, listing.Quantity, listing.Effects)) return;

            var seller = SessionRegistry.FindByCharacter(listing.SellerCharacterId);
            if (seller != null && seller.IsInWorld)
            {
                var received = TradeHandler.Receive(seller, listing.Gid, listing.Quantity, listing.Effects);
                if (received != null)
                {
                    await seller.SendAsync(received.Value.Update);
                    await WeightAsync(seller);
                    return;
                }
            }
            long uid = DatabaseManager.NextItemUid();
            if (!DatabaseManager.InsertCharacterItem(uid, listing.SellerCharacterId, listing.Gid, listing.Quantity,
                                                     Equipment.Bag, listing.Effects))
                Console.WriteLine($"[Marketplaces] Listing {listing.Id} could not be given back to {listing.SellerCharacterId}.");
        }

        /// <summary>The seller's account: Characters.AccountId, the session's when the row is missing.</summary>
        private static long AccountOf(GameSession session)
        {
            long account = DatabaseManager.AccountIdOfCharacter(session.CharacterId);
            return account > 0 ? account : session.AccountId;
        }

    }
}
