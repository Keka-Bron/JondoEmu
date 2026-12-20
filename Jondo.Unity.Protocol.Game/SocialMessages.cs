using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public enum AddFailureReason { Unknown, OverQuota, NotFound, Egocentric, IsDouble, IsConflictingDouble }
public sealed record ContactInformation(AccountTag? AccountTag, long AccountId);
public sealed record FriendDeleteRequest(long AccountId) : GameRequest;
public sealed record AcquaintanceAddedEvent(AcquaintanceInformation? Acquaintance) : GameEvent;
public sealed record FriendAddFailureEvent(AddFailureReason Reason) : GameEvent;
public sealed record FriendDeletionResultEvent(bool Success, AccountTag? AccountTag) : GameEvent;

public sealed record BlockListRequest() : GameRequest;
public sealed record BlockListEvent(IReadOnlyList<ContactInformation> Blocked) : GameEvent;
public sealed record BlockRequest(PlayerSearch? PlayerSearch) : GameRequest;
public sealed record BlockEvent(BlockEventCase ResultCase) : GameEvent;
public sealed record BlockError(AddFailureReason Reason);
public sealed record BlockSuccess(ContactInformation? Blocked);

[JsonDerivedType(typeof(BlockEventCaseNone), "None")]
[JsonDerivedType(typeof(BlockEventCaseError), "Error")]
[JsonDerivedType(typeof(BlockEventCaseSuccess), "Success")]
public abstract record BlockEventCase;
public sealed record BlockEventCaseNone() : BlockEventCase;
public sealed record BlockEventCaseError(BlockError Value) : BlockEventCase;
public sealed record BlockEventCaseSuccess(BlockSuccess Value) : BlockEventCase;

public sealed record UnBlockRequest(long AccountId) : GameRequest;
public sealed record UnBlockEvent(UnBlockEventCase ResultCase) : GameEvent;
public sealed record UnBlockError();
public sealed record UnBlockSuccess(AccountTag? Tag);

[JsonDerivedType(typeof(UnBlockEventCaseNone), "None")]
[JsonDerivedType(typeof(UnBlockEventCaseError), "Error")]
[JsonDerivedType(typeof(UnBlockEventCaseSuccess), "Success")]
public abstract record UnBlockEventCase;
public sealed record UnBlockEventCaseNone() : UnBlockEventCase;
public sealed record UnBlockEventCaseError(UnBlockError Value) : UnBlockEventCase;
public sealed record UnBlockEventCaseSuccess(UnBlockSuccess Value) : UnBlockEventCase;

public sealed record IgnoreRequest(PlayerSearch? PlayerSearch) : GameRequest;
public sealed record IgnoreEvent(IgnoreEventCase ResultCase) : GameEvent;
public sealed record IgnoreError(AddFailureReason Reason);
public sealed record IgnoreSuccess(ContactInformation? Ignored);

[JsonDerivedType(typeof(IgnoreEventCaseNone), "None")]
[JsonDerivedType(typeof(IgnoreEventCaseError), "Error")]
[JsonDerivedType(typeof(IgnoreEventCaseSuccess), "Success")]
public abstract record IgnoreEventCase;
public sealed record IgnoreEventCaseNone() : IgnoreEventCase;
public sealed record IgnoreEventCaseError(IgnoreError Value) : IgnoreEventCase;
public sealed record IgnoreEventCaseSuccess(IgnoreSuccess Value) : IgnoreEventCase;

public sealed record UnIgnoreRequest(long AccountId) : GameRequest;
public sealed record UnIgnoreEvent(UnIgnoreEventCase ResultCase) : GameEvent;
public sealed record UnIgnoreError();
public sealed record UnIgnoreSuccess(AccountTag? IgnoredTag);

[JsonDerivedType(typeof(UnIgnoreEventCaseNone), "None")]
[JsonDerivedType(typeof(UnIgnoreEventCaseError), "Error")]
[JsonDerivedType(typeof(UnIgnoreEventCaseSuccess), "Success")]
public abstract record UnIgnoreEventCase;
public sealed record UnIgnoreEventCaseNone() : UnIgnoreEventCase;
public sealed record UnIgnoreEventCaseError(UnIgnoreError Value) : UnIgnoreEventCase;
public sealed record UnIgnoreEventCaseSuccess(UnIgnoreSuccess Value) : UnIgnoreEventCase;

public sealed record WhoIsRequest(PlayerSearch? Target, bool Verbose) : GameRequest;
public sealed record DateEvent(int Year, int Month, int Day) : GameEvent;
public sealed record WhoIsEvent(string AccountName, int AreaId, CharacterState State, string AccountTag,
    bool DisplayInChat, long CharacterId, int ServerId, Hierarchy Position, AllianceInformation? AllianceInformation,
    GuildInformation? GuildInformation, int OriginServerId, string CharacterName) : GameEvent;

public sealed record EntityPingRequest(int PingKind, long EntityId) : GameRequest;
public sealed record EntityPingedEvent(long EntityId, long PingerCharacterId) : GameEvent;
