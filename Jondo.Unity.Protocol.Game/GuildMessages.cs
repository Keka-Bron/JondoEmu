using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record GuildModificationStartedEvent(bool CanChangeEmblem, bool CanChangeName) : GameEvent;
public sealed record GuildModificationNameValidRequest(string Name) : GameRequest;
public sealed record GuildModificationEmblemValidRequest(SocialEmblem? Emblem) : GameRequest;
public sealed record GuildInvitationRequest(long TargetId) : GameRequest;
public enum SocialGroupInvitationState
{
    SocialGroupInvitationFailed, SocialGroupInvitationSent, SocialGroupInvitationCanceled, SocialGroupInvitationOk
}
public sealed record GuildInvitationStateRecruiterEvent(string RecruitedName, int RecruitedId,
    SocialGroupInvitationState InvitationState) : GameEvent;
public sealed record GuildInvitationStateRecruitedEvent(SocialGroupInvitationState InvitationState) : GameEvent;
public sealed record GuildJoinedEvent(int RankId, GuildInformation? GuildInformation) : GameEvent;
public sealed record GuildKickRequest(long KickedId) : GameRequest;
public sealed record GuildLeftEvent() : GameEvent;
public sealed record EmoteRemovedEvent(int EmoteId) : GameEvent;

public sealed record GuildWindowOpenRequest() : GameRequest;
public sealed record GuildRecruitmentEvent(GuildRecruitmentInformation? Recruitment) : GameEvent;
public sealed record GuildSummaryRequest() : GameRequest;
public sealed record GuildSummaryEvent(IReadOnlyList<GuildInformation> Guilds, long Total, long Offset, long Count) : GameEvent;
public sealed record GuildCardRequest(int GuildId) : GameRequest;
public sealed record GuildCardEvent(IReadOnlyList<Character> Members, int CreationDate, GuildInformation? Info) : GameEvent;

public enum SocialApplicationState { ApplicationAdded, ApplicationDeleted, ApplicationUpdated }
public sealed record GuildApplicationListenRequest(bool Listen) : GameRequest;
public sealed record GuildApplicationsRequest(int Count, long Offset) : GameRequest;
public sealed record GuildApplicationsEvent(IReadOnlyList<SocialApplicationInformation> Applies, long Total) : GameEvent;
public sealed record GuildApplicationGetOwnRequest() : GameRequest;
public sealed record GuildApplicationPlayerEvent(GuildApplicationPlayerEventApplicationInformation? Application) : GameEvent;
public sealed record GuildApplicationPlayerEventApplicationInformation(GuildInformation? GuildInformation,
    SocialApplicationInformation? Apply);
public sealed record GuildApplicationSubmitRequest(string ApplyText, int GuildId) : GameRequest;
public sealed record GuildApplicationUpdateRequest(int GuildId, string ApplyText) : GameRequest;
public sealed record GuildApplicationReceivedEvent(long PlayerId, string PlayerName) : GameEvent;
public sealed record GuildApplicationModifiedEvent(SocialApplicationState State,
    SocialApplicationInformation? Application, long PlayerId) : GameEvent;
public sealed record GuildApplicationDeleteRequest() : GameRequest;
public sealed record GuildApplicationDeletedEvent(bool Deleted) : GameEvent;
public sealed record GuildApplicationAnswerRequest(bool Accepted, long PlayerId) : GameRequest;
public sealed record GuildApplicationAnswerEvent(GuildInformation? GuildInformation, bool Accepted) : GameEvent;

public sealed record GuildRanksRequest() : GameRequest;
public sealed record GuildRankCreateRequest(int ParentRankId, string Name, int GfxId) : GameRequest;
public sealed record GuildRankRemoveRequest(int RankId, int NewRankId) : GameRequest;
public sealed record GuildRankUpdateRequest(RankInformation? Rank) : GameRequest;
public sealed record GuildRankUpdateAllRequest(IReadOnlyList<RankInformation> Ranks) : GameRequest;
public sealed record GuildRightsUpdateRequest(IReadOnlyList<int> Rights, int RankId) : GameRequest;
public sealed record GuildMemberParametersChangeRequest(long MemberId, int RankId) : GameRequest;
public sealed record GuildNoteUpdateRequest(string Note, long PlayerId) : GameRequest;
public sealed record GuildMotdSetRequest(string Content) : GameRequest;
public sealed record GuildMotdEvent(SocialNoticeInformation? Motd) : GameEvent;

