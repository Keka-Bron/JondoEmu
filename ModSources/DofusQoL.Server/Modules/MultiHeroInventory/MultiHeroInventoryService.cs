using DofusQoL.Core;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.MultiHeroInventory;

internal sealed class MultiHeroInventoryService
{
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(5);

    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly LockRepository _locks;
    private readonly Action<string> _log;

    public MultiHeroInventoryService(QoLSettings settings, ServerBridge bridge, LockRepository locks, Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _locks = locks;
        _log = log;
    }

    public ServerModControlResponse GetState(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveMultiHeroInventory)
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
            var memberDtos = new List<object>(members.Count);

            foreach (var member in members)
            {
                var session = member.Session;
                var state = session.State;
                long charId = session.CharacterId;

                var liveItems = _bridge.AsSession(session, () =>
                    Equipment.All
                        .Where(i => i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                        .OrderBy(i => i.Position)
                        .ThenBy(i => i.Uid)
                        .Select(i => (i.Uid, i.Template, i.Quantity, i.Position, Effects: i.Effects.ToArray()))
                        .ToList());

                var liveUids = new HashSet<long>();
                foreach (var it in liveItems)
                    liveUids.Add(it.Uid);

                _locks.PruneMissing(accountId, charId, liveUids);
                var lockedSet = _locks.GetLockedUids(accountId, charId);

                var seenUids = new HashSet<long>();
                var itemDtos = new List<object>(liveItems.Count);
                foreach (var it in liveItems)
                {
                    if (!seenUids.Add(it.Uid)) continue;

                    var (_, category) = _bridge.GetItemCategory(it.Template);
                    int unitWeight = _bridge.ItemWeight(it.Template);
                    var eqEffects = it.Effects;

                    bool characterBound = _bridge.IsCharacterBound(eqEffects);
                    bool isEquipped = it.Position != Equipment.Bag;
                    bool canEquip = isEquipped ? Equipment.HoldsOne(it.Position) : _bridge.IsEquippable(it.Template);

                    itemDtos.Add(new
                    {
                        uid = it.Uid,
                        gid = it.Template,
                        quantity = it.Quantity,
                        position = it.Position,
                        isEquipped,
                        canEquip,
                        unitWeight,
                        category,
                        characterBound,
                        locked = lockedSet.Contains(it.Uid),
                        effects = eqEffects
                            .Where(e => e.Effect > 0)
                            .Select(e => new
                            {
                                id = e.Effect,
                                value = e.Value,
                                diceNum = e.DiceNum,
                                diceSide = e.DiceSide,
                                text = e.Text ?? ""
                            })
                            .ToArray()
                    });
                }

                memberDtos.Add(new
                {
                    characterId = charId,
                    name = state.CharacterName ?? "",
                    level = state.CharacterLevel,
                    breed = state.Breed,
                    isMaster = member.IsMaster,
                    inFight = state.IsInFight,
                    kamas = state.Kamas,
                    podsCarried = _bridge.Carried(state),
                    podsCapacity = _bridge.Capacity(state),
                    items = itemDtos
                });
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                masterId = master.CharacterId,
                members = memberDtos
            });
        }
    }

    public ServerModControlResponse ToggleLock(long accountId, long characterId, long objectUid)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveItemLock)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (characterId <= 0 || objectUid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == characterId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            var item = _bridge.AsSession(target.Session, () => Equipment.ByUid(objectUid));
            if (item == null || _bridge.IsInvisible(item.Template))
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.invalid_request");

            bool locked = _locks.ToggleLock(accountId, characterId, objectUid);
            string key = locked ? "dofus_qol.inv.item_locked" : "dofus_qol.inv.item_unlocked";
            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                characterId,
                objectUid,
                locked,
                messageKey = key,
                messageArgs = Array.Empty<object>()
            });
        }
    }

    public async Task<ServerModControlResponse> MoveItemAsync(long accountId, long fromCharId, long toCharId, long objectUid, int requestedQty)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveMultiHeroInventory)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (fromCharId <= 0 || toCharId <= 0 || fromCharId == toCharId || objectUid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var fromMember = members.FirstOrDefault(m => m.Session.CharacterId == fromCharId);
            var toMember = members.FirstOrDefault(m => m.Session.CharacterId == toCharId);
            if (fromMember.Session == null || toMember.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (fromMember.Session.State.IsInFight || toMember.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var item = _bridge.AsSession(fromMember.Session, () => Equipment.ByUid(objectUid));
            if (item == null || _bridge.IsInvisible(item.Template))
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.invalid_request");

            if (item.Position != Equipment.Bag)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equipped_item");

            if (_locks.IsLocked(accountId, fromCharId, objectUid))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.item_locked");

            if (_bridge.IsCharacterBound(item.Effects))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.character_bound");

            int qty = requestedQty <= 0 ? item.Quantity : Math.Min(requestedQty, item.Quantity);
            if (qty <= 0)
                return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

            int unitWeight = _bridge.ItemWeight(item.Template);
            long freePods = Math.Max(0, _bridge.Capacity(toMember.Session.State) - _bridge.Carried(toMember.Session.State));
            long neededPods = (long)unitWeight * qty;
            if (unitWeight > 0 && neededPods > freePods)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, neededPods);

            var given = _bridge.GiveStack(fromMember.Session, objectUid, qty);
            if (given == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.transfer_failed");

            var received = _bridge.ReceiveStack(toMember.Session, given.Value.Gid, qty, given.Value.Effects);
            if (received == null)
            {
                // Compensating rollback to giver
                _bridge.ReceiveStack(fromMember.Session, given.Value.Gid, qty, given.Value.Effects);
                return QoLProtocol.ErrorReply(500, "dofus_qol.inv.error.transfer_failed");
            }

            await _bridge.NotifyPacketAsync(fromMember.Session, given.Value.Opcode, given.Value.Body);
            await _bridge.NotifyPacketAsync(toMember.Session, received.Value.Opcode, received.Value.Body);
            await _bridge.NotifyPodsAsync(fromMember.Session);
            await _bridge.NotifyPodsAsync(toMember.Session);

            return QoLProtocol.OkMessage("dofus_qol.inv.moved_item", qty);
        }
    }

    public async Task<ServerModControlResponse> MoveKamasAsync(long accountId, long fromCharId, long toCharId, long amount)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveMultiHeroInventory)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (fromCharId <= 0 || toCharId <= 0 || fromCharId == toCharId || amount <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var fromMember = members.FirstOrDefault(m => m.Session.CharacterId == fromCharId);
            var toMember = members.FirstOrDefault(m => m.Session.CharacterId == toCharId);
            if (fromMember.Session == null || toMember.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (fromMember.Session.State.IsInFight || toMember.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            if (fromMember.Session.State.Kamas < amount)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.insufficient_kamas");

            fromMember.Session.State.Kamas -= amount;
            toMember.Session.State.Kamas = checked(toMember.Session.State.Kamas + amount);
            _bridge.SaveCharacter(fromMember.Session);
            _bridge.SaveCharacter(toMember.Session);

            await _bridge.NotifyKamasAsync(fromMember.Session);
            await _bridge.NotifyKamasAsync(toMember.Session);

            return QoLProtocol.OkMessage("dofus_qol.inv.moved_kamas", amount);
        }
    }

    public async Task<ServerModControlResponse> GatherItemsAsync(long accountId, long targetCharId, string? categoryFilter)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveGatherItems)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (targetCharId <= 0)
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

            if (string.Equals(categoryFilter?.Trim(), "equipped", StringComparison.OrdinalIgnoreCase))
                return QoLProtocol.OkMessage("dofus_qol.inv.gather_nothing");

            string normalizedCategory = NormalizeCategory(categoryFilter);
            long freePods = Math.Max(0, _bridge.Capacity(target.Session.State) - _bridge.Carried(target.Session.State));
            int movedUnits = 0;
            int skippedPods = 0;
            var touchedSessions = new HashSet<GameSession>();

            foreach (var source in members)
            {
                if (source.Session.CharacterId == targetCharId) continue;
                if (source.Session.State.IsInFight) continue;

                var lockedSet = _locks.GetLockedUids(accountId, source.Session.CharacterId);
                var candidates = _bridge.AsSession(source.Session, () =>
                    Equipment.All
                        .Where(i => i.Position == Equipment.Bag && !_bridge.IsInvisible(i.Template))
                        .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                        .ToList());

                foreach (var stack in candidates)
                {
                    if (lockedSet.Contains(stack.Uid)) continue;
                    if (_bridge.IsCharacterBound(stack.Effects)) continue;

                    if (normalizedCategory != "all")
                    {
                        var (_, cat) = _bridge.GetItemCategory(stack.Template);
                        if (!string.Equals(cat, normalizedCategory, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }

                    int unitWeight = _bridge.ItemWeight(stack.Template);
                    int qtyToMove = unitWeight <= 0
                        ? stack.Quantity
                        : (int)Math.Min(stack.Quantity, freePods / unitWeight);

                    if (qtyToMove <= 0)
                    {
                        skippedPods++;
                        continue;
                    }

                    var given = _bridge.GiveStack(source.Session, stack.Uid, qtyToMove);
                    if (given == null) continue;

                    var received = _bridge.ReceiveStack(target.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                    if (received == null)
                    {
                        _bridge.ReceiveStack(source.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                        continue;
                    }

                    freePods -= (long)unitWeight * qtyToMove;
                    movedUnits += qtyToMove;
                    if (qtyToMove < stack.Quantity)
                        skippedPods++;

                    touchedSessions.Add(source.Session);
                    touchedSessions.Add(target.Session);
                    await _bridge.NotifyPacketAsync(source.Session, given.Value.Opcode, given.Value.Body);
                    await _bridge.NotifyPacketAsync(target.Session, received.Value.Opcode, received.Value.Body);
                }
            }

            foreach (var s in touchedSessions)
                await _bridge.NotifyPodsAsync(s);

            if (movedUnits == 0 && skippedPods == 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.gather_nothing");

            if (skippedPods > 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.gather_partial", movedUnits, skippedPods);

            return QoLProtocol.OkMessage("dofus_qol.inv.gather_success", movedUnits);
        }
    }

    public async Task<ServerModControlResponse> SendToHeroAsync(
        long accountId, long fromCharId, long toCharId, string? category, List<long>? objectUids)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveSendToHero)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (fromCharId <= 0 || toCharId <= 0 || fromCharId == toCharId)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var fromMember = members.FirstOrDefault(m => m.Session.CharacterId == fromCharId);
            var toMember = members.FirstOrDefault(m => m.Session.CharacterId == toCharId);
            if (fromMember.Session == null || toMember.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (fromMember.Session.State.IsInFight || toMember.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            HashSet<long>? uidFilter = objectUids is { Count: > 0 } ? new HashSet<long>(objectUids) : null;
            if (uidFilter == null && string.Equals(category?.Trim(), "equipped", StringComparison.OrdinalIgnoreCase))
                return QoLProtocol.OkMessage("dofus_qol.inv.send_nothing");

            string normalizedCategory = NormalizeCategory(category);
            var lockedSet = _locks.GetLockedUids(accountId, fromCharId);

            var candidates = _bridge.AsSession(fromMember.Session, () =>
                Equipment.All
                    .Where(i => i.Position == Equipment.Bag && !_bridge.IsInvisible(i.Template))
                    .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                    .ToList());

            long freePods = Math.Max(0, _bridge.Capacity(toMember.Session.State) - _bridge.Carried(toMember.Session.State));
            int movedUnits = 0;
            int skippedPods = 0;

            foreach (var stack in candidates)
            {
                if (uidFilter != null && !uidFilter.Contains(stack.Uid)) continue;
                if (lockedSet.Contains(stack.Uid)) continue;
                if (_bridge.IsCharacterBound(stack.Effects)) continue;

                if (uidFilter == null && normalizedCategory != "all")
                {
                    var (_, cat) = _bridge.GetItemCategory(stack.Template);
                    if (!string.Equals(cat, normalizedCategory, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                int unitWeight = _bridge.ItemWeight(stack.Template);
                int qtyToMove = unitWeight <= 0
                    ? stack.Quantity
                    : (int)Math.Min(stack.Quantity, freePods / unitWeight);

                if (qtyToMove <= 0)
                {
                    skippedPods++;
                    continue;
                }

                var given = _bridge.GiveStack(fromMember.Session, stack.Uid, qtyToMove);
                if (given == null) continue;

                var received = _bridge.ReceiveStack(toMember.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                if (received == null)
                {
                    _bridge.ReceiveStack(fromMember.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                    continue;
                }

                freePods -= (long)unitWeight * qtyToMove;
                movedUnits += qtyToMove;
                if (qtyToMove < stack.Quantity)
                    skippedPods++;

                await _bridge.NotifyPacketAsync(fromMember.Session, given.Value.Opcode, given.Value.Body);
                await _bridge.NotifyPacketAsync(toMember.Session, received.Value.Opcode, received.Value.Body);
            }

            if (movedUnits > 0)
            {
                await _bridge.NotifyPodsAsync(fromMember.Session);
                await _bridge.NotifyPodsAsync(toMember.Session);
            }

            if (movedUnits == 0 && skippedPods == 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.send_nothing");

            if (skippedPods > 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.send_partial", movedUnits, skippedPods);

            return QoLProtocol.OkMessage("dofus_qol.inv.send_success", movedUnits);
        }
    }

    public async Task<ServerModControlResponse> MoveItemsBatchAsync(
        long accountId, long fromCharId, long toCharId, List<long> objectUids, int requestedQty)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveMultiHeroInventory)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (fromCharId <= 0 || toCharId <= 0 || fromCharId == toCharId || objectUids == null || objectUids.Count == 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var fromMember = members.FirstOrDefault(m => m.Session.CharacterId == fromCharId);
            var toMember = members.FirstOrDefault(m => m.Session.CharacterId == toCharId);
            if (fromMember.Session == null || toMember.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (fromMember.Session.State.IsInFight || toMember.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var uidFilter = new HashSet<long>(objectUids);
            var lockedSet = _locks.GetLockedUids(accountId, fromCharId);
            var candidates = _bridge.AsSession(fromMember.Session, () =>
                Equipment.All
                    .Where(i => uidFilter.Contains(i.Uid) && i.Position == Equipment.Bag && !_bridge.IsInvisible(i.Template))
                    .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                    .ToList());

            long freePods = Math.Max(0, _bridge.Capacity(toMember.Session.State) - _bridge.Carried(toMember.Session.State));
            int movedUnits = 0;
            int skippedPods = 0;

            foreach (var stack in candidates)
            {
                if (lockedSet.Contains(stack.Uid)) continue;
                if (_bridge.IsCharacterBound(stack.Effects)) continue;

                int want = requestedQty <= 0 ? stack.Quantity : Math.Min(requestedQty, stack.Quantity);
                if (want <= 0) continue;

                int unitWeight = _bridge.ItemWeight(stack.Template);
                int qtyToMove = unitWeight <= 0
                    ? want
                    : (int)Math.Min(want, freePods / unitWeight);

                if (qtyToMove <= 0)
                {
                    skippedPods++;
                    continue;
                }

                var given = _bridge.GiveStack(fromMember.Session, stack.Uid, qtyToMove);
                if (given == null) continue;

                var received = _bridge.ReceiveStack(toMember.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                if (received == null)
                {
                    _bridge.ReceiveStack(fromMember.Session, given.Value.Gid, qtyToMove, given.Value.Effects);
                    continue;
                }

                freePods -= (long)unitWeight * qtyToMove;
                movedUnits += qtyToMove;
                if (qtyToMove < want)
                    skippedPods++;

                await _bridge.NotifyPacketAsync(fromMember.Session, given.Value.Opcode, given.Value.Body);
                await _bridge.NotifyPacketAsync(toMember.Session, received.Value.Opcode, received.Value.Body);
            }

            if (movedUnits > 0)
            {
                await _bridge.NotifyPodsAsync(fromMember.Session);
                await _bridge.NotifyPodsAsync(toMember.Session);
            }

            if (movedUnits == 0 && skippedPods == 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.moved_batch_nothing");

            if (skippedPods > 0)
                return QoLProtocol.OkMessage("dofus_qol.inv.moved_batch_partial", movedUnits, skippedPods);

            return QoLProtocol.OkMessage("dofus_qol.inv.moved_batch_success", movedUnits);
        }
    }

    public async Task<ServerModControlResponse> ToggleEquipAsync(long accountId, long characterId, long objectUid, string? requestedAction)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveMultiHeroInventory)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (characterId <= 0 || objectUid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == characterId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");

            if (target.Session.State.IsInFight)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var snapshot = _bridge.AsSession(target.Session, () =>
            {
                var found = Equipment.ByUid(objectUid);
                return found == null
                    ? (Found: false, Template: 0, Position: Equipment.Bag, Quantity: 0)
                    : (Found: true, found.Template, found.Position, found.Quantity);
            });

            if (!snapshot.Found || snapshot.Quantity <= 0 || _bridge.IsInvisible(snapshot.Template))
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.invalid_request");

            bool isWorn = Equipment.HoldsOne(snapshot.Position);
            bool isInBag = snapshot.Position == Equipment.Bag;
            if (!isWorn && !isInBag)
                return QoLProtocol.ErrorReply(400, "dofus_qol.inv.error.not_equippable");

            string normalizedAction = (requestedAction ?? "").Trim().ToLowerInvariant();
            if (normalizedAction == "equip" && isWorn)
                return QoLProtocol.OkMessage("dofus_qol.inv.equipped_success");
            if (normalizedAction == "unequip" && isInBag)
                return QoLProtocol.OkMessage("dofus_qol.inv.unequipped_success");

            bool equip = isInBag;
            if (equip)
            {
                int? slot = _bridge.ResolveEquipSlot(target.Session, snapshot.Template);
                if (!slot.HasValue)
                    return QoLProtocol.ErrorReply(400, "dofus_qol.inv.error.not_equippable");

                string? blockReasonKey = null;
                object[] blockArgs = Array.Empty<object>();

                _bridge.AsSession(target.Session, () =>
                {
                    int reqLevel = DatabaseManager.ItemLevelRequirement(snapshot.Template);
                    if (reqLevel > target.Session.State.CharacterLevel)
                    {
                        blockReasonKey = "dofus_qol.inv.error.level_too_low";
                        blockArgs = [reqLevel];
                        return 0;
                    }

                    if ((ItemSets.SetsOf(snapshot.Template).Count > 0 || Equipment.IsDofus(snapshot.Template))
                        && Equipment.All.Any(i => i.Uid != objectUid
                                               && i.Template == snapshot.Template
                                               && i.Position != slot.Value
                                               && Equipment.IsWorn(i.Position)))
                    {
                        blockReasonKey = "dofus_qol.inv.error.already_equipped_unique";
                        return 0;
                    }

                    string criterion = DatabaseManager.GetItemTemplateCriterion(snapshot.Template);
                    if (!string.IsNullOrWhiteSpace(criterion) && !ItemCriteria.Holds(criterion))
                    {
                        blockReasonKey = "dofus_qol.inv.error.criteria_not_met";
                        return 0;
                    }

                    return 0;
                });

                if (blockReasonKey != null)
                    return QoLProtocol.ErrorReply(409, blockReasonKey, blockArgs);

                bool ok = await EquipmentHandler.MoveItemAsync(target.Session, objectUid, slot.Value, sheet: true);
                if (!ok)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equip_failed");

                return QoLProtocol.OkMessage("dofus_qol.inv.equipped_success");
            }
            else
            {
                bool ok = await EquipmentHandler.MoveItemAsync(target.Session, objectUid, Equipment.Bag, sheet: true);
                if (!ok)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equip_failed");

                return QoLProtocol.OkMessage("dofus_qol.inv.unequipped_success");
            }
        }
    }

    private static string NormalizeCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "all";
        return raw.Trim().ToLowerInvariant() switch
        {
            "equipment" or "consumables" or "resources" or "cosmetics" or "quest" => raw.Trim().ToLowerInvariant(),
            _ => "all"
        };
    }
}
