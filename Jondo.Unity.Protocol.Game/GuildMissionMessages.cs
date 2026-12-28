using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record GuildWeeklyActivity(int ActivityId, int Step, int PersonalActivityLimit,
    int PersonalActivity, int? NextActivityId);
public sealed record GuildNextWeeklyActivityRequest(int ActivityId) : GameRequest;
public sealed record GuildWeeklyActivityUpdatedEvent(GuildWeeklyActivity? Activity) : GameEvent;
public sealed record GuildWeeklyActivityRequest() : GameRequest;
public sealed record GuildWeeklyActivityResponse(GuildWeeklyActivityResponseCase ResultCase) : GameResponse;
public sealed record GuildWeeklyActivityResponseSuccess(GuildWeeklyActivity? Activity);
public sealed record GuildWeeklyActivityResponseUnselected();

[JsonDerivedType(typeof(GuildWeeklyActivityResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildWeeklyActivityResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildWeeklyActivityResponseCaseUnselected), "Unselected")]
public abstract record GuildWeeklyActivityResponseCase;
public sealed record GuildWeeklyActivityResponseCaseNone() : GuildWeeklyActivityResponseCase;
public sealed record GuildWeeklyActivityResponseCaseSuccess(GuildWeeklyActivityResponseSuccess Value) : GuildWeeklyActivityResponseCase;
public sealed record GuildWeeklyActivityResponseCaseUnselected(GuildWeeklyActivityResponseUnselected Value) : GuildWeeklyActivityResponseCase;

public sealed record GuildActivityTierSelectResponse(GuildActivityTierSelectResponseCase ResultCase) : GameResponse;
public sealed record GuildActivityTierSelectResponseSuccess(GuildMissionPreferences? Preferences,
    GuildWeeklyActivity? Activity, GuildMissionPool? Pool);

[JsonDerivedType(typeof(GuildActivityTierSelectResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildActivityTierSelectResponseCaseSuccess), "Success")]
public abstract record GuildActivityTierSelectResponseCase;
public sealed record GuildActivityTierSelectResponseCaseNone() : GuildActivityTierSelectResponseCase;
public sealed record GuildActivityTierSelectResponseCaseSuccess(GuildActivityTierSelectResponseSuccess Value) : GuildActivityTierSelectResponseCase;

public sealed record GuildWeeklyRewardsRequest() : GameRequest;
public sealed record GuildWeeklyRewardsClaimRequest() : GameRequest;
public sealed record GuildWeeklyRewardsResponse(GuildWeeklyRewards? Rewards) : GameResponse;
public sealed record GuildWeeklyRewards(int WeeklyTokens);

public sealed record GuildMissionPreferencesRequest() : GameRequest;
public sealed record GuildMissionPreferencesResponse(GuildMissionPreferencesResponseCase ResultCase) : GameResponse;
public sealed record GuildMissionPreferencesResponseSuccess(GuildMissionPreferences? Preferences);
public sealed record GuildMissionPreferencesResponseError();

[JsonDerivedType(typeof(GuildMissionPreferencesResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionPreferencesResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildMissionPreferencesResponseCaseError), "Error")]
public abstract record GuildMissionPreferencesResponseCase;
public sealed record GuildMissionPreferencesResponseCaseNone() : GuildMissionPreferencesResponseCase;
public sealed record GuildMissionPreferencesResponseCaseSuccess(GuildMissionPreferencesResponseSuccess Value) : GuildMissionPreferencesResponseCase;
public sealed record GuildMissionPreferencesResponseCaseError(GuildMissionPreferencesResponseError Value) : GuildMissionPreferencesResponseCase;

public sealed record GuildMissionPreferencesUpdateRequest(GuildMissionPreferences? Preferences) : GameRequest;
public sealed record GuildMissionPreferencesUpdateResponse(GuildMissionPreferencesUpdateResponseCase ResultCase) : GameResponse;
public sealed record GuildMissionPreferencesUpdateResponseSuccess(GuildMissionPreferences? Preferences);
public sealed record GuildMissionPreferencesUpdateResponseError();

[JsonDerivedType(typeof(GuildMissionPreferencesUpdateResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionPreferencesUpdateResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildMissionPreferencesUpdateResponseCaseError), "Error")]
public abstract record GuildMissionPreferencesUpdateResponseCase;
public sealed record GuildMissionPreferencesUpdateResponseCaseNone() : GuildMissionPreferencesUpdateResponseCase;
public sealed record GuildMissionPreferencesUpdateResponseCaseSuccess(GuildMissionPreferencesUpdateResponseSuccess Value) : GuildMissionPreferencesUpdateResponseCase;
public sealed record GuildMissionPreferencesUpdateResponseCaseError(GuildMissionPreferencesUpdateResponseError Value) : GuildMissionPreferencesUpdateResponseCase;

