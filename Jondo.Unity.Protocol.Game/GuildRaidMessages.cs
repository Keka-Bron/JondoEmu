using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

// Board participants and raid states
public sealed record RaidGuildInformation(string GuildId, SocialEmblem? Emblem, string Name);
public sealed record RaidNoteAuthor(long CharacterId, string Name);
public sealed record RaidNote(RaidNoteAuthor? Author, string CreationDate, string Description);
public sealed record RaidParticipant(int GroupId, bool IsCaptain, bool IsGuest, OptionalPlayerInformation? Player);
public sealed record RaidUnavailablePlayer(string ParticipantKey);
public sealed record OptionalPlayerInformation(OptionalPlayerInformationCase Information);

[JsonDerivedType(typeof(OptionalPlayerInformationCaseNone), "None")]
[JsonDerivedType(typeof(OptionalPlayerInformationCasePlayer), "Player")]
[JsonDerivedType(typeof(OptionalPlayerInformationCaseUnavailable), "Unavailable")]
public abstract record OptionalPlayerInformationCase;
public sealed record OptionalPlayerInformationCaseNone() : OptionalPlayerInformationCase;
public sealed record OptionalPlayerInformationCasePlayer(RaidPlayerInformation Value) : OptionalPlayerInformationCase;
public sealed record OptionalPlayerInformationCaseUnavailable(RaidUnavailablePlayer Value) : OptionalPlayerInformationCase;

public sealed record RaidInConstitution(
    RaidNote? Note, IReadOnlyList<RaidParticipant> Participants, int RaidId, IReadOnlyList<RaidPlayerInformation> BlockedPlayers);
public sealed record RaidStarting(
    IReadOnlyList<string> AcceptedParticipantKeys, string Deadline, IReadOnlyList<RaidParticipant> Participants,
    int RaidId, RaidNote? Note);
public sealed record RaidRunningSummary(int RaidId, IReadOnlyList<RaidParticipant> Participants, RaidNote? Note, string RaidUuid);
public sealed record RaidFinished(
    string RaidUuid, IReadOnlyList<RaidParticipant> Participants, int RaidId, long Duration,
    IReadOnlyList<int> ValidatedGoalIds, int Score, RaidNote? Note);

public sealed record GuildRaidShowRequest() : GameRequest;
public sealed record GuildRaidShowResponse(GuildRaidShowResponseCase Result) : GameResponse;
public enum GuildRaidShowError { GuildRequired }
public sealed record GuildRaidShowSuccess(
    IReadOnlyDictionary<string, RaidInConstitution> InConstitution,
    IReadOnlyDictionary<string, RaidRunningSummary> Running,
    IReadOnlyDictionary<string, RaidStarting> Starting,
    IReadOnlyDictionary<string, RaidFinished> Finished);

[JsonDerivedType(typeof(GuildRaidShowResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildRaidShowResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildRaidShowResponseCaseError), "Error")]
public abstract record GuildRaidShowResponseCase;
public sealed record GuildRaidShowResponseCaseNone() : GuildRaidShowResponseCase;
public sealed record GuildRaidShowResponseCaseSuccess(GuildRaidShowSuccess Value) : GuildRaidShowResponseCase;
public sealed record GuildRaidShowResponseCaseError(GuildRaidShowError Value) : GuildRaidShowResponseCase;

public sealed record RaidUpdatedEvent(string RaidUuid, RaidUpdatedEventCase State) : GameEvent;

[JsonDerivedType(typeof(RaidUpdatedEventCaseNone), "None")]
[JsonDerivedType(typeof(RaidUpdatedEventCaseInConstitution), "InConstitution")]
[JsonDerivedType(typeof(RaidUpdatedEventCaseStarting), "Starting")]
[JsonDerivedType(typeof(RaidUpdatedEventCaseRunning), "Running")]
[JsonDerivedType(typeof(RaidUpdatedEventCaseFinished), "Finished")]
public abstract record RaidUpdatedEventCase;
public sealed record RaidUpdatedEventCaseNone() : RaidUpdatedEventCase;
public sealed record RaidUpdatedEventCaseInConstitution(RaidInConstitution Value) : RaidUpdatedEventCase;
public sealed record RaidUpdatedEventCaseStarting(RaidStarting Value) : RaidUpdatedEventCase;
public sealed record RaidUpdatedEventCaseRunning(RaidRunningSummary Value) : RaidUpdatedEventCase;
public sealed record RaidUpdatedEventCaseFinished(RaidFinished Value) : RaidUpdatedEventCase;

