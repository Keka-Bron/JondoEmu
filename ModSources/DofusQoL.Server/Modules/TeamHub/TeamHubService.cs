using System.Collections.Concurrent;
using DofusQoL.Core;
using DofusQoL.Modules.MultiHeroInventory;
using DofusQoL.Modules.UniversalWorkbench;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;

namespace DofusQoL.Modules.TeamHub;

internal sealed class TeamHubService
{
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AutoHealTurnTimeout = TimeSpan.FromMilliseconds(750);

    private sealed class ConsumableStack
    {
        public required Equipment.Item ItemRef { get; init; }
        public long Uid { get; init; }
        public int Gid { get; init; }
        public int RemainingQty { get; set; }
        public int MinHeal { get; init; }
        public int MaxHeal { get; init; }
        public int EnergyMin { get; init; }
        public int EnergyMax { get; init; }
        public bool Locked { get; init; }
    }

    private sealed record LastHealRecord(
        DateTime TimestampUtc,
        bool IsAutomatic,
        int HealedMembers,
        int ConsumedUnits,
        int TotalHpRestored,
        string ReasonKey);

    private readonly QoLSettings _settings;
    private readonly ServerBridge _bridge;
    private readonly LockRepository _locks;
    private readonly TeamHubRepository _repo;
    private readonly FreeDungeonEntryManager _freeDungeonEntry;
    private readonly UniversalWorkbenchManager _universalWorkbench;
    private readonly AccountJobsWatcher _accountJobsWatcher;
    private readonly Action<string> _log;
    private readonly ConcurrentDictionary<long, LastHealRecord> _lastHealByAccount = new();

