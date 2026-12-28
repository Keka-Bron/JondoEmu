using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Heroes.Server;

public sealed partial class HeroesMod
{
    /// <summary>More than the client's queue ever needs to offer at once: each hero takes one.</summary>
    private const int MaxElements = 64;

    private static void RegisterHarvestRoutes(IServerModHost host, ICharacterWorld world, HeroGroups groups)
    {
        host.RegisterAuthenticatedControlRoute(Path("harvest"), request =>
        {
            if (!groups.HarvestsTogether) return Error("off");
            var master = world.FindSelectedSession(request.AccountId);
            if (master == null) return Error("world");
            if (Elements(request.Body) is not { } elements) return Reply(400, new { error = "elements" });
            using var turn = master.EnterTurnAsync().GetAwaiter().GetResult();
            var (result, accepted) = groups.HarvestAsync(master, elements).GetAwaiter().GetResult();
            return result == "ok" ? Reply(200, new { accepted }) : Error(result);
        });
        host.RegisterAuthenticatedControlRoute(Path("harvest/cancel"), request =>
        {
            var master = world.FindSelectedSession(request.AccountId);
            if (master == null) return Error("world");
            if (Elements(request.Body) is not { } elements) return Reply(400, new { error = "elements" });
            using var turn = master.EnterTurnAsync().GetAwaiter().GetResult();
            return Reply(200, new { cancelled = groups.CancelHarvests(master.CharacterId, elements) });
        });
    }

    /// <summary>The body's «elements», none when it names none, or null when they are not a short list of ids.</summary>
    internal static IReadOnlyList<int>? Elements(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!json.RootElement.TryGetProperty("elements", out var list)) return [];
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > MaxElements) return null;
            var ids = new List<int>();
            foreach (var one in list.EnumerateArray())
            {
                if (one.ValueKind != JsonValueKind.Number || !one.TryGetInt32(out int id) || id <= 0) return null;
                ids.Add(id);
            }
            return ids;
        }
        catch (JsonException) { return null; }
    }
}