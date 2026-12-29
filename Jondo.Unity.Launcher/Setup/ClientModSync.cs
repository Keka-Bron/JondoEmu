using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Launcher.Setup;

internal static class ClientModSync
{
    /// <param name="bundleRoot">The folder of the version played, with the mods that came with it.</param>
    internal static ClientModDeployment.Plan? Prepare(string address, ClientInstallation client, bool enableNativeMods,
        Func<string, ClientModManifest, string, bool>? approve, GameVersion game, string bundleRoot)
    {
        bool hasMelonLoader = client.HasMelonLoader;
        if (!client.IsWindows && (!enableNativeMods || !hasMelonLoader)) return null;

        var server = LauncherPreferences.ServerPorts.HaapiUri(address);
        string cache = Path.Combine(UserDirectories.Data, "Jondo", "client-mods");
        string identity = server.GetLeftPart(UriPartial.Authority);
        var plan = ClientModDeployment.Prepare(server, bundleRoot, cache, LauncherPreferences.TrustedModManifest(identity),
            hasMelonLoader, approve, game);
        if (plan.NewApproval.Length != 0) LauncherPreferences.TrustModManifest(identity, plan.NewApproval);
        return plan;
    }

    internal static void Activate(ClientInstallation client, ClientModDeployment.Plan plan, System.Diagnostics.ProcessStartInfo start,
        GameVersion game, string bundleRoot)
        => ClientModDeployment.Activate(client.Root, bundleRoot, plan, start,
            WineClient.Runs(client) ? WineClient.WindowsPath : null, game);
}
