using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace DofusQoL.Core;

internal readonly record struct TeamMemberSession(
    GameSession Session,
    bool IsMaster,
    int Order);

internal readonly record struct GivenStackResult(
    long Uid,
    int Left,
    int Gid,
    string Effects,
    string Opcode,
    byte[] Body);

internal readonly record struct ReceivedStackResult(
    long Uid,
    int Quantity,
    string Opcode,
    byte[] Body);

/// <summary>
/// Non-invasive read/write adapter to Jondo.Unity.Server internals and Heroes companion sessions.
/// Never modifies Heroes or Core source code.
/// </summary>
internal sealed class ServerBridge
{
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly int[] AllEquipSlots = [0, 1, 2, 4, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, Equipment.CompanionSlot];
    private static readonly int[] CrushableGearSlots = [0, 1, 2, 3, 4, 5, 6, 7, 15];

    private IReadOnlyDictionary<int, (int ResultGid, int RequiredQty)>? _runeFusionMap;
    private readonly object _fusionGate = new();

    private readonly ICharacterWorld _characterWorld;
    private readonly IItemWorld _itemWorld;
    private readonly Action<string> _log;

    private readonly MethodInfo? _companionOfMethod;
    private readonly MethodInfo? _characterOnlyMethod;
    private readonly MethodInfo? _blocksTransferMethod;
    private readonly MethodInfo? _tradeGiveMethod;
    private readonly MethodInfo? _tradeReceiveMethod;
    private readonly MethodInfo? _withReferenceMethod;
    private readonly MethodInfo? _purchasedEffectsMethod;
    private readonly MethodInfo? _marketBoughtMethod;
    private readonly MethodInfo? _marketAddedMethod;
    private readonly MethodInfo? _marketPriceChangedMethod;
    private readonly MethodInfo? _offerChangedAsyncMethod;
    private readonly MethodInfo? _notifySellerPaidAsyncMethod;
    private readonly MethodInfo? _refPricesHooksMethod;
    private readonly MethodInfo? _zaapKnownMapsMethod;
    private readonly MethodInfo? _zaapCostBetweenMethod;
    private readonly MethodInfo? _zaapClosedToLevelMethod;
    private readonly MethodInfo? _zaapArrivalCellMethod;
    private readonly MethodInfo? _merkasakoEnterBagMethod;
    private readonly bool _merkasakoEnterBagUsesSession;
    private readonly MethodInfo? _merkasakoExitMethod;
    private readonly bool _merkasakoExitUsesSession;
    private readonly MethodInfo? _conquestHoldsInMethod;
    private readonly bool _conquestHoldsInUsesSession;
    private readonly MethodInfo? _playerPolicyBlocksMethod;
    private readonly bool _playerPolicyBlocksUsesSession;
    private readonly int _playerPolicyBlocksParamCount;
    private readonly int _playerActivityMerkasako;
    private readonly PropertyInfo? _travelWindowProp;
    private readonly MethodInfo? _spendOneAsyncMethod;
    private readonly MethodInfo? _criterionHoldsAsyncMethod;
    private readonly object? _characteristicsLiveInstance;
    private readonly MethodInfo? _characteristicsSendAsyncMethod;
    private readonly MethodInfo? _entryEnvSendDiscoveredMethod;
    private readonly MethodInfo? _serverTimeSnapshotMethod;
    private readonly object? _inventoryMessagesCatalogueInstance;
    private readonly MethodInfo? _inventoryStoredItemMethod;
    private readonly MethodInfo? _jailHoldNoticeMethod;
    private readonly MethodInfo? _gatheringCancelAsyncMethod;
    private readonly MethodInfo? _allowSupersededMapMethod;
    private readonly MethodInfo? _teleportToMapAdmittedMethod;
    private readonly MethodInfo? _dungeonProgressSetRoomMethod;
    private readonly Dictionary<int, int> _typeToCategory = new();
    private readonly Dictionary<int, int> _typeToSuperType = new();
    private readonly ConcurrentDictionary<int, (int TypeId, string Category)> _itemCategoryCache = new();

