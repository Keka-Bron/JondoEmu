using System.Collections.Generic;

namespace Jondo.Unity.Protocol.Game;

public enum RealEstateOrder { PriceAsc, PriceDsc }

public sealed record HousesToSellFiltersRequest(long PriceMax, int AtLeastRoomNumber, int SkillRequested,
    int AreaId, int AtLeastChestNumber, RealEstateOrder OrderBy) : GameRequest;
public sealed record HousesToSellRequest(int PageIndex) : GameRequest;
public sealed record HouseForSale(string OwnerName, int Chests, MapCoordinates Coordinates, bool Owned, long Price,
    int InstanceId, string OwnerTag, int Rooms, bool Locked, int ModelId, int SubAreaId);
public sealed record HousesToSellEvent(IReadOnlyList<HouseForSale> Houses, int PageIndex, int PageCount) : GameEvent;
public sealed record GuildHouseUpdateEvent(House House) : GameEvent;
public sealed record GuildHouseRemovedEvent(int InstanceId, int HouseId) : GameEvent;

public sealed record HavenBagExitRequest : GameRequest;
public sealed record HavenBagEnterRequest(long Owner) : GameRequest;
public sealed record HavenBagPermissionsUpdateRequest(int Permissions) : GameRequest;
public sealed record HavenBagInvitationRequest(long GuestId) : GameRequest;
public sealed record HavenBagInvitationAnswerRequest(bool Accepted) : GameRequest;
public sealed record HavenBagKickRequest(long GuestId) : GameRequest;
public sealed record HavenBagChangeRoomRequest(int RoomId) : GameRequest;
public sealed record HavenBagThemeChangeRequest(int Theme) : GameRequest;
public sealed record HavenBagEditRequest : GameRequest;
public sealed record HavenBagFurnitureOpenRequest : GameRequest;
public sealed record HavenBagFurnitureRequest(IReadOnlyList<HavenBagElement> Furniture) : GameRequest;
public sealed record HavenBagFurnitureCloseRequest : GameRequest;
public sealed record HavenBagEditCancelRequest : GameRequest;

public sealed record HavenBagEditStartedEvent : GameEvent;
public sealed record HavenBagEditFinishedEvent : GameEvent;
public sealed record HavenBagInvitationEvent(Character Host, long AnswerSeconds) : GameEvent;
public sealed record HavenBagInvitationAnswerEvent(Character Guest, bool Accepted) : GameEvent;

public sealed record ExchangePlayerRequest(long TargetId) : GameRequest;
public sealed record ExchangePlayerRequestedEvent(long SourceId, long TargetId, ExchangeType ExchangeType) : GameEvent;
public sealed record ExchangeStartedWithPodsEvent(long SourceId, int SourceCapacity, int SourceCarried,
    long TargetId, int TargetCapacity, int TargetCarried, ExchangeType ExchangeType) : GameEvent;
public sealed record ExchangeObject(int Quantity, int ObjectUid);
public sealed record ExchangeObjectsSellRequest(IReadOnlyList<ExchangeObject> Objects) : GameRequest;
