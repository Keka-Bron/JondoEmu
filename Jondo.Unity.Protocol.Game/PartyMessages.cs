using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record PlayerSearch(PlayerSearchCase PlayerSearchCase);
public sealed record SearchByCharacterName(string Name);
public sealed record SearchByAccount(string Name, string Tag);

[JsonDerivedType(typeof(PlayerSearchCaseNone), "None")]
[JsonDerivedType(typeof(PlayerSearchCaseSearchByCharacterName), "SearchByCharacterName")]
[JsonDerivedType(typeof(PlayerSearchCaseSearchByAccount), "SearchByAccount")]
public abstract record PlayerSearchCase;
public sealed record PlayerSearchCaseNone() : PlayerSearchCase;
public sealed record PlayerSearchCaseSearchByCharacterName(SearchByCharacterName Value) : PlayerSearchCase;
public sealed record PlayerSearchCaseSearchByAccount(SearchByAccount Value) : PlayerSearchCase;

public enum PartyType { Undefined, Classical, Arena }
public sealed record PartyGuest(EntityLook? Look, string Name, long PlayerId, long HostId,
    CharacterStatus? Status, IReadOnlyList<PartyEntity> Entities, int Breed);

public sealed record PartyInvitationRequest(PlayerSearch? Target, PartyType PartyType) : GameRequest;
public sealed record PartyInvitationAcceptRequest(int PartyId) : GameRequest;
public sealed record PartyInvitationRefuseRequest(int PartyId) : GameRequest;
public sealed record PartyInvitationCancelRequest(int PartyId, long GuestId) : GameRequest;
public sealed record PartyInvitationDetailsRequest(int PartyId) : GameRequest;

public sealed record PartyInvitationEvent(long FromPlayerId, int PartyId, PartyType PartyType,
    string FromPlayerName) : GameEvent;
public sealed record PartyInvitationDetailsEvent(PartyType PartyType, IReadOnlyList<Character> Members,
    int PartyId, IReadOnlyList<PartyGuest> Guests, long LeaderId, string FromPlayerName) : GameEvent;
public sealed record PartyNewGuestEvent(int PartyId, PartyGuest? Guest) : GameEvent;
public sealed record PartyInvitationRefusedEvent(long GuestId, int PartyId) : GameEvent;
public sealed record PartyInvitationCancelledForGuestEvent(int PartyId) : GameEvent;
public sealed record PartyInvitationCancelledEvent(int PartyId, long GuestId, long CancellerId) : GameEvent;

public sealed record PartyLeaveRequest(int PartyId) : GameRequest;
public sealed record PartyAbdicateThroneRequest(long PlayerId, int PartyId) : GameRequest;
public sealed record PartyPledgeLoyaltyRequest(int PartyId, bool Loyal) : GameRequest;
public sealed record PartyJoinEvent(IReadOnlyList<Character> Members, IReadOnlyList<PartyGuest> Guests,
    long LeaderId, PartyType PartyType, bool Restricted, int PartyId, int MaxParticipants) : GameEvent;
public sealed record PartyNewMemberEvent(int PartyId, Character? Member) : GameEvent;
public sealed record PartyLeaveEvent(int PartyId) : GameEvent;
public sealed record PartyDeletedEvent(int PartyId) : GameEvent;
public sealed record PartyLeaderUpdateEvent(long PartyLeaderId, int PartyId) : GameEvent;
public sealed record PartyLoyaltyStatusEvent(bool Loyal, int PartyId) : GameEvent;

public sealed record PartyFollowLeaderEnableRequest(bool Enabled) : GameRequest;
public sealed record PartyFollowLeaderRequest() : GameRequest;
public sealed record PartyUnfollowLeaderRequest() : GameRequest;
public sealed record PartyFollowMemberRequest(long PlayerId, int PartyId) : GameRequest;
public sealed record PartyStopFollowMemberRequest(long PlayerId, int PartyId) : GameRequest;
public sealed record PartyFollowStatusUpdateEvent(long FollowedId, bool Success, bool IsFollowed) : GameEvent;
public sealed record PartyFollowResponse() : GameResponse;
public sealed record PartyUnfollowResponse() : GameResponse;
public sealed record PartyFollowEndedEvent(long FollowerId) : GameEvent;
