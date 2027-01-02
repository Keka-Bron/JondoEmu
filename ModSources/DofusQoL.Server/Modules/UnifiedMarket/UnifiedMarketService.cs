using DofusQoL.Core;
using DofusQoL.Modules.MultiHeroInventory;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.UnifiedMarket;

internal sealed class UnifiedMarketService
{
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(5);

    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly LockRepository _locks;
    private readonly Action<string> _log;

    public UnifiedMarketService(QoLSettings settings, ServerBridge bridge, LockRepository locks, Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _locks = locks;
        _log = log;
    }

    public ServerModControlResponse GetCatalog(long accountId, int houseIdFilter = 0, List<int>? typeIdsFilter = null)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (!master.IsInWorld)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

            long acct = _bridge.AccountOf(master);
            var members = _bridge.GetTeamMembers(master);
            var memberDtos = members.Select(m => new
            {
                characterId = m.Session.CharacterId,
                name = m.Session.State.CharacterName ?? "",
                level = m.Session.State.CharacterLevel,
                isMaster = m.IsMaster,
                inFight = m.Session.State.IsInFight,
                kamas = m.Session.State.Kamas,
                podsCarried = _bridge.Carried(m.Session.State),
                podsCapacity = _bridge.Capacity(m.Session.State)
            }).ToArray();

            var myByHouse = MarketplaceListings.OfSeller(acct)
                .GroupBy(l => l.House)
                .ToDictionary(g => g.Key, g => g.Count());

            HashSet<int>? allowedTypes = typeIdsFilter is { Count: > 0 }
                ? new HashSet<int>(typeIdsFilter)
                : null;

            var houseDtos = new List<object>();
            var itemDtos = new List<object>();
            var selectedAvailableTypes = new Dictionary<int, int>();

            foreach (var house in Marketplaces.All.OrderBy(h => h.Id))
            {
                myByHouse.TryGetValue(house.Id, out int myCount);

                var houseTypeCounts = new Dictionary<int, int>();
                var listings = MarketplaceListings.InHouse(house.Id);
                bool includeHouse = houseIdFilter <= 0 || house.Id == houseIdFilter;

                foreach (var grp in listings.GroupBy(l => l.Gid))
                {
                    int gid = grp.Key;
                    long minPrice = long.MaxValue;
                    int minLot = int.MaxValue;
                    int lotCount = 0;

                    foreach (var l in grp)
                    {
                        lotCount++;
                        if (l.Price < minPrice) minPrice = l.Price;
                        if (l.Quantity < minLot) minLot = l.Quantity;
                    }

                    if (lotCount == 0) continue;

                    int typeId = _bridge.ItemTemplateType(gid);
                    if (typeId > 0)
                    {
                        houseTypeCounts.TryGetValue(typeId, out int cur);
                        houseTypeCounts[typeId] = cur + 1;
                    }

                    if (!includeHouse) continue;

                    if (typeId > 0)
                    {
                        selectedAvailableTypes.TryGetValue(typeId, out int selCur);
                        selectedAvailableTypes[typeId] = selCur + 1;
                    }

                    if (allowedTypes != null && !allowedTypes.Contains(typeId))
                        continue;

                    itemDtos.Add(new
                    {
                        houseId = house.Id,
                        gid,
                        typeId,
                        isWeapon = _bridge.IsWeaponType(typeId),
                        level = _bridge.ItemLevel(gid),
                        minPrice = minPrice == long.MaxValue ? 0 : minPrice,
                        avgPrice = _bridge.ReferenceOrAveragePrice(gid),
                        lotCount,
                        minLot = minLot == int.MaxValue ? 1 : minLot
                    });
                }

                var houseAvailable = houseTypeCounts
                    .OrderBy(kv => kv.Key)
                    .Select(kv => new
                    {
                        typeId = kv.Key,
                        count = kv.Value,
                        isWeapon = _bridge.IsWeaponType(kv.Key)
                    })
                    .ToArray();

                houseDtos.Add(new
                {
                    id = house.Id,
                    name = house.Name,
                    lots = house.Lots,
                    taxPercentage = house.TaxPercentage,
                    taxModPercentage = house.TaxModificationPercentage,
                    maxListings = house.MaxListings,
                    myListingCount = myCount,
                    availableTypes = houseAvailable
                });
            }