    public TeamHubService(
        QoLSettings settings,
        ServerBridge bridge,
        LockRepository locks,
        TeamHubRepository repo,
        FreeDungeonEntryManager freeDungeonEntry,
        UniversalWorkbenchManager universalWorkbench,
        AccountJobsWatcher accountJobsWatcher,
        Action<string> log)
    {
        _settings = settings;
        _bridge = bridge;
        _locks = locks;
        _repo = repo;
        _freeDungeonEntry = freeDungeonEntry;
        _universalWorkbench = universalWorkbench;
        _accountJobsWatcher = accountJobsWatcher;
        _log = log;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // REMOTE ACCOUNT BANK
    // ─────────────────────────────────────────────────────────────────────────

    public ServerModControlResponse GetBankState(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRemoteBank)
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

            long realAccount = _bridge.AccountOf(master);
            long bankKamas = Bank.KamasOf(realAccount);
            var bankStored = Bank.ItemsOf(realAccount);

            var bankItems = bankStored.Select(s =>
            {
                var (typeId, category) = _bridge.GetItemCategory(s.Gid);
                var parsedEffects = Equipment.ParseEffects(s.Effects);
                return new
                {
                    uid = s.Uid,
                    gid = s.Gid,
                    quantity = s.Quantity,
                    typeId,
                    category,
                    level = _bridge.ItemLevel(s.Gid),
                    unitWeight = _bridge.ItemWeight(s.Gid),
                    effects = MapEffectsDto(parsedEffects)
                };
            }).ToArray();

            var members = _bridge.GetTeamMembers(master);
            var heroDtos = new List<object>(members.Count);
            foreach (var m in members)
            {
                var session = m.Session;
                long charId = session.CharacterId;
                var lockedSet = _locks.GetLockedUids(accountId, charId);

                var bagItems = _bridge.AsSession(session, () =>
                    Equipment.All
                        .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                        .OrderBy(i => i.Uid)
                        .Select(i =>
                        {
                            var (typeId, category) = _bridge.GetItemCategory(i.Template);
                            var effArr = i.Effects.ToArray();
                            return new
                            {
                                uid = i.Uid,
                                gid = i.Template,
                                quantity = i.Quantity,
                                typeId,
                                category,
                                level = _bridge.ItemLevel(i.Template),
                                unitWeight = _bridge.ItemWeight(i.Template),
                                locked = lockedSet.Contains(i.Uid),
                                characterBound = _bridge.IsCharacterBound(effArr),
                                effects = MapEffectsDto(effArr)
                            };
                        })
                        .ToArray());

                heroDtos.Add(new
                {
                    characterId = charId,
                    name = session.State.CharacterName ?? "",
                    level = session.State.CharacterLevel,
                    isMaster = m.IsMaster,
                    inFight = session.State.IsInFight,
                    kamas = session.State.Kamas,
                    podsCarried = _bridge.Carried(session.State),
                    podsCapacity = _bridge.Capacity(session.State),
                    bagItems
                });
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                bankKamas,
                bankItems,
                heroes = heroDtos
            });
        }
    }

    public async Task<ServerModControlResponse> DepositBankItemAsync(long accountId, long heroId, long uid, int quantity)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRemoteBank)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (heroId <= 0 || uid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == heroId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");
            if (target.Session.State.IsInFight || target.Session.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var item = _bridge.AsSession(target.Session, () => Equipment.ByUid(uid));
            if (item == null || item.Quantity <= 0 || _bridge.IsInvisible(item.Template))
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.invalid_request");
            if (item.Position != Equipment.Bag)
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.equipped_item");
            if (_locks.IsLocked(accountId, heroId, uid))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.item_locked");
            if (_bridge.IsCharacterBound(item.Effects))
                return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.character_bound");

            int qty = quantity <= 0 ? item.Quantity : Math.Min(quantity, item.Quantity);
            long realAccount = _bridge.AccountOf(target.Session);

            var deposit = await Bank.DepositAsync(realAccount, heroId, uid, qty).ConfigureAwait(false);
            if (deposit == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.bank_transfer_failed");

            _bridge.AsSession(target.Session, () =>
            {
                Equipment.Remove(deposit.FromUid, deposit.Moved);
                return 0;
            });
            _bridge.RefreshLegacyInventory(target.Session);

            if (deposit.LeftInBag <= 0)
                await _bridge.NotifyObjectDeletedAsync(target.Session, uid).ConfigureAwait(false);
            else
                await _bridge.NotifyObjectQuantityAsync(target.Session, uid, deposit.LeftInBag).ConfigureAwait(false);

            await _bridge.NotifyPodsAsync(target.Session).ConfigureAwait(false);
            await _bridge.NotifyBankWindowsAsync(realAccount).ConfigureAwait(false);

            return QoLProtocol.OkMessage("dofus_qol.hub.bank_deposited", deposit.Moved);
        }
    }

    public async Task<ServerModControlResponse> WithdrawBankItemAsync(long accountId, long heroId, long bankUid, int quantity)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRemoteBank)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (heroId <= 0 || bankUid <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == heroId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");
            if (target.Session.State.IsInFight || target.Session.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long realAccount = _bridge.AccountOf(target.Session);
            var bankEntry = Bank.ItemsOf(realAccount).FirstOrDefault(i => i.Uid == bankUid);
            if (bankEntry == null || bankEntry.Quantity <= 0)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.invalid_request");

            int wanted = quantity <= 0 ? bankEntry.Quantity : Math.Min(quantity, bankEntry.Quantity);
            int unitWeight = _bridge.ItemWeight(bankEntry.Gid);
            long freePods = Math.Max(0, _bridge.Capacity(target.Session.State) - _bridge.Carried(target.Session.State));
            if (unitWeight > 0)
            {
                long maxByPods = freePods / unitWeight;
                if (maxByPods <= 0)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.inv.error.pods_exceeded", freePods, (long)unitWeight * wanted);
                if (wanted > maxByPods)
                    wanted = (int)maxByPods;
            }

            var withdrawal = await Bank.WithdrawAsync(realAccount, heroId, bankUid, wanted).ConfigureAwait(false);
            if (withdrawal == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.bank_transfer_failed");

            _bridge.AsSession(target.Session, () =>
            {
                Equipment.Add(withdrawal.InBag.Uid, withdrawal.InBag.Gid, withdrawal.Moved, Equipment.Bag, withdrawal.InBag.Effects);
                return 0;
            });
            _bridge.RefreshLegacyInventory(target.Session);

            if (withdrawal.Merged)
                await _bridge.NotifyObjectQuantityAsync(target.Session, withdrawal.InBag.Uid, withdrawal.InBag.Quantity).ConfigureAwait(false);
            else
                await _bridge.NotifyStoredItemAddedAsync(target.Session, withdrawal.InBag).ConfigureAwait(false);

            await _bridge.NotifyPodsAsync(target.Session).ConfigureAwait(false);
            await _bridge.NotifyBankWindowsAsync(realAccount).ConfigureAwait(false);

            return QoLProtocol.OkMessage("dofus_qol.hub.bank_withdrawn", withdrawal.Moved);
        }
    }

    public async Task<ServerModControlResponse> DepositBankBatchAsync(
        long accountId,
        long heroId,
        string mode,
        string categoryFilter)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRemoteBank)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (heroId <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == heroId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");
            if (target.Session.State.IsInFight || target.Session.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long realAccount = _bridge.AccountOf(target.Session);
            bool existingOnly = string.Equals(mode, "existing_in_bank", StringComparison.OrdinalIgnoreCase);
            HashSet<int>? existingBankGids = existingOnly
                ? Bank.ItemsOf(realAccount).Select(i => i.Gid).ToHashSet()
                : null;

            var lockedSet = _locks.GetLockedUids(accountId, heroId);
            var bagSnapshot = _bridge.AsSession(target.Session, () =>
                Equipment.All
                    .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                    .OrderBy(i => i.Uid)
                    .Select(i => (i.Uid, i.Template, i.Quantity, Effects: i.Effects.ToArray()))
                    .ToList());

            int movedStacks = 0;
            int movedUnits = 0;
            int skippedLocked = 0;
            int skippedBound = 0;
            var notifications = new List<(long Uid, int Left)>();

            foreach (var it in bagSnapshot)
            {
                if (!string.IsNullOrEmpty(categoryFilter)
                    && !string.Equals(categoryFilter, "all", StringComparison.OrdinalIgnoreCase))
                {
                    var (_, cat) = _bridge.GetItemCategory(it.Template);
                    if (!string.Equals(cat, categoryFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                if (existingBankGids != null && !existingBankGids.Contains(it.Template))
                    continue;

                if (lockedSet.Contains(it.Uid))
                {
                    skippedLocked++;
                    continue;
                }

                if (_bridge.IsCharacterBound(it.Effects))
                {
                    skippedBound++;
                    continue;
                }

                var deposit = await Bank.DepositAsync(realAccount, heroId, it.Uid, it.Quantity).ConfigureAwait(false);
                if (deposit == null) continue;

                _bridge.AsSession(target.Session, () =>
                {
                    Equipment.Remove(deposit.FromUid, deposit.Moved);
                    return 0;
                });

                movedStacks++;
                movedUnits += deposit.Moved;
                notifications.Add((it.Uid, deposit.LeftInBag));
            }

            if (movedStacks == 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.bank_nothing_to_deposit");

            _bridge.RefreshLegacyInventory(target.Session);
            foreach (var (uid, left) in notifications)
            {
                if (left <= 0)
                    await _bridge.NotifyObjectDeletedAsync(target.Session, uid).ConfigureAwait(false);
                else
                    await _bridge.NotifyObjectQuantityAsync(target.Session, uid, left).ConfigureAwait(false);
            }

            await _bridge.NotifyPodsAsync(target.Session).ConfigureAwait(false);
            await _bridge.NotifyBankWindowsAsync(realAccount).ConfigureAwait(false);

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                movedStacks,
                movedUnits,
                skippedLocked,
                skippedBound,
                messageKey = "dofus_qol.hub.bank_batch_deposited",
                messageArgs = new object[] { movedStacks, movedUnits }
            });
        }
    }

    public async Task<ServerModControlResponse> MoveBankKamasAsync(long accountId, long heroId, long amount)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveRemoteBank)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (heroId <= 0 || amount == 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var members = _bridge.GetTeamMembers(master);
            var target = members.FirstOrDefault(m => m.Session.CharacterId == heroId);
            if (target.Session == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.error.character_not_in_team");
            if (target.Session.State.IsInFight || target.Session.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long realAccount = _bridge.AccountOf(target.Session);
            var moved = await Bank.MoveKamasAsync(realAccount, heroId, target.Session.State.Kamas, amount).ConfigureAwait(false);
            if (moved == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.bank_kamas_unavailable");

            target.Session.State.Kamas -= moved.Value.Moved;
            _bridge.SaveCharacter(target.Session);
            await _bridge.NotifyKamasAsync(target.Session).ConfigureAwait(false);
            await _bridge.NotifyBankWindowsAsync(realAccount).ConfigureAwait(false);

            string msgKey = moved.Value.Moved > 0 ? "dofus_qol.hub.bank_kamas_deposited" : "dofus_qol.hub.bank_kamas_withdrawn";
            return QoLProtocol.OkMessage(msgKey, Math.Abs(moved.Value.Moved));
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QUICK TRAVEL (ZAAPS & HAVEN BAG)
    // ─────────────────────────────────────────────────────────────────────────

    public ServerModControlResponse GetTravelState(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveQuickTravel)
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

            long currentMapId = master.MapId;
            bool inHavenBag = Merkasako.IsHavenBag(currentMapId);
            long entryMapId = master.State.HavenBagEntryMapId > 0
                ? master.State.HavenBagEntryMapId
                : HavenBagStore.EntryOf(master.CharacterId).MapId;
            long savedMapId = SavedPositions.Of(master.CharacterId);
            if (savedMapId <= 0 || MapManager.GetMapInfo(savedMapId) == null)
                savedMapId = CharacterCreationHandler.StartingMap;

            long refFromMap = inHavenBag
                ? (entryMapId > 0 && !Merkasako.IsHavenBag(entryMapId) ? entryMapId : savedMapId)
                : currentMapId;

            var curMapInfo = MapManager.GetMapInfo(inHavenBag && entryMapId > 0 ? entryMapId : currentMapId);
            int curSubAreaId = curMapInfo?.SubAreaId ?? DatabaseManager.SubAreaOfMap(currentMapId);
            string curSubAreaName = curSubAreaId > 0 ? DatabaseManager.GetSubAreaName(curSubAreaId) : "";

            var known = _bridge.GetKnownZaapMaps(master.CharacterId);
            var favorites = _repo.GetFavoriteZaaps(accountId);
            int level = master.State.CharacterLevel;

            bool currentMapHasZaap = !inHavenBag && Interactives.WaypointOf(currentMapId) is { Activated: true };

            var zaapDtos = new List<object>();
            string savedSubAreaName = "";
            int savedSubAreaId = 0;

            foreach (var wp in Interactives.Waypoints)
            {
                if (!wp.Activated) continue;
                var info = MapManager.GetMapInfo(wp.MapId);
                if (info == null) continue;
                if (!Interactives.ZaapElements(wp.MapId).Exists(e => !Interactives.IsVestige(wp.MapId, e)))
                    continue;
                if (wp.MapId != currentMapId && !known.Contains(wp.MapId))
                    continue;

                bool isFav = favorites.Contains(wp.MapId);
                bool isSaved = wp.MapId == savedMapId;
                bool isCurrent = !inHavenBag && wp.MapId == currentMapId;
                bool frigostLocked = _bridge.IsFrigostLocked(wp.SubAreaId, level);
                long cost = isCurrent ? 0L : _bridge.GetZaapCost(refFromMap, wp.MapId);
                string subName = DatabaseManager.GetSubAreaName(wp.SubAreaId);

                if (isSaved)
                {
                    savedSubAreaId = wp.SubAreaId;
                    savedSubAreaName = subName;
                }

                zaapDtos.Add(new
                {
                    mapId = wp.MapId,
                    subAreaId = wp.SubAreaId,
                    subAreaName = subName,
                    posX = info.PosX,
                    posY = info.PosY,
                    level = Interactives.LevelOfSubArea(wp.SubAreaId),
                    cost,
                    isFavorite = isFav,
                    isSaved,
                    isCurrent,
                    frigostLocked
                });
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                inFight = master.State.IsInFight || master.State.FightId != 0,
                level,
                kamas = master.State.Kamas,
                currentMapId,
                currentSubAreaId = curSubAreaId,
                currentSubAreaName = curSubAreaName,
                currentX = curMapInfo?.PosX ?? 0,
                currentY = curMapInfo?.PosY ?? 0,
                inHavenBag,
                havenBagMinLevel = MerkasakoHandler.MinimumLevel,
                currentMapHasZaap,
                savedMapId,
                savedSubAreaId,
                savedSubAreaName,
                zaaps = zaapDtos
            });
        }
    }

    public ServerModControlResponse ToggleFavoriteZaap(long accountId, long mapId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveQuickTravel)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (mapId <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        bool favorite = _repo.ToggleFavoriteZaap(accountId, mapId);
        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            mapId,
            favorite,
            messageKey = favorite ? "dofus_qol.hub.zaap_favorited" : "dofus_qol.hub.zaap_unfavorited",
            messageArgs = Array.Empty<object>()
        });
    }

    public async Task<ServerModControlResponse> TravelToZaapAsync(long accountId, long targetMapId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveQuickTravel)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        if (targetMapId <= 0)
            return QoLProtocol.ErrorReply(400, "dofus_qol.error.invalid_request");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null || master.Stream == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (!master.IsInWorld || master.Stream == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");
            if (master.State.IsInFight || master.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            using var ctx = SessionContext.Push(master);

            if (_bridge.IsJailed(master))
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.jailed");

            if (await _bridge.IsConquestBlockedAsync(master, ConquestHandler.NoTeleportInAWar).ConfigureAwait(false))
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.action_blocked");

            var waypoint = Interactives.WaypointOf(targetMapId);
            if (waypoint is not { Activated: true }
                || !Interactives.ZaapElements(targetMapId).Exists(e => !Interactives.IsVestige(targetMapId, e))
                || MapManager.GetMapInfo(targetMapId) == null)
                return QoLProtocol.ErrorReply(404, "dofus_qol.hub.error.zaap_unavailable");

            var known = _bridge.GetKnownZaapMaps(master.CharacterId);
            if (targetMapId != master.MapId && !known.Contains(targetMapId))
                return QoLProtocol.ErrorReply(403, "dofus_qol.hub.error.zaap_undiscovered");

            int targetSubArea = DatabaseManager.SubAreaOfMap(targetMapId);
            if (_bridge.IsFrigostLocked(targetSubArea, master.State.CharacterLevel))
                return QoLProtocol.ErrorReply(403, "dofus_qol.hub.error.frigost_locked", 50);

            bool wasInHavenBag = Merkasako.IsHavenBag(master.MapId);
            long entryMapId = master.State.HavenBagEntryMapId > 0
                ? master.State.HavenBagEntryMapId
                : HavenBagStore.EntryOf(master.CharacterId).MapId;
            long savedMapId = SavedPositions.Of(master.CharacterId);
            if (savedMapId <= 0 || MapManager.GetMapInfo(savedMapId) == null)
                savedMapId = CharacterCreationHandler.StartingMap;

            long fromCostMap = wasInHavenBag
                ? (entryMapId > 0 && !Merkasako.IsHavenBag(entryMapId) ? entryMapId : savedMapId)
                : master.MapId;
            long cost = (!wasInHavenBag && targetMapId == master.MapId) ? 0L : _bridge.GetZaapCost(fromCostMap, targetMapId);

            if (master.State.Kamas < cost)
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.insufficient_kamas_travel", cost);

            await _bridge.CancelGatheringAsync(master).ConfigureAwait(false);

            var previousMap = master.Map;
            master.State.Kamas -= cost;
            master.State.MapId = targetMapId;
            master.State.CellId = _bridge.GetZaapArrivalCell(targetMapId);
            if (wasInHavenBag)
            {
                master.State.HavenBagEntryMapId = 0;
                master.State.HavenBagEntryCell = 0;
            }
            DatabaseManager.SaveCurrentCharacter();

            await PartyFollowHandler.LeaderTravelledAsync(master).ConfigureAwait(false);
            await SessionRegistry.AnunciarMudanzaAsync(master, previousMap).ConfigureAwait(false);

            if (wasInHavenBag)
            {
                master.State.HavenBagOwnerId = 0;
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(master.Stream, ConnectionProtocol.BuildActorLeft(master.CharacterId)).ConfigureAwait(false);
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(master.Stream, ConnectionProtocol.Push(Op.Kml)).ConfigureAwait(false);
                await Jondo.Protocol.NetworkMessage.WriteFrameAsync(master.Stream, ConnectionProtocol.Push(Op.Kmp)).ConfigureAwait(false);
            }

            await _bridge.NotifyZaapArrivalPacketsAsync(master, targetMapId).ConfigureAwait(false);

            string destName = DatabaseManager.GetSubAreaName(targetSubArea);
            _log($"[TeamHub] {master.State.CharacterName} travelled via Zaap to {destName} ({targetMapId}) for {cost} kamas.");
            return QoLProtocol.OkMessage("dofus_qol.hub.zaap_travelled", destName, cost);
        }
    }

    public async Task<ServerModControlResponse> SaveCurrentZaapAsync(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveQuickTravel)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null || master.Stream == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (master.State.IsInFight || master.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            long here = master.MapId;
            if (Merkasako.IsHavenBag(here) || Interactives.WaypointOf(here) is not { Activated: true })
                return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.must_be_at_zaap");

            SavedPositions.Save(master.CharacterId, here);
            await master.SendAsync(new Jondo.Unity.Protocol.Game.TextInformationEvent(
                Jondo.Unity.Protocol.Game.TextInformationType.TextInformationMessage,
                SavedPositions.SavedMessage,
                [])).ConfigureAwait(false);

            string subName = DatabaseManager.GetSubAreaName(DatabaseManager.SubAreaOfMap(here));
            return QoLProtocol.OkMessage("dofus_qol.hub.zaap_saved_ok", subName);
        }
    }

    public async Task<ServerModControlResponse> ToggleHavenBagAsync(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveQuickTravel)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        if (!_bridge.TryAcquireTurn(master, TurnTimeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            var (ok, key) = await _bridge.ToggleHavenBagAsync(master).ConfigureAwait(false);
            if (!ok)
                return QoLProtocol.ErrorReply(409, key);
            return QoLProtocol.OkMessage(key);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TEAM UTILITIES (ALMANAX + CONSUMABLE AUTO-HEAL)
    // ─────────────────────────────────────────────────────────────────────────

    public ServerModControlResponse GetUtilitiesState(long accountId)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveTeamUtilities && !flags.EffectiveDungeonSkip && !flags.EffectiveFreeDungeonEntry && !flags.EffectiveUniversalWorkbench && !flags.EffectiveAccountWideJobs)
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

            bool dungeonSkipEnabled = _repo.GetDungeonSkipEnabled(accountId);
            bool freeDungeonEntryEnabled = flags.EffectiveFreeDungeonEntry && _freeDungeonEntry.IsActive;
            bool universalWorkbenchEnabled = flags.EffectiveUniversalWorkbench && _repo.GetUniversalWorkbenchEnabled(accountId);
            bool accountWideJobsEnabled = flags.EffectiveAccountWideJobs && _repo.GetAccountWideJobsEnabled(accountId);

            if (!flags.EffectiveTeamUtilities)
            {
                return QoLProtocol.JsonReply(200, new
                {
                    ok = true,
                    flags = flags.ToWirePayload(),
                    dungeonSkipEnabled,
                    freeDungeonEntryEnabled,
                    universalWorkbenchEnabled,
                    accountWideJobsEnabled,
                    autoHealEnabled = false,
                    almanax = new
                    {
                        available = false,
                        dayId = 0,
                        questId = 0,
                        saintId = 0,
                        dateText = "",
                        offeringGid = 0,
                        offeringCount = 0,
                        teamBagOfferingQty = 0L,
                        bankOfferingQty = 0L,
                        bonuses = Array.Empty<object>(),
                        heroes = Array.Empty<object>()
                    },
                    teamLife = Array.Empty<object>(),
                    leaderConsumables = Array.Empty<object>(),
                    lastHeal = (object?)null
                });
            }

            long realAccount = _bridge.AccountOf(master);
            var members = _bridge.GetTeamMembers(master);

            // 1. Daily Almanax
            Almanax.Load();
            var today = Almanax.Today();
            var parisDate = Jondo.Unity.World.Quests.QuestCriterion.OnParisClock(Almanax.Clock());

            int offeringGid = 0;
            int offeringCount = 0;
            if (today != null)
            {
                var step = Quests.Book?.Of(today.QuestId)?.Steps.FirstOrDefault();
                var bring = step?.Objectives.FirstOrDefault(o => o.ConsumesItems && o.NpcId == Almanax.Giver);
                if (bring != null)
                {
                    offeringGid = bring.ItemId;
                    offeringCount = Math.Max(1, bring.ItemCount);
                }
            }

            long teamBagOfferingQty = 0;
            long bankOfferingQty = offeringGid > 0
                ? Bank.ItemsOf(realAccount).Where(i => i.Gid == offeringGid).Sum(i => (long)i.Quantity)
                : 0;

            var almanaxHeroes = new List<object>(members.Count);
            foreach (var m in members)
            {
                long charId = m.Session.CharacterId;
                int charQty = offeringGid > 0
                    ? _bridge.AsSession(m.Session, () => Equipment.HowMany(offeringGid))
                    : 0;
                teamBagOfferingQty += charQty;

                bool doneToday = today != null && Almanax.OfferedToday(m.Session.State.AchievementTallies, today.QuestId);
                bool inProgress = today != null && (m.Session.State.Quests?.Active(today.QuestId) == true);
                bool tooLow = m.Session.State.CharacterLevel < 20;

                almanaxHeroes.Add(new
                {
                    characterId = charId,
                    name = m.Session.State.CharacterName ?? "",
                    level = m.Session.State.CharacterLevel,
                    isMaster = m.IsMaster,
                    bagQty = charQty,
                    doneToday,
                    inProgress,
                    tooLow
                });
            }

            var bonuses = today?.Bonuses.Select(b => new
            {
                type = b.Type,
                amount = b.Amount
            }).ToArray() ?? [];

            // 2. Team Life & Leader Consumables
            var teamLifeDtos = new List<object>(members.Count);
            foreach (var m in members)
            {
                var (curHp, maxHp, missingHp) = _bridge.GetCharacterLife(m.Session);
                teamLifeDtos.Add(new
                {
                    characterId = m.Session.CharacterId,
                    name = m.Session.State.CharacterName ?? "",
                    isMaster = m.IsMaster,
                    inFight = m.Session.State.IsInFight,
                    currentHp = curHp,
                    maxHp,
                    missingHp
                });
            }

            var leaderLocked = _locks.GetLockedUids(accountId, master.CharacterId);
            var consumables = _bridge.AsSession(master, () =>
            {
                var list = new List<ConsumableStack>();
                foreach (var it in Equipment.All)
                {
                    if (it.Position != Equipment.Bag || it.Quantity <= 0 || _bridge.IsInvisible(it.Template))
                        continue;
                    if (_bridge.TryGetPureLifeConsumable(it.Template, out int minH, out int maxH, out int eMin, out int eMax))
                    {
                        list.Add(new ConsumableStack
                        {
                            ItemRef = it,
                            Uid = it.Uid,
                            Gid = it.Template,
                            RemainingQty = it.Quantity,
                            MinHeal = minH,
                            MaxHeal = maxH,
                            EnergyMin = eMin,
                            EnergyMax = eMax,
                            Locked = leaderLocked.Contains(it.Uid)
                        });
                    }
                }
                return list;
            })
            .OrderBy(c => c.MinHeal)
            .ThenBy(c => c.MaxHeal)
            .ThenBy(c => c.Gid)
            .Select(c => new
            {
                uid = c.Uid,
                gid = c.Gid,
                quantity = c.RemainingQty,
                minHeal = c.MinHeal,
                maxHeal = c.MaxHeal,
                locked = c.Locked
            })
            .ToArray();

            bool autoHealEnabled = _repo.GetAutoHealEnabled(accountId);
            _lastHealByAccount.TryGetValue(accountId, out var lastHeal);

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                flags = flags.ToWirePayload(),
                dungeonSkipEnabled,
                freeDungeonEntryEnabled,
                universalWorkbenchEnabled,
                accountWideJobsEnabled,
                autoHealEnabled,
                almanax = new
                {
                    available = today != null,
                    dayId = today?.Id ?? 0,
                    questId = today?.QuestId ?? 0,
                    saintId = today?.Saint ?? 0,
                    dateText = parisDate.ToString("dd/MM/yyyy"),
                    offeringGid,
                    offeringCount,
                    teamBagOfferingQty,
                    bankOfferingQty,
                    bonuses,
                    heroes = almanaxHeroes
                },
                teamLife = teamLifeDtos,
                leaderConsumables = consumables,
                lastHeal = lastHeal == null ? null : new
                {
                    timestampUtc = lastHeal.TimestampUtc.ToString("HH:mm:ss"),
                    isAutomatic = lastHeal.IsAutomatic,
                    healedMembers = lastHeal.HealedMembers,
                    consumedUnits = lastHeal.ConsumedUnits,
                    totalHpRestored = lastHeal.TotalHpRestored,
                    reasonKey = lastHeal.ReasonKey
                }
            });
        }
    }

    public ServerModControlResponse SetAutoHealEnabled(long accountId, bool enabled)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveTeamUtilities)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        _repo.SetAutoHealEnabled(accountId, enabled);
        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            autoHealEnabled = enabled,
            messageKey = enabled ? "dofus_qol.hub.auto_heal_enabled_msg" : "dofus_qol.hub.auto_heal_disabled_msg",
            messageArgs = Array.Empty<object>()
        });
    }

    public ServerModControlResponse SetDungeonSkipEnabled(long accountId, bool enabled)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveDungeonSkip)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        _repo.SetDungeonSkipEnabled(accountId, enabled);
        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            dungeonSkipEnabled = enabled,
            messageKey = enabled ? "dofus_qol.hub.dungeon_skip_enabled_msg" : "dofus_qol.hub.dungeon_skip_disabled_msg",
            messageArgs = Array.Empty<object>()
        });
    }

    public ServerModControlResponse SetFreeDungeonEntryEnabled(long accountId, bool enabled)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveFreeDungeonEntry)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        _repo.SetFreeDungeonEntryEnabled(accountId, enabled);
        _freeDungeonEntry.Apply(enabled);
        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            freeDungeonEntryEnabled = _freeDungeonEntry.IsActive,
            messageKey = _freeDungeonEntry.IsActive ? "dofus_qol.hub.free_dungeon_enabled_msg" : "dofus_qol.hub.free_dungeon_disabled_msg",
            messageArgs = Array.Empty<object>()
        });
    }

    public ServerModControlResponse SetUniversalWorkbenchEnabled(long accountId, bool enabled)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveUniversalWorkbench)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        _repo.SetUniversalWorkbenchEnabled(accountId, enabled);
        _universalWorkbench.SyncFromSettings();
        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            universalWorkbenchEnabled = enabled,
            messageKey = enabled ? "dofus_qol.hub.workbench_enabled_msg" : "dofus_qol.hub.workbench_disabled_msg",
            messageArgs = Array.Empty<object>()
        });
    }

    public async Task<ServerModControlResponse> SetAccountWideJobsEnabledAsync(long accountId, bool enabled)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveAccountWideJobs)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        _repo.SetAccountWideJobsEnabled(accountId, enabled);
        if (enabled)
            await _accountJobsWatcher.SyncAccountNowAsync(accountId).ConfigureAwait(false);
        else
            _accountJobsWatcher.InvalidateAccount(accountId);

        return QoLProtocol.JsonReply(200, new
        {
            ok = true,
            accountWideJobsEnabled = enabled,
            messageKey = enabled ? "dofus_qol.hub.account_jobs_enabled_msg" : "dofus_qol.hub.account_jobs_disabled_msg",
            messageArgs = Array.Empty<object>()
        });
    }

    public async Task<ServerModControlResponse> HealTeamWithLeaderConsumablesAsync(long accountId, bool isAutomatic)
    {
        var flags = _settings.Snapshot;
        if (!flags.EffectiveTeamUtilities)
            return QoLProtocol.ErrorReply(403, "dofus_qol.error.feature_disabled");

        var master = _bridge.FindMasterSession(accountId);
        if (master == null || master.Stream == null)
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");

        var timeout = isAutomatic ? AutoHealTurnTimeout : TurnTimeout;
        if (!_bridge.TryAcquireTurn(master, timeout, out var turn))
            return QoLProtocol.ErrorReply(409, "dofus_qol.error.busy");

        using (turn)
        {
            if (!master.IsInWorld || master.Stream == null)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.not_in_world");
            if (master.State.IsInFight || master.State.FightId != 0)
                return QoLProtocol.ErrorReply(409, "dofus_qol.error.in_fight");

            var now = DateTime.UtcNow;
            var members = _bridge.GetTeamMembers(master);
            var wounded = new List<(GameSession Session, int Missing)>();
            foreach (var m in members)
            {
                if (m.Session.State.IsInFight || m.Session.State.FightId != 0) continue;
                var (_, _, missing) = _bridge.GetCharacterLife(m.Session);
                if (missing > 0)
                    wounded.Add((m.Session, missing));
            }

            if (wounded.Count == 0)
            {
                if (!isAutomatic)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.team_already_full");
                return QoLProtocol.JsonReply(200, new { ok = true, healedMembers = 0, consumedUnits = 0, totalHpRestored = 0 });
            }

            // Collect pure life consumables ONLY from Leader's bag; padlock is explicitly ALLOWED for consumption
            var leaderBag = _bridge.AsSession(master, () =>
                Equipment.All
                    .Where(i => i.Position == Equipment.Bag && i.Quantity > 0 && !_bridge.IsInvisible(i.Template))
                    .Select(i => (Item: i, Uid: i.Uid, Gid: i.Template, Qty: i.Quantity))
                    .ToList());

            var eligible = new List<ConsumableStack>();
            foreach (var entry in leaderBag)
            {
                if (!_bridge.TryGetPureLifeConsumable(entry.Gid, out int minH, out int maxH, out int eMin, out int eMax))
                    continue;
                if (!await _bridge.CheckItemCriterionAsync(master, entry.Item).ConfigureAwait(false))
                    continue;

                eligible.Add(new ConsumableStack
                {
                    ItemRef = entry.Item,
                    Uid = entry.Uid,
                    Gid = entry.Gid,
                    RemainingQty = entry.Qty,
                    MinHeal = minH,
                    MaxHeal = maxH,
                    EnergyMin = eMin,
                    EnergyMax = eMax
                });
            }

            if (eligible.Count == 0)
            {
                // Strict rule: if Leader has no consumables, heal NOBODY.
                _lastHealByAccount[accountId] = new LastHealRecord(
                    DateTime.Now, isAutomatic, 0, 0, 0, "dofus_qol.hub.error.no_leader_consumables");
                if (!isAutomatic)
                    return QoLProtocol.ErrorReply(409, "dofus_qol.hub.error.no_leader_consumables");
                return QoLProtocol.JsonReply(200, new { ok = true, healedMembers = 0, consumedUnits = 0, totalHpRestored = 0, reason = "no_consumables" });
            }

            // Priority: smallest healing consumables first to avoid waste
            eligible.Sort((a, b) =>
            {
                int cmp = a.MinHeal.CompareTo(b.MinHeal);
                if (cmp != 0) return cmp;
                cmp = a.MaxHeal.CompareTo(b.MaxHeal);
                if (cmp != 0) return cmp;
                return a.Gid.CompareTo(b.Gid);
            });

            int lifeBonus = Almanax.BonusPercent(Almanax.BonusType.ConsumableLife, Almanax.Where.Anywhere);
            int energyBonus = Almanax.BonusPercent(Almanax.BonusType.ConsumableEnergy, Almanax.Where.Anywhere);

            int healedMembers = 0;
            int consumedUnits = 0;
            int totalHpRestored = 0;
            int stackIdx = 0;

            foreach (var (memberSession, initialMissing) in wounded)
            {
                int missing = initialMissing;
                int restoredThisMember = 0;
                int energy = Energy.Of(memberSession.CharacterId);

                while (missing > 0 && stackIdx < eligible.Count)
                {
                    var stack = eligible[stackIdx];
                    if (stack.RemainingQty <= 0)
                    {
                        stackIdx++;
                        continue;
                    }

                    bool spent = await _bridge.SpendConsumableOneAsync(master, stack.Uid).ConfigureAwait(false);
                    if (!spent)
                    {
                        stack.RemainingQty = 0;
                        stackIdx++;
                        continue;
                    }

                    stack.RemainingQty--;
                    consumedUnits++;

                    long rolled = stack.MaxHeal > stack.MinHeal
                        ? Random.Shared.Next(stack.MinHeal, stack.MaxHeal + 1)
                        : stack.MinHeal;
                    rolled += rolled * Math.Max(0, lifeBonus) / 100;
                    long scaled = rolled * Math.Clamp(energy, 0, DefeatPenalty.MaxEnergy) / DefeatPenalty.MaxEnergy;
                    int lifeHealed = (int)Math.Min(Math.Max(rolled > 0 ? 1L : 0L, scaled), missing);

                    missing = Math.Max(0, missing - lifeHealed);
                    restoredThisMember += lifeHealed;
                    totalHpRestored += lifeHealed;

                    if (stack.EnergyMin > 0)
                    {
                        int toFull = Math.Max(0, DefeatPenalty.MaxEnergy - energy);
                        if (toFull > 0)
                        {
                            int rolledEnergy = stack.EnergyMax > stack.EnergyMin
                                ? Random.Shared.Next(stack.EnergyMin, stack.EnergyMax + 1)
                                : stack.EnergyMin;
                            int gained = Math.Min(rolledEnergy * (100 + Math.Max(0, energyBonus)) / 100, toFull);
                            if (gained > 0)
                            {
                                energy += gained;
                                Energy.Set(memberSession.CharacterId, energy);
                            }
                        }
                    }

                    RestingLife.Set(memberSession.CharacterId, missing, now);
                    memberSession.State.RegenerationStartedUtc = now;
                }

                if (restoredThisMember > 0)
                {
                    healedMembers++;
                    await _bridge.NotifyLifeUpdatedAsync(memberSession).ConfigureAwait(false);
                }

                if (stackIdx >= eligible.Count)
                    break;
            }

            if (consumedUnits > 0)
            {
                _bridge.RefreshLegacyInventory(master);
                await _bridge.NotifyPodsAsync(master).ConfigureAwait(false);
                _lastHealByAccount[accountId] = new LastHealRecord(
                    DateTime.Now, isAutomatic, healedMembers, consumedUnits, totalHpRestored, "dofus_qol.hub.heal_success");
                _log($"[TeamHub] {(isAutomatic ? "Auto-heal" : "Manual heal")} for account {accountId}: {healedMembers} member(s), +{totalHpRestored} HP using {consumedUnits} leader consumable(s).");
            }

            return QoLProtocol.JsonReply(200, new
            {
                ok = true,
                healedMembers,
                consumedUnits,
                totalHpRestored,
                messageKey = "dofus_qol.hub.heal_success",
                messageArgs = new object[] { healedMembers, totalHpRestored, consumedUnits }
            });
        }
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