// Purchase and membership
public sealed record RaidPurchaseRequest(int RaidId, int? GroupId) : GameRequest;
public sealed record RaidPurchaseResponse(RaidPurchaseResult Result) : GameResponse;
public sealed record RaidPurchasedEvent(RaidInConstitution? Raid, string RaidUuid) : GameEvent;
public enum RaidPurchaseResult
{
    Success, UnknownRaid, MissingRight, NotEnoughMoney, CaptainHasActiveRaid, InvalidGroup, GuildRequired,
    UnknownError, RaidDeactivated,
}

public sealed record RaidJoinRequest(int? GroupId, string RaidUuid) : GameRequest;
public sealed record RaidJoinResponse(RaidJoinResult Result) : GameResponse;
public enum RaidJoinResult
{
    Success, GuildRequired, NoRaidInConstitution, InvalidGroup, RaidOrGroupFull, IsInBlockList, AlreadyInRaid,
    IsInAnotherRaid, UnknownError, RaidIsStarting, SubscriptionRequired,
}

public sealed record RaidLeaveRequest() : GameRequest;
public sealed record RaidLeaveResponse(RaidLeaveResult Result) : GameResponse;
public enum RaidLeaveResult { Success, RequireRaid, ImpossibleWhileCaptain }
public sealed record RaidUpdateCaptainRequest(string CaptainKey, string RaidUuid) : GameRequest;
public sealed record RaidUpdateCaptainResponse(RaidUpdateCaptainResult Result) : GameResponse;
public enum RaidUpdateCaptainResult
{
    Success, GuildRequired, RaidNotFound, NotCaptainAndMissingRight, ExternCannotBeCaptain, TargetNotInRaid,
    TargetIsAlreadyCaptain, RaidIsStarting,
}

public sealed record RaidRemoveParticipantRequest(string RaidUuid, string ParticipantKey, bool Block) : GameRequest;
public sealed record RaidRemoveParticipantResponse(RaidRemoveParticipantResult Result) : GameResponse;
public enum RaidRemoveParticipantResult
{
    Success, RequireRaid, RaidInProgress, NotCaptain, TargetNotInRaid, RaidIsStarting, UnknownError,
}
public sealed record RaidUnblockRequest(string ParticipantKey, string RaidUuid) : GameRequest;
public sealed record RaidUpdateDescriptionRequest(string Description, string RaidUuid) : GameRequest;
public sealed record RaidMoveGroupRequest(int GroupId) : GameRequest;

// Start and cancellation
public sealed record RaidStartRequest() : GameRequest;
public sealed record RaidStartResponse(RaidStartResponseCase Result) : GameResponse;
public sealed record RaidStartSuccess();
public sealed record RaidStartDisconnectedParticipants(IReadOnlyList<OptionalPlayerInformation> Participants);
public sealed record RaidStartSubscriptionsMissing(IReadOnlyList<OptionalPlayerInformation> Participants);
public enum RaidStartError
{
    NoError, NoRaidInConstitution, MissingCaptain, MalformedRaid, NotCaptain, RaidDeactivated, NotMember, SubscriptionsMissing,
}

