using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record GuildLogbookRequest() : GameRequest;
public sealed record GuildLogbookEvent(IReadOnlyList<GuildLogbookEntry> GlobalActivities,
    IReadOnlyList<GuildLogbookEntry> MissionActivities, IReadOnlyList<GuildLogbookEntry> RaidActivities,
    IReadOnlyList<GuildLogbookEntry> ChestActivities) : GameEvent;
public sealed record GuildLogbookEntry(int GuildId, long Date, GuildLogbookEntryCase ActivityCase);

public enum GuildChestEventType { Deposit, Withdraw, Transfer }
public enum GuildPlayerFlowEventType { Join, Leave, ApplyRefused }
public enum GuildRankActivityType { Creation, Update, Delete }

public sealed record GuildLogbookEntryChestActivity(int Quantity, ObjectItem? Object, int SourceTabId,
    int DestinationTabId, string PlayerName, long PlayerId, GuildChestEventType EventType);
public sealed record GuildLogbookEntryUnlockNewTabActivity();
public sealed record GuildLogbookEntryLevelUpActivity(int NewGuildLevel);
public sealed record GuildLogbookEntryPlayerFlowActivity(long PlayerId, string PlayerName,
    GuildPlayerFlowEventType PlayerFlowEventType);
public sealed record GuildLogbookEntryRankActivity(RankInformation? RankInformation, GuildRankActivityType RankActivityType);
public sealed record GuildLogbookEntryPlayerRankUpdateActivity(RankInformation? RankInformation, long TargetPlayerId,
    long SourcePlayerId, string TargetPlayerName, string SourcePlayerName);

public sealed record GuildLogbookEntryWeeklyStepActivity(int Step, int ActivityId);
public sealed record GuildLogbookEntryUpdateNextWeeklyActivity(long PlayerId, int ActivityId, string PlayerName);
public sealed record GuildLogbookEntryMissionConfigurationActivity(long PlayerId, string PlayerName);
public sealed record GuildLogbookEntryMissionCompleteActivity(long PlayerId, string PlayerName, int MissionId);
public sealed record GuildLogbookEntryMissionRerollActivity(int PreviousMissionId, long PlayerId,
    string PlayerName, int NewMissionId);

public sealed record GuildLogbookEntryRaidPurchaseActivity(int RaidId, string PlayerName, string RaidUuid, long PlayerId);
public sealed record GuildLogbookEntryRaidFinishedActivity(int RaidId, string RaidUuid);
public sealed record GuildLogbookEntryRaidUpdateDescriptionActivity(long PlayerId, int RaidId, string PlayerName,
    string RaidUuid, string Description);
public sealed record GuildLogbookEntryRaidKickedActivity(long SourcePlayerId, string TargetPlayerName,
    long TargetPlayerId, string RaidUuid, int RaidId, string SourcePlayerName);
public sealed record GuildLogbookEntryRaidUpdateCaptainActivity(long TargetPlayerId, string RaidUuid,
    int RaidId, string SourcePlayerName, string TargetPlayerName, long SourcePlayerId);

[JsonDerivedType(typeof(GuildLogbookEntryCaseNone), "None")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseChestActivity), "ChestActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseUnlockNewTabActivity), "UnlockNewTabActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseLevelUpActivity), "LevelUpActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCasePlayerFlowActivity), "PlayerFlowActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRankActivity), "RankActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCasePlayerRankUpdateActivity), "PlayerRankUpdateActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseWeeklyStepActivity), "WeeklyStepActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseUpdateNextWeeklyActivity), "UpdateNextWeeklyActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseMissionConfigurationActivity), "MissionConfigurationActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseMissionCompleteActivity), "MissionCompleteActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseMissionRerollActivity), "MissionRerollActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRaidPurchaseActivity), "RaidPurchaseActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRaidFinishedActivity), "RaidFinishedActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRaidUpdateDescriptionActivity), "RaidUpdateDescriptionActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRaidKickedActivity), "RaidKickedActivity")]
[JsonDerivedType(typeof(GuildLogbookEntryCaseRaidUpdateCaptainActivity), "RaidUpdateCaptainActivity")]
public abstract record GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseNone() : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseChestActivity(GuildLogbookEntryChestActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseUnlockNewTabActivity(GuildLogbookEntryUnlockNewTabActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseLevelUpActivity(GuildLogbookEntryLevelUpActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCasePlayerFlowActivity(GuildLogbookEntryPlayerFlowActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRankActivity(GuildLogbookEntryRankActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCasePlayerRankUpdateActivity(GuildLogbookEntryPlayerRankUpdateActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseWeeklyStepActivity(GuildLogbookEntryWeeklyStepActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseUpdateNextWeeklyActivity(GuildLogbookEntryUpdateNextWeeklyActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseMissionConfigurationActivity(GuildLogbookEntryMissionConfigurationActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseMissionCompleteActivity(GuildLogbookEntryMissionCompleteActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseMissionRerollActivity(GuildLogbookEntryMissionRerollActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRaidPurchaseActivity(GuildLogbookEntryRaidPurchaseActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRaidFinishedActivity(GuildLogbookEntryRaidFinishedActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRaidUpdateDescriptionActivity(GuildLogbookEntryRaidUpdateDescriptionActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRaidKickedActivity(GuildLogbookEntryRaidKickedActivity Value) : GuildLogbookEntryCase;
public sealed record GuildLogbookEntryCaseRaidUpdateCaptainActivity(GuildLogbookEntryRaidUpdateCaptainActivity Value) : GuildLogbookEntryCase;