    public ServerBridge(IServerModHost host)
    {
        _characterWorld = host.GetService<ICharacterWorld>();
        _itemWorld = host.GetService<IItemWorld>();
        _log = host.Log;

        var serverAssembly = typeof(GameSession).Assembly;

        var companionSessionsType = serverAssembly.GetType("Jondo.Unity.Server.Managers.CompanionSessions");
        _companionOfMethod = companionSessionsType?.GetMethod("Of", AnyStatic, [typeof(long)]);

        var itemBindingType = serverAssembly.GetType("Jondo.Unity.Server.Managers.ItemBinding");
        _characterOnlyMethod = itemBindingType?.GetMethod("CharacterOnly", AnyStatic, [typeof(IEnumerable<Equipment.ItemEffect>)]);
        _blocksTransferMethod = itemBindingType?.GetMethod("BlocksTransfer", AnyStatic, [typeof(IEnumerable<Equipment.ItemEffect>), typeof(DateTimeOffset)]);

        _tradeGiveMethod = typeof(TradeHandler).GetMethod("Give", AnyStatic, [typeof(long), typeof(int), typeof(bool)]);
        _tradeReceiveMethod = typeof(TradeHandler).GetMethod("Receive", AnyStatic, [typeof(int), typeof(int), typeof(string)]);

        var marketEventsType = serverAssembly.GetType("Jondo.Unity.Server.Mods.MarketplaceEvents");
        _withReferenceMethod = marketEventsType?.GetMethod("WithReference", AnyStatic, [typeof(int), typeof(long)]);
        _purchasedEffectsMethod = marketEventsType?.GetMethod("PurchasedEffects", AnyStatic, [typeof(MarketplaceListings.Listing)]);
        _marketBoughtMethod = marketEventsType?.GetMethod("Bought", AnyStatic, [typeof(MarketplaceListings.Listing), typeof(long)]);
        _marketAddedMethod = marketEventsType?.GetMethod("Added", AnyStatic, [typeof(MarketplaceListings.Listing)]);
        _marketPriceChangedMethod = marketEventsType?.GetMethod("PriceChanged", AnyStatic, [typeof(MarketplaceListings.Listing), typeof(long)]);

        _offerChangedAsyncMethod = typeof(MarketplaceHandler).GetMethod("OfferChangedAsync", AnyStatic,
            [typeof(Marketplaces.House), typeof(MarketplaceListings.OfferView), typeof(bool)]);
        _notifySellerPaidAsyncMethod = typeof(MarketplaceHandler).GetMethod("NotifySellerPaidAsync", AnyStatic,
            [typeof(MarketplaceListings.Listing)]);

        var hooksType = serverAssembly.GetType("Jondo.Unity.Server.Mods.ServerModHooks");
        var allGeneric = hooksType?.GetMethod("All", AnyStatic);
        if (allGeneric is { IsGenericMethodDefinition: true })
            _refPricesHooksMethod = allGeneric.MakeGenericMethod(typeof(IMarketplaceReferencePrices));

        var zaapDiscoveriesType = serverAssembly.GetType("Jondo.Unity.Server.Managers.ZaapDiscoveries");
        _zaapKnownMapsMethod = zaapDiscoveriesType?.GetMethod("KnownMaps", AnyStatic, [typeof(long)]);
        _zaapCostBetweenMethod = typeof(ZaapTravelHandler).GetMethod("CostBetween", AnyStatic, [typeof(long), typeof(long)]);
        _zaapClosedToLevelMethod = typeof(ZaapTravelHandler).GetMethod("ClosedToLevel", AnyStatic, [typeof(int), typeof(int)]);
        _zaapArrivalCellMethod = typeof(FightHandler).GetMethod("ZaapArrivalCell", AnyStatic, [typeof(long)]);
        _merkasakoEnterBagMethod = typeof(MerkasakoHandler).GetMethod("EnterBagAsync", AnyStatic,
            [typeof(GameSession), typeof(long), typeof(bool)]);
        if (_merkasakoEnterBagMethod != null)
        {
            _merkasakoEnterBagUsesSession = true;
        }
        else
        {
            _merkasakoEnterBagMethod = typeof(MerkasakoHandler).GetMethod("EnterBagAsync", AnyStatic,
                [typeof(NetworkStream), typeof(long), typeof(bool)]);
        }

        _merkasakoExitMethod = typeof(MerkasakoHandler).GetMethod("ExitAsync", AnyStatic, [typeof(GameSession)]);
        if (_merkasakoExitMethod != null)
        {
            _merkasakoExitUsesSession = true;
        }
        else
        {
            _merkasakoExitMethod = typeof(MerkasakoHandler).GetMethod("ExitAsync", AnyStatic, [typeof(NetworkStream)]);
        }

        _conquestHoldsInMethod = typeof(ConquestHandler).GetMethod("HoldsInAsync", AnyStatic, [typeof(GameSession), typeof(int)]);
        if (_conquestHoldsInMethod != null)
        {
            _conquestHoldsInUsesSession = true;
        }
        else
        {
            _conquestHoldsInMethod = typeof(ConquestHandler).GetMethod("HoldsInAsync", AnyStatic, [typeof(NetworkStream), typeof(int)]);
        }

        var activityEnum = typeof(PlayerActivity);
        var policyType = serverAssembly.GetType("Jondo.Unity.Server.Mods.PlayerPolicies");
        if (policyType != null)
        {
            _playerPolicyBlocksMethod = policyType.GetMethod("BlocksActivityAsync", AnyStatic,
                [typeof(GameSession), activityEnum, typeof(bool)]);
            if (_playerPolicyBlocksMethod != null)
            {
                _playerPolicyBlocksUsesSession = true;
                _playerPolicyBlocksParamCount = 3;
            }
            else
            {
                _playerPolicyBlocksMethod = policyType.GetMethod("BlocksActivityAsync", AnyStatic,
                    [typeof(GameSession), activityEnum]);
                if (_playerPolicyBlocksMethod != null)
                {
                    _playerPolicyBlocksUsesSession = true;
                    _playerPolicyBlocksParamCount = 2;
                }
                else
                {
                    _playerPolicyBlocksMethod = policyType.GetMethod("BlocksActivityAsync", AnyStatic,
                        [typeof(NetworkStream), activityEnum]);
                    if (_playerPolicyBlocksMethod != null)
                        _playerPolicyBlocksParamCount = 2;
                }
            }
            _playerActivityMerkasako = (int)PlayerActivity.Merkasako;
        }

        _travelWindowProp = typeof(SessionState).GetProperty("TravelWindow", AnyInstance);

        _spendOneAsyncMethod = typeof(ItemUseHandler).GetMethod("SpendOneAsync", AnyStatic,
            [typeof(GameSession), typeof(long), typeof(bool)]);
        _criterionHoldsAsyncMethod = typeof(ItemUseHandler).GetMethod("CriterionHoldsAsync", AnyStatic,
            [typeof(GameSession), typeof(Equipment.Item)]);

        var charMsgType = serverAssembly.GetType("Jondo.Unity.Server.Network.CharacteristicsMessages");
        _characteristicsLiveInstance = charMsgType?.GetProperty("Live", AnyStatic)?.GetValue(null);
        _characteristicsSendAsyncMethod = charMsgType?.GetMethod("SendAsync", AnyInstance, [typeof(GameSession)]);

        var entryEnvType = serverAssembly.GetType("Jondo.Unity.Server.Network.EntryEnvironmentMessages");
        _entryEnvSendDiscoveredMethod = entryEnvType?.GetMethod("SendDiscoveredAsync", AnyStatic, [typeof(GameSession), typeof(long)]);

        var serverTimeType = serverAssembly.GetType("Jondo.Unity.Server.Network.ServerTimeMessages");
        _serverTimeSnapshotMethod = serverTimeType?.GetMethod("Snapshot", AnyStatic, [typeof(TimeProvider)]);

        var invMsgType = serverAssembly.GetType("Jondo.Unity.Server.Network.InventoryMessages");
        _inventoryMessagesCatalogueInstance = invMsgType?.GetProperty("FromCatalogue", AnyStatic)?.GetValue(null);
        _inventoryStoredItemMethod = invMsgType?.GetMethod("StoredItem", AnyInstance, [typeof(HavenBagStore.StoredItem)]);

        _jailHoldNoticeMethod = typeof(Jail).GetMethod("HoldNotice", AnyStatic, [typeof(GameSession)]);
        _gatheringCancelAsyncMethod = typeof(GatheringHandler).GetMethod("CancelAsync", AnyStatic, [typeof(GameSession)]);
        _allowSupersededMapMethod = typeof(GameSession).GetMethod("AllowSupersededMapAcknowledgements", AnyInstance, Type.EmptyTypes);
        _teleportToMapAdmittedMethod = typeof(TeleportHandler).GetMethod("ToMapAsync", AnyStatic,
            [typeof(GameSession), typeof(long), typeof(int), typeof(IReadOnlyList<ICompanion>), typeof(bool)]);

        var dungeonProgressType = serverAssembly.GetType("Jondo.Unity.Server.Managers.DungeonProgress");
        _dungeonProgressSetRoomMethod = dungeonProgressType?.GetMethod("SetRoom", AnyStatic,
            [typeof(long), typeof(DungeonManager.Dungeon), typeof(long)]);

        LoadItemCategories();
    }

