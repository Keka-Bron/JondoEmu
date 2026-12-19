using DofusQoL.Core;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.UniversalWorkbench;

internal static class UniversalWorkbenchRoutes
{
    public static void Register(IServerModHost host, UniversalWorkbenchService service)
    {
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "workbench/poll", req =>
            service.Poll(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "workbench/catalog", req =>
            service.GetCatalog(req.AccountId));

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "workbench/open", req =>
        {
            int skillId = QoLProtocol.ReadInt(req.Body, "skillId");
            return service.OpenWorkshopAsync(req.AccountId, skillId).GetAwaiter().GetResult();
        });
    }
}
