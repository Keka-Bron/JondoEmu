using DofusQoL.Core;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.CrusherAndVault;

internal static class CrusherAndVaultRoutes
{
    public static void Register(IServerModHost host, CrusherAndVaultService service)
    {
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "crusher/state", req =>
            service.GetCrusherState(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "crusher/preview", req =>
        {
            var items = QoLProtocol.ReadTargetItems(req.Body);
            int focus = QoLProtocol.ReadInt(req.Body, "focusEffectId");
            return service.PreviewCrush(req.AccountId, items, focus);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "crusher/execute", req =>
        {
            var items = QoLProtocol.ReadTargetItems(req.Body);
            int focus = QoLProtocol.ReadInt(req.Body, "focusEffectId");
            bool toVault = QoLProtocol.ReadBool(req.Body, "toVault", fallback: true);
            long bagReceiver = QoLProtocol.ReadLong(req.Body, "bagReceiverCharacterId");
            return service.ExecuteCrushAsync(req.AccountId, items, focus, toVault, bagReceiver).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/state", req =>
            service.GetVaultStateAsync(req.AccountId).GetAwaiter().GetResult());

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/deposit", req =>
        {
            long charId = QoLProtocol.ReadLong(req.Body, "characterId");
            long uid = QoLProtocol.ReadLong(req.Body, "objectUid");
            int qty = QoLProtocol.ReadInt(req.Body, "quantity");
            return service.DepositRuneAsync(req.AccountId, charId, uid, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/deposit-all", req =>
            service.DepositAllTeamRunesAsync(req.AccountId).GetAwaiter().GetResult());

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/withdraw", req =>
        {
            long charId = QoLProtocol.ReadLong(req.Body, "targetCharacterId");
            int gid = QoLProtocol.ReadInt(req.Body, "runeGid");
            long qty = QoLProtocol.ReadLong(req.Body, "quantity");
            return service.WithdrawRuneAsync(req.AccountId, charId, gid, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/fuse", req =>
        {
            int sourceGid = QoLProtocol.ReadInt(req.Body, "sourceGid");
            long count = QoLProtocol.ReadLong(req.Body, "count");
            return service.FuseRunes(req.AccountId, sourceGid, count);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/fuse-all", req =>
        {
            var sourceGids = QoLProtocol.ReadIntList(req.Body, "sourceGids");
            return service.FuseAllRunes(req.AccountId, sourceGids);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "vault/sell", req =>
        {
            int gid = QoLProtocol.ReadInt(req.Body, "runeGid");
            int lot = QoLProtocol.ReadInt(req.Body, "lot");
            long price = QoLProtocol.ReadLong(req.Body, "price");
            return service.SellRuneFromVaultAsync(req.AccountId, gid, lot, price).GetAwaiter().GetResult();
        });
    }
}
