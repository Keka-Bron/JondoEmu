using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Launcher.Setup;

internal static class ClientModSync
{
    internal static ClientModDeployment.Plan? Prepare(string address, ClientInstallation client, bool enableNativeMods,
        Func<string, ClientModManifest, string, bool>? approve)
    {
        bool hasMelonLoader = client.HasMelonLoader;
        if (!client.IsWindows && (!enableNativeMods || !hasMelonLoader)) return null;

        var server = LauncherPreferences.ServerPorts.HaapiUri(address);
        string cache = Path.Combine(UserDirectories.Data, "Jondo", "client-mods");
        string identity = server.GetLeftPart(UriPartial.Authority);
        var plan = ClientModDeployment.Prepare(server, Paths.Root, cache, LauncherPreferences.TrustedModManifest(identity),
            hasMelonLoader, approve);
        if (plan.NewApproval.Length != 0) LauncherPreferences.TrustModManifest(identity, plan.NewApproval);
        return plan;
    }

    internal static void Activate(ClientInstallation client, ClientModDeployment.Plan plan, System.Diagnostics.ProcessStartInfo start)
        => ClientModDeployment.Activate(client.Root, Paths.Root, plan, start,
            WineClient.Runs(client) ? WineClient.WindowsPath : null);
}
