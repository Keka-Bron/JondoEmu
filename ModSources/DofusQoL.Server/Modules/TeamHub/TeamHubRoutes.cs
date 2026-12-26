using DofusQoL.Core;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.TeamHub;

internal static class TeamHubRoutes
{
    public static void Register(IServerModHost host, TeamHubService service)
    {
        // Remote Account Bank
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/bank/state", req =>
            service.GetBankState(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/bank/deposit", req =>
        {
            long heroId = QoLProtocol.ReadLong(req.Body, "characterId");
            long uid = QoLProtocol.ReadLong(req.Body, "objectUid");
            int qty = QoLProtocol.ReadInt(req.Body, "quantity");
            return service.DepositBankItemAsync(req.AccountId, heroId, uid, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/bank/withdraw", req =>
        {
            long heroId = QoLProtocol.ReadLong(req.Body, "targetCharacterId");
            long bankUid = QoLProtocol.ReadLong(req.Body, "bankUid");
            int qty = QoLProtocol.ReadInt(req.Body, "quantity");
            return service.WithdrawBankItemAsync(req.AccountId, heroId, bankUid, qty).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/bank/deposit-batch", req =>
        {
            long heroId = QoLProtocol.ReadLong(req.Body, "characterId");
            string mode = QoLProtocol.ReadString(req.Body, "mode");
            string cat = QoLProtocol.ReadString(req.Body, "category");
            return service.DepositBankBatchAsync(req.AccountId, heroId, mode, cat).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/bank/kamas", req =>
        {
            long heroId = QoLProtocol.ReadLong(req.Body, "characterId");
            long amount = QoLProtocol.ReadLong(req.Body, "amount");
            return service.MoveBankKamasAsync(req.AccountId, heroId, amount).GetAwaiter().GetResult();
        });

        // Quick Travel (Zaaps & Haven Bag)
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/travel/state", req =>
            service.GetTravelState(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/travel/zaap", req =>
        {
            long mapId = QoLProtocol.ReadLong(req.Body, "mapId");
            return service.TravelToZaapAsync(req.AccountId, mapId).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/travel/favorite", req =>
        {
            long mapId = QoLProtocol.ReadLong(req.Body, "mapId");
            return service.ToggleFavoriteZaap(req.AccountId, mapId);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/travel/save-zaap", req =>
            service.SaveCurrentZaapAsync(req.AccountId).GetAwaiter().GetResult());

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/travel/haven-bag", req =>
            service.ToggleHavenBagAsync(req.AccountId).GetAwaiter().GetResult());

        // Team Utilities (Almanax & Post-Combat Auto-Heal)
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/state", req =>
            service.GetUtilitiesState(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/auto-heal-toggle", req =>
        {
            bool enabled = QoLProtocol.ReadBool(req.Body, "enabled", fallback: true);
            return service.SetAutoHealEnabled(req.AccountId, enabled);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/heal-now", req =>
            service.HealTeamWithLeaderConsumablesAsync(req.AccountId, isAutomatic: false).GetAwaiter().GetResult());

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/dungeon-skip-toggle", req =>
        {
            bool enabled = QoLProtocol.ReadBool(req.Body, "enabled", fallback: true);
            return service.SetDungeonSkipEnabled(req.AccountId, enabled);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/free-dungeon-toggle", req =>
        {
            bool enabled = QoLProtocol.ReadBool(req.Body, "enabled", fallback: true);
            return service.SetFreeDungeonEntryEnabled(req.AccountId, enabled);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/universal-workbench-toggle", req =>
        {
            bool enabled = QoLProtocol.ReadBool(req.Body, "enabled", fallback: true);
            return service.SetUniversalWorkbenchEnabled(req.AccountId, enabled);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "hub/utilities/account-jobs-toggle", req =>
        {
            bool enabled = QoLProtocol.ReadBool(req.Body, "enabled", fallback: true);
            return service.SetAccountWideJobsEnabledAsync(req.AccountId, enabled).GetAwaiter().GetResult();
        });
    }
}