    public GameSession? FindMasterSession(long accountId)
    {
        try
        {
            if (_characterWorld.FindSelectedSession(accountId) is GameSession selected
                && selected.IsInWorld && selected.HasCharacter)
                return selected;
        }
        catch { }

        return SessionRegistry.All().FirstOrDefault(s =>
            s.AccountId == accountId && s.IsInWorld && s.HasCharacter && s.Stream != null);
    }

    public List<TeamMemberSession> GetTeamMembers(GameSession master)
    {
        var members = new List<TeamMemberSession>
        {
            new(master, IsMaster: true, Order: 0)
        };

        if (_companionOfMethod == null) return members;

        try
        {
            if (_companionOfMethod.Invoke(null, [master.CharacterId]) is IReadOnlyList<ICompanion> companions)
            {
                int order = 1;
                foreach (var companion in companions)
                {
                    if (companion?.Session is GameSession heroSession
                        && heroSession.CharacterId > 0
                        && heroSession.CharacterId != master.CharacterId)
                    {
                        members.Add(new TeamMemberSession(heroSession, IsMaster: false, Order: order++));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Failed reading Heroes companions: {ex.Message}");
        }

        return members;
    }

    public IReadOnlyList<ICompanion> GetCompanionsOnMap(GameSession master, long mapId)
    {
        if (_companionOfMethod == null || master.CharacterId <= 0)
            return [];

        try
        {
            if (_companionOfMethod.Invoke(null, [master.CharacterId]) is IReadOnlyList<ICompanion> companions)
            {
                var result = new List<ICompanion>();
                foreach (var companion in companions)
                {
                    if (companion?.Session is GameSession heroSession
                        && companion.ControllerId == master.CharacterId
                        && !heroSession.State.IsInFight
                        && heroSession.MapId == mapId)
                    {
                        result.Add(companion);
                    }
                }
                return result;
            }
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Failed reading companions on map {mapId}: {ex.Message}");
        }

        return [];
    }

    public void AllowSupersededMapAcknowledgements(GameSession session)
    {
        try { _allowSupersededMapMethod?.Invoke(session, null); }
        catch (Exception ex) { _log($"[ServerBridge] AllowSupersededMapAcknowledgements warning: {ex.Message}"); }
    }

    public async Task<int> TeleportToMapAsync(GameSession session, long mapId, int targetCell, IReadOnlyList<ICompanion>? admitted)
    {
        if (_teleportToMapAdmittedMethod != null)
        {
            try
            {
                IReadOnlyList<ICompanion>? list = admitted is { Count: > 0 } ? admitted : null;
                if (_teleportToMapAdmittedMethod.Invoke(null, [session, mapId, targetCell, list, false]) is Task<int> task)
                    return await task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log($"[ServerBridge] TeleportToMapAsync reflection warning: {ex.Message}");
            }
        }

        return await TeleportHandler.ToMapAsync(session, mapId, targetCell).ConfigureAwait(false);
    }

    public void SetDungeonProgressRoom(long characterId, DungeonManager.Dungeon dungeon, long roomMapId)
    {
        if (characterId <= 0 || roomMapId <= 0) return;
        try { _dungeonProgressSetRoomMethod?.Invoke(null, [characterId, dungeon, roomMapId]); }
        catch (Exception ex) { _log($"[ServerBridge] SetDungeonProgressRoom warning: {ex.Message}"); }
    }

    public async Task SendChatNoticeAsync(GameSession session, string text)
    {
        if (session.Stream == null || string.IsNullOrWhiteSpace(text)) return;
        try
        {
            await session.SendAsync(new Game.TextInformationEvent(
                Game.TextInformationType.TextInformationMessage,
                InfoMessages.FreeText,
                [text])).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] SendChatNoticeAsync warning: {ex.Message}");
        }
    }

    public bool TryAcquireTurn(GameSession session, TimeSpan timeout, out IDisposable? hold)
    {
        hold = null;
        if (!session.UnoCadaVez.Wait(timeout))
            return false;

        hold = new TurnReleaser(session.UnoCadaVez);
        return true;
    }

    public T AsSession<T>(GameSession session, Func<T> action)
    {
        using (SessionContext.Push(session))
            return action();
    }

    public long Carried(SessionState state) => ConnectionProtocol.Carried(state);

    public long Capacity(SessionState state) => ConnectionProtocol.Capacity(state);

    public int ItemWeight(int gid) => Math.Max(0, DatabaseManager.GetItemRealWeight(gid));

    public bool IsInvisible(int gid) => Equipment.IsInvisible(gid);

    public bool IsEquippable(int gid)
    {
        if (gid <= 0 || Equipment.IsInvisible(gid) || Equipment.IsTaxCollectorPiece(gid))
            return false;

        foreach (int slot in AllEquipSlots)
        {
            if (Equipment.MayGoIn(gid, slot))
                return true;
        }
        return false;
    }

    public int? ResolveEquipSlot(GameSession session, int gid)
    {
        return AsSession<int?>(session, () =>
        {
            if (!IsEquippable(gid)) return null;

            var validSlots = new List<int>();
            foreach (int slot in AllEquipSlots)
            {
                if (Equipment.MayGoIn(gid, slot))
                    validSlots.Add(slot);
            }

            if (validSlots.Count == 0) return null;

            foreach (int slot in validSlots)
            {
                if (!Equipment.All.Any(i => i.Position == slot))
                    return slot;
            }

            return validSlots[0];
        });
    }

    public bool IsCharacterBound(IEnumerable<Equipment.ItemEffect> effects)
    {
        if (_characterOnlyMethod != null)
        {
            try
            {
                if (_characterOnlyMethod.Invoke(null, [effects]) is bool result)
                    return result;
            }
            catch { }
        }

        // Effect 981 = ItemBinding.Character
        foreach (var e in effects)
        {
            if (e.Effect == 981) return true;
        }
        return false;
    }

    public bool BlocksTransfer(IEnumerable<Equipment.ItemEffect> effects)
    {
        if (_blocksTransferMethod != null)
        {
            try
            {
                if (_blocksTransferMethod.Invoke(null, [effects, DateTimeOffset.UtcNow]) is bool result)
                    return result;
            }
            catch { }
        }

        return IsCharacterBound(effects);
    }

    public long AccountOf(GameSession session)
    {
        long account = DatabaseManager.AccountIdOfCharacter(session.CharacterId);
        return account > 0 ? account : session.AccountId;
    }

    public long ReferenceOrAveragePrice(int gid)
    {
        long average = MarketplaceListings.AveragePrice(gid);
        if (_withReferenceMethod != null)
        {
            try
            {
                if (_withReferenceMethod.Invoke(null, [gid, average]) is long price)
                    return price;
            }
            catch { }
        }
        return average;
    }

    public bool HasReferencePriceHooks()
    {
        if (_refPricesHooksMethod == null) return false;
        try
        {
            if (_refPricesHooksMethod.Invoke(null, null) is IReadOnlyList<IMarketplaceReferencePrices> list)
                return list.Count > 0;
        }
        catch { }
        return false;
    }

    public string ResolvePurchasedEffects(MarketplaceListings.Listing listing)
    {
        if (_purchasedEffectsMethod != null)
        {
            try
            {
                if (_purchasedEffectsMethod.Invoke(null, [listing]) is string effects)
                    return effects;
            }
            catch { }
        }
        return listing.Effects;
    }

    public void NotifyMarketBought(MarketplaceListings.Listing listing, long buyerCharacterId)
    {
        try { _marketBoughtMethod?.Invoke(null, [listing, buyerCharacterId]); }
        catch (Exception ex) { _log($"[ServerBridge] NotifyMarketBought error: {ex.Message}"); }
    }

    public void NotifyMarketAdded(MarketplaceListings.Listing listing)
    {
        try { _marketAddedMethod?.Invoke(null, [listing]); }
        catch (Exception ex) { _log($"[ServerBridge] NotifyMarketAdded error: {ex.Message}"); }
    }

    public void NotifyMarketPriceChanged(MarketplaceListings.Listing after, long previousPrice)
    {
        try { _marketPriceChangedMethod?.Invoke(null, [after, previousPrice]); }
        catch (Exception ex) { _log($"[ServerBridge] NotifyMarketPriceChanged error: {ex.Message}"); }
    }

    public async Task NotifyMarketOfferChangedAsync(Marketplaces.House house, MarketplaceListings.OfferView offer, bool added)
    {
        if (_offerChangedAsyncMethod == null) return;
        try
        {
            if (_offerChangedAsyncMethod.Invoke(null, [house, offer, added]) is Task task)
                await task;
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyMarketOfferChangedAsync error: {ex.Message}");
        }
    }

    public async Task NotifyMarketSellerPaidAsync(MarketplaceListings.Listing listing)
    {
        if (_notifySellerPaidAsyncMethod == null) return;
        try
        {
            if (_notifySellerPaidAsyncMethod.Invoke(null, [listing]) is Task task)
                await task;
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyMarketSellerPaidAsync error: {ex.Message}");
        }
    }

    public Marketplaces.House? FindHouseForItem(int gid)
    {
        var template = Forgemagic.TemplateOf(gid);
        if (template == null) return null;
        foreach (var house in Marketplaces.All)
        {
            if (house.Accepts(template.Type))
                return house;
        }
        return null;
    }

    public int ItemTemplateType(int gid) => Forgemagic.TemplateOf(gid)?.Type ?? 0;

    public bool IsWeaponType(int typeId) => _typeToSuperType.TryGetValue(typeId, out int st) && st == 2;

    public int ItemLevel(int gid) => Forgemagic.TemplateOf(gid)?.Level ?? 0;

    public bool ItemStacks(int gid) => Forgemagic.TemplateOf(gid) is { } t && Forgemagic.Stacks(t);

    public bool IsCrushableGear(int gid, IEnumerable<Equipment.ItemEffect> effects)
    {
        if (gid <= 0 || Equipment.IsInvisible(gid) || Equipment.IsTaxCollectorPiece(gid)
            || Equipment.IsDofus(gid) || Pets.IsPet(gid))
            return false;

        var tpl = Forgemagic.TemplateOf(gid);
        if (tpl == null || tpl.Type == Forgemagic.RuneType || tpl.Type == Forgemagic.TranscendenceType)
            return false;

        if (GetItemCategory(gid).Category != "equipment")
            return false;

        bool validSlot = false;
        foreach (int slot in CrushableGearSlots)
        {
            if (Equipment.MayGoIn(gid, slot))
            {
                validSlot = true;
                break;
            }
        }

        return validSlot && Breaking.Breakable(effects);
    }

    public bool IsVaultRune(int gid)
    {
        if (gid <= 0 || Equipment.IsInvisible(gid))
            return false;

        var tpl = Forgemagic.TemplateOf(gid);
        return tpl != null && (tpl.Type == Forgemagic.RuneType || tpl.Type == Forgemagic.TranscendenceType);
    }

    public string SerializeRuneEffects(int gid)
    {
        var tpl = Forgemagic.TemplateOf(gid);
        return tpl == null ? "[]" : Forgemagic.Serialize(Forgemagic.Perfect(tpl));
    }

    public IReadOnlyDictionary<int, (int ResultGid, int RequiredQty)> GetRuneFusionMap()
    {
        lock (_fusionGate)
        {
            if (_runeFusionMap != null)
                return _runeFusionMap;

            var map = new Dictionary<int, (int ResultGid, int RequiredQty)>();
            try
            {
                foreach (var r in RecipeManager.All)
                {
                    if (r.ResultTypeId != Forgemagic.RuneType || r.Ingredients.Count != 1)
                        continue;

                    var ing = r.Ingredients[0];
                    if (ing.Quantity <= 1) continue;
                    if (Forgemagic.RuneOf(ing.ItemId) == null || Forgemagic.RuneOf(r.ResultId) == null)
                        continue;

                    if (!map.TryGetValue(ing.ItemId, out var existing) || ing.Quantity < existing.RequiredQty)
                        map[ing.ItemId] = (r.ResultId, ing.Quantity);
                }
            }
            catch (Exception ex)
            {
                _log($"[ServerBridge] Failed building rune fusion map: {ex.Message}");
            }

            if (map.Count > 0)
                _runeFusionMap = map;

            return map;
        }
    }

    public async Task CountBreakAchievementAsync(GameSession session, int brokenUnits)
    {
        if (brokenUnits <= 0) return;
        try
        {
            await Achievements.CountAsync(session, "Eu", 0, brokenUnits, defer: session.Stream == null);
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Achievements.CountAsync warning: {ex.Message}");
        }
    }

    public (int TypeId, string Category) GetItemCategory(int gid)
    {
        return _itemCategoryCache.GetOrAdd(gid, id =>
        {
            var template = _itemWorld.Template(id);
            if (template == null) return (0, "quest");
            int catId = _typeToCategory.TryGetValue(template.Type, out int c) ? c : 3;
            return (template.Type, MapCategoryKey(catId));
        });
    }

    public static string MapCategoryKey(int categoryId) => categoryId switch
    {
        0 => "equipment",
        1 => "consumables",
        2 => "resources",
        3 => "quest",
        5 => "cosmetics",
        _ => "quest"
    };

    public GivenStackResult? GiveStack(GameSession giver, long uid, int quantity)
    {
        if (_tradeGiveMethod == null) return null;

        return AsSession(giver, () =>
        {
            object? boxed = _tradeGiveMethod.Invoke(null, [uid, quantity, true]);
            if (boxed == null) return (GivenStackResult?)null;

            var t = boxed.GetType();
            long outUid = ReadProp<long>(t, boxed, "Uid");
            int left = ReadProp<int>(t, boxed, "Left");
            int gid = ReadProp<int>(t, boxed, "Gid");
            string effects = ReadProp<string>(t, boxed, "Effects") ?? "";
            string opcode = ReadProp<string>(t, boxed, "Opcode") ?? Op.Ium;
            byte[] body = ReadProp<byte[]>(t, boxed, "Body") ?? [];
            return new GivenStackResult(outUid, left, gid, effects, opcode, body);
        });
    }

    public ReceivedStackResult? ReceiveStack(GameSession receiver, int gid, int quantity, string effects)
    {
        if (_tradeReceiveMethod == null) return null;

        return AsSession(receiver, () =>
        {
            object? boxed = _tradeReceiveMethod.Invoke(null, [gid, quantity, effects]);
            if (boxed == null) return (ReceivedStackResult?)null;

            var t = boxed.GetType();
            long uid = ReadProp<long>(t, boxed, "Uid");
            int qty = ReadProp<int>(t, boxed, "Quantity");
            string opcode = ReadProp<string>(t, boxed, "Opcode") ?? Op.Iua;
            byte[] body = ReadProp<byte[]>(t, boxed, "Body") ?? [];
            return new ReceivedStackResult(uid, qty, opcode, body);
        });
    }

    public void SaveCharacter(GameSession session)
    {
        AsSession(session, () =>
        {
            DatabaseManager.SaveCurrentCharacter();
            return 0;
        });
    }

    public void RefreshLegacyInventory(GameSession session)
    {
        AsSession(session, () =>
        {
            try
            {
                session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
            }
            catch (Exception ex)
            {
                _log($"[ServerBridge] RefreshLegacyInventory warning: {ex.Message}");
            }
            return 0;
        });
    }

    public async Task NotifyBankWindowsAsync(long accountId)
    {
        try
        {
            await BankHandler.RefreshWindowsAsync(accountId, null).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyBankWindowsAsync warning: {ex.Message}");
        }
    }

    public Game.ObjectItemInventory? BuildStoredInventoryItem(HavenBagStore.StoredItem stored)
    {
        if (_inventoryMessagesCatalogueInstance == null || _inventoryStoredItemMethod == null)
            return null;
        try
        {
            return _inventoryStoredItemMethod.Invoke(_inventoryMessagesCatalogueInstance, [stored]) as Game.ObjectItemInventory;
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] BuildStoredInventoryItem error: {ex.Message}");
            return null;
        }
    }

    public async Task NotifyObjectQuantityAsync(GameSession session, long uid, int quantity)
    {
        if (session.Stream == null) return;
        try
        {
            await session.SendAsync(new Game.ObjectQuantityEvent(
                Game.ObjectOrigin.OriginUndefined,
                new Game.ObjectUidWithQuantity(checked((int)uid), quantity),
                Array.Empty<Game.ObjectStorageQuantity>()));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyObjectQuantityAsync warning: {ex.Message}");
        }
    }

    public async Task NotifyObjectDeletedAsync(GameSession session, long uid)
    {
        if (session.Stream == null) return;
        try
        {
            await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)uid)));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyObjectDeletedAsync warning: {ex.Message}");
        }
    }

    public async Task NotifyStoredItemAddedAsync(GameSession session, HavenBagStore.StoredItem stored)
    {
        if (session.Stream == null) return;
        try
        {
            var itemMsg = BuildStoredInventoryItem(stored);
            if (itemMsg != null)
                await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined, itemMsg));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyStoredItemAddedAsync warning: {ex.Message}");
        }
    }

    public HashSet<long> GetKnownZaapMaps(long characterId)
    {
        var result = new HashSet<long>();
        if (_zaapKnownMapsMethod != null)
        {
            try
            {
                if (_zaapKnownMapsMethod.Invoke(null, [characterId]) is IEnumerable<long> maps)
                {
                    foreach (long m in maps)
                        if (m > 0) result.Add(m);
                    return result;
                }
            }
            catch (Exception ex)
            {
                _log($"[ServerBridge] GetKnownZaapMaps fallback: {ex.Message}");
            }
        }

        foreach (var wp in Interactives.Waypoints)
        {
            if (wp.Activated && Interactives.ZaapElements(wp.MapId).Exists(e => !Interactives.IsVestige(wp.MapId, e)))
                result.Add(wp.MapId);
        }
        return result;
    }

    public long GetZaapCost(long fromMapId, long toMapId)
    {
        if (fromMapId == toMapId || fromMapId <= 0 || toMapId <= 0) return 0;
        if (_zaapCostBetweenMethod != null)
        {
            try
            {
                if (_zaapCostBetweenMethod.Invoke(null, [fromMapId, toMapId]) is long cost)
                    return cost;
            }
            catch { }
        }

        var a = MapManager.GetMapInfo(fromMapId);
        var b = MapManager.GetMapInfo(toMapId);
        if (a == null || b == null) return 0;
        long dx = a.PosX - b.PosX;
        long dy = a.PosY - b.PosY;
        long steps = (long)Math.Floor(Math.Sqrt(dx * dx + dy * dy));
        long fallbackCost = Math.Max(steps * 10L, 10L);
        bool toIncarnam = Interactives.AreaOfSubArea(b.SubAreaId) == 45;
        bool fromIncarnam = Interactives.AreaOfSubArea(a.SubAreaId) == 45;
        return toIncarnam && !fromIncarnam ? fallbackCost + 1000L : fallbackCost;
    }

    public bool IsFrigostLocked(int subAreaId, int level)
    {
        if (_zaapClosedToLevelMethod != null)
        {
            try
            {
                if (_zaapClosedToLevelMethod.Invoke(null, [subAreaId, level]) is bool locked)
                    return locked;
            }
            catch { }
        }
        return level < 50 && Interactives.AreaOfSubArea(subAreaId) == 48;
    }

    public int GetZaapArrivalCell(long mapId)
    {
        if (_zaapArrivalCellMethod != null)
        {
            try
            {
                if (_zaapArrivalCellMethod.Invoke(null, [mapId]) is int cell)
                    return cell;
            }
            catch { }
        }
        return MapManager.GetNearestWalkableCell(mapId, TeleportHandler.MapCentre);
    }

    public async Task NotifyZaapArrivalPacketsAsync(GameSession session, long targetMapId)
    {
        if (session.Stream == null) return;
        try
        {
            await session.SendAsync(new Game.MapChangeOrientationEvent(session.CharacterId, Game.Direction.East));
            await session.SendAsync(new Game.MapCurrentEvent(targetMapId));

            if (_serverTimeSnapshotMethod?.Invoke(null, [null]) is Game.GameEvent timeEv)
                await session.SendAsync(timeEv);

            if (_entryEnvSendDiscoveredMethod?.Invoke(null, [session, targetMapId]) is Task discTask)
                await discTask;

            await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyZaapArrivalPacketsAsync error: {ex.Message}");
        }
    }

    public bool IsJailed(GameSession session)
    {
        if (_jailHoldNoticeMethod != null)
        {
            try
            {
                return _jailHoldNoticeMethod.Invoke(null, [session]) != null;
            }
            catch { }
        }
        return session.MapId == Jail.MapId;
    }

    public async Task CancelGatheringAsync(GameSession session)
    {
        if (_gatheringCancelAsyncMethod == null) return;
        try
        {
            if (_gatheringCancelAsyncMethod.Invoke(null, [session]) is Task t)
                await t;
        }
        catch { }
    }

    public bool HasOpenTravelWindow(GameSession session)
    {
        try { return _travelWindowProp?.GetValue(session.State) != null; }
        catch { return false; }
    }

    public async Task<bool> IsConquestBlockedAsync(GameSession session, int refusal)
    {
        if (_conquestHoldsInMethod == null) return false;
        object? arg = _conquestHoldsInUsesSession ? session : session.Stream;
        if (arg == null) return false;
        try
        {
            if (_conquestHoldsInMethod.Invoke(null, [arg, refusal]) is Task<bool> task)
                return await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] IsConquestBlockedAsync warning: {ex.Message}");
        }
        return false;
    }

    public async Task<(bool Ok, string ErrorKey)> ToggleHavenBagAsync(GameSession master)
    {
        if (master.Stream == null)
            return (false, "dofus_qol.error.not_in_world");
        if (master.State.IsInFight || master.State.FightId != 0)
            return (false, "dofus_qol.error.in_fight");

        using var ctx = SessionContext.Push(master);

        if (IsJailed(master))
            return (false, "dofus_qol.hub.error.jailed");

        if (_playerPolicyBlocksMethod != null)
        {
            try
            {
                var enumType = _playerPolicyBlocksMethod.GetParameters()[1].ParameterType;
                object activityVal = Enum.ToObject(enumType, _playerActivityMerkasako);
                object? targetArg = _playerPolicyBlocksUsesSession ? master : master.Stream;
                object?[] args = _playerPolicyBlocksParamCount == 3
                    ? [targetArg, activityVal, true]
                    : [targetArg, activityVal];
                if (_playerPolicyBlocksMethod.Invoke(null, args) is Task<bool> blockedTask
                    && await blockedTask)
                    return (false, "dofus_qol.hub.error.action_blocked");
            }
            catch { }
        }

        if (Merkasako.IsHavenBag(master.MapId))
        {
            if (_merkasakoExitMethod == null)
                return (false, "dofus_qol.error.invalid_request");

            object? exitArg = _merkasakoExitUsesSession ? master : master.Stream;
            if (exitArg != null && _merkasakoExitMethod.Invoke(null, [exitArg]) is Task exitTask)
                await exitTask;
            return (true, "dofus_qol.hub.haven_exited");
        }

        if (await IsConquestBlockedAsync(master, ConquestHandler.NoHavenBagInAWar))
            return (false, "dofus_qol.hub.error.action_blocked");

        if (master.State.CharacterLevel < MerkasakoHandler.MinimumLevel)
            return (false, "dofus_qol.hub.error.haven_min_level");

        if (_merkasakoEnterBagMethod == null)
            return (false, "dofus_qol.error.invalid_request");

        object? enterArg = _merkasakoEnterBagUsesSession ? master : master.Stream;
        if (enterArg != null && _merkasakoEnterBagMethod.Invoke(null, [enterArg, 0L, false]) is Task enterTask)
            await enterTask;

        return (true, "dofus_qol.hub.haven_entered");
    }

    public (int CurrentHp, int MaxHp, int MissingHp) GetCharacterLife(GameSession session)
    {
        int max = Math.Max(1, AsSession(session, () => session.Combat.GetPlayerMaxHp()));
        int missing = Math.Min(RestingLife.MissingAt(session.CharacterId, DateTime.UtcNow), Math.Max(0, max - 1));
        int current = Math.Max(1, max - missing);
        return (current, max, missing);
    }

    public bool TryGetPureLifeConsumable(int gid, out int minHeal, out int maxHeal, out int energyMin, out int energyMax)
    {
        minHeal = 0;
        maxHeal = 0;
        energyMin = 0;
        energyMax = 0;
        if (gid <= 0) return false;

        var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(gid));
        if (effects.Count == 0) return false;

        DatabaseManager.ItemEffectData? life = null;
        DatabaseManager.ItemEffectData? energy = null;
        foreach (var e in effects)
        {
            if (e.EffectId == RecoveryItemHandler.LifeEffect)
            {
                life ??= e;
                continue;
            }
            if (e.EffectId == RecoveryItemHandler.EnergyEffect)
            {
                energy ??= e;
                continue;
            }
            if (e.EffectId is 981 or 983 or 2818)
                continue;
            return false;
        }

        if (life == null || life.DiceNum <= 0)
            return false;

        minHeal = life.DiceNum;
        maxHeal = Math.Max(life.DiceNum, life.DiceSide);
        if (energy != null && energy.DiceNum > 0)
        {
            energyMin = energy.DiceNum;
            energyMax = Math.Max(energy.DiceNum, energy.DiceSide);
        }
        return true;
    }

    public async Task<bool> CheckItemCriterionAsync(GameSession session, Equipment.Item item)
    {
        if (_criterionHoldsAsyncMethod == null) return true;
        try
        {
            if (_criterionHoldsAsyncMethod.Invoke(null, [session, item]) is Task<bool> task)
                return await task;
        }
        catch { }
        return true;
    }

    public async Task<bool> SpendConsumableOneAsync(GameSession leader, long uid)
    {
        if (_spendOneAsyncMethod != null)
        {
            try
            {
                if (_spendOneAsyncMethod.Invoke(null, [leader, uid, false]) is Task<bool> task)
                    return await task;
            }
            catch (Exception ex)
            {
                _log($"[ServerBridge] SpendConsumableOneAsync reflection warning: {ex.Message}");
            }
        }

        var given = GiveStack(leader, uid, 1);
        if (given == null) return false;
        await NotifyPacketAsync(leader, given.Value.Opcode, given.Value.Body);
        return true;
    }

    public async Task NotifyLifeUpdatedAsync(GameSession member)
    {
        if (member.Stream == null) return;
        try
        {
            if (_characteristicsLiveInstance != null && _characteristicsSendAsyncMethod != null)
            {
                if (_characteristicsSendAsyncMethod.Invoke(_characteristicsLiveInstance, [member]) is Task t)
                    await t;
            }
            await Jondo.Protocol.NetworkMessage.WriteFrameAsync(
                member.Stream,
                ConnectionProtocol.BuildRegenerationStarted(ConnectionProtocol.RegenerationRateNow()));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] NotifyLifeUpdatedAsync warning: {ex.Message}");
        }
    }

    public async Task NotifyPacketAsync(GameSession session, string opcode, byte[] body)
    {
        if (session.Stream == null || string.IsNullOrEmpty(opcode)) return;
        try
        {
            await session.SendAsync(ConnectionProtocol.Push(opcode, body));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Failed notifying packet {opcode} to char {session.CharacterId}: {ex.Message}");
        }
    }

    public async Task NotifyPodsAsync(GameSession session)
    {
        if (session.Stream == null) return;
        try
        {
            long carried = Carried(session.State);
            long capacity = Capacity(session.State);
            await session.SendAsync(ConnectionProtocol.Push(Op.Iun, ConnectionProtocol.BuildPods(carried, capacity)));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Failed notifying pods to char {session.CharacterId}: {ex.Message}");
        }
    }

    public async Task NotifyKamasAsync(GameSession session)
    {
        if (session.Stream == null) return;
        try
        {
            await session.SendAsync(ConnectionProtocol.Push(Op.Ivf, ConnectionProtocol.BuildKamas(session.State.Kamas)));
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Failed notifying kamas to char {session.CharacterId}: {ex.Message}");
        }
    }

    public async Task SendSilentJobsAndPodsRefreshAsync(GameSession session)
    {
        if (session.Stream == null || !session.IsInWorld || !session.HasCharacter) return;
        try
        {
            var jobs = ArtisanHandler.Jobs();
            var descriptions = new List<Game.JobDescription>(jobs.Count);
            var experiences = new List<Game.JobExperience>(jobs.Count);

            foreach (int jobId in jobs)
            {
                if (jobId == WorkshopHandler.BaseJob) continue;

                long xp = session.State.Jobs.TryGetValue(jobId, out var progress) ? progress.Experience : 0L;
                int level = JobExperience.LevelOf(xp);

                var skills = SkillManager.ForJob(jobId).OrderBy(s => s.Id);
                var actions = new List<Game.JobSkillAction>();
                foreach (var skill in skills)
                {
                    if (skill.IsGathering)
                    {
                        int ceiling = level >= skill.LevelMin ? GatheringHandler.Ceiling(level, skill.LevelMin) : 1;
                        actions.Add(new Game.JobSkillAction(
                            skill.Id,
                            new Game.JobSkillActionCaseTimed(new(new Game.JobSkillActionCollect(ceiling, 1), Resources.GatherTenths))));
                    }
                    else
                    {
                        actions.Add(new Game.JobSkillAction(
                            skill.Id,
                            new Game.JobSkillActionCaseCraft(new(100))));
                    }
                }

                descriptions.Add(new Game.JobDescription(jobId, actions));
                experiences.Add(new Game.JobExperience(
                    jobId,
                    JobExperience.Next(level),
                    level,
                    JobExperience.Floor(level),
                    xp));
            }

            await session.SendAsync(new Game.JobDescriptionEvent(descriptions)).ConfigureAwait(false);
            await session.SendAsync(new Game.JobExperiencesUpdateEvent(experiences)).ConfigureAwait(false);
            await session.SendAsync(new Game.InventoryWeightEvent(
                checked((int)Carried(session.State)),
                checked((int)Capacity(session.State)))).ConfigureAwait(false);

            if (_characteristicsLiveInstance != null && _characteristicsSendAsyncMethod != null)
            {
                if (_characteristicsSendAsyncMethod.Invoke(_characteristicsLiveInstance, [session]) is Task charTask)
                    await charTask.ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] SendSilentJobsAndPodsRefreshAsync warning: {ex.Message}");
        }
    }

    private void LoadItemCategories()
    {
        try
        {
            string datosDir = Path.Combine(Paths.Root, "datos");
            if (!Directory.Exists(datosDir)) return;

            string? path = Path.Combine(datosDir, "item_types_3.6.10.11.json");
            if (!File.Exists(path))
                path = Directory.EnumerateFiles(datosDir, "item_types_*.json").OrderDescending().FirstOrDefault();
            if (path == null || !File.Exists(path)) return;

            using var stream = File.OpenRead(path);
            using var doc = JsonDocument.Parse(stream);
            if (!doc.RootElement.TryGetProperty("types", out var types) || types.ValueKind != JsonValueKind.Array)
                return;

            foreach (var entry in types.EnumerateArray())
            {
                if (entry.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out int id))
                {
                    if (entry.TryGetProperty("categoryId", out var catEl) && catEl.TryGetInt32(out int cat))
                        _typeToCategory[id] = cat;
                    if (entry.TryGetProperty("superTypeId", out var stEl) && stEl.TryGetInt32(out int st))
                        _typeToSuperType[id] = st;
                }
            }
        }
        catch (Exception ex)
        {
            _log($"[ServerBridge] Could not load item_types catalog: {ex.Message}");
        }
    }

    private static T? ReadProp<T>(Type type, object instance, string propName)
    {
        var prop = type.GetProperty(propName, AnyInstance);
        if (prop == null) return default;
        object? val = prop.GetValue(instance);
        return val is T typed ? typed : default;
    }

    private sealed class TurnReleaser(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;
        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
