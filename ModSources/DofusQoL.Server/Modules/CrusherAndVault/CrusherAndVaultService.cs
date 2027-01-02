using DofusQoL.Core;
using DofusQoL.Modules.MultiHeroInventory;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.CrusherAndVault;

internal sealed class CrusherAndVaultService
{
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(5);

    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly LockRepository _locks;
    private readonly RuneVaultRepository _vault;
    private readonly Action<string> _log;

    public CrusherAndVaultService(
        QoLSettings settings,
        ServerBridge bridge,
        LockRepository locks,
        RuneVaultRepository vault,
        Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _locks = locks;
        _vault = vault;
        _log = log;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // ITEM CRUSHER
    // ─────────────────────────────────────────────────────────────────────────

    public ServerModControlResponse GetCrusherState(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveItemCrusher)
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

            var members = _bridge.GetTeamMembers(master);
            var memberDtos = BuildMemberDtos(members);
            var itemDtos = new List<object>();

            foreach (var member in members)
            {
                long charId = member.Session.CharacterId;
                string charName = member.Session.State.CharacterName ?? "";
                var lockedSet = _locks.GetLockedUids(accountId, charId);

                var bagItems = _bridge.AsSession(member.Session, () =>
                    Equipment.All
                        .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                        .OrderBy(i => i.Uid)
                        .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                        .ToList());

                foreach (var it in bagItems)
                {
                    if (lockedSet.Contains(it.Uid)) continue;
                    if (_bridge.BlocksTransfer(it.Effects)) continue;
                    if (!_bridge.IsCrushableGear(it.Template, it.Effects)) continue;

                    double coeffPct = Math.Round(Breaking.CoefficientOf(it.Template) * 100.0, 1);
                    var focusEffects = ExtractFocusOptions(it.Effects)
                        .Select(f => new { effectId = f.EffectId, baseRuneGid = f.BaseRuneGid })
                        .ToArray();

                    itemDtos.Add(new
                    {
                        characterId = charId,
                        characterName = charName,
                        uid = it.Uid,
                        gid = it.Template,
                        quantity = it.Quantity,
                        level = _bridge.ItemLevel(it.Template),
                        unitWeight = _bridge.ItemWeight(it.Template),
                        coefficientPercent = coeffPct,
                        focusEffects,
                        effects = MapEffectsDto(it.Effects)
                    });
                }
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                runeVaultEnabled = flags.EffectiveRuneVault,
                members = memberDtos,
                items = itemDtos
            });
        }
    }

    public ServerModControlResponse PreviewCrush(
        long accountId,
        List<(long CharacterId, long Uid)> targets,
        int focusEffectId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveItemCrusher)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var byCharId = members.ToDictionary(m => m.Session.CharacterId, m => m.Session);

            var expectedByRune = new Dictionary<int, (double Expected, int MinQty, int MaxQty)>();
            var focusSeen = new Dictionary<int, int>();
            var usedUnitsByGid = new Dictionary<int, int>();

            int validCount = 0;
            int totalUnits = 0;
            int skippedCount = 0;
            double coeffSum = 0;

            foreach (var (charId, uid) in targets)
            {
                if (!byCharId.TryGetValue(charId, out var ownerSession))
                {
                    skippedCount++;
                    continue;
                }

                if (_locks.IsLocked(accountId, charId, uid))
                {
                    skippedCount++;
                    continue;
                }

                var snap = _bridge.AsSession(ownerSession, () =>
                {
                    var item = Equipment.ByUid(uid);
                    return item == null
                        ? (Found: false, Gid: 0, Position: 0, Quantity: 0, Effects: Array.Empty<Equipment.ItemEffect>())
                        : (Found: true, Gid: item.Template, Position: item.Position, Quantity: item.Quantity, Effects: item.Effects.ToArray());
                });

                if (!snap.Found || snap.Position != Equipment.Bag || snap.Quantity <= 0
                    || _bridge.BlocksTransfer(snap.Effects) || !_bridge.IsCrushableGear(snap.Gid, snap.Effects))
                {
                    skippedCount++;
                    continue;
                }

                var tpl = Forgemagic.TemplateOf(snap.Gid);
                if (tpl == null)
                {
                    skippedCount++;
                    continue;
                }

                foreach (var opt in ExtractFocusOptions(snap.Effects))
                    focusSeen.TryAdd(opt.EffectId, opt.BaseRuneGid);

                double baseCoeff = Breaking.CoefficientOf(snap.Gid);
                int alreadyUsed = usedUnitsByGid.TryGetValue(snap.Gid, out int prev) ? prev : 0;

                validCount++;
                totalUnits += snap.Quantity;

                for (int u = 0; u < snap.Quantity; u++)
                {
                    double unitCoeff = Math.Max(Breaking.LeastCoefficient, baseCoeff * Math.Pow(1.0 - Breaking.DropPerUnit, alreadyUsed + u));
                    coeffSum += unitCoeff;

                    var lines = EstimateUnitLines(tpl.Level, snap.Effects, unitCoeff, focusEffectId);
                    foreach (var (runeGid, exactCount) in lines)
                    {
                        if (exactCount <= 0) continue;
                        int floorQty = (int)Math.Floor(exactCount);
                        int ceilQty = (int)Math.Ceiling(exactCount);
                        var cur = expectedByRune.TryGetValue(runeGid, out var acc) ? acc : (0.0, 0, 0);
                        expectedByRune[runeGid] = (cur.Item1 + exactCount, cur.Item2 + floorQty, cur.Item3 + ceilQty);
                    }
                }

                usedUnitsByGid[snap.Gid] = alreadyUsed + snap.Quantity;
            }

            long totalEstimatedKamas = 0;
            var runeDtos = expectedByRune
                .Select(kv =>
                {
                    int runeGid = kv.Key;
                    double exp = kv.Value.Expected;
                    long avgPrice = _bridge.ReferenceOrAveragePrice(runeGid);
                    long estKamas = avgPrice > 0 ? (long)Math.Round(exp * avgPrice, MidpointRounding.AwayFromZero) : 0L;
                    totalEstimatedKamas += estKamas;
                    return new
                    {
                        gid = runeGid,
                        expected = Math.Round(exp, 2),
                        minQty = kv.Value.MinQty,
                        maxQty = kv.Value.MaxQty,
                        avgPrice,
                        estimatedKamas = estKamas
                    };
                })
                .OrderByDescending(r => r.estimatedKamas)
                .ThenByDescending(r => r.expected)
                .ToArray();

            var focusDtos = focusSeen
                .Select(kv => new { effectId = kv.Key, baseRuneGid = kv.Value })
                .ToArray();

            double avgCoeffPct = totalUnits > 0 ? Math.Round((coeffSum / totalUnits) * 100.0, 1) : 0.0;

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                validCount,
                totalUnits,
                skippedCount,
                avgCoefficientPercent = avgCoeffPct,
                totalEstimatedKamas,
                focusOptions = focusDtos,
                runes = runeDtos
            });
        }
    }

    public async Task<ServerModControlResponse> ExecuteCrushAsync(
        long accountId,
        List<(long CharacterId, long Uid)> targets,
        int focusEffectId,
        bool toVault,
        long bagReceiverCharId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveItemCrusher)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (targets.Count == 0)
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

            var members = _bridge.GetTeamMembers(master);
            var byCharId = members.ToDictionary(m => m.Session.CharacterId, m => m.Session);
            bool depositVault = toVault && flags.EffectiveRuneVault;

            GameSession bagReceiver = master;
            if (!depositVault && bagReceiverCharId > 0)
            {
                if (!byCharId.TryGetValue(bagReceiverCharId, out var chosen))
                    return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");
                bagReceiver = chosen;
            }

            if (!depositVault && bagReceiver.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            // Validate targets & reject if any targeted owner is currently in fight
            var validated = new List<(GameSession Owner, long Uid, int Gid, int Level, int Quantity, Equipment.ItemEffect[] Effects)>();
            foreach (var (charId, uid) in targets)
            {
                if (!byCharId.TryGetValue(charId, out var ownerSession))
                    continue;
                if (ownerSession.State.IsInFight)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");
                if (_locks.IsLocked(accountId, charId, uid))
                    continue;

                var snap = _bridge.AsSession(ownerSession, () =>
                {
                    var item = Equipment.ByUid(uid);
                    return item == null
                        ? (Found: false, Gid: 0, Position: 0, Quantity: 0, Effects: Array.Empty<Equipment.ItemEffect>())
                        : (Found: true, Gid: item.Template, Position: item.Position, Quantity: item.Quantity, Effects: item.Effects.ToArray());
                });

                if (!snap.Found || snap.Position != Equipment.Bag || snap.Quantity <= 0)
                    continue;
                if (_bridge.BlocksTransfer(snap.Effects) || !_bridge.IsCrushableGear(snap.Gid, snap.Effects))
                    continue;

                var tpl = Forgemagic.TemplateOf(snap.Gid);
                if (tpl == null) continue;

                validated.Add((ownerSession, uid, snap.Gid, tpl.Level, snap.Quantity, snap.Effects));
            }

            if (validated.Count == 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.crusher.error.nothing_crushable");

            var gained = new Dictionary<int, int>();
            var modifiedOwners = new HashSet<GameSession>();
            var ownerPackets = new List<(GameSession Session, string Opcode, byte[] Body)>();
            int brokenStacks = 0;
            int brokenUnits = 0;

            foreach (var entry in validated)
            {
                var given = _bridge.GiveStack(entry.Owner, entry.Uid, entry.Quantity);
                if (given == null) continue;

                brokenStacks++;
                brokenUnits += entry.Quantity;
                modifiedOwners.Add(entry.Owner);
                ownerPackets.Add((entry.Owner, given.Value.Opcode, given.Value.Body));

                double coeff = Breaking.CoefficientOf(entry.Gid);
                for (int u = 0; u < entry.Quantity; u++)
                {
                    var rolled = Breaking.Yield(entry.Level, entry.Effects, coeff, Random.Shared, focusEffectId);
                    foreach (var (runeGid, count) in rolled)
                    {
                        if (count <= 0) continue;
                        gained[runeGid] = (gained.TryGetValue(runeGid, out int had) ? had : 0) + count;
                    }
                }
                Breaking.Broke(entry.Gid, entry.Quantity);
            }

            if (brokenStacks == 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.crusher.error.nothing_crushable");

            long acct = _bridge.AccountOf(master);
            int runesIntoVault = 0;
            int runesIntoBag = 0;

            if (depositVault)
            {
                _vault.AddBatch(acct, gained);
                runesIntoVault = gained.Values.Sum();
            }
            else
            {
                foreach (var (runeGid, qty) in gained)
                {
                    if (qty <= 0) continue;
                    var received = _bridge.ReceiveStack(bagReceiver, runeGid, qty, _bridge.SerializeRuneEffects(runeGid));
                    if (received != null)
                    {
                        runesIntoBag += qty;
                        modifiedOwners.Add(bagReceiver);
                        ownerPackets.Add((bagReceiver, received.Value.Opcode, received.Value.Body));
                    }
                    else if (flags.EffectiveRuneVault)
                    {
                        _vault.Add(acct, runeGid, qty);
                        runesIntoVault += qty;
                    }
                }
            }

            foreach (var session in modifiedOwners)
                _bridge.SaveCharacter(session);

            foreach (var pkt in ownerPackets)
                await _bridge.NotifyPacketAsync(pkt.Session, pkt.Opcode, pkt.Body);

            foreach (var session in modifiedOwners)
                await _bridge.NotifyPodsAsync(session);

            await _bridge.CountBreakAchievementAsync(master, brokenUnits);

            int totalRunes = runesIntoVault + runesIntoBag;
            var runesDto = gained
                .Where(kv => kv.Value > 0)
                .OrderByDescending(kv => kv.Value)
                .Select(kv => new { gid = kv.Key, quantity = kv.Value })
                .ToArray();

            bool finalVault = runesIntoVault > 0 && runesIntoBag == 0;
            string msgKey = finalVault ? "dofus_qol.crusher.crush_success_vault" : "dofus_qol.crusher.crush_success_bag";

            _log($"[Crusher] Account {acct} crushed {brokenUnits} item(s) (focus={focusEffectId}) -> {totalRunes} rune(s) (vault={runesIntoVault}, bag={runesIntoBag}).");

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                brokenStacks,
                brokenUnits,
                totalRunes,
                toVault = finalVault,
                runesGained = runesDto,
                messageKey = msgKey,
                messageArgs = new object[] { brokenUnits, totalRunes }
            });
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // SHARED RUNE VAULT
    // ─────────────────────────────────────────────────────────────────────────

    public async Task<ServerModControlResponse> GetVaultStateAsync(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        await MarketplaceHandler.SweepExpiredAsync();

        using (turn)
        {
            if (!master.IsInWorld)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

            long acct = _bridge.AccountOf(master);
            var members = _bridge.GetTeamMembers(master);
            var stored = _vault.GetAll(acct);
            var fusionMap = _bridge.GetRuneFusionMap();

            Marketplaces.TryGet(1264, out var runeHouse);
            int myListings = runeHouse != null ? MarketplaceListings.OfAccount(runeHouse.Id, acct).Count : 0;

            var storedDtos = stored
                .Where(kv => kv.Value > 0 && _bridge.IsVaultRune(kv.Key))
                .Select(kv =>
                {
                    int gid = kv.Key;
                    long qty = kv.Value;
                    var tpl = Forgemagic.TemplateOf(gid);
                    bool isTrans = tpl?.Type == Forgemagic.TranscendenceType;
                    long avgPrice = _bridge.ReferenceOrAveragePrice(gid);
                    IReadOnlyList<long> lowest = runeHouse != null ? MarketplaceListings.LowestPrices(runeHouse, gid) : [];
                    long[] suggested = runeHouse != null ? BuildSuggestedPrices(runeHouse, lowest, avgPrice) : [];

                    bool canFuse = false;
                    int fuseTargetGid = 0;
                    int fuseReq = 0;
                    long maxFusions = 0;
                    if (fusionMap.TryGetValue(gid, out var recipe) && recipe.RequiredQty > 1)
                    {
                        canFuse = true;
                        fuseTargetGid = recipe.ResultGid;
                        fuseReq = recipe.RequiredQty;
                        maxFusions = qty / recipe.RequiredQty;
                    }

                    return new
                    {
                        gid,
                        quantity = qty,
                        isTranscendence = isTrans,
                        unitWeight = _bridge.ItemWeight(gid),
                        avgPrice,
                        lowestPrices = lowest,
                        suggestedPrices = suggested,
                        canFuse,
                        fuseTargetGid,
                        fuseRequiredQty = fuseReq,
                        maxFusions
                    };
                })
                .OrderBy(r => r.isTranscendence)
                .ThenByDescending(r => r.avgPrice * r.quantity)
                .ThenBy(r => r.gid)
                .ToArray();

            var bagRunes = new List<object>();
            foreach (var member in members)
            {
                long charId = member.Session.CharacterId;
                string charName = member.Session.State.CharacterName ?? "";
                var lockedSet = _locks.GetLockedUids(accountId, charId);

                var stacks = _bridge.AsSession(member.Session, () =>
                    Equipment.All
                        .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && _bridge.IsVaultRune(i.Template))
                        .OrderBy(i => i.Uid)
                        .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                        .ToList());

                foreach (var st in stacks)
                {
                    if (lockedSet.Contains(st.Uid) || _bridge.BlocksTransfer(st.Effects))
                        continue;

                    var tpl = Forgemagic.TemplateOf(st.Template);
                    bagRunes.Add(new
                    {
                        characterId = charId,
                        characterName = charName,
                        uid = st.Uid,
                        gid = st.Template,
                        quantity = st.Quantity,
                        isTranscendence = tpl?.Type == Forgemagic.TranscendenceType,
                        unitWeight = _bridge.ItemWeight(st.Template)
                    });
                }
            }

            object? houseDto = runeHouse == null ? null : new
            {
                id = runeHouse.Id,
                lots = runeHouse.Lots,
                taxPercentage = runeHouse.TaxPercentage,
                maxListings = runeHouse.MaxListings,
                myListingCount = myListings
            };

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                marketEnabled = flags.EffectiveUnifiedMarket && runeHouse != null,
                dynamicEconomyActive = _bridge.HasReferencePriceHooks(),
                leaderKamas = master.State.Kamas,
                bankKamas = Bank.KamasOf(acct),
                house = houseDto,
                members = BuildMemberDtos(members),
                runes = storedDtos,
                bagRunes
            });
        }
    }

    public async Task<ServerModControlResponse> DepositRuneAsync(
        long accountId, long ownerCharId, long objectUid, int quantity)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (ownerCharId <= 0 || objectUid <= 0)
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

            if (owner.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var snap = _bridge.AsSession(owner.Session, () =>
            {
                var found = Equipment.ByUid(objectUid);
                return found == null
                    ? (Found: false, Gid: 0, Position: 0, Quantity: 0, Effects: Array.Empty<Equipment.ItemEffect>())
                    : (Found: true, Gid: found.Template, Position: found.Position, Quantity: found.Quantity, Effects: found.Effects.ToArray());
            });

            if (!snap.Found || snap.Quantity <= 0 || !_bridge.IsVaultRune(snap.Gid))
                return QoLProtocol.ErrorReply(400, "dofus_qol.vault.error.not_a_rune");

            if (snap.Position != Equipment.Bag)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equipped_item");

            if (_locks.IsLocked(accountId, ownerCharId, objectUid))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.item_locked");

            if (_bridge.BlocksTransfer(snap.Effects))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.character_bound");

            int take = quantity <= 0 ? snap.Quantity : Math.Min(quantity, snap.Quantity);
            var given = _bridge.GiveStack(owner.Session, objectUid, take);
            if (given == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.invalid_request");

            long acct = _bridge.AccountOf(master);
            try
            {
                _vault.Add(acct, given.Value.Gid, take);
            }
            catch
            {
                _bridge.ReceiveStack(owner.Session, given.Value.Gid, take, given.Value.Effects);
                throw;
            }

            _bridge.SaveCharacter(owner.Session);
            await _bridge.NotifyPacketAsync(owner.Session, given.Value.Opcode, given.Value.Body);
            await _bridge.NotifyPodsAsync(owner.Session);

            return QoLProtocol.OkMessage("dofus_qol.vault.deposit_success", take);
        }
    }

    public async Task<ServerModControlResponse> DepositAllTeamRunesAsync(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (master.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var members = _bridge.GetTeamMembers(master);
            var deposited = new Dictionary<int, int>();
            var rollbackList = new List<(GameSession Session, int Gid, int Qty, string Effects)>();
            var packets = new List<(GameSession Session, string Opcode, byte[] Body)>();
            var modified = new HashSet<GameSession>();
            int totalUnits = 0;
            int totalStacks = 0;

            foreach (var member in members)
            {
                if (member.Session.State.IsInFight) continue;
                long charId = member.Session.CharacterId;
                var lockedSet = _locks.GetLockedUids(accountId, charId);

                var stacks = _bridge.AsSession(member.Session, () =>
                    Equipment.All
                        .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && _bridge.IsVaultRune(i.Template))
                        .OrderBy(i => i.Uid)
                        .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                        .ToList());

                foreach (var st in stacks)
                {
                    if (lockedSet.Contains(st.Uid) || _bridge.BlocksTransfer(st.Effects))
                        continue;

                    var given = _bridge.GiveStack(member.Session, st.Uid, st.Quantity);
                    if (given == null) continue;

                    deposited[given.Value.Gid] = (deposited.TryGetValue(given.Value.Gid, out int had) ? had : 0) + st.Quantity;
                    rollbackList.Add((member.Session, given.Value.Gid, st.Quantity, given.Value.Effects));
                    packets.Add((member.Session, given.Value.Opcode, given.Value.Body));
                    modified.Add(member.Session);
                    totalUnits += st.Quantity;
                    totalStacks++;
                }
            }

            if (totalUnits == 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.no_bag_runes");

            long acct = _bridge.AccountOf(master);
            try
            {
                _vault.AddBatch(acct, deposited);
            }
            catch
            {
                foreach (var rb in rollbackList)
                    _bridge.ReceiveStack(rb.Session, rb.Gid, rb.Qty, rb.Effects);
                throw;
            }

            foreach (var session in modified)
                _bridge.SaveCharacter(session);
            foreach (var pkt in packets)
                await _bridge.NotifyPacketAsync(pkt.Session, pkt.Opcode, pkt.Body);
            foreach (var session in modified)
                await _bridge.NotifyPodsAsync(session);

            return QoLProtocol.OkMessage("dofus_qol.vault.deposit_all_success", totalUnits, totalStacks);
        }
    }

    public async Task<ServerModControlResponse> WithdrawRuneAsync(
        long accountId, long targetCharId, int runeGid, long quantity)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (targetCharId <= 0 || runeGid <= 0 || !_bridge.IsVaultRune(runeGid))
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == targetCharId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (target.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long acct = _bridge.AccountOf(master);
            long available = _vault.GetQuantity(acct, runeGid);
            if (available <= 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.insufficient_runes");

            long desired = quantity <= 0 ? available : Math.Min(quantity, available);
            desired = Math.Min(desired, int.MaxValue);

            int unitWeight = _bridge.ItemWeight(runeGid);
            long freePods = Math.Max(0, _bridge.Capacity(target.Session.State) - _bridge.Carried(target.Session.State));
            if (unitWeight > 0)
            {
                long maxByPods = freePods / unitWeight;
                if (quantity <= 0)
                    desired = Math.Min(desired, maxByPods);
                else if (desired > maxByPods)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, desired * unitWeight);
            }

            if (desired <= 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, unitWeight);

            int take = (int)desired;
            if (!_vault.TrySubtract(acct, runeGid, take))
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.insufficient_runes");

            var received = _bridge.ReceiveStack(target.Session, runeGid, take, _bridge.SerializeRuneEffects(runeGid));
            if (received == null)
            {
                _vault.Add(acct, runeGid, take);
                return QoLProtocol.ErrorReply(500, "dofus_qol.error.invalid_request");
            }

            _bridge.SaveCharacter(target.Session);
            await _bridge.NotifyPacketAsync(target.Session, received.Value.Opcode, received.Value.Body);
            await _bridge.NotifyPodsAsync(target.Session);

            return QoLProtocol.OkMessage("dofus_qol.vault.withdraw_success", take, target.Session.State.CharacterName ?? "");
        }
    }

    public ServerModControlResponse FuseRunes(long accountId, int sourceGid, long count)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (sourceGid <= 0)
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

            var fusionMap = _bridge.GetRuneFusionMap();
            if (!fusionMap.TryGetValue(sourceGid, out var recipe) || recipe.RequiredQty <= 1)
                return QoLProtocol.ErrorReply(400, "dofus_qol.vault.error.no_fusion_recipe");

            long acct = _bridge.AccountOf(master);
            long available = _vault.GetQuantity(acct, sourceGid);
            long maxCrafts = available / recipe.RequiredQty;
            long crafts = count <= 0 ? maxCrafts : Math.Min(count, maxCrafts);
            if (crafts <= 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.insufficient_runes");

            long consumed = crafts * recipe.RequiredQty;
            if (!_vault.TryFuse(acct, sourceGid, consumed, recipe.ResultGid, crafts))
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.insufficient_runes");

            return QoLProtocol.OkMessage("dofus_qol.vault.fuse_success", consumed, crafts);
        }
    }

    public ServerModControlResponse FuseAllRunes(long accountId, List<int>? sourceGids = null)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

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
            var fusionMap = _bridge.GetRuneFusionMap();
            HashSet<int>? allowed = sourceGids is { Count: > 0 } ? new HashSet<int>(sourceGids) : null;
            var (consumed, created) = _vault.TryFuseAll(acct, fusionMap, allowed);
            if (created <= 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.nothing_to_fuse");

            _log($"[RuneVault] Account {acct} fused runes (selected={allowed?.Count ?? 0}): {consumed} consumed -> {created} higher-tier rune(s).");
            return QoLProtocol.OkMessage("dofus_qol.vault.fuse_all_success", consumed, created);
        }
    }

    public async Task<ServerModControlResponse> SellRuneFromVaultAsync(
        long accountId, int runeGid, int lot, long price)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRuneVault || !flags.EffectiveUnifiedMarket)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (runeGid <= 0 || lot <= 0 || price <= 0 || !_bridge.IsVaultRune(runeGid))
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        await MarketplaceHandler.SweepExpiredAsync();

        using (turn)
        {
            if (master.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var tpl = Forgemagic.TemplateOf(runeGid);
            var house = _bridge.FindHouseForItem(runeGid);
            if (tpl == null || house == null)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            if (house.LotIndex(lot) < 0 || (lot > 1 && !_bridge.ItemStacks(runeGid)))
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.invalid_lot");

            if (house.MaxItemLevel > 0 && tpl.Level > house.MaxItemLevel)
                return QoLProtocol.ErrorReply(400, "dofus_qol.market.error.not_sellable");

            long acct = _bridge.AccountOf(master);
            if (house.MaxListings > 0 && MarketplaceListings.OfAccount(house.Id, acct).Count >= house.MaxListings)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.max_listings");

            long tax = house.Tax(price);
            if (master.State.Kamas < tax)
                return QoLProtocol.ErrorReply(409, "dofus_qol.market.error.insufficient_tax", tax);

            if (!_vault.TrySubtract(acct, runeGid, lot))
                return QoLProtocol.ErrorReply(409, "dofus_qol.vault.error.insufficient_runes");

            string effects = _bridge.SerializeRuneEffects(runeGid);
            var added = MarketplaceListings.Add(house, master.CharacterId, acct, runeGid, tpl.Type, lot, effects, price, DateTime.UtcNow);
            if (added == null)
            {
                _vault.Add(acct, runeGid, lot);
                return QoLProtocol.ErrorReply(500, "dofus_qol.market.error.sell_failed");
            }

            master.State.Kamas -= tax;
            _bridge.SaveCharacter(master);

            await _bridge.NotifyKamasAsync(master);
            await _bridge.NotifyMarketOfferChangedAsync(house, added.Value.Offer, added.Value.NewOffer);
            _bridge.NotifyMarketAdded(added.Value.Listing);

            return QoLProtocol.OkMessage("dofus_qol.market.sell_success", lot, price, tax);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // HELPERS
    // ─────────────────────────────────────────────────────────────────────────

    private object[] BuildMemberDtos(List<TeamMemberSession> members)
    {
        return members.Select(m => new
        {
            characterId = m.Session.CharacterId,
            name = m.Session.State.CharacterName ?? "",
            level = m.Session.State.CharacterLevel,
            isMaster = m.IsMaster,
            inFight = m.Session.State.IsInFight,
            podsCarried = _bridge.Carried(m.Session.State),
            podsCapacity = _bridge.Capacity(m.Session.State)
        }).ToArray<object>();
    }

    private static List<(int EffectId, int BaseRuneGid)> ExtractFocusOptions(IEnumerable<Equipment.ItemEffect> effects)
    {
        var seen = new HashSet<int>();
        var list = new List<(int, int)>();
        foreach (var line in effects)
        {
            if (line.Effect <= 0 || line.Text != null || line.DiceNum != 0 || line.DiceSide != 0 || line.Value <= 0)
                continue;
            var info = Forgemagic.InfoOf(line.Effect);
            if (info.Weight <= 0 || info.IsMalus || info.IsWeaponDamage) continue;
            var rune = Breaking.BaseRuneOf(line.Effect);
            if (rune == null || rune.Value.Weight <= 0) continue;
            if (seen.Add(line.Effect))
                list.Add((line.Effect, rune.Value.Gid));
        }
        return list;
    }

    private static Dictionary<int, double> EstimateUnitLines(
        int level,
        IEnumerable<Equipment.ItemEffect> effects,
        double coefficient,
        int focusEffectId)
    {
        var lines = new List<(int Effect, double Weight, Forgemagic.Rune Rune)>();
        foreach (var line in effects)
        {
            if (line.Effect <= 0 || line.Text != null || line.DiceNum != 0 || line.DiceSide != 0 || line.Value <= 0)
                continue;
            var info = Forgemagic.InfoOf(line.Effect);
            if (info.Weight <= 0 || info.IsMalus || info.IsWeaponDamage) continue;
            var rune = Breaking.BaseRuneOf(line.Effect);
            if (rune == null || rune.Value.Weight <= 0) continue;
            lines.Add((line.Effect, (3.0 * line.Value * info.Weight * level / 200.0 + 1.0) * coefficient, rune.Value));
        }

        if (focusEffectId != 0 && lines.Any(l => l.Effect == focusEffectId))
        {
            var focused = lines.First(l => l.Effect == focusEffectId);
            double weight = lines.Sum(l => l.Effect == focusEffectId ? l.Weight : l.Weight * Breaking.FocusShare);
            lines = new List<(int, double, Forgemagic.Rune)> { (focusEffectId, weight, focused.Rune) };
        }

        var result = new Dictionary<int, double>();
        foreach (var (_, weight, rune) in lines)
        {
            double count = weight / rune.Weight;
            if (count <= 0) continue;
            result[rune.Gid] = (result.TryGetValue(rune.Gid, out double had) ? had : 0.0) + count;
        }
        return result;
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
