using System.Text.Json;

namespace Jondo.Unity.Server.Mods;

/// <summary>
/// After a save, hands each running package whose effective settings changed to <c>IServerMod.ApplySettings</c>. When it
/// cannot apply them all and declares <c>reloadable</c>, the package reloads with them instead of waiting for a restart.
/// The running settings adopt what took effect, so the window asks for a restart only for what is still waiting.
/// Activating or deactivating a package, or changing the startup list, always waits for a restart.
/// </summary>
internal static class ServerModLiveSettings
{
    internal static string[] Apply(ServerSettings saved, ServerSettings running, ServerModLoader? loader,
        IEnumerable<ServerModDescription> packages)
    {
        if (loader == null) return [];
        var applied = new List<string>();
        foreach (var package in packages)
        {
            string id = package.Id;
            if (!loader.IsRunning(id)) continue;
            var schema = package.Configuration;
            var before = ServerModConfiguration.Resolve(running, id, schema);
            var after = ServerModConfiguration.Resolve(saved, id, schema);
            if (JsonElement.DeepEquals(before, after)) continue;
            if (ServerModConfiguration.IsActive(schema, before) != ServerModConfiguration.IsActive(schema, after)) continue;
            string[] took = loader.ApplySettings(id, after) ? [id] : loader.CanReload(id) ? loader.Reload(id, saved) : [];
            foreach (string done in took)
            {
                if (saved.ModSettings.TryGetValue(done, out var section)) running.ModSettings[done] = section.Clone();
                else running.ModSettings.Remove(done);
                applied.Add(done);
            }
        }
        return applied.ToArray();
    }
}
