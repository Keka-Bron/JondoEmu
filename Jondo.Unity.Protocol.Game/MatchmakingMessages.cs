using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record DungeonMatchmakingAvailableDungeonsRequest() : GameRequest;
public sealed record DungeonMatchmakingAvailableDungeon(int DungeonId, int AnomalyPercentage);
public sealed record DungeonMatchmakingAvailableDungeonsResponse(
    IReadOnlyList<DungeonMatchmakingAvailableDungeon> Dungeons, long? BanSeconds) : GameResponse;

// Slice identities are profile-specific. Their level boundaries are a gameplay rule.
public enum DungeonMatchmakingLevelSlice
{
    Unknown0, Slice1, Slice2, Slice3, Slice4, Slice5, Slice6, Slice7,
#if !JONDO_PROTOCOL_DECEMBER
    Slice8, Slice9, Slice10,
#endif
}

public sealed record DungeonMatchmakingClassicSearch(IReadOnlyList<int> DungeonIds);
public sealed record DungeonMatchmakingRandomSearch(IReadOnlyList<DungeonMatchmakingLevelSlice> LevelSlices);
public sealed record DungeonMatchmakingPartyCompletion();
public sealed record DungeonMatchmakingSearchRequest(DungeonMatchmakingSearchRequestCase Search) : GameRequest;

[JsonDerivedType(typeof(DungeonMatchmakingSearchRequestCaseNone), "None")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchRequestCaseClassic), "Classic")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchRequestCaseRandom), "Random")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchRequestCasePartyCompletion), "PartyCompletion")]
public abstract record DungeonMatchmakingSearchRequestCase;
public sealed record DungeonMatchmakingSearchRequestCaseNone() : DungeonMatchmakingSearchRequestCase;
public sealed record DungeonMatchmakingSearchRequestCaseClassic(DungeonMatchmakingClassicSearch Value) : DungeonMatchmakingSearchRequestCase;
public sealed record DungeonMatchmakingSearchRequestCaseRandom(DungeonMatchmakingRandomSearch Value) : DungeonMatchmakingSearchRequestCase;
public sealed record DungeonMatchmakingSearchRequestCasePartyCompletion(DungeonMatchmakingPartyCompletion Value) : DungeonMatchmakingSearchRequestCase;

public enum DungeonMatchmakingSearchRefusalReason
{
    Unknown0, Unknown1, EmptySlice, Unknown3, Unknown4, BadRequiredLevel, Unknown6, Unknown7,
    PayzoneLimit, NoDungeonLeft, InternalError, InvalidRequest, NotLeader, Unknown13, UpcomingShutdown,
    DungeonCriterion, KeyMissing, Unknown17, Unknown18, AlreadyInColosseum, Unknown20, Unknown21
}

public sealed record DungeonMatchmakingSearchRefused(DungeonMatchmakingSearchRefusalReason Reason);
public sealed record DungeonMatchmakingSearchAccepted(long? EstimatedWaitSeconds = null);
public sealed record DungeonMatchmakingSearchBanned(long SecondsRemaining);
public sealed record DungeonMatchmakingSearchResponse(DungeonMatchmakingSearchResponseCase Result) : GameResponse;

[JsonDerivedType(typeof(DungeonMatchmakingSearchResponseCaseNone), "None")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchResponseCaseRefused), "Refused")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchResponseCaseAccepted), "Accepted")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchResponseCaseBanned), "Banned")]
public abstract record DungeonMatchmakingSearchResponseCase;
public sealed record DungeonMatchmakingSearchResponseCaseNone() : DungeonMatchmakingSearchResponseCase;
public sealed record DungeonMatchmakingSearchResponseCaseRefused(DungeonMatchmakingSearchRefused Value) : DungeonMatchmakingSearchResponseCase;
public sealed record DungeonMatchmakingSearchResponseCaseAccepted(DungeonMatchmakingSearchAccepted Value) : DungeonMatchmakingSearchResponseCase;
public sealed record DungeonMatchmakingSearchResponseCaseBanned(DungeonMatchmakingSearchBanned Value) : DungeonMatchmakingSearchResponseCase;

public sealed record DungeonMatchmakingActiveSearch(IReadOnlyList<int> DungeonIds);
public sealed record DungeonMatchmakingSearchStartedEvent(DungeonMatchmakingSearchStartedEventCase Search,
    long? EstimatedWaitSeconds = null) : GameEvent;