            var topAvailable = selectedAvailableTypes
                .OrderBy(kv => kv.Key)
                .Select(kv => new
                {
                    typeId = kv.Key,
                    count = kv.Value,
                    isWeapon = _bridge.IsWeaponType(kv.Key)
                })
                .ToArray();

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                dynamicEconomyActive = _bridge.HasReferencePriceHooks(),
                bankKamas = Bank.KamasOf(acct),
                leaderKamas = master.State.Kamas,
                members = memberDtos,
                houses = houseDtos,
                availableTypes = topAvailable,
                items = itemDtos
            });
        }
    }

    public async Task<ServerModControlResponse> GetOffersAsync(long accountId, int houseId, int gid)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (houseId <= 0 || gid <= 0 || !Marketplaces.TryGet(houseId, out var house))
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        await MarketplaceHandler.SweepExpiredAsync();

        var offers = MarketplaceListings.OffersOf(house, gid);
        var lowest = MarketplaceListings.LowestPrices(house, gid);
        long avgPrice = _bridge.ReferenceOrAveragePrice(gid);

        var offerDtos = offers.Select(o => new
        {
            offerId = o.Id,
            prices = o.Prices,
            effects = MapEffectsDto(o.Effects)
        }).ToArray();

        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            houseId = house.Id,
            gid,
            lots = house.Lots,
            avgPrice,
            lowestPrices = lowest,
            offers = offerDtos
        });
    }

    public async Task<ServerModControlResponse> BuyOfferAsync(
        long accountId, long buyerCharId, int houseId, int offerId, int lot, long expectedPrice)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (buyerCharId <= 0 || houseId <= 0 || offerId <= 0 || lot <= 0 || expectedPrice <= 0
            || !Marketplaces.TryGet(houseId, out var house) || house.LotIndex(lot) < 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var buyer = members.FirstOrDefault(m => m.Session.CharacterId == buyerCharId);
            if (buyer.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (buyer.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            if (buyer.Session.State.Kamas < expectedPrice)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_kamas");

            await MarketplaceHandler.SweepExpiredAsync();

            var bought = MarketplaceListings.Buy(house, offerId, lot, expectedPrice, buyer.Session.CharacterId, DateTime.UtcNow, out _);
            if (bought == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.sold_out");

            var (listing, offer) = bought.Value;

            int unitWeight = _bridge.ItemWeight(listing.Gid);
            long neededPods = (long)unitWeight * listing.Quantity;
            long freePods = Math.Max(0, _bridge.Capacity(buyer.Session.State) - _bridge.Carried(buyer.Session.State));
            if (unitWeight > 0 && neededPods > freePods)
            {
                MarketplaceListings.Restore(listing, buyer.Session.CharacterId);
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, neededPods);
            }

            if (buyer.Session.State.Kamas < listing.Price)
            {
                MarketplaceListings.Restore(listing, buyer.Session.CharacterId);
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_kamas");
            }

            buyer.Session.State.Kamas -= listing.Price;
            _bridge.SaveCharacter(buyer.Session);

            string effectsToGive = _bridge.ResolvePurchasedEffects(listing);
            var received = _bridge.ReceiveStack(buyer.Session, listing.Gid, listing.Quantity, effectsToGive);
            if (received == null)
            {
                buyer.Session.State.Kamas += listing.Price;
                _bridge.SaveCharacter(buyer.Session);
                MarketplaceListings.Restore(listing, buyer.Session.CharacterId);
                return QoLProtocol.ErrorReply(500, "dofus_qol.market.error.buy_failed");
            }

            await Bank.AddKamasAsync(listing.SellerAccountId, listing.Price);
            await _bridge.NotifyMarketOfferChangedAsync(house, offer, added: false);
            await _bridge.NotifyKamasAsync(buyer.Session);
            await _bridge.NotifyPacketAsync(buyer.Session, received.Value.Opcode, received.Value.Body);
            await _bridge.NotifyPodsAsync(buyer.Session);
            await _bridge.NotifyMarketSellerPaidAsync(listing);
            _bridge.NotifyMarketBought(listing, buyer.Session.CharacterId);

            return QoLProtocol.OkMessage("dofus_qol.market.buy_success", listing.Quantity, listing.Price);
        }
    }

    public async Task<ServerModControlResponse> GetSellableItemsAsync(long accountId, long characterId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        await MarketplaceHandler.SweepExpiredAsync();

        using (turn)
        {
            long acct = _bridge.AccountOf(master);
            var members = _bridge.GetTeamMembers(master);
            var target = characterId > 0
                ? members.FirstOrDefault(m => m.Session.CharacterId == characterId)
                : members[0];
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            var lockedSet = _locks.GetLockedUids(accountId, target.Session.CharacterId);
            var rawItems = _bridge.AsSession(target.Session, () =>
                Equipment.All
                    .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                    .OrderBy(i => i.Uid)
                    .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                    .ToList());

            var myCountsByHouse = MarketplaceListings.OfSeller(acct)
                .GroupBy(l => l.House)
                .ToDictionary(g => g.Key, g => g.Count());

            var dtos = new List<object>();
            foreach (var it in rawItems)
            {
                if (lockedSet.Contains(it.Uid)) continue;
                if (_bridge.BlocksTransfer(it.Effects)) continue;

                var house = _bridge.FindHouseForItem(it.Template);
                if (house == null) continue;
                int level = _bridge.ItemLevel(it.Template);
                if (house.MaxItemLevel > 0 && level > house.MaxItemLevel) continue;

                var lowest = MarketplaceListings.LowestPrices(house, it.Template);
                long avg = _bridge.ReferenceOrAveragePrice(it.Template);
                var suggested = BuildSuggestedPrices(house, lowest, avg);
                myCountsByHouse.TryGetValue(house.Id, out int myCount);

                dtos.Add(new
                {
                    uid = it.Uid,
                    gid = it.Template,
                    quantity = it.Quantity,
                    level,
                    unitWeight = _bridge.ItemWeight(it.Template),
                    itemStacks = _bridge.ItemStacks(it.Template),
                    houseId = house.Id,
                    lots = house.Lots,
                    taxPercentage = house.TaxPercentage,
                    maxListings = house.MaxListings,
                    myListingCount = myCount,
                    avgPrice = avg,
                    lowestPrices = lowest,
                    suggestedPrices = suggested,
                    effects = MapEffectsDto(it.Effects)
                });
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                characterId = target.Session.CharacterId,
                leaderKamas = master.State.Kamas,
                items = dtos
            });
        }
    }

    public async Task<ServerModControlResponse> SellItemAsync(
        long accountId, long ownerCharId, long objectUid, int lot, long price)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (ownerCharId <= 0 || objectUid <= 0 || lot <= 0 || price <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var owner = members.FirstOrDefault(m => m.Session.CharacterId == ownerCharId);
            if (owner.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (master.State.IsInFight || owner.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var snapshot = _bridge.AsSession(owner.Session, () =>
            {
                var found = Equipment.ByUid(objectUid);
                return found == null
                    ? (Found: false, Gid: 0, Position: 0, Quantity: 0, Effects: Array.Empty<Equipment.ItemEffect>())
                    : (Found: true, Gid: found.Template, Position: found.Position, Quantity: found.Quantity, Effects: found.Effects.ToArray());
            });

            if (!snapshot.Found || _bridge.IsInvisible(snapshot.Gid) || snapshot.Quantity < lot)
                return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

            if (snapshot.Position != Equipment.Bag)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equipped_item");

            if (_locks.IsLocked(accountId, ownerCharId, objectUid))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.item_locked");

            if (_bridge.BlocksTransfer(snapshot.Effects))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.character_bound");

            var house = _bridge.FindHouseForItem(snapshot.Gid);
            if (house == null)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            if (house.LotIndex(lot) < 0 || (lot > 1 && !_bridge.ItemStacks(snapshot.Gid)))
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.invalid_lot");

            if (house.MaxItemLevel > 0 && _bridge.ItemLevel(snapshot.Gid) > house.MaxItemLevel)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            long acct = _bridge.AccountOf(master);
            if (house.MaxListings > 0 && MarketplaceListings.OfAccount(house.Id, acct).Count >= house.MaxListings)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.max_listings");

            long tax = house.Tax(price);
            if (master.State.Kamas < tax)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_tax", tax);

            var given = _bridge.GiveStack(owner.Session, objectUid, lot);
            if (given == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.sell_failed");

            int typeId = _bridge.ItemTemplateType(given.Value.Gid);
            var added = MarketplaceListings.Add(house, master.CharacterId, acct, given.Value.Gid, typeId, lot, given.Value.Effects, price, DateTime.UtcNow);
            if (added == null)
            {
                _bridge.ReceiveStack(owner.Session, given.Value.Gid, lot, given.Value.Effects);
                return QoLProtocol.ErrorReply(500, "dofus_qol.market.error.sell_failed");
            }

            master.State.Kamas -= tax;
            _bridge.SaveCharacter(master);

            await _bridge.NotifyKamasAsync(master);
            await _bridge.NotifyPacketAsync(owner.Session, given.Value.Opcode, given.Value.Body);
            await _bridge.NotifyPodsAsync(owner.Session);
            await _bridge.NotifyMarketOfferChangedAsync(house, added.Value.Offer, added.Value.NewOffer);
            _bridge.NotifyMarketAdded(added.Value.Listing);

            return QoLProtocol.OkMessage("dofus_qol.market.sell_success", lot, price, tax);
        }
    }

    internal static List<(int LotSize, long Price)> PlanStackLots(
        IReadOnlyList<int> houseLots,
        IReadOnlyList<long> lowestPrices,
        long avgUnitPrice,
        int totalQty,
        bool itemStacks,
        int remainingSlots,
        int selectedLot,
        long manualPrice)
    {
        var planned = new List<(int LotSize, long Price)>();
        if (totalQty <= 0 || remainingSlots <= 0 || houseLots.Count == 0)
            return planned;

        IEnumerable<int> candidateSizes = itemStacks
            ? houseLots.Where(l => l > 0).Distinct().OrderByDescending(l => l)
            : (houseLots.Contains(1) ? [1] : Array.Empty<int>());

        int remainingQty = totalQty;
        int slotsLeft = remainingSlots;

        foreach (int lotSize in candidateSizes)
        {
            if (remainingQty < lotSize || slotsLeft <= 0)
                continue;

            int idx = -1;
            for (int i = 0; i < houseLots.Count; i++)
            {
                if (houseLots[i] == lotSize)
                {
                    idx = i;
                    break;
                }
            }

            long price = 0;
            if (manualPrice > 0 && selectedLot > 0 && lotSize == selectedLot)
            {
                price = manualPrice;
            }
            else
            {
                long low = (idx >= 0 && idx < lowestPrices.Count) ? lowestPrices[idx] : 0;
                if (low > 1) price = low - 1;
                else if (low == 1) price = 1;
                else if (avgUnitPrice > 0) price = Math.Max(1L, avgUnitPrice * lotSize);

                if (price <= 0 && manualPrice > 0 && selectedLot > 0)
                    price = Math.Max(1L, (long)Math.Round((double)manualPrice * lotSize / selectedLot, MidpointRounding.AwayFromZero));
            }

            if (price <= 0)
                continue;

            while (remainingQty >= lotSize && slotsLeft > 0)
            {
                planned.Add((lotSize, price));
                remainingQty -= lotSize;
                slotsLeft--;
            }
        }

        return planned;
    }

    public async Task<ServerModControlResponse> SellStackAllAsync(
        long accountId, long ownerCharId, long objectUid, int selectedLot, long manualPrice)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (ownerCharId <= 0 || objectUid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        await MarketplaceHandler.SweepExpiredAsync();

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var owner = members.FirstOrDefault(m => m.Session.CharacterId == ownerCharId);
            if (owner.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (master.State.IsInFight || owner.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var snapshot = _bridge.AsSession(owner.Session, () =>
            {
                var found = Equipment.ByUid(objectUid);
                return found == null
                    ? (Found: false, Gid: 0, Position: 0, Quantity: 0, Effects: Array.Empty<Equipment.ItemEffect>())
                    : (Found: true, Gid: found.Template, Position: found.Position, Quantity: found.Quantity, Effects: found.Effects.ToArray());
            });

            if (!snapshot.Found || _bridge.IsInvisible(snapshot.Gid) || snapshot.Quantity <= 0)
                return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

            if (snapshot.Position != Equipment.Bag)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equipped_item");

            if (_locks.IsLocked(accountId, ownerCharId, objectUid))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.item_locked");

            if (_bridge.BlocksTransfer(snapshot.Effects))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.character_bound");

            var house = _bridge.FindHouseForItem(snapshot.Gid);
            if (house == null)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            if (house.MaxItemLevel > 0 && _bridge.ItemLevel(snapshot.Gid) > house.MaxItemLevel)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            long acct = _bridge.AccountOf(master);
            int remainingSlots = house.MaxListings > 0
                ? Math.Max(0, house.MaxListings - MarketplaceListings.OfAccount(house.Id, acct).Count)
                : int.MaxValue;
            if (remainingSlots <= 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.max_listings");

            var lowest = MarketplaceListings.LowestPrices(house, snapshot.Gid);
            long avg = _bridge.ReferenceOrAveragePrice(snapshot.Gid);
            bool itemStacks = _bridge.ItemStacks(snapshot.Gid);

            var planned = PlanStackLots(house.Lots, lowest, avg, snapshot.Quantity, itemStacks, remainingSlots, selectedLot, manualPrice);
            if (planned.Count == 0)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.sell_all_no_price");

            long totalTax = planned.Sum(p => house.Tax(p.Price));
            if (master.State.Kamas < totalTax)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_tax", totalTax);

            int typeId = _bridge.ItemTemplateType(snapshot.Gid);
            int publishedLots = 0;
            int publishedUnits = 0;
            long totalRevenue = 0;
            long totalTaxPaid = 0;

            foreach (var (lotSize, lotPrice) in planned)
            {
                long tax = house.Tax(lotPrice);
                if (master.State.Kamas < tax) break;

                var given = _bridge.GiveStack(owner.Session, objectUid, lotSize);
                if (given == null) break;

                var added = MarketplaceListings.Add(house, master.CharacterId, acct, given.Value.Gid, typeId, lotSize, given.Value.Effects, lotPrice, DateTime.UtcNow);
                if (added == null)
                {
                    _bridge.ReceiveStack(owner.Session, given.Value.Gid, lotSize, given.Value.Effects);
                    break;
                }

                master.State.Kamas -= tax;
                publishedLots++;
                publishedUnits += lotSize;
                totalRevenue += lotPrice;
                totalTaxPaid += tax;

                await _bridge.NotifyPacketAsync(owner.Session, given.Value.Opcode, given.Value.Body);
                await _bridge.NotifyMarketOfferChangedAsync(house, added.Value.Offer, added.Value.NewOffer);
                _bridge.NotifyMarketAdded(added.Value.Listing);
            }

            if (publishedLots == 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.sell_failed");

            _bridge.SaveCharacter(master);
            await _bridge.NotifyKamasAsync(master);
            await _bridge.NotifyPodsAsync(owner.Session);

            int leftoverQty = Math.Max(0, snapshot.Quantity - publishedUnits);
            return leftoverQty > 0
                ? QoLProtocol.OkMessage("dofus_qol.market.sell_all_partial_success", publishedLots, publishedUnits, totalRevenue, totalTaxPaid, leftoverQty)
                : QoLProtocol.OkMessage("dofus_qol.market.sell_all_success", publishedLots, publishedUnits, totalRevenue, totalTaxPaid);
        }
    }

    public async Task<ServerModControlResponse> GetMyListingsAsync(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        await MarketplaceHandler.SweepExpiredAsync();

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            long acct = _bridge.AccountOf(master);
            var now = DateTime.UtcNow;
            var listings = MarketplaceListings.OfSeller(acct)
                .OrderByDescending(l => l.Id)
                .Select(l =>
                {
                    Marketplaces.TryGet(l.House, out var house);
                    long lowestForLot = 0;
                    if (house != null)
                    {
                        var lowest = MarketplaceListings.LowestPrices(house, l.Gid);
                        int idx = house.LotIndex(l.Quantity);
                        if (idx >= 0 && idx < lowest.Count)
                            lowestForLot = lowest[idx];
                    }

                    return new
                    {
                        id = l.Id,
                        houseId = l.House,
                        gid = l.Gid,
                        quantity = l.Quantity,
                        price = l.Price,
                        hoursLeft = Math.Max(0, (long)Math.Ceiling((l.ExpiresUtc - now).TotalHours)),
                        taxModPercentage = house?.TaxModificationPercentage ?? 1f,
                        lowestForLot,
                        effects = MapEffectsDto(Equipment.ParseEffects(l.Effects))
                    };
                })
                .ToArray();

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                bankKamas = Bank.KamasOf(acct),
                leaderKamas = master.State.Kamas,
                listings
            });
        }
    }

    public async Task<ServerModControlResponse> ModifyListingPriceAsync(long accountId, int listingId, long newPrice)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (listingId <= 0 || newPrice <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (master.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long acct = _bridge.AccountOf(master);
            var listing = MarketplaceListings.Find(listingId);
            if (listing == null || listing.SellerAccountId != acct || !Marketplaces.TryGet(listing.House, out var house))
                return QoLProtocol.ErrorReply(404, "dofus_qol.market.error.listing_not_found");

            if (listing.Price == newPrice)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.same_price");

            long tax = house.ModificationTax(listing.Price, newPrice);
            if (master.State.Kamas < tax)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_tax", tax);

            var changed = MarketplaceListings.ChangePrice(house, acct, listingId, newPrice);
            if (changed == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.market.error.listing_not_found");

            var (before, after, offer) = changed.Value;
            master.State.Kamas -= tax;
            _bridge.SaveCharacter(master);

            await _bridge.NotifyKamasAsync(master);
            await _bridge.NotifyMarketOfferChangedAsync(house, offer, added: false);
            _bridge.NotifyMarketPriceChanged(after, before.Price);

            return QoLProtocol.OkMessage("dofus_qol.market.reprice_success", newPrice, tax);
        }
    }

    public async Task<ServerModControlResponse> WithdrawListingAsync(long accountId, int listingId, long targetCharId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (listingId <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = targetCharId > 0
                ? members.FirstOrDefault(m => m.Session.CharacterId == targetCharId)
                : members[0];
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (target.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long acct = _bridge.AccountOf(master);
            var existing = MarketplaceListings.Find(listingId);
            if (existing == null || existing.SellerAccountId != acct || !Marketplaces.TryGet(existing.House, out var house))
                return QoLProtocol.ErrorReply(404, "dofus_qol.market.error.listing_not_found");

            int unitWeight = _bridge.ItemWeight(existing.Gid);
            long neededPods = (long)unitWeight * existing.Quantity;
            long freePods = Math.Max(0, _bridge.Capacity(target.Session.State) - _bridge.Carried(target.Session.State));
            if (unitWeight > 0 && neededPods > freePods)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, neededPods);

            var withdrawn = MarketplaceListings.Withdraw(house, acct, listingId);
            if (withdrawn == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.market.error.listing_not_found");

            var (listing, offer) = withdrawn.Value;
            var received = _bridge.ReceiveStack(target.Session, listing.Gid, listing.Quantity, listing.Effects);
            if (received == null)
            {
                await Bank.AddItemAsync(acct, listing.Gid, listing.Quantity, listing.Effects);
            }
            else
            {
                await _bridge.NotifyPacketAsync(target.Session, received.Value.Opcode, received.Value.Body);
                await _bridge.NotifyPodsAsync(target.Session);
            }

            await _bridge.NotifyMarketOfferChangedAsync(house, offer, added: false);
            return QoLProtocol.OkMessage("dofus_qol.market.withdraw_success", listing.Quantity);
        }
    }

    public async Task<ServerModControlResponse> PreviewTeamLootBatchAsync(
        long accountId, bool includeResources, bool includeConsumables, bool includeRunes)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveTeamLootBatchSell)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        await MarketplaceHandler.SweepExpiredAsync();

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var plan = BuildBatchPlan(accountId, master, includeResources, includeConsumables, includeRunes);
            var groupedEntries = plan.Lots
                .GroupBy(l => new { l.OwnerCharacterId, l.OwnerName, l.Gid, l.House.Id, l.LotSize, l.PricePerLot })
                .Select(g => new
                {
                    characterId = g.Key.OwnerCharacterId,
                    characterName = g.Key.OwnerName,
                    gid = g.Key.Gid,
                    houseId = g.Key.Id,
                    lotSize = g.Key.LotSize,
                    lotCount = g.Count(),
                    pricePerLot = g.Key.PricePerLot,
                    totalPrice = g.Sum(x => x.PricePerLot),
                    totalTax = g.Sum(x => x.Tax)
                })
                .OrderByDescending(e => e.totalPrice)
                .ToArray();

            var unpricedDtos = plan.UnpricedItems
                .GroupBy(u => new { u.OwnerName, u.Gid })
                .Select(g => new
                {
                    characterName = g.Key.OwnerName,
                    gid = g.Key.Gid,
                    quantity = g.Sum(x => x.Quantity)
                })
                .ToArray();

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                dynamicEconomyActive = _bridge.HasReferencePriceHooks(),
                leaderKamas = master.State.Kamas,
                totalLots = plan.Lots.Count,
                totalUnits = plan.Lots.Sum(l => l.LotSize),
                totalEstimatedKamas = plan.TotalEstimatedKamas,
                totalTax = plan.TotalTax,
                skippedLocked = plan.SkippedLocked,
                skippedBound = plan.SkippedBound,
                skippedNoPrice = plan.SkippedNoPrice,
                skippedLimit = plan.SkippedLimit,
                entries = groupedEntries,
                unpricedItems = unpricedDtos
            });
        }
    }

    public async Task<ServerModControlResponse> ExecuteTeamLootBatchAsync(
        long accountId, bool includeResources, bool includeConsumables, bool includeRunes)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveTeamLootBatchSell)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        await MarketplaceHandler.SweepExpiredAsync();

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (master.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var plan = BuildBatchPlan(accountId, master, includeResources, includeConsumables, includeRunes);
            if (plan.Lots.Count == 0)
                return QoLProtocol.OkMessage("dofus_qol.market.batch_nothing");

            if (master.State.Kamas < plan.TotalTax)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_tax", plan.TotalTax);

            long acct = _bridge.AccountOf(master);
            int publishedLots = 0;
            long totalRevenueEst = 0;
            long totalTaxPaid = 0;
            var touchedSessions = new HashSet<GameSession>();

            foreach (var lotPlan in plan.Lots)
            {
                if (master.State.Kamas < lotPlan.Tax) break;

                var given = _bridge.GiveStack(lotPlan.OwnerSession, lotPlan.ObjectUid, lotPlan.LotSize);
                if (given == null) continue;

                int typeId = _bridge.ItemTemplateType(given.Value.Gid);
                var added = MarketplaceListings.Add(
                    lotPlan.House,
                    master.CharacterId,
                    acct,
                    given.Value.Gid,
                    typeId,
                    lotPlan.LotSize,
                    given.Value.Effects,
                    lotPlan.PricePerLot,
                    DateTime.UtcNow);

                if (added == null)
                {
                    _bridge.ReceiveStack(lotPlan.OwnerSession, given.Value.Gid, lotPlan.LotSize, given.Value.Effects);
                    continue;
                }

                master.State.Kamas -= lotPlan.Tax;
                totalTaxPaid += lotPlan.Tax;
                totalRevenueEst += lotPlan.PricePerLot;
                publishedLots++;

                touchedSessions.Add(lotPlan.OwnerSession);
                await _bridge.NotifyPacketAsync(lotPlan.OwnerSession, given.Value.Opcode, given.Value.Body);
                await _bridge.NotifyMarketOfferChangedAsync(lotPlan.House, added.Value.Offer, added.Value.NewOffer);
                _bridge.NotifyMarketAdded(added.Value.Listing);
            }

            if (publishedLots == 0)
                return QoLProtocol.OkMessage("dofus_qol.market.batch_nothing");

            _bridge.SaveCharacter(master);
            await _bridge.NotifyKamasAsync(master);
            foreach (var s in touchedSessions)
                await _bridge.NotifyPodsAsync(s);

            return QoLProtocol.OkMessage("dofus_qol.market.batch_success", publishedLots, totalRevenueEst, totalTaxPaid);
        }
    }

    private sealed class PlannedBatchLot
    {
        public GameSession OwnerSession { get; init; } = null!;
        public long OwnerCharacterId { get; init; }
        public string OwnerName { get; init; } = "";
        public long ObjectUid { get; init; }
        public int Gid { get; init; }
        public Marketplaces.House House { get; init; } = null!;
        public int LotSize { get; init; }
        public long PricePerLot { get; init; }
        public long Tax { get; init; }
    }

    private sealed class BatchPlan
    {
        public List<PlannedBatchLot> Lots { get; } = new();
        public List<(string OwnerName, int Gid, int Quantity)> UnpricedItems { get; } = new();
        public long TotalEstimatedKamas { get; set; }
        public long TotalTax { get; set; }
        public int SkippedLocked { get; set; }
        public int SkippedBound { get; set; }
        public int SkippedNoPrice { get; set; }
        public int SkippedLimit { get; set; }
    }

    private BatchPlan BuildBatchPlan(
        long accountId,
        GameSession master,
        bool includeResources,
        bool includeConsumables,
        bool includeRunes)
    {
        var plan = new BatchPlan();
        var allowedHouses = new HashSet<int>();
        if (includeResources) allowedHouses.Add(1261);
        if (includeConsumables) allowedHouses.Add(1263);
        if (includeRunes) allowedHouses.Add(1264);
        if (allowedHouses.Count == 0) return plan;

        long acct = _bridge.AccountOf(master);
        var members = _bridge.GetTeamMembers(master);

        var remainingSlotsByHouse = new Dictionary<int, int>();
        var currentListingsByHouse = MarketplaceListings.OfSeller(acct)
            .GroupBy(l => l.House)
            .ToDictionary(g => g.Key, g => g.Count());
        foreach (int hid in allowedHouses)
        {
            if (!Marketplaces.TryGet(hid, out var h)) continue;
            currentListingsByHouse.TryGetValue(hid, out int cur);
            remainingSlotsByHouse[hid] = h.MaxListings > 0 ? Math.Max(0, h.MaxListings - cur) : int.MaxValue;
        }

        foreach (var member in members)
        {
            if (member.Session.State.IsInFight) continue;

            string ownerName = member.Session.State.CharacterName ?? "";
            var lockedSet = _locks.GetLockedUids(accountId, member.Session.CharacterId);
            var candidates = _bridge.AsSession(member.Session, () =>
                Equipment.All
                    .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                    .OrderBy(i => i.Uid)
                    .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                    .ToList());

            foreach (var stack in candidates)
            {
                var house = _bridge.FindHouseForItem(stack.Template);
                if (house == null || !allowedHouses.Contains(house.Id)) continue;
                if (house.MaxItemLevel > 0 && _bridge.ItemLevel(stack.Template) > house.MaxItemLevel) continue;

                if (lockedSet.Contains(stack.Uid))
                {
                    plan.SkippedLocked++;
                    continue;
                }

                if (_bridge.BlocksTransfer(stack.Effects))
                {
                    plan.SkippedBound++;
                    continue;
                }

                var lowest = MarketplaceListings.LowestPrices(house, stack.Template);
                long avgUnit = _bridge.ReferenceOrAveragePrice(stack.Template);

                var pricedSizes = new List<(int LotSize, long Price)>();
                foreach (int lotSize in house.Lots.OrderByDescending(q => q))
                {
                    int idx = house.LotIndex(lotSize);
                    long low = (idx >= 0 && idx < lowest.Count) ? lowest[idx] : 0;
                    long price = 0;
                    if (low > 1) price = low - 1;
                    else if (low == 1) price = 1;
                    else if (avgUnit > 0) price = Math.Max(1L, avgUnit * lotSize);

                    if (price > 0)
                        pricedSizes.Add((lotSize, price));
                }

                if (pricedSizes.Count == 0)
                {
                    plan.SkippedNoPrice++;
                    plan.UnpricedItems.Add((ownerName, stack.Template, stack.Quantity));
                    continue;
                }

                int remainingQty = stack.Quantity;
                int remainingSlots = remainingSlotsByHouse.TryGetValue(house.Id, out int rem) ? rem : 0;

                foreach (var (lotSize, price) in pricedSizes)
                {
                    while (remainingQty >= lotSize && remainingSlots > 0)
                    {
                        long tax = house.Tax(price);
                        plan.Lots.Add(new PlannedBatchLot
                        {
                            OwnerSession = member.Session,
                            OwnerCharacterId = member.Session.CharacterId,
                            OwnerName = ownerName,
                            ObjectUid = stack.Uid,
                            Gid = stack.Template,
                            House = house,
                            LotSize = lotSize,
                            PricePerLot = price,
                            Tax = tax
                        });
                        plan.TotalEstimatedKamas += price;
                        plan.TotalTax += tax;
                        remainingQty -= lotSize;
                        remainingSlots--;
                    }
                }

                remainingSlotsByHouse[house.Id] = remainingSlots;
                if (remainingQty > 0 && remainingSlots <= 0)
                    plan.SkippedLimit++;
            }
        }

        return plan;
    }

    private static long[] BuildSuggestedPrices(Marketplaces.House house, IReadOnlyList<long> lowest, long avgUnit)
    {
        var suggested = new long[house.Lots.Count];
        for (int i = 0; i < house.Lots.Count; i++)
        {
            long low = i < lowest.Count ? lowest[i] : 0;
            if (low > 1) suggested[i] = low - 1;
            else if (low == 1) suggested[i] = 1;
            else if (avgUnit > 0) suggested[i] = Math.Max(1L, avgUnit * house.Lots[i]);
            else suggested[i] = 0;
        }
        return suggested;
    }

    private static object[] MapEffectsDto(IEnumerable<Equipment.ItemEffect> effects)
    {
        return effects
            .Where(e => e.Effect > 0)
            .Select(e => new
            {
                id = e.Effect,
                value = e.Value,
                diceNum = e.DiceNum,
                diceSide = e.DiceSide,
                text = e.Text ?? ""
            })
            .ToArray<object>();
    }
}
