namespace Jondo.Unity.ServerMods;

/// <summary>Optional autonomous population. The host remains authoritative for every game action.</summary>
public interface IPlayerbotsWorld
{
    IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director);
    void UpdatePopulation(PlayerbotPopulationOptions options);
    PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30);
    bool IsAdministrator(long accountId);
}

/// <summary>The package chooses intentions; native sessions execute them with ordinary game rules.</summary>
public interface IPlayerbotDirector
{
    PlayerbotDecision Decide(PlayerbotObservation observation);
    void Observe(PlayerbotOutcome outcome);
}

public enum PlayerbotActivity
{
    Rest, Explore, Quest, Gather, Equipment, Monsters, Duel, Koliseum, Social, Group
}

public sealed record PlayerbotPopulationOptions
{
    public const int MaximumPopulation = 10_000;
    public int Population { get; init; } = 700;
    public int DecisionsPerSecond { get; init; } = 24;
    public int ConcurrentActivities { get; init; } = 32;
    public int AutonomousFights { get; init; } = 16;
    public int SpawnIntervalMilliseconds { get; init; } = 500;
    public int MinimumThinkMilliseconds { get; init; } = 5_000;
    public int DistantThinkMilliseconds { get; init; } = 30_000;
    public int DungeonReservePercent { get; init; } = 20;
    public int DungeonResponseSeconds { get; init; } = 10;
    // An invitation from level 100 accepts at 104 and is refused at 105.
    public int MaximumLevelAdvantage => 4;
    public int InitialMinimumLevel { get; init; } = 1;
    public int InitialMaximumLevel { get; init; } = 200;
    public bool SpawnInAstrub { get; init; } = true;
    public bool EnableQuests { get; init; } = true;
    // Keep upstream's economy OFF by default to avoid unintentional kama injection.
    // The existing PTS explicitly enables economy, with strict market budgets.
    public bool EnableEconomy { get; init; }
    public bool EnableStarterEquipment { get; init; } = true;
    public bool EnableGuilds { get; init; } = true;
    public bool EnableDuels { get; init; } = true;
    public bool EnableKoliseum { get; init; } = true;
    public bool EnableGathering { get; init; } = true;
    public bool EnableWorldTravel { get; init; } = true;
    public bool EnableDungeonReserve { get; init; } = true;
    public bool EnableChat { get; init; }
    public int MarketBudgetPercent { get; init; } = 25;
    public int MaxSalesPerVisit { get; init; } = 3;
    public int MarketVisitMinutes { get; init; } = 30;
    public int MarketActionsPerMinute { get; init; } = 90;
    public int SocialCooldownMinutes { get; init; } = 15;
}

public readonly record struct PlayerbotObservation(
    int Number, long CharacterId, int Level, long MapId, long Kamas,
    bool NearHuman, bool GroupCommitted, bool QueuedForKoliseum, DateTime UtcNow);

public readonly record struct PlayerbotDecision(PlayerbotActivity Activity, int ThinkMilliseconds, string Reason);

public readonly record struct PlayerbotOutcome(
    int Number, PlayerbotActivity Activity, bool Succeeded, DateTime UtcNow, string Detail);

public sealed record PlayerbotPopulationStatus(
    bool Running, int TargetPopulation, int Connected, int InWorld, int InCombat,
    int WithPlayers, int BusyActivities, long Decisions, long DeferredDecisions,
    long FailedActivities, double LastDecisionMilliseconds,
    IReadOnlyList<PlayerbotStatus> Bots);

public sealed record PlayerbotStatus(
    int Number, long CharacterId, string Name, int Level, long MapId,
    string Activity, string Reason, string QuestGoal, int QuestObjectives,
    bool InCombat, bool GroupCommitted);
