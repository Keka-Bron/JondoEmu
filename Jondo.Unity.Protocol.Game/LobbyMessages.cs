using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record LobbyPlayerInfo(long CharacterId, string ApplicationDate, int BreedId, int Level,
    string PlayerUid, Gender Gender, string Name);
public sealed record LobbyAnnouncement(int ActivityType, int ActivityId, int GroupSize, bool AutoJoin, string LobbyUid,
    IReadOnlyList<int> AchievementIds, IReadOnlyList<int> TagIds, string CreationDate, int MinimumLevel,
    LobbyPlayerInfo Owner, IReadOnlyList<LobbyPlayerInfo> Members, string Description);
public enum LobbyApplicationState { Rejected, Pending }
public sealed record LobbyApplication(LobbyApplicationState State, string LobbyUid);
public sealed record LobbyBoard(IReadOnlyList<LobbyAnnouncement> Announcements, IReadOnlyList<LobbyApplication> Applications);
public enum LobbyBoardError { Disabled, Unknown1, InvalidPlayer }
public sealed record LobbyBoardRequest() : GameRequest;
public sealed record LobbyBoardResponse(LobbyBoardResponseCase Result) : GameResponse;

[JsonDerivedType(typeof(LobbyBoardResponseCaseNone), "None")]
[JsonDerivedType(typeof(LobbyBoardResponseCaseBoard), "Board")]
[JsonDerivedType(typeof(LobbyBoardResponseCaseError), "Error")]
public abstract record LobbyBoardResponseCase;
public sealed record LobbyBoardResponseCaseNone() : LobbyBoardResponseCase;
public sealed record LobbyBoardResponseCaseBoard(LobbyBoard Value) : LobbyBoardResponseCase;
public sealed record LobbyBoardResponseCaseError(LobbyBoardError Value) : LobbyBoardResponseCase;

public sealed record LobbyCloseBoardRequest() : GameRequest;
public sealed record LobbyOwnedAnnouncement(IReadOnlyList<LobbyPlayerInfo> Applicants, LobbyAnnouncement Announcement,
    IReadOnlyList<LobbyPlayerInfo> RejectedPlayers);
public sealed record LobbyOwnAnnouncementRequest() : GameRequest;
public sealed record LobbyOwnAnnouncementResponse(LobbyOwnedAnnouncement? OwnedLobby) : GameResponse;

public enum LobbyWriteResult
{
    Success, Success1, InvalidAuthor, InvalidTags, InvalidDescription, NotOwned, AlreadyOwned, InvalidGroupSize,
    InvalidActivityType, Disabled, AlreadyMember, PlayerDelayed, MutedAuthor, AlreadyApplying, NotDungeonId,
    MonsterNotFound, MonsterNoBountyQuest, InvalidLevel, InvalidQuest, NotRaidCaptain, InvalidRaid, DungeonUnavailable,
#if JONDO_MODERN_PROTOCOL
    FullWithPartyMembers, Unknown23,
#endif
}

public sealed record LobbyCreateRequest(IReadOnlyList<int> TagIds, bool ClearApplications, int ActivityType,
    string Description, int GroupSize, IReadOnlyList<int> AchievementIds, int ActivityId, bool AutoJoin,
#if JONDO_MODERN_PROTOCOL
    int MinimumLevel, bool AddGroupMembers) : GameRequest;
public sealed record LobbyCreateResponse(LobbyWriteResult Result, LobbyAnnouncement? Announcement,
    IReadOnlyList<long> ExcludedMemberIds) : GameResponse;
#else
    int MinimumLevel) : GameRequest;
public sealed record LobbyCreateResponse(LobbyWriteResult Result, string LobbyUid) : GameResponse;
#endif

public sealed record LobbyEditRequest(IReadOnlyList<int> TagIds, string Description) : GameRequest;
public sealed record LobbyEditResponse(LobbyWriteResult Result) : GameResponse;
public sealed record LobbyEditedEvent(string LobbyUid, string Description, IReadOnlyList<int> TagIds) : GameEvent;
public enum LobbyDeleteResult { Success, Disabled, InvalidPlayer, NotAuthor }
public sealed record LobbyDeleteRequest(string LobbyUid) : GameRequest;
public sealed record LobbyDeleteResponse(LobbyDeleteResult Result) : GameResponse;
public sealed record LobbyRemovedEvent(string LobbyUid) : GameEvent;

public enum LobbyApplyResult
{
    Pending, Joined, Disabled, InvalidPlayer, InvalidAnnouncement, CriteriaNotMet, ApplicationsFull, MembersFull,
    Cooldown, Blacklisted, AlreadyApplying, PlayerApplicationsFull, AlreadyMember, AlreadyOwner
}
public sealed record LobbyApplyRequest(string LobbyUid) : GameRequest;
public sealed record LobbyApplyResponse(LobbyApplyResult Result) : GameResponse;
public sealed record LobbyMemberJoinedEvent(LobbyPlayerInfo Member, string LobbyUid) : GameEvent;
public sealed record LobbyJoinConfirmedEvent() : GameEvent;
public sealed record LobbyApplicationReceivedEvent(LobbyPlayerInfo Applicant) : GameEvent;

public enum LobbyLeaveResult { Success, Disabled, Blacklisted, InvalidPlayer, InvalidAnnouncement, NotInLobby }
public sealed record LobbyLeaveRequest(string LobbyUid) : GameRequest;
public sealed record LobbyLeaveResponse(LobbyLeaveResult Result) : GameResponse;
public sealed record LobbyMemberLeftEvent(string LobbyUid, string PlayerUid) : GameEvent;
public sealed record LobbyApplicationWithdrawnEvent(LobbyPlayerInfo Applicant) : GameEvent;

public enum LobbyAnswerApplicationResult { Rejected, Accepted, Disabled, NotOwned, ApplicantsFull, NoApplicant, InvalidPlayer }
public sealed record LobbyAnswerApplicationRequest(string PlayerUid, bool Accepted) : GameRequest;
public sealed record LobbyAnswerApplicationResponse(LobbyAnswerApplicationResult Result) : GameResponse;
public sealed record LobbyApplicationAnsweredEvent(string LobbyUid, bool Accepted) : GameEvent;

public enum LobbyClearRejectedApplicantsError { Disabled, InvalidPlayer, NotOwned }
public sealed record LobbyClearApplicantResult(bool Cleared, string PlayerUid);
public sealed record LobbyClearedApplicants(IReadOnlyList<LobbyClearApplicantResult> Results);
public sealed record LobbyClearRejectedApplicantsRequest(IReadOnlyList<string> PlayerUids) : GameRequest;
public sealed record LobbyClearRejectedApplicantsResponse(LobbyClearRejectedApplicantsResponseCase Result) : GameResponse;

[JsonDerivedType(typeof(LobbyClearRejectedApplicantsResponseCaseNone), "None")]
[JsonDerivedType(typeof(LobbyClearRejectedApplicantsResponseCaseError), "Error")]
[JsonDerivedType(typeof(LobbyClearRejectedApplicantsResponseCaseCleared), "Cleared")]
public abstract record LobbyClearRejectedApplicantsResponseCase;
public sealed record LobbyClearRejectedApplicantsResponseCaseNone() : LobbyClearRejectedApplicantsResponseCase;
public sealed record LobbyClearRejectedApplicantsResponseCaseError(LobbyClearRejectedApplicantsError Value) : LobbyClearRejectedApplicantsResponseCase;
public sealed record LobbyClearRejectedApplicantsResponseCaseCleared(LobbyClearedApplicants Value) : LobbyClearRejectedApplicantsResponseCase;
