using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Mods;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// A simulated player's equipment: what it should wear (<see cref="Outfitter"/>), bought at the
    /// marketplace when it is on sale, crafted at a workshop when it is not, put on, and what it no
    /// longer wears sold, with what it gathered and looted. All of it over its socket, at the
    /// counters and benches of the world, as a player does it.
    /// </summary>
    /// <remarks>
    /// Asked for on 2026-11-08. A bot is born a craftsman of the equipment trades at its own level,
    /// as it is born at a level drawn for it (<see cref="RaiseTradesOffline"/>), so that it can make
    /// what it wears. What a recipe needs it buys at the marketplace when someone sells it -- a
    /// player's lots among them --; what nobody sells it brings, paying for it what the item is worth,
    /// as the resources it gathered and looted while nobody was looking.
    /// <para>That historical shortcut is confined to legacy simulated players. Managed Playerbots
    /// keep their actual job levels and only buy, gather or loot recipe ingredients; their marketplace
    /// visits have a finite total allowance and a shared action budget.</para>
    /// </remarks>
    internal sealed partial class SimulatedPlayer
    {
        public const int EquipmentHouse = 1262, ResourceHouse = 1261, ConsumableHouse = 1263;

        /// <summary>The trades of what the bots wear: jeweller, shoemaker, tailor, smith, carver and the shield maker.</summary>
        internal static readonly int[] Trades = { 16, 15, 27, 11, 13, 60 };

        /// <summary>When it next looks at what it wears; at once after a level.</summary>
        private DateTime _nextGearAt = DateTime.UtcNow + TimeSpan.FromMinutes(1);
        private int _gearedLevel;
        private DateTime _lastGearAt;
        private long _marketAllowance;
        private int _marketPurchases;
        private int _marketListings;
        private HashSet<(int Gid, int Lot, long Price)> _ownMarketOffers = new();
        private static readonly PlayerbotMarketGate MarketTraffic = new();
        private static readonly ConcurrentDictionary<int, (DateTime Until, long Price)> MarketReferences = new();
        private static readonly ConcurrentDictionary<long, bool> EconomicActors = new();
        private static readonly object MarketCatalogGate = new();
        private static DateTime _marketCatalogUntil;
        private static IReadOnlyList<MarketPiece> _marketCatalog = Array.Empty<MarketPiece>();
        private sealed record MarketPiece(Outfitter.Piece Piece, long CheapestLot);

        /// <summary>The most pieces it crafts on one errand, and lots it puts on sale.</summary>
        private const int CraftsPerErrand = 9, SalesPerErrand = 6;

        private Outfitter.Element MyElement => IsPlayerbotManaged && PartyBreed == 7
            ? Outfitter.Element.Intelligence : Elements[_number % Elements.Length];

        private Task EquipAsync(long uid, int position)
            => SendAsync(new Game.ObjectSetPositionRequest(1, checked((int)uid), position));

        /// <summary>Its trades raised to its level before it comes in, the way its level was drawn.</summary>
        internal static void RaiseTradesOffline(long character, int level)
        {
            var owner = DatabaseManager.GetCharacterById(character);
            if (owner == null) return;
            var jobs = DatabaseManager.LoadJobExperience(owner.AccountId, owner.ServerId);
            long floor = JobExperience.Floor(Math.Clamp(level, 1, JobExperience.MaxLevel));
            foreach (int job in Trades)
            {
                if (jobs.TryGetValue(job, out long had) && had >= floor) continue;
                DatabaseManager.SaveJobExperience(owner.AccountId, owner.ServerId, job, floor, allowDecrease: false);
            }
        }

        // ─── The errand ──────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Now and then, and after every level: the outfit of its level, what is missing of it bought
        /// or crafted, put on, the rest sold, and back where it was.
        /// </summary>
        private async Task<bool> GearUpAsync(GameSession session, CancellationToken stop)
        {
            if (IsPlayerbotManaged && PlayerbotOptions?.EnableEconomy != true) return false;
            int level = session.State.CharacterLevel;
            var now = DateTime.UtcNow;
            if (now < _nextGearAt && level == _gearedLevel) return false;
            if (IsPlayerbotManaged && now < _lastGearAt.AddMinutes(2)) return false;
            _lastGearAt = now;
            int visitMinutes = IsPlayerbotManaged ? Math.Max(5, PlayerbotOptions?.MarketVisitMinutes ?? 30) : 30;
            _nextGearAt = now + TimeSpan.FromMinutes(IsPlayerbotManaged
                ? visitMinutes * (0.8 + _dice.NextDouble() * 0.4) : _dice.Next(20, 45));
            _gearedLevel = level;

            try
            {
                await ErrandAsync(session, level, stop);
            }
            catch (PlayerbotActivityPreemptedException)
            {
                _nextGearAt = DateTime.UtcNow.AddMinutes(2);
                throw;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                SimulatedPlayers.Journal($"{_name}'s errand broke: {ex}");
            }
            return true;
        }

        private async Task ErrandAsync(GameSession session, int level, CancellationToken stop)
        {
            BeginMarketVisit(session);
            if (IsPlayerbotManaged && PlayerbotOptions?.EnableQuests == true)
            {
                IReadOnlyDictionary<int, int> wanted;
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session)) wanted = QuestWantedItems();
                foreach (var group in wanted.Where(w => w.Value > 0 && HouseFor(w.Key) != 0).Take(4).GroupBy(w => HouseFor(w.Key)))
                    await AtCounterAsync(session, group.Key, async () =>
                    {
                        foreach (var item in group)
                            await BuyLotsAsync(session, group.Key, item.Key, item.Value, stop);
                    }, stop);
            }
            var plan = PlanFor(session);
            var missing = plan.Slots.Where(s => WornIn(session, s.Key)?.Template != s.Value.Gid
                                                && InBag(session, s.Value.Gid) == null)
                                    .ToList();
            long origin = session.State.MapId;
            long kamas = session.State.Kamas;

            // What is on sale, bought; the rest crafted.
            var buy = missing.Where(m => CheapestOffer(EquipmentHouse, m.Value.Gid, 1, Budget(session)) != null).ToList();
            if (buy.Count > 0) await AtCounterAsync(session, EquipmentHouse, () => BuyEachAsync(session, buy.Select(b => b.Value.Gid), stop), stop);
            var craft = missing.Where(m => InBag(session, m.Value.Gid) == null && RecipeManager.TryGetByResult(m.Value.Gid, out var r)
                                           && CostToBring(session, r) <= Budget(session))
                               .Take(CraftsPerErrand).ToList();
            if (craft.Count > 0) await CraftEachAsync(session, craft.Select(c => c.Value.Gid).ToList(), stop);

            await PutOnAsync(session, plan, stop);
            int listed = await SellAsync(session, plan, stop);

            if (session.State.MapId != origin && !session.State.IsInFight)
            {
                if (!await GoToAsync(session, origin, stop)) await GoToAsync(session, m => AreaOf(m) == _range, stop);
            }
            int worn = plan.Slots.Count(s => WornIn(session, s.Key)?.Template == s.Value.Gid);
            SimulatedPlayers.Journal($"{_name} (level {level}, {MyElement}): wears {worn} of the {plan.Slots.Count} planned pieces; " +
                                     $"{buy.Count} to buy, {craft.Count} to craft, {listed} lot(s) put on sale; " +
                                     $"kamas {kamas} -> {session.State.Kamas}.");
        }

        /// <summary>
        /// What it should wear: the plan of its level and element over what it can craft -- its
        /// trades reach the recipe -- and what is on sale within its means.
        /// </summary>
        private Outfitter.Plan PlanFor(GameSession session)
        {
            int level = session.State.CharacterLevel;
            var pool = new List<Outfitter.Piece>();
            foreach (var piece in Outfitter.Craftable.Value)
            {
                if (piece.Level > level || !RecipeManager.TryGetByResult(piece.Gid, out var recipe)) continue;
                if (session.State.JobLevel(recipe.JobId) >= recipe.ResultLevel) pool.Add(piece);
            }
            long budget = Budget(session);
            if (IsPlayerbotManaged)
            {
                // One shared snapshot per minute. Probe at most eight useful/affordable pieces per
                // slot instead of rescanning every offer and its sales history for every character.
                var candidates = MarketEquipmentCatalog().Where(c => c.Piece.Level <= level && c.CheapestLot <= budget)
                    .Select(c => (c.Piece, c.CheapestLot, Score: Outfitter.Score(c.Piece, MyElement)))
                    .Where(c => c.Score > 0)
                    .GroupBy(c => Outfitter.SlotsOf(c.Piece.Type)[0]);
                foreach (var slot in candidates)
                {
                    var selected = slot.OrderByDescending(c => c.Score).Take(4)
                        .Concat(slot.OrderByDescending(c => c.Score / Math.Sqrt(c.CheapestLot)).Take(4))
                        .DistinctBy(c => c.Piece.Gid);
                    foreach (var candidate in selected)
                        if (CheapestOffer(EquipmentHouse, candidate.Piece.Gid, 1, budget) != null)
                            pool.Add(candidate.Piece);
                }
            }
            else if (Marketplaces.TryGet(EquipmentHouse, out var house))
            {
                foreach (int type in Outfitter.WornTypes)
                    foreach (int gid in MarketplaceListings.ItemsOf(EquipmentHouse, type))
                        if (Outfitter.PieceOf(gid) is { } piece && piece.Level <= level
                            && CheapestOffer(EquipmentHouse, gid, 1, budget) != null)
                            pool.Add(piece);
            }
            // What it already has counts, whatever its roll.
            foreach (var item in Bag(session))
                if (Outfitter.PieceOf(item.Template) is { } piece && piece.Level <= level) pool.Add(piece);
            return Outfitter.Best(level, MyElement, pool);
        }

        private static IReadOnlyList<MarketPiece> MarketEquipmentCatalog()
        {
            lock (MarketCatalogGate)
            {
                var now = DateTime.UtcNow;
                if (_marketCatalogUntil > now) return _marketCatalog;
                _marketCatalog = MarketplaceListings.InHouse(EquipmentHouse)
                    .Where(l => l.Quantity == 1 && l.Price > 0 && l.ExpiresUtc > now)
                    .GroupBy(l => l.Gid)
                    .Select(g => (Piece: Outfitter.PieceOf(g.Key), Price: g.Min(l => l.Price)))
                    .Where(p => p.Piece != null)
                    .Select(p => new MarketPiece(p.Piece!, p.Price)).ToArray();
                _marketCatalogUntil = now.AddMinutes(1);
                return _marketCatalog;
            }
        }

        /// <summary>The legacy one-item budget, or a managed bot's remaining finite visit allowance.</summary>
        private long Budget(GameSession session) => IsPlayerbotManaged
            ? Math.Min(Math.Max(0, session.State.Kamas), Math.Max(0, _marketAllowance))
            : Math.Max(0, session.State.Kamas / 3);

        private void BeginMarketVisit(GameSession session)
        {
            ThrowIfAutonomousPartyPriority();
            if (!IsPlayerbotManaged) return;
            _marketAllowance = PlayerbotEconomyPolicy.Allowance(session.State.Kamas, PlayerbotOptions?.MarketBudgetPercent ?? 25);
            _marketPurchases = 0;
            _marketListings = 0;
            _ownMarketOffers = MarketplaceListings.OfSeller(_accountId)
                .Select(l => (l.Gid, l.Quantity, l.Price)).ToHashSet();
        }

        private bool ReserveMarketAction(GameSession session, long cost, bool listing = false)
        {
            ThrowIfAutonomousPartyPriority();
            if (!IsPlayerbotManaged) return true;
            int maximum = listing ? Math.Clamp(PlayerbotOptions?.MaxSalesPerVisit ?? 3, 0, 20) : 12;
            if (cost < 0 || cost > Budget(session) || (listing ? _marketListings : _marketPurchases) >= maximum)
                return false;
            if (!MarketTraffic.TryTake(DateTime.UtcNow, PlayerbotOptions?.MarketActionsPerMinute ?? 90)) return false;
            _marketAllowance -= cost;
            if (listing) _marketListings++; else _marketPurchases++;
            return true;
        }

        // ─── What it has ─────────────────────────────────────────────────────────────────────

        /// <summary>Its items, read off the server as a client reads its inventory.</summary>
        private static List<Equipment.Item> Items(GameSession session)
        {
            for (int tries = 0; tries < 3; tries++)
            {
                try { return session.State.EquipmentItems.Values.ToList(); }
                catch (InvalidOperationException) { }
            }
            return new List<Equipment.Item>();
        }

        private static IEnumerable<Equipment.Item> Bag(GameSession session)
            => Items(session).Where(i => i.Position == Equipment.Bag);

        private static Equipment.Item? InBag(GameSession session, int gid)
            => Bag(session).FirstOrDefault(i => i.Template == gid);

        private static Equipment.Item? WornIn(GameSession session, int slot)
            => Items(session).FirstOrDefault(i => i.Position == slot);

        private static int HowMany(GameSession session, int gid) => Bag(session).Where(i => i.Template == gid).Sum(i => i.Quantity);

        /// <summary>Move each planned piece from the bag to its slot.</summary>
        private async Task PutOnAsync(GameSession session, Outfitter.Plan plan, CancellationToken stop)
        {
            foreach (var (slot, piece) in plan.Slots)
            {
                ThrowIfAutonomousPartyPriority();
                if (WornIn(session, slot)?.Template == piece.Gid) continue;
                var item = InBag(session, piece.Gid);
                if (item == null) continue;
                await EquipAsync(item.Uid, slot);
                await Task.Delay(IsLobbyBot ? 120 : 400, stop);
            }
        }

        // ─── The marketplace ─────────────────────────────────────────────────────────────────

        /// <summary>A marketplace's counter on a map: its element and its skill's instance.</summary>
        private static (Interactives.Element Element, int Instance)? CounterOn(long map, int house)
        {
            foreach (var interactive in InteractiveRegistry.OnMap(map))
                foreach (var action in interactive.Actions)
                    if (action.Kind == InteractiveActionKind.Marketplace
                        && Marketplaces.TryGetByElement(interactive.Element.Id, out var h) && h.Id == house)
                        return (interactive.Element, action.SkillInstanceId);
            return null;
        }

        /// <summary>Visit the nearest marketplace counter and close the exchange after use.</summary>
        private async Task<bool> AtCounterAsync(GameSession session, int house, Func<Task> work, CancellationToken stop)
        {
            if (!await GoToAsync(session, m => CounterOn(m, house) != null, stop))
            {
                SimulatedPlayers.Journal($"{_name} found no way from {session.State.MapId} to a counter of marketplace {house}.");
                return false;
            }
            var counter = CounterOn(session.State.MapId, house);
            if (counter == null) return false;
            ThrowIfAutonomousPartyPriority();
            await WalkNextToAsync(session, counter.Value.Element.Cell, stop);
            ThrowIfAutonomousPartyPriority();
            await UseInteractiveAsync(counter.Value.Instance, counter.Value.Element.Id);
            try
            {
                for (int waited = 0; waited < 30 && session.State.Marketplace == null; waited++)
                {
                    ThrowIfAutonomousPartyPriority();
                    await Task.Delay(100, stop);
                }
                ThrowIfAutonomousPartyPriority();
                if (session.State.Marketplace == null) return false;
                await work();
                return true;
            }
            finally
            {
                await SendAsync(new Game.DialogLeaveRequest());
                await Task.Delay(300, stop);
            }
        }

        /// <summary>The cheapest offer of an item in lots of a size, within a price; null when there is none.</summary>
        private (int Offer, long Price)? CheapestOffer(int houseId, int gid, int lot, long most)
        {
            if (!Marketplaces.TryGet(houseId, out var house)) return null;
            int index = house.LotIndex(lot);
            if (index < 0) return null;
            (int, long)? best = null;
            foreach (var offer in MarketplaceListings.OffersOf(house, gid))
            {
                if (offer.Gone || index >= offer.Prices.Count) continue;
                long price = offer.Prices[index];
                if (price <= 0 || price > most) continue;
                if (IsPlayerbotManaged)
                {
                    if (_ownMarketOffers.Contains((gid, lot, price))) continue;
                    decimal quality = OfferQuality(gid, offer.Effects);
                    if (quality < 0.35m) continue;
                    long ceiling = PlayerbotEconomyPolicy.Multiply(ReferencePrice(gid), lot,
                        1.25m * Math.Clamp(quality, 0.5m, 1.5m));
                    if (price > ceiling) continue;
                }
                if (best == null || price < best.Value.Item2) best = (offer.Id, price);
            }
            return best;
        }

        /// <summary>Buy the cheapest single-item lot of each item.</summary>
        private async Task BuyEachAsync(GameSession session, IEnumerable<int> gids, CancellationToken stop)
        {
            foreach (int gid in gids)
            {
                var offer = CheapestOffer(EquipmentHouse, gid, 1, Budget(session));
                if (offer == null) continue;
                if (!ReserveMarketAction(session, offer.Value.Price)) break;
                await SendAsync(new Game.ExchangeBidHouseBuyRequest(checked((int)offer.Value.Offer), offer.Value.Price, 1));
                await Task.Delay(500, stop);
            }
        }

        /// <summary>
        /// So many of an item bought where it is sold, lot by lot, each lot the largest that does not
        /// go over what is wanted, or the smallest there is; what is still missing is returned.
        /// </summary>
        private async Task<int> BuyLotsAsync(GameSession session, int houseId, int gid, int wanted, CancellationToken stop = default)
        {
            if (!Marketplaces.TryGet(houseId, out var house)) return wanted;
            for (int bought = 0; wanted > 0 && bought < 10; bought++)
            {
                long most = Math.Max(0, Budget(session) / 4);
                var lots = house.Lots.OrderByDescending(l => l).ToList();
                (int Offer, long Price)? offer = null;
                int size = 0;
                foreach (int lot in lots.Where(l => l <= wanted).Concat(lots.Where(l => l > wanted).OrderBy(l => l)))
                {
                    offer = CheapestOffer(houseId, gid, lot, most);
                    if (offer != null) { size = lot; break; }
                }
                if (offer == null) break;
                if (!ReserveMarketAction(session, offer.Value.Price)) break;
                int had = HowMany(session, gid);
                await SendAsync(new Game.ExchangeBidHouseBuyRequest(checked((int)offer.Value.Offer), offer.Value.Price, size));
                await Task.Delay(500, stop);
                int got = HowMany(session, gid) - had;
                if (got <= 0) break;
                wanted -= got;
            }
            return Math.Max(0, wanted);
        }

        /// <summary>The marketplace that takes an item of this type, among the three of Astrub.</summary>
        private int HouseFor(int gid)
        {
            int type = Forgemagic.TemplateOf(gid)?.Type ?? -1;
            foreach (int id in new[] { ResourceHouse, ConsumableHouse, EquipmentHouse })
                if (Marketplaces.TryGet(id, out var house) && house.Accepts(type)) return id;
            return IsPlayerbotManaged ? Marketplaces.All.FirstOrDefault(h => h.Accepts(type))?.Id ?? 0 : 0;
        }

        // ─── Crafting ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// These pieces crafted: their ingredients bought where they are sold and brought when they
        /// are not, then each at a workshop of its recipe's skill.
        /// </summary>
        private async Task CraftEachAsync(GameSession session, List<int> gids, CancellationToken stop)
        {
            var recipes = gids.Select(g => RecipeManager.TryGetByResult(g, out var r) ? r : null)
                              .Where(r => r != null && (!IsPlayerbotManaged || session.State.JobLevel(r.JobId) >= r.ResultLevel))
                              .Cast<RecipeDefinition>().ToList();
            var needed = new Dictionary<int, int>();
            foreach (var recipe in recipes)
                foreach (var ingredient in recipe.Ingredients)
                    needed[ingredient.ItemId] = needed.GetValueOrDefault(ingredient.ItemId) + ingredient.Quantity;

            var missing = needed.ToDictionary(n => n.Key, n => Math.Max(0, n.Value - HowMany(session, n.Key)))
                                .Where(n => n.Value > 0).ToDictionary(n => n.Key, n => n.Value);
            foreach (var house in missing.Keys.GroupBy(HouseFor).Where(g => g.Key != 0))
            {
                await AtCounterAsync(session, house.Key, async () =>
                {
                    foreach (int gid in house) missing[gid] = await BuyLotsAsync(session, house.Key, gid, missing[gid], stop);
                }, stop);
            }
            // Legacy simulated players modelled unobserved gathering by materialising ingredients.
            // Playerbots only use resources actually gathered, looted or purchased through normal rules.
            if (!IsPlayerbotManaged) await BringAsync(session, missing.Where(m => m.Value > 0));

            foreach (var bySkill in recipes.GroupBy(r => r.SkillId))
            {
                await AtBenchAsync(session, bySkill.Key, async () =>
                {
                    foreach (var recipe in bySkill)
                    {
                        ThrowIfAutonomousPartyPriority();
                        if (recipe.Ingredients.Any(i => HowMany(session, i.ItemId) < i.Quantity))
                        {
                            SimulatedPlayers.Journal($"{_name} lacks the ingredients of {recipe.ResultId}.");
                            continue;
                        }
                        int had = HowMany(session, recipe.ResultId);
                        await SendAsync(new Game.ExchangeSetCraftRecipeRequest(recipe.ResultId));
                        await Task.Delay(400, stop);
                        ThrowIfAutonomousPartyPriority();
                        await SendAsync(new Game.ExchangeReadyRequest(true));
                        await Task.Delay(900, stop);
                        if (HowMany(session, recipe.ResultId) <= had)
                            SimulatedPlayers.Journal($"{_name} could not craft {recipe.ResultId} (recipe level {recipe.ResultLevel}, " +
                                                     $"job {recipe.JobId} at {session.State.JobLevel(recipe.JobId)}).");
                    }
                }, stop);
            }
        }

        /// <summary>What the ingredients of a recipe it lacks would cost it to bring, at their own price.</summary>
        private static long CostToBring(GameSession session, RecipeDefinition recipe)
            => recipe.Ingredients.Sum(i => Math.Max(0, i.Quantity - HowMany(session, i.ItemId)) * Outfitter.BasePrice(i.ItemId));

        /// <summary>
        /// What nobody sells, brought into the bag: the resources it gathered and looted while
        /// nobody was looking. It pays for them what they are worth, so they are not free.
        /// </summary>
        private async Task BringAsync(GameSession session, IEnumerable<KeyValuePair<int, int>> items)
        {
            if (IsPlayerbotManaged) return;
            var stream = session.Stream;
            if (stream == null) return;
            using (SessionContext.Push(session))
            {
                foreach (var (gid, quantity) in items)
                {
                    if (!await Equipment.GiveAsync(session, gid, quantity)) continue;
                    session.State.Kamas = Math.Max(0, session.State.Kamas - Outfitter.BasePrice(gid) * quantity);
                }
                await session.SendAsync(new Jondo.Unity.Protocol.Game.KamasUpdateEvent(session.State.Kamas));
                DatabaseManager.SaveCurrentCharacter();
            }
        }

        /// <summary>A workshop's bench of a skill on a map: its element and its skill's instance.</summary>
        private static (Interactives.Element Element, int Instance)? BenchOn(long map, int skill)
        {
            foreach (var interactive in InteractiveRegistry.OnMap(map))
                foreach (var action in interactive.Actions)
                    if (action.Kind == InteractiveActionKind.Workshop && action.SkillId == skill)
                        return (interactive.Element, action.SkillInstanceId);
            return null;
        }

        /// <summary>Visit the nearest bench for a skill and close the exchange after use.</summary>
        private async Task<bool> AtBenchAsync(GameSession session, int skill, Func<Task> work, CancellationToken stop)
        {
            if (!await GoToAsync(session, m => BenchOn(m, skill) != null, stop))
            {
                SimulatedPlayers.Journal($"{_name} found no way from {session.State.MapId} to a bench of skill {skill}.");
                return false;
            }
            var bench = BenchOn(session.State.MapId, skill);
            if (bench == null) return false;
            ThrowIfAutonomousPartyPriority();
            await WalkNextToAsync(session, bench.Value.Element.Cell, stop);
            ThrowIfAutonomousPartyPriority();
            await UseInteractiveAsync(bench.Value.Instance, bench.Value.Element.Id);
            try
            {
                for (int waited = 0; waited < 30 && session.State.Workshop == null; waited++)
                {
                    ThrowIfAutonomousPartyPriority();
                    await Task.Delay(100, stop);
                }
                ThrowIfAutonomousPartyPriority();
                if (session.State.Workshop == null) return false;
                await work();
                return true;
            }
            finally
            {
                await SendAsync(new Game.DialogLeaveRequest());
                await Task.Delay(300, stop);
            }
        }

        // ─── Selling ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// What an item is worth to it, a unit: what it sells for here, or what its ingredients are
        /// worth and a little more, or the price of its template; ten kamas a level at the least.
        /// </summary>
        internal static long ValueOf(int gid, int depth = 0)
        {
            long average = MarketplaceListings.AveragePrice(gid);
            if (average > 0) return average;
            int level = Forgemagic.TemplateOf(gid)?.Level ?? 1;
            long floor = Math.Max(1, 10L * level);
            if (depth < 2 && RecipeManager.TryGetByResult(gid, out var recipe))
                return Math.Max(floor, recipe.Ingredients.Sum(i => ValueOf(i.ItemId, depth + 1) * i.Quantity) * 11 / 10);
            return Math.Max(depth == 0 ? floor : 1, 2 * Outfitter.BasePrice(gid));
        }

        /// <summary>
        /// What it no longer wears, and the resources it has ten or more of, put on sale: at the
        /// equipment counter the one, at the resources counter the other.
        /// </summary>
        private async Task<int> SellAsync(GameSession session, Outfitter.Plan plan, CancellationToken stop)
        {
            if (IsPlayerbotManaged)
            {
                // A managed bot sells nothing with the economy off, and never its starter outfit:
                // the tags are read again here, and if they cannot be read nothing is listed.
                if (PlayerbotOptions?.EnableEconomy != true) return 0;
                try { _starterItemUids = PlayerbotStarterKit.Read(_characterId).Tagged; }
                catch (Exception ex) when (ex is not OperationCanceledException) { return 0; }
            }
            int before = MarketplaceListings.OfAccount(EquipmentHouse, _accountId).Count
                         + MarketplaceListings.OfAccount(ResourceHouse, _accountId).Count;
            var planned = plan.Slots.Values.Select(p => p.Gid).ToHashSet();
            int maximum = IsPlayerbotManaged ? Math.Clamp(PlayerbotOptions?.MaxSalesPerVisit ?? 3, 0, 20) : SalesPerErrand;
            IReadOnlyDictionary<int, int> questReserves = new Dictionary<int, int>();
            if (IsPlayerbotManaged)
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session)) questReserves = QuestReservedItems();
            int QuestReserve(int gid) => questReserves.GetValueOrDefault(gid);
            var gear = Bag(session).Where(i => !IsPlayerbotManaged || !_starterItemUids.Contains(i.Uid))
                .Where(i => Outfitter.SlotsOf(Forgemagic.TemplateOf(i.Template)?.Type ?? -1).Count > 0
                                               && !planned.Contains(i.Template)
                                               && (!IsPlayerbotManaged || (Forgemagic.TemplateOf(i.Template)?.Level ?? 0) <= session.State.CharacterLevel)
                                               && i.Quantity > QuestReserve(i.Template))
                                   .Take(maximum).Select(i => (i.Uid, i.Template, Lot: 1)).ToList();
            if (gear.Count > 0) await AtCounterAsync(session, EquipmentHouse, () => ListAsync(session, EquipmentHouse, gear, stop), stop);

            var resources = new List<(long Uid, int Template, int Lot)>();
            if (Marketplaces.TryGet(ResourceHouse, out var house))
            {
                foreach (var stack in Bag(session).Where(i => i.Quantity >= 10
                                                             && house.Accepts(Forgemagic.TemplateOf(i.Template)?.Type ?? -1)))
                {
                    if (resources.Count + gear.Count >= maximum) break;
                    int reserve = IsPlayerbotManaged ? Math.Max(30, QuestReserve(stack.Template)) : 0;
                    int lot = IsPlayerbotManaged ? PlayerbotEconomyPolicy.SaleLot(stack.Quantity, reserve, house.Lots) : 10;
                    if (lot > 0) resources.Add((stack.Uid, stack.Template, lot));
                }
            }
            if (resources.Count > 0) await AtCounterAsync(session, ResourceHouse, () => ListAsync(session, ResourceHouse, resources, stop), stop);
            return MarketplaceListings.OfAccount(EquipmentHouse, _accountId).Count
                   + MarketplaceListings.OfAccount(ResourceHouse, _accountId).Count - before;
        }

        /// <summary>The marketplace to selling, and these lots on sale at what they are worth.</summary>
        private async Task ListAsync(GameSession session, int houseId, List<(long Uid, int Template, int Lot)> lots, CancellationToken stop)
        {
            if (!Marketplaces.TryGet(houseId, out var house)) return;
            ThrowIfAutonomousPartyPriority();
            await SendAsync(new Game.NpcGenericActionRequest(MarketplaceProtocol.SellAction, 0, (int)MarketplaceProtocol.NoNpc));
            await Task.Delay(500, stop);
            foreach (var (uid, template, lot) in lots)
            {
                if (house.MaxListings > 0 && MarketplaceListings.OfAccount(houseId, _accountId).Count >= house.MaxListings) break;
                long price = IsPlayerbotManaged
                    ? PlayerbotEconomyPolicy.Multiply(ReferencePrice(template), lot,
                        (0.94m + (_number % 13) / 100m) * Math.Clamp(OfferQuality(template,
                            Items(session).FirstOrDefault(i => i.Uid == uid)?.Effects ?? new List<Equipment.ItemEffect>()), 0.5m, 1.5m))
                    : ValueOf(template) * lot;
                long tax = house.Tax(price);
                if (tax > session.State.Kamas) continue;
                if (IsPlayerbotManaged)
                {
                    // Travel can advance or start a quest after the initial sale plan. Refresh
                    // its reserved stock under the session turn, then release before sending.
                    bool stillSurplus;
                    using (await session.EnterTurnAsync())
                    using (SessionContext.Push(session))
                    {
                        var item = Equipment.ByUid(session, uid);
                        int reserve = Math.Max(houseId == ResourceHouse ? 30 : 0, QuestReserveFor(template));
                        stillSurplus = item != null && item.Position == Equipment.Bag
                            && item.Template == template && item.Quantity >= lot && item.Quantity - lot >= reserve;
                    }
                    if (!stillSurplus) continue;
                }
                if (!ReserveMarketAction(session, tax, listing: true)) break;
                await SendAsync(new Game.ExchangeObjectMovePricedRequest(price, checked((int)uid), lot));
                await Task.Delay(400, stop);
            }
        }

        private decimal OfferQuality(int gid, IReadOnlyList<Equipment.ItemEffect> effects)
        {
            var piece = Outfitter.PieceOf(gid);
            if (piece == null) return 1m;
            double normal = Outfitter.Score(piece, MyElement);
            if (normal <= 0) return 1m;
            double actual = effects.Sum(e => Outfitter.Worth(e.Effect, e.Sheet, MyElement));
            return (decimal)Math.Clamp(actual / normal, 0d, 3d);
        }

        /// <summary>Cached independent references plus robust human sales; no bot wash trade can teach the planner a price.</summary>
        private static long ReferencePrice(int gid)
        {
            var now = DateTime.UtcNow;
            if (MarketReferences.TryGetValue(gid, out var cached) && cached.Until > now) return cached.Price;
            long independent = MarketplaceEvents.WithReference(gid, 0);
            if (independent <= 0)
                independent = Math.Max(10L * (Forgemagic.TemplateOf(gid)?.Level ?? 1), PlayerbotEconomyPolicy.Multiply(Outfitter.BasePrice(gid), 2));
            var sales = new List<PlayerbotEconomyPolicy.Sale>();
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT s.Price, s.Quantity, s.SellerAccountId, b.AccountId " +
                    "FROM MarketplaceSales s JOIN Characters b ON b.Id=s.BuyerCharacterId " +
                    "WHERE s.Gid=$gid AND s.SoldAt >= $since AND s.Quantity>0 AND s.Price>0 " +
                    "ORDER BY s.Id DESC LIMIT 501;";
                command.Parameters.AddWithValue("$gid", gid);
                command.Parameters.AddWithValue("$since", new DateTimeOffset(now.AddDays(-14)).ToUnixTimeSeconds());
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    long seller = reader.GetInt64(2), buyer = reader.GetInt64(3);
                    if (IsEconomicActor(seller) || IsEconomicActor(buyer)) continue;
                    sales.Add(new(reader.GetInt64(0) / reader.GetInt64(1), seller, buyer));
                }
            }
            catch (SqliteException) { /* A fresh world has no marketplace history yet. */ }
            long price = PlayerbotEconomyPolicy.Reference(sales, independent);
            if (MarketReferences.Count >= 4096) MarketReferences.Clear();
            MarketReferences[gid] = (now.AddMinutes(10), price);
            return price;
        }

        private static bool IsEconomicActor(long account)
        {
            if (SimulatedPlayers.IsSimulated(account)) return true;
            if (EconomicActors.TryGetValue(account, out bool cached)) return cached;
            string login = DatabaseManager.GetAccountById(account)?.Login ?? "";
            bool automated = login.StartsWith("jondobot-", StringComparison.OrdinalIgnoreCase)
                || login.StartsWith("economy_", StringComparison.OrdinalIgnoreCase);
            if (EconomicActors.Count >= 16384) EconomicActors.Clear();
            EconomicActors[account] = automated;
            return automated;
        }
    }
}
