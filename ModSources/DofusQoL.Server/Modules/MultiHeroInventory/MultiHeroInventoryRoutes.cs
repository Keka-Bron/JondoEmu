using DofusQoL.Core;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.MultiHeroInventory;

internal static class MultiHeroInventoryRoutes
{
    public static void Register(IServerModHost host, MultiHeroInventoryService service)
    {
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/state", req =>
            service.GetState(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/lock", req =>
        {
            long charId = QoLProtocol.ReadLong(req.Body, "characterId");
            long uid = QoLProtocol.ReadLong(req.Body, "objectUid");
            return service.ToggleLock(req.AccountId, charId, uid);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/move", req =>
        {
            long fromCharId = QoLProtocol.ReadLong(req.Body, "fromCharacterId");
            long toCharId = QoLProtocol.ReadLong(req.Body, "toCharacterId");
            long uid = QoLProtocol.ReadLong(req.Body, "objectUid");
            int qty = QoLProtocol.ReadInt(req.Body, "quantity");
            return service.MoveItemAsync(req.AccountId, fromCharId, toCharId, uid, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/move-batch", req =>
        {
            long fromCharId = QoLProtocol.ReadLong(req.Body, "fromCharacterId");
            long toCharId = QoLProtocol.ReadLong(req.Body, "toCharacterId");
            var uids = QoLProtocol.ReadLongList(req.Body, "objectUids");
            int qty = QoLProtocol.ReadInt(req.Body, "quantity");
            return service.MoveItemsBatchAsync(req.AccountId, fromCharId, toCharId, uids, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/kamas", req =>
        {
            long fromCharId = QoLProtocol.ReadLong(req.Body, "fromCharacterId");
            long toCharId = QoLProtocol.ReadLong(req.Body, "toCharacterId");
            long amount = QoLProtocol.ReadLong(req.Body, "amount");
            return service.MoveKamasAsync(req.AccountId, fromCharId, toCharId, amount).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/gather", req =>
        {
            long targetCharId = QoLProtocol.ReadLong(req.Body, "targetCharacterId");
            string category = QoLProtocol.ReadString(req.Body, "category");
            return service.GatherItemsAsync(req.AccountId, targetCharId, category).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/send", req =>
        {
            long fromCharId = QoLProtocol.ReadLong(req.Body, "fromCharacterId");
            long toCharId = QoLProtocol.ReadLong(req.Body, "toCharacterId");
            string category = QoLProtocol.ReadString(req.Body, "category");
            var uids = QoLProtocol.ReadLongList(req.Body, "objectUids");
            return service.SendToHeroAsync(req.AccountId, fromCharId, toCharId, category, uids).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "inventory/equip", req =>
        {
            long charId = QoLProtocol.ReadLong(req.Body, "characterId");
            long uid = QoLProtocol.ReadLong(req.Body, "objectUid");
            string action = QoLProtocol.ReadString(req.Body, "action");
            return service.ToggleEquipAsync(req.AccountId, charId, uid, action).GetAwaiter().GetResult();
        });
    }
}