public sealed record GuildHallSelectRequest() : GameRequest;
public sealed record GuildHallChangedEvent(int HallId) : GameEvent;
public sealed record GuildHallThemeSelectRequest(int ThemeId) : GameRequest;
public sealed record GuildHallRefreshThemeEvent(int ThemeId) : GameEvent;

public sealed record GuildKamasUpdatedEvent(long GuildKamas) : GameEvent;
public sealed record GuildShopListRequest() : GameRequest;
public sealed record GuildShopListEvent(GuildShopListEventCase ResultCase) : GameEvent;
public sealed record GuildShopListEventSuccess(int ActiveAccountCount, IReadOnlyDictionary<int, GuildShopBoost> Boosts);

[JsonDerivedType(typeof(GuildShopListEventCaseNone), "None")]
[JsonDerivedType(typeof(GuildShopListEventCaseSuccess), "Success")]
public abstract record GuildShopListEventCase;
public sealed record GuildShopListEventCaseNone() : GuildShopListEventCase;
public sealed record GuildShopListEventCaseSuccess(GuildShopListEventSuccess Value) : GuildShopListEventCase;

public sealed record GuildShopBoost(int Price, GuildShopBoostState? State);
public sealed record GuildShopBoostState(GuildShopBoostStateCase StateCase);
public sealed record GuildShopBoostStateAvailable();
public sealed record GuildShopBoostStateUnavailable(GuildShopBoostUnavailableReason Reason, string Date);
public enum GuildShopBoostUnavailableReason { Unknown0, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5 }

[JsonDerivedType(typeof(GuildShopBoostStateCaseNone), "None")]
[JsonDerivedType(typeof(GuildShopBoostStateCaseAvailable), "Available")]
[JsonDerivedType(typeof(GuildShopBoostStateCaseUnavailable), "Unavailable")]
public abstract record GuildShopBoostStateCase;
public sealed record GuildShopBoostStateCaseNone() : GuildShopBoostStateCase;
public sealed record GuildShopBoostStateCaseAvailable(GuildShopBoostStateAvailable Value) : GuildShopBoostStateCase;
public sealed record GuildShopBoostStateCaseUnavailable(GuildShopBoostStateUnavailable Value) : GuildShopBoostStateCase;

public sealed record GuildBoostStateRefreshEvent(GuildShopBoostState? State, int BoostId) : GameEvent;
public sealed record GuildShopClaimBoostRequest(int BoostId) : GameRequest;
public sealed record GuildShopClaimBoostEvent(bool Success) : GameEvent;
public sealed record GuildShopBuyBoostRequest(int BoostId) : GameRequest;
#if JONDO_MODERN_PROTOCOL
public sealed record GuildShopBuyBoostResponse(int BoostId, GuildShopBuyBoostResponseCase Result) : GameResponse;
public sealed record GuildShopBuyBoostResponseSuccess();
public sealed record GuildShopBuyBoostResponseError();
public sealed record GuildShopBuyBoostResponseRestricted(string Date);
public sealed record GuildShopBuyBoostResponseMissingRight();

[JsonDerivedType(typeof(GuildShopBuyBoostResponseCaseNone), "None")]
[JsonDerivedType(typeof(GuildShopBuyBoostResponseCaseSuccess), "Success")]
[JsonDerivedType(typeof(GuildShopBuyBoostResponseCaseError), "Error")]
[JsonDerivedType(typeof(GuildShopBuyBoostResponseCaseRestricted), "Restricted")]
[JsonDerivedType(typeof(GuildShopBuyBoostResponseCaseMissingRight), "MissingRight")]
public abstract record GuildShopBuyBoostResponseCase;
public sealed record GuildShopBuyBoostResponseCaseNone() : GuildShopBuyBoostResponseCase;
public sealed record GuildShopBuyBoostResponseCaseSuccess(GuildShopBuyBoostResponseSuccess Value) : GuildShopBuyBoostResponseCase;
public sealed record GuildShopBuyBoostResponseCaseError(GuildShopBuyBoostResponseError Value) : GuildShopBuyBoostResponseCase;
public sealed record GuildShopBuyBoostResponseCaseRestricted(GuildShopBuyBoostResponseRestricted Value) : GuildShopBuyBoostResponseCase;
public sealed record GuildShopBuyBoostResponseCaseMissingRight(GuildShopBuyBoostResponseMissingRight Value) : GuildShopBuyBoostResponseCase;
#else
public sealed record GuildShopBuyBoostEvent(bool Success) : GameEvent;
#endif
