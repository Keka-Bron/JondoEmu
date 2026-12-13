using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Heroes.Server;

public sealed partial class HeroesMod
{
    private static void RegisterAiPlayRoute(IServerModHost host, ICharacterWorld world, HeroGroups groups,
        ICompanionFightAutomation automation)
    {
        host.RegisterAuthenticatedControlRoute(Path("ai-play"), request =>
        {
            if (!TryReadAiPlay(request.Body, out bool enabled, out long expectedMaster))
                return Reply(400, new { error = "request" });
            var master = world.FindSelectedSession(request.AccountId);
            if (master == null) return Error("world");
            if (master.AccountId != request.AccountId || master.CharacterId != expectedMaster)
                return Error("master");

            // Do not wait for a session/fight turn here: OFF must be visible to an AI
            // that is currently planning or finishing its one already-started action.
            string result = groups.SetAiPlay(master, enabled, expectedMaster);
            if (result != "ok")
                return result == "storage" ? Reply(500, new { error = result }) : Error(result);
            automation.Refresh(master);
            return Reply(200, new { aiPlayEnabled = enabled });
        });
    }

    private static bool TryReadAiPlay(string body, out bool enabled, out long masterId)
    {
        enabled = false;
        masterId = 0;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("enabled", out var flag)
                || flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !root.TryGetProperty("masterId", out var id)
                || !id.TryGetInt64(out masterId) || masterId <= 0)
                return false;
            enabled = flag.GetBoolean();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
