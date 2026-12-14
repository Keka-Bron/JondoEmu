using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Jondo.Playerbots;

internal sealed record PlayerbotSettings(bool Enabled, PlayerbotPopulationOptions Population)
{
    internal static PlayerbotSettings Read(JsonElement json)
    {
        if (json.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return new(false, new());
        if (json.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Playerbots settings must be a JSON object.");
        var options = json.Deserialize<PlayerbotPopulationOptions>(new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? new();
        bool enabled = json.TryGetProperty("Enabled", out var enabledValue) && enabledValue.GetBoolean();
        string? error = Validate(options);
        if (error != null) throw new ArgumentException(error);
        return new(enabled, options);
    }

    internal static string? Validate(PlayerbotPopulationOptions o)
    {
        if (o.Population is < 1 or > PlayerbotPopulationOptions.MaximumPopulation)
            return "Population must be between 1 and 10,000.";
        if (o.DecisionsPerSecond is < 1 or > 500) return "DecisionsPerSecond must be between 1 and 500.";
        if (o.ConcurrentActivities is < 1 or > 256) return "ConcurrentActivities must be between 1 and 256.";
        if (o.AutonomousFights is < 0 or > 256) return "AutonomousFights must be between 0 and 256.";
        if (o.SpawnIntervalMilliseconds is < 100 or > 60_000) return "SpawnIntervalMilliseconds must be between 100 and 60,000.";
        if (o.MinimumThinkMilliseconds is < 1_000 or > 60_000) return "MinimumThinkMilliseconds must be between 1,000 and 60,000.";
        if (o.DistantThinkMilliseconds < o.MinimumThinkMilliseconds || o.DistantThinkMilliseconds > 300_000)
            return "DistantThinkMilliseconds must be at least MinimumThinkMilliseconds and at most 300,000.";
        if (o.DungeonReservePercent is < 1 or > 100) return "DungeonReservePercent must be between 1 and 100.";
        if (o.DungeonResponseSeconds is < 1 or > 120) return "DungeonResponseSeconds must be between 1 and 120.";
        if (o.InitialMinimumLevel is < 1 or > 200 || o.InitialMaximumLevel < o.InitialMinimumLevel || o.InitialMaximumLevel > 200)
            return "Initial levels must satisfy 1 <= minimum <= maximum <= 200.";
        if (o.MarketBudgetPercent is < 1 or > 50) return "MarketBudgetPercent must be between 1 and 50.";
        if (o.MaxSalesPerVisit is < 0 or > 10) return "MaxSalesPerVisit must be between 0 and 10.";
        if (o.MarketVisitMinutes is < 5 or > 1_440) return "MarketVisitMinutes must be between 5 and 1,440.";
        if (o.MarketActionsPerMinute is < 1 or > 3_600) return "MarketActionsPerMinute must be between 1 and 3,600.";
        if (o.SocialCooldownMinutes is < 1 or > 1_440) return "SocialCooldownMinutes must be between 1 and 1,440.";
        return null;
    }
}
