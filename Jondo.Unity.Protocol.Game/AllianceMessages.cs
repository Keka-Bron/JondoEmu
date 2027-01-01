namespace Jondo.Unity.Protocol.Game;

public sealed record AllianceModificationStartedEvent(bool CanChangeEmblem, bool CanChangeName) : GameEvent;
public sealed record AllianceNameAndTagModificationValidRequest(string AllianceName, string AllianceTag) : GameRequest;
public sealed record AllianceEmblemModificationValidRequest(SocialEmblem? AllianceEmblem) : GameRequest;
public sealed record AllianceModificationValidRequest(
    SocialEmblem? AllianceEmblem, string AllianceName, string AllianceTag) : GameRequest;
public sealed record AllianceModificationResultEvent(SocialGroupOperationResult Result) : GameEvent;
public sealed record AllianceInsiderInformationRequest() : GameRequest;
public sealed record AllianceInvitationRequest(long CharacterId) : GameRequest;
public sealed record AllianceInvitedEvent(string RecruiterName, AllianceInformation? AllianceInformation) : GameEvent;
public sealed record AllianceInvitationAnswerRequest(bool Accepted) : GameRequest;
public sealed record AllianceInvitationStateRecruiterEvent(
    string RecruitedName, SocialGroupInvitationState InvitationState) : GameEvent;
public sealed record AllianceInvitationStateRecruitedEvent(SocialGroupInvitationState InvitationState) : GameEvent;
public sealed record AllianceJoinedEvent(int RankId, AllianceInformation? AllianceInformation) : GameEvent;
public sealed record AllianceKickRequest(long KickedId) : GameRequest;
public sealed record AllianceMemberLeavingEvent(long MemberId) : GameEvent;
public sealed record AllianceLeftEvent() : GameEvent;

public sealed record AllianceRecruitmentAutomaticJoinRequest(string AllianceUid) : GameRequest;
public sealed record AllianceRecruitmentInformationRequest() : GameRequest;
public sealed record AllianceRecruitmentInformationEvent(AllianceRecruitmentInformation? Recruitment) : GameEvent;
public sealed record AllianceRecruitmentUpdateRequest(AllianceRecruitmentInformation? Recruitment) : GameRequest;
public sealed record AllianceApplicationListenRequest(bool State) : GameRequest;
public sealed record AllianceApplicationRequest() : GameRequest;
public sealed record AllianceApplicationNoInformationEvent() : GameEvent;
public sealed record AllianceApplicationListRequest(long Offset, long Count) : GameRequest;
public sealed record AllianceApplicationListEvent(
    IReadOnlyList<SocialApplicationInformation> Applies, long Total, long Offset, long Count) : GameEvent;
public sealed record AllianceApplicationSubmitRequest(string AllianceUid, string Text) : GameRequest;
public sealed record AllianceApplicationUpdateRequest(string AllianceUid, string Text) : GameRequest;
public sealed record AllianceApplicationReceivedEvent(long PlayerId, string PlayerName) : GameEvent;
public sealed record AllianceApplicationModifiedEvent(
    SocialApplicationState State, SocialApplicationInformation? Apply, long PlayerId) : GameEvent;
public sealed record AllianceApplicationDeletionRequest() : GameRequest;
public sealed record AllianceApplicationDeletedEvent(bool Success) : GameEvent;
public sealed record AllianceApplicationAnswerRequest(bool Accepted, long PlayerId) : GameRequest;
public sealed record AllianceApplicationResponseEvent(AllianceInformation? AllianceInformation, bool Accepted) : GameEvent;

public enum DirectoryTextFilter { AllianceSearchDefaultFilter, AllianceSearchNameFilter, AllianceSearchTagFilter }
public enum AllianceSummarySort { SortByAllianceName, SortByAllianceTag, SortByNbTerritories, SortByAllianceNbMembers }
public sealed record AllianceSummaryRequest(
    long Offset, long Count, AllianceSummarySort SortType, bool SortDescending,
    DirectoryTextFilter FilterType, string TextFilter, bool FollowingAllianceCriteria, bool HideFullFilter,
    int MinPlayerLevelFilter, int MaxPlayerLevelFilter, IReadOnlyList<int> CriterionFilter,
    IReadOnlyList<int> LanguagesFilter, IReadOnlyList<SocialRecruitmentType> RecruitmentTypeFilter) : GameRequest;
public sealed record AllianceSummaryEvent(
    IReadOnlyList<AllianceInformation> Alliances, long Total, long Offset, long Count) : GameEvent;
public sealed record AllianceFactsRequest(string AllianceUuid) : GameRequest;
public sealed record AllianceFactsEvent(AllianceInformation? AllianceInformation, long LeaderId,
    IReadOnlyList<Character> Members, IReadOnlyList<int> ControlledSubareaIds) : GameEvent;

public sealed record AllianceRanksRequest() : GameRequest;
public sealed record AllianceRankCreationRequest(int ParentRankId, string Name, int GfxId) : GameRequest;
public sealed record AllianceRankDeletionRequest(int RankId, int ReplacementRankId) : GameRequest;
public sealed record AllianceRankUpdateRequest(RankInformation? Rank) : GameRequest;
public sealed record AllianceRankUpdateAllRequest(IReadOnlyList<RankInformation> Ranks) : GameRequest;
public sealed record AllianceRightsUpdateRequest(IReadOnlyList<int> Rights, int RankId) : GameRequest;
public sealed record AllianceRankChangeRequest(long MemberId, int RankId) : GameRequest;
public sealed record AllianceMotdSetRequest(string Content) : GameRequest;
public sealed record AllianceBulletinSetRequest(string Content) : GameRequest;
public enum SocialNoticeError { SocialNoticeUnknownError, SocialNoticeInvalidRights, SocialNoticeCooldown }
public sealed record AllianceMotdSetErrorEvent(SocialNoticeError Error) : GameEvent;
public sealed record AllianceBulletinSetErrorEvent(SocialNoticeError Error) : GameEvent;
public sealed record AllianceMemberStartWarningOnConnectionRequest() : GameRequest;
public sealed record AllianceMemberStopWarningOnConnectionRequest() : GameRequest;
public sealed record AVAStateUpdateRequest(bool Enable) : GameRequest;

public sealed record PrismExchangeRequest() : GameRequest;
public sealed record PrismDialogQuestionEvent() : GameEvent;
public sealed record FreeSoulRequest() : GameRequest;