public sealed record GuildMissionListenStartRequest() : GameRequest;
public sealed record GuildMissionListenStartResponse() : GameResponse;
public sealed record GuildMissionListenStopRequest() : GameRequest;
public sealed record GuildMissionListenStopResponse() : GameResponse;
public sealed record GuildMissionNotificationEvent(int MissionId) : GameEvent;
public sealed record GuildMissionUpdatedEvent(GuildMission? Mission) : GameEvent;
#if !JONDO_MODERN_PROTOCOL
public sealed record GuildMissionPool(IReadOnlyList<GuildMission> Missions, IReadOnlyList<GuildMission> EventMissions);
#else
public sealed record GuildMissionPool(IReadOnlyList<GuildMission> Missions);
#endif
public sealed record GuildMission(string Uuid, IReadOnlyList<GuildMissionSubscriber> Subscribers,
    int MissionId, GuildMissionObjective? Objective);
public sealed record GuildMissionSubscriber(bool Connected, string PlayerName, int BreedId, int Level,
    bool Finished, Gender Gender, long PlayerId);
public sealed record GuildMissionObjective(int ObjectiveId, GuildMissionObjectiveCase StateCase);
public sealed record GuildMissionObjectiveDefaultState();
public sealed record GuildMissionObjectiveCompleted();
public sealed record GuildMissionObjectiveProgress(long Value);

[JsonDerivedType(typeof(GuildMissionObjectiveCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionObjectiveCaseDefaultState), "DefaultState")]
[JsonDerivedType(typeof(GuildMissionObjectiveCaseCompleted), "Completed")]
[JsonDerivedType(typeof(GuildMissionObjectiveCaseProgress), "Progress")]
public abstract record GuildMissionObjectiveCase;
public sealed record GuildMissionObjectiveCaseNone() : GuildMissionObjectiveCase;
public sealed record GuildMissionObjectiveCaseDefaultState(GuildMissionObjectiveDefaultState Value) : GuildMissionObjectiveCase;
public sealed record GuildMissionObjectiveCaseCompleted(GuildMissionObjectiveCompleted Value) : GuildMissionObjectiveCase;
public sealed record GuildMissionObjectiveCaseProgress(GuildMissionObjectiveProgress Value) : GuildMissionObjectiveCase;

public sealed record GuildMissionPoolRequest() : GameRequest;
public sealed record GuildMissionPoolResponse(GuildMissionPoolResponseCase ResultCase) : GameResponse;
public sealed record GuildMissionPoolResponseSuccess(GuildMissionPool? Pool);
public sealed record GuildMissionPoolResponseError();

[JsonDerivedType(typeof(GuildMissionPoolResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionPoolResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildMissionPoolResponseCaseError), "Error")]
public abstract record GuildMissionPoolResponseCase;
public sealed record GuildMissionPoolResponseCaseNone() : GuildMissionPoolResponseCase;
public sealed record GuildMissionPoolResponseCaseSuccess(GuildMissionPoolResponseSuccess Value) : GuildMissionPoolResponseCase;
public sealed record GuildMissionPoolResponseCaseError(GuildMissionPoolResponseError Value) : GuildMissionPoolResponseCase;

public sealed record GuildMissionSubscribeRequest(bool Subscribe, string MissionUuid) : GameRequest;
public sealed record GuildMissionSubscribeResponse(GuildMissionSubscribeResponseCase ResultCase) : GameResponse;
public sealed record GuildMissionSubscribeResponseSuccess(GuildMission? Mission);

[JsonDerivedType(typeof(GuildMissionSubscribeResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionSubscribeResponseCaseSuccess), "Success")]
public abstract record GuildMissionSubscribeResponseCase;
public sealed record GuildMissionSubscribeResponseCaseNone() : GuildMissionSubscribeResponseCase;
public sealed record GuildMissionSubscribeResponseCaseSuccess(GuildMissionSubscribeResponseSuccess Value) : GuildMissionSubscribeResponseCase;

public sealed record GuildMissionRerollRequest(string MissionUuid) : GameRequest;
public sealed record GuildMissionRerollResponse(GuildMissionRerollResponseCase ResultCase) : GameResponse;
public sealed record GuildMissionRerollResponseSuccess(string PreviousMissionUuid, GuildMission? Mission);
public sealed record GuildMissionRerollResponseError();

[JsonDerivedType(typeof(GuildMissionRerollResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildMissionRerollResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildMissionRerollResponseCaseError), "Error")]
public abstract record GuildMissionRerollResponseCase;
public sealed record GuildMissionRerollResponseCaseNone() : GuildMissionRerollResponseCase;
public sealed record GuildMissionRerollResponseCaseSuccess(GuildMissionRerollResponseSuccess Value) : GuildMissionRerollResponseCase;
public sealed record GuildMissionRerollResponseCaseError(GuildMissionRerollResponseError Value) : GuildMissionRerollResponseCase;