[JsonDerivedType(typeof(DungeonMatchmakingSearchStartedEventCaseNone), "None")]
[JsonDerivedType(typeof(DungeonMatchmakingSearchStartedEventCaseActive), "Active")]
public abstract record DungeonMatchmakingSearchStartedEventCase;
public sealed record DungeonMatchmakingSearchStartedEventCaseNone() : DungeonMatchmakingSearchStartedEventCase;
public sealed record DungeonMatchmakingSearchStartedEventCaseActive(DungeonMatchmakingActiveSearch Value) : DungeonMatchmakingSearchStartedEventCase;

public enum DungeonMatchmakingStopReason
{
    Stopped, GroupChanged, UserDisconnected, NotSubscribed, UpcomingShutdown, Unknown6, ColosseumRegistration, Unknown8, Unknown9
}
public sealed record DungeonMatchmakingStopSearchRequest() : GameRequest;
public sealed record DungeonMatchmakingStopSearchResponse(DungeonMatchmakingStopReason Reason) : GameResponse;

public enum DungeonMatchmakingParticipantStatus { Accepted, Waiting }
public sealed record DungeonMatchmakingParticipant(DungeonMatchmakingParticipantStatus Status, Gender Gender, int BreedId);
public sealed record DungeonMatchmakingReadyCheckEvent(IReadOnlyList<DungeonMatchmakingParticipant> Participants,
    long SecondsRemaining, bool Accepted, int? DungeonId) : GameEvent;
public enum DungeonMatchmakingAcceptResult
{
    Success, PlayerOccupied, InternalError, DungeonCriterion, KeyNeeded, NoWaitingInvitation, CannotRemoveCompanion, PlayerCannotTeleport
}
public sealed record DungeonMatchmakingAcceptRequest() : GameRequest;
public sealed record DungeonMatchmakingAcceptResponse(DungeonMatchmakingAcceptResult Result) : GameResponse;
public sealed record DungeonMatchmakingRefuseRequest() : GameRequest;

public sealed record DungeonMatchmakingSuccess(int DungeonId);
public sealed record DungeonMatchmakingFailure(bool ContinueSearch);
public sealed record DungeonMatchmakingResultEvent(DungeonMatchmakingResultEventCase Result) : GameEvent;

[JsonDerivedType(typeof(DungeonMatchmakingResultEventCaseNone), "None")]
[JsonDerivedType(typeof(DungeonMatchmakingResultEventCaseSuccess), "Success")]
[JsonDerivedType(typeof(DungeonMatchmakingResultEventCaseFailure), "Failure")]
public abstract record DungeonMatchmakingResultEventCase;
public sealed record DungeonMatchmakingResultEventCaseNone() : DungeonMatchmakingResultEventCase;
public sealed record DungeonMatchmakingResultEventCaseSuccess(DungeonMatchmakingSuccess Value) : DungeonMatchmakingResultEventCase;
public sealed record DungeonMatchmakingResultEventCaseFailure(DungeonMatchmakingFailure Value) : DungeonMatchmakingResultEventCase;

public enum DungeonMatchmakingSurrenderResult { Favorable, NotFavorable, Expired }
public sealed record DungeonMatchmakingSurrenderRequest(bool Accepted) : GameRequest;
public sealed record DungeonMatchmakingSurrenderVoteEvent(IReadOnlyList<bool> Votes, long SecondsRemaining) : GameEvent;
public sealed record DungeonMatchmakingSurrenderResultEvent(DungeonMatchmakingSurrenderResult Result) : GameEvent;
public sealed record DungeonMatchmakingSurrenderCooldownEvent(long SecondsRemaining) : GameEvent;

public enum DungeonMatchmakingKickResult { Favorable, NotFavorable, Expired }
public sealed record PartyKickRequest(int PartyId, long PlayerId) : GameRequest;
public sealed record DungeonMatchmakingKickRefuseRequest() : GameRequest;
public sealed record DungeonMatchmakingKickVoteEvent(IReadOnlyList<bool> Votes, long PlayerId, long MillisecondsRemaining) : GameEvent;
public sealed record DungeonMatchmakingKickResultEvent(long PlayerId, DungeonMatchmakingKickResult Result) : GameEvent;
public sealed record DungeonMatchmakingKickCooldownEvent(long SecondsRemaining) : GameEvent;
public sealed record DungeonMatchmakingLeavePenaltyEvent(long SecondsRemaining) : GameEvent;