[JsonDerivedType(typeof(RaidStartResponseCaseNone), "None")]
[JsonDerivedType(typeof(RaidStartResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(RaidStartResponseCaseError), "Error")]
[JsonDerivedType(typeof(RaidStartResponseCaseDisconnectedParticipants), "DisconnectedParticipants")]
[JsonDerivedType(typeof(RaidStartResponseCaseSubscriptionsMissing), "SubscriptionsMissing")]
public abstract record RaidStartResponseCase;
public sealed record RaidStartResponseCaseNone() : RaidStartResponseCase;
public sealed record RaidStartResponseCaseSuccess(RaidStartSuccess Value) : RaidStartResponseCase;
public sealed record RaidStartResponseCaseError(RaidStartError Value) : RaidStartResponseCase;
public sealed record RaidStartResponseCaseDisconnectedParticipants(RaidStartDisconnectedParticipants Value) : RaidStartResponseCase;
public sealed record RaidStartResponseCaseSubscriptionsMissing(RaidStartSubscriptionsMissing Value) : RaidStartResponseCase;

public sealed record RaidStartPromptEvent(int RaidId, string Deadline) : GameEvent;
public sealed record RaidStartAnswerRequest(bool Accepted) : GameRequest;
public sealed record RaidStartAnswerResponse(RaidStartAnswerResult Result) : GameResponse;
public enum RaidStartAnswerResult { Accepted, OccupiedCannotAccept, Declined }
public sealed record RaidStartCanceledEvent(RaidStartCanceledEventCase Reason) : GameEvent;
public sealed record RaidStartRefused(OptionalPlayerInformation? Participant);
public sealed record RaidStartTimedOut(IReadOnlyList<OptionalPlayerInformation> MissingParticipants);
public sealed record RaidStartCanceledSubscriptionsMissing(IReadOnlyList<OptionalPlayerInformation> Participants);

[JsonDerivedType(typeof(RaidStartCanceledEventCaseNone), "None")]
[JsonDerivedType(typeof(RaidStartCanceledEventCaseRefused), "Refused")]
[JsonDerivedType(typeof(RaidStartCanceledEventCaseTimedOut), "TimedOut")]
[JsonDerivedType(typeof(RaidStartCanceledEventCaseSubscriptionsMissing), "SubscriptionsMissing")]
public abstract record RaidStartCanceledEventCase;
public sealed record RaidStartCanceledEventCaseNone() : RaidStartCanceledEventCase;
public sealed record RaidStartCanceledEventCaseRefused(RaidStartRefused Value) : RaidStartCanceledEventCase;
public sealed record RaidStartCanceledEventCaseTimedOut(RaidStartTimedOut Value) : RaidStartCanceledEventCase;
public sealed record RaidStartCanceledEventCaseSubscriptionsMissing(RaidStartCanceledSubscriptionsMissing Value) : RaidStartCanceledEventCase;

// Running raid tracking and controls
public sealed record ShowAndListenRunningRaidRequest(string RaidUuid) : GameRequest;
public sealed record StopListeningRunningRaidRequest() : GameRequest;
public sealed record ShowAndListenRunningRaidResponse(ShowAndListenRunningRaidResponseCase Result) : GameResponse;
public sealed record ShowAndListenRunningRaidSuccess(RunningRaid? Raid);
public enum ShowAndListenRunningRaidError { Unknown0, UseJoinedRaid, Unknown2, Unknown3 }

[JsonDerivedType(typeof(ShowAndListenRunningRaidResponseCaseNone), "None")]
[JsonDerivedType(typeof(ShowAndListenRunningRaidResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(ShowAndListenRunningRaidResponseCaseError), "Error")]
public abstract record ShowAndListenRunningRaidResponseCase;
public sealed record ShowAndListenRunningRaidResponseCaseNone() : ShowAndListenRunningRaidResponseCase;
public sealed record ShowAndListenRunningRaidResponseCaseSuccess(ShowAndListenRunningRaidSuccess Value) : ShowAndListenRunningRaidResponseCase;
public sealed record ShowAndListenRunningRaidResponseCaseError(ShowAndListenRunningRaidError Value) : ShowAndListenRunningRaidResponseCase;

public sealed record RunningRaidUpdateCaptainRequest(string CaptainKey) : GameRequest;
public sealed record RunningRaidUpdateCaptainResponse(RunningRaidUpdateCaptainResult Result) : GameResponse;
public sealed record RunningRaidCaptainUpdatedEvent(string CaptainKey, string RaidUuid) : GameEvent;
public enum RunningRaidUpdateCaptainResult
{
    Success, NotInRaid, NotCaptain, TargetIsDisconnected, TargetHasLeftRaid, InvalidTarget,
}
public sealed record RunningRaidLeaveRequest() : GameRequest;
public sealed record RunningRaidLeaveResponse(RunningRaidLeaveResult Result) : GameResponse;
public enum RunningRaidLeaveResult { Success, NotInRaid, TargetIsOccupied }
public sealed record RunningRaidRestartRequest() : GameRequest;
public sealed record RunningRaidRestartResponse(RunningRaidRestartResult Result) : GameResponse;
public enum RunningRaidRestartResult { Success, NotInRaid, ImpossibleForThisRaid, NotCaptain, FailedRestart }
public sealed record RunningRaidRestartedEvent(string RaidUuid, RunningRaid? Raid) : GameEvent;
public sealed record RunningRaidFinishRequest() : GameRequest;
public sealed record RunningRaidFinishResponse(RunningRaidFinishResult Result) : GameResponse;
public enum RunningRaidFinishResult { Success, NotInRaid, ImpossibleForThisRaid, NotCaptain }
public sealed record RunningRaidFinishedEvent(
    long Duration, int Score, IReadOnlyList<int> ValidatedGoalIds, bool NewHighScore,
    IReadOnlyDictionary<int, RaidRewardState> RewardStates) : GameEvent;
public enum RaidRewardState { Unknown0, ToClaim, Unknown2 }

// Player raids and weekly rewards
public sealed record PlayerRaid(RaidGuildInformation? Guild, string RaidUuid, PlayerRaidCase State);

[JsonDerivedType(typeof(PlayerRaidCaseNone), "None")]
[JsonDerivedType(typeof(PlayerRaidCaseInConstitution), "InConstitution")]
[JsonDerivedType(typeof(PlayerRaidCaseStarting), "Starting")]
[JsonDerivedType(typeof(PlayerRaidCaseRunning), "Running")]
public abstract record PlayerRaidCase;
public sealed record PlayerRaidCaseNone() : PlayerRaidCase;
public sealed record PlayerRaidCaseInConstitution(RaidInConstitution Value) : PlayerRaidCase;
public sealed record PlayerRaidCaseStarting(RaidStarting Value) : PlayerRaidCase;
public sealed record PlayerRaidCaseRunning(RaidRunningSummary Value) : PlayerRaidCase;

public sealed record PlayerFinishedRaid(RaidGuildInformation? Guild, RaidFinished? Raid);
public sealed record PlayerRaidWeeklyResult(IReadOnlyList<int> UnlockedRewardIds, int BestScore);
public sealed record PlayerRaidClaimedRewards(IReadOnlyList<int> RewardIds, int RaidId);
public sealed record PlayerRaidShowAndListenRequest() : GameRequest;
public sealed record PlayerRaidStopListeningRequest() : GameRequest;
public sealed record PlayerRaidShowAndListenResponse(
    IReadOnlyDictionary<string, PlayerFinishedRaid> FinishedRaids,
    IReadOnlyDictionary<int, PlayerRaidWeeklyResult> WeeklyResults,
    PlayerRaid? CurrentRaid, PlayerRaidClaimedRewards? ClaimedRewards) : GameResponse;
public sealed record PlayerRaidUpdatedEvent(PlayerRaid? PlayerRaid) : GameEvent;
public sealed record PlayerRaidClearedEvent() : GameEvent;
public sealed record RaidClaimRewardsRequest(int RaidId) : GameRequest;
public sealed record RaidClaimRewardsResponse(RaidClaimRewardsResult Result) : GameResponse;
public enum RaidClaimRewardsResult
{
    Success, NoRewardToClaim, RewardsAlreadyClaimed, InvalidRaid, InventoryFull, SubscriptionRequired,
}

// Invitations
public sealed record RaidInvitationRequest(long TargetId) : GameRequest;
public sealed record RaidInvitationResponse(RaidInvitationResult Result) : GameResponse;
public enum RaidInvitationResult
{
    Success, RequireRaid, RaidFull, TargetNotFound, TargetIsOccupied, TargetHasRaid, InvitationImpossibleForExtern,
    NoRaidInConstitution, TargetIsInYourRaid, TargetIsBlocked, TargetIsDisconnected, TargetSubscriptionRequired,
}
public sealed record RaidInvitationEvent(RaidGuildInformation? Guild, int RaidId) : GameEvent;
public sealed record RaidInvitationAnswerRequest(bool Accepted) : GameRequest;
public sealed record RaidInvitationAnswerResponse(RaidInvitationAnswerResult Result, PlayerRaid? PlayerRaid) : GameResponse;
public enum RaidInvitationAnswerResult
{
    Success, NoPendingInvitation, RaidFull, AlreadyInRaid, NoRaidInConstitution, IsInBlockList, UnknownError,
    RaidIsStarting, SubscriptionRequired,
}

// Weekly ladder
public sealed record RaidLadderEntry(int Position, int Score, long Duration, RaidGuildInformation? Guild);
public sealed record RaidLadder(int RankedGuildCount, IReadOnlyList<RaidLadderEntry> Entries);
public sealed record ShowAndListenRaidLadderRequest() : GameRequest;
public sealed record ShowAndListenRaidLadderResponse(
    IReadOnlyDictionary<int, RaidLadder> CurrentLadders,
    IReadOnlyDictionary<int, RaidLadder> PreviousLadders,
    IReadOnlyDictionary<int, RaidLadderEntry> PreviousGuildEntries,
    IReadOnlyDictionary<int, RaidLadderEntry> CurrentGuildEntries) : GameResponse;
public sealed record StopListeningRaidLadderRequest() : GameRequest;
public sealed record StopListeningRaidLadderResponse() : GameResponse;
public sealed record RaidLadderUpdatedEvent(RaidLadder? Ladder, int RaidId, RaidLadderEntry? GuildEntry) : GameEvent;
public sealed record RaidLaddersUpdatedEvent(
    IReadOnlyDictionary<int, RaidLadderEntry> GuildEntries, IReadOnlyDictionary<int, RaidLadder> Ladders) : GameEvent;
