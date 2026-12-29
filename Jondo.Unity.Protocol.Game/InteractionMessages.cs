using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

// Guilds, alliances and raids
public sealed record AllianceCreationResultEvent(SocialGroupOperationResult Result) : GameEvent;
public sealed record AllianceCreationStartedEvent() : GameEvent;
public sealed record AllianceCreationValidRequest(
    SocialEmblem? AllianceEmblem, string AllianceName, string AllianceTag) : GameRequest;
public sealed record NuggetsListenStartRequest() : GameRequest;
public sealed record NuggetsBeneficiary(long CharacterId, int NuggetsQuantity);
public sealed record AllianceNuggetsDistributionRequest(IReadOnlyList<NuggetsBeneficiary> Beneficiaries) : GameRequest;
public sealed record AllianceNuggetsInformationEvent(int Quantity) : GameEvent;
public sealed record AllianceNuggetsListenStopRequest() : GameRequest;
public sealed record GuildActivityTierSelectRequest(int TierId, GuildMissionPreferences? Preferences) : GameRequest;
public sealed record GuildChestCurrentListenersAddEvent(string Players) : GameEvent;
public sealed record GuildChestCurrentListenersEvent(IReadOnlyList<string> Players) : GameEvent;
public sealed record GuildChestTabSelectRequest(int TabNumber) : GameRequest;
public sealed record GuildContributionRequest(int ContributionCount) : GameRequest;
public sealed record GuildCreationResultEvent(SocialGroupOperationResult Result) : GameEvent;
public sealed record GuildCreationStartedEvent() : GameEvent;
public sealed record GuildCreationValidRequest(SocialEmblem? Emblem, string Name) : GameRequest;
public sealed record GuildInvitationAnswerRequest(bool Accepted) : GameRequest;
public sealed record GuildInvitedEvent(GuildInformation? GuildInformation, string RecruiterName) : GameEvent;
public sealed record GuildJoinAutomaticallyRequest(int GuildId) : GameRequest;
public sealed record GuildMissionPreferences(IReadOnlyList<int> SuperCategoryIds, IReadOnlyList<int> Ranks);
public sealed record GuildRecruitmentUpdateRequest(GuildRecruitmentInformation? Recruitment) : GameRequest;
public sealed record RunningRaidStateUpdatedEvent(RunningRaidState? State, string RaidUuid) : GameEvent;
public enum SocialGroupOperationResult
{
    SocialGroupOperationOk, SocialGroupErrorNameInvalid, SocialGroupErrorAlreadyInGroup,
    SocialGroupErrorNameAlreadyExists, SocialGroupErrorLeave, SocialGroupErrorCancel,
    SocialGroupErrorRequirementUnmet, SocialGroupErrorEmblemInvalid, SocialGroupErrorTagInvalid,
    SocialGroupErrorTagAlreadyExists, SocialGroupErrorUnknown,
}
public sealed record TaxCollectorCollectRequest(string TaxCollectorUid) : GameRequest;
public sealed record TaxCollectorTopListEvent(
    IReadOnlyList<TaxCollectorInformation> WorldTaxCollectorsInformation,
    IReadOnlyList<TaxCollectorInformation> DungeonTaxCollectorsInformation) : GameEvent;

// Housing and locks
public enum DailyLotteryResult
{
    HavenBagDailyLotteryOk, HavenBagDailyLotteryAlreadyUsed, HavenBagDailyLotteryError,
}
public sealed record HavenBagLotteryResultEvent(
    long? PrizeItemUid, DailyLotteryResult Result = DailyLotteryResult.HavenBagDailyLotteryOk) : GameEvent;
public sealed record HouseBuyRequest(long ProposedPrice) : GameRequest;
public sealed record HouseGuildRightsEvent(int InstanceId, int HouseId, GuildInformation? Guild = null, int Rights = 0) : GameEvent;
public sealed record HouseGuildRightsViewRequest(int HouseId, int InstanceId) : GameRequest;
public sealed record HouseGuildShareRequest(bool Share, int HouseId, int InstanceId, int Rights) : GameRequest;
public sealed record HouseInformationRequest(long HouseInstanceId, int HouseId) : GameRequest;
public sealed record HouseInformationResponse(HouseInstance? HouseInformation) : GameResponse;
public sealed record HouseKickRequest(long PlayerId) : GameRequest;
public sealed record HousePropertiesEvent(HouseInstance? Properties, IReadOnlyList<int> DoorsOnMap) : GameEvent;
public sealed record HouseSellRequest(long Amount, int InstanceId, bool ForSale, bool IsInside) : GameRequest;
public sealed record HouseSellingUpdateEvent(int HouseId, long Price, int InstanceId) : GameEvent;
public sealed record HouseTeleportRequest(int HouseId, int InstanceId) : GameRequest;
public sealed record LockableChangeCodeRequest(string Code) : GameRequest;
public enum LockableCodeDialogAction
{
    Change, Use,
}
public enum LockableCodeResult
{
    Unlocked, CodeError, UnlockForbidden,
}
public sealed record LockableCodeResultEvent(LockableCodeResult Result) : GameEvent;
public sealed record LockableShowCodeDialogEvent(LockableCodeDialogAction Action, int CodeSize) : GameEvent;
public sealed record LockableUseCodeRequest(string Code) : GameRequest;
public enum PurchasableDialogAction
{
    Buy, Sell,
}
public sealed record PurchasableDialogEvent(
    long PurchasableId, int PurchasableInstanceId, PurchasableDialogAction Action, long Price) : GameEvent;

// Infinite Dreams
public sealed record InfiniteDreamDrop(string Criterion, int ObjectGid, int Quantity, float DropPercent);
public sealed record InfiniteDreamDropTableRequest() : GameRequest;
public sealed record InfiniteDreamDropTableResponse(IReadOnlyList<InfiniteDreamDrop> Drops) : GameResponse;
public sealed record InfiniteDreamEnterRequest(InfiniteDreamEnterCase Action) : GameRequest;
public sealed record InfiniteDreamEnterResponse() : GameResponse;
[JsonDerivedType(typeof(InfiniteDreamEnterCaseNone), "None")]
[JsonDerivedType(typeof(InfiniteDreamEnterCaseNewDream), "NewDream")]
[JsonDerivedType(typeof(InfiniteDreamEnterCaseResumeDream), "ResumeDream")]
public abstract record InfiniteDreamEnterCase;
public sealed record InfiniteDreamEnterCaseNone() : InfiniteDreamEnterCase;
public sealed record InfiniteDreamEnterCaseNewDream(InfiniteDreamNewRun Value) : InfiniteDreamEnterCase;
public sealed record InfiniteDreamEnterCaseResumeDream(InfiniteDreamResumeRun Value) : InfiniteDreamEnterCase;
public sealed record InfiniteDreamExitRequest() : GameRequest;
public sealed record InfiniteDreamExitResponse() : GameResponse;
public sealed record InfiniteDreamHubEvent(InfiniteDreamSavedDream? SavedDream) : GameEvent;
public sealed record InfiniteDreamInvitationAnswerRequest(bool Accepted) : GameRequest;
public sealed record InfiniteDreamInvitationEvent(string InviterName, int TimeLimit) : GameEvent;
public sealed record InfiniteDreamInviteGroupRequest() : GameRequest;
public sealed record InfiniteDreamNewRun(string Seed, bool Training, int Intensity);
public sealed record InfiniteDreamRerollRequest() : GameRequest;
public sealed record InfiniteDreamRerollResultEvent(bool Success) : GameEvent;
public sealed record InfiniteDreamResumeRun();
public sealed record InfiniteDreamRewardBuyRequest(int RewardId) : GameRequest;
public sealed record InfiniteDreamRoomClickRequest(string RoomId) : GameRequest;
public sealed record InfiniteDreamSavedDream(
    int Life, int DreamPoints, string OwnerName, int Rerolls, string Seed, IReadOnlyList<InfiniteDreamBonus> Bonuses,
    int ScaledLevel, int BonusLevels, bool Training, int Intensity, bool IsPlayerDream, bool IsAccessible,
    string CurrentRoomId, IReadOnlyList<InfiniteDreamMap> Maps);
public sealed record InfiniteDreamShopOpenEvent() : GameEvent;
public sealed record InfiniteDreamTeleportRequest() : GameRequest;

// Map interactions and travel
public sealed record InteractiveElementUpdatedEvent(InteractiveElement? InteractiveElement) : GameEvent;
public sealed record InteractiveMapUpdateEvent(IReadOnlyList<InteractiveElement> InteractiveElements) : GameEvent;
#if JONDO_MODERN_PROTOCOL
public sealed record InteractiveUseEndedEvent() : GameEvent;
#else
public sealed record InteractiveUseEndedEvent(int ElementId) : GameEvent;
#endif
public sealed record InteractiveUseErrorEvent(int ElementId) : GameEvent;
public sealed record InteractiveUseRequest(int SkillInstanceUid, int ElementId, int? SpecificInstanceId) : GameRequest;
public sealed record InteractiveUsedEvent(
    bool CanMove, int ElementId, int Duration, int SkillId, long EntityId) : GameEvent;
public sealed record MapCurrentInstanceEvent(long MapId) : GameEvent;
public sealed record MapObstacleUpdateEvent(IReadOnlyList<MapObstacle> Obstacles) : GameEvent;
public sealed record MapTeleportOnSameEvent(long PlayerId, int CellId) : GameEvent;
public sealed record PrismTeleportationRequest() : GameRequest;
public sealed record StatedElementUpdatedEvent(StatedElement? StatedElement) : GameEvent;
public sealed record StatedMapUpdateEvent(IReadOnlyList<StatedElement> StatedElements) : GameEvent;
public enum TeleporterType { Zaap, Subway, Prism, HavenBag, Anomaly, Unknown5 }
#if JONDO_MODERN_PROTOCOL
public sealed record TeleportDestination(
    int Level, long MapId, int SubareaId, TeleportDestinationCase ComplementaryInformationCase, TeleporterType Type);
#else
public sealed record TeleportDestination(
    int Level, int Cost, long MapId, int SubareaId, TeleportDestinationCase ComplementaryInformationCase, TeleporterType Type);
#endif
[JsonDerivedType(typeof(TeleportDestinationCaseNone), "None")]
[JsonDerivedType(typeof(TeleportDestinationCaseAnomaly), "Anomaly")]
public abstract record TeleportDestinationCase;
public sealed record TeleportDestinationCaseNone() : TeleportDestinationCase;
public sealed record TeleportDestinationCaseAnomaly(TeleportDestinationAnomaly Value) : TeleportDestinationCase;
public sealed record TeleportDestinationAnomaly(long RemainingTime, int BonusPercentage);
public sealed record TeleportDestinationsEvent(
    long? SpawnMapId, IReadOnlyList<TeleportDestination> Destinations, TeleporterType Type) : GameEvent;
// SourceType is the teleporter the choice comes from: the open window's type, or Unknown5 when no
// teleporter is open (the 3.8 autopilot and world map ask a known zaap from anywhere).
public sealed record TeleportRequest(long MapId, TeleporterType DestinationType = TeleporterType.Zaap,
    TeleporterType SourceType = TeleporterType.Zaap) : GameRequest;
#if !JONDO_MODERN_PROTOCOL
public sealed record ZaapPriceEvent(long MapId, int Price) : GameEvent;
#endif
#if !JONDO_MODERN_PROTOCOL
public sealed record ZaapPriceRequest(long MapId) : GameRequest;
#endif
public sealed record ZaapRespawnSaveRequest() : GameRequest;

// Marketplace
public sealed record BidItem(int Uid, IReadOnlyList<ObjectEffect> Effects, int Gid, int Quantity);
public sealed record BidPriceForSeller(IReadOnlyList<long> MinimalPrices);
public sealed record ExchangeBidHouseBuyRequest(int ObjectUid, long Price, int Quantity) : GameRequest;
public sealed record ExchangeBidHouseBuyResultEvent(bool Bought) : GameEvent;
public sealed record ExchangeBidHouseInListAddedEvent(
    IReadOnlyList<ObjectEffect> Effects, int ObjectType, int ObjectGid, IReadOnlyList<long> Prices,
    int ObjectUid) : GameEvent;
public sealed record ExchangeBidHouseInListRemovedEvent(int ObjectGid, int ObjectType, int ObjectUid) : GameEvent;
public sealed record ExchangeBidHouseItemAddedEvent(BidItem? Item, long Price, long UnsoldDelay) : GameEvent;
public sealed record ExchangeBidHouseItemRemovedEvent(int SellId) : GameEvent;
public sealed record ExchangeBidHousePriceRequest(int ObjectGid) : GameRequest;
public sealed record ExchangeBidHouseSearchRequest(int ObjectGid, bool Follow) : GameRequest;
public sealed record ExchangeBidHouseTypeRequest(bool Follow, int TypeId) : GameRequest;
public sealed record ExchangeBidPriceForSellerEvent(
    long AveragePrice, BidPriceForSeller? BidPriceForSeller) : GameEvent;
public sealed record ExchangeBidSellerStartedEvent(
    IReadOnlyList<ItemToSellInBid> Objects, SellingConditions? SellingConditions) : GameEvent;
public sealed record ExchangeTypesExchangerDescriptionForUserEvent(
    IReadOnlyList<int> TypeDescription, int ObjectType) : GameEvent;
public sealed record ItemToSellInBid(BidItem? Object, long Price, int UnsoldDelay);
public sealed record SalesHistoryRequest() : GameRequest;

// Paddock and breeding
public sealed record PaddockAccessibleListEvent(IReadOnlyDictionary<int, bool> AccessiblePaddocks) : GameEvent;
#if JONDO_MODERN_PROTOCOL
public sealed record PaddockBreedingContentEvent(PaddockContentData? PaddockContent, PaddockStableRefreshData? StableContent) : GameEvent;
#else
public sealed record PaddockBreedingContentEvent(PaddockContentData? PaddockContent, IReadOnlyDictionary<string, PaddockRideData> StableRides) : GameEvent;
#endif
public sealed record PaddockBreedingInitRequest() : GameRequest;
public sealed record PaddockBreedingOpenEvent(int PaddockId) : GameEvent;
public sealed record PaddockContentUpdateEvent(PaddockContentData? PaddockContent) : GameEvent;
public sealed record PaddockEnabledGaugeData(IReadOnlyList<PaddockGauge> ActiveGauges);
public enum PaddockLine { Paddock, Stable }
public enum PaddockGauge
{
    Slapper, Patter, Blaster, DrinkingTrough, DragoButt, Feeder,
}
public sealed record PaddockGaugeDisableRequest(PaddockGauge Gauge) : GameRequest;
public sealed record PaddockGaugeDisableResponse(PaddockGaugeDisableResult Result) : GameResponse;
public sealed record PaddockGaugeEnableRequest(PaddockGauge Gauge) : GameRequest;
public sealed record PaddockGaugeEnableResponse(PaddockGaugeEnableCase Result) : GameResponse;
[JsonDerivedType(typeof(PaddockGaugeEnableCaseNone), "None")]
[JsonDerivedType(typeof(PaddockGaugeEnableCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockGaugeEnableCaseRefusal), "Refusal")]
public abstract record PaddockGaugeEnableCase;
public sealed record PaddockGaugeEnableCaseNone() : PaddockGaugeEnableCase;
public sealed record PaddockGaugeEnableCaseSuccess(PaddockEnabledGaugeData Value) : PaddockGaugeEnableCase;
public sealed record PaddockGaugeEnableCaseRefusal(PaddockGaugeEnableError Value) : PaddockGaugeEnableCase;
public sealed record PaddockGaugeFillData(IReadOnlyList<PaddockGaugeValue> GaugeValues);
public sealed record PaddockGaugeFillRequest(IReadOnlyDictionary<int, int> ItemQuantities) : GameRequest;
#if JONDO_MODERN_PROTOCOL
public sealed record PaddockGaugeSimulationData(IReadOnlyList<PaddockGaugeValue> GaugeValues);
#else
public sealed record PaddockGaugeSimulationData(IReadOnlyList<PaddockGaugeValue> GaugeValues, IReadOnlyDictionary<int, int> UnitsUsedByItemUid);
#endif
public sealed record PaddockGaugeSimulationEvent(PaddockGaugeSimulationCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockGaugeSimulationCaseNone), "None")]
[JsonDerivedType(typeof(PaddockGaugeSimulationCaseSuccess), "Success")]
public abstract record PaddockGaugeSimulationCase;
public sealed record PaddockGaugeSimulationCaseNone() : PaddockGaugeSimulationCase;
public sealed record PaddockGaugeSimulationCaseSuccess(PaddockGaugeSimulationData Value) : PaddockGaugeSimulationCase;
public sealed record PaddockGaugeSimulationRequest(IReadOnlyDictionary<int, int> ItemQuantities) : GameRequest;
public sealed record PaddockGaugeValuesEvent(PaddockGaugeValuesCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockGaugeValuesCaseNone), "None")]
[JsonDerivedType(typeof(PaddockGaugeValuesCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockGaugeValuesCaseRefusal), "Refusal")]
public abstract record PaddockGaugeValuesCase;
public sealed record PaddockGaugeValuesCaseNone() : PaddockGaugeValuesCase;
public sealed record PaddockGaugeValuesCaseSuccess(PaddockGaugeFillData Value) : PaddockGaugeValuesCase;
public sealed record PaddockGaugeValuesCaseRefusal(PaddockGaugeFillError Value) : PaddockGaugeValuesCase;
public sealed record PaddockMatingPreviewData(PaddockBreederExperiencePreview? ExperiencePreview, IReadOnlyList<PaddockCapacityChance> CapacityChances,
    int ChildCount, IReadOnlyList<PaddockColourChance> ColourChances, bool MakinaFits, int TargetTokens);
public sealed record PaddockMatingPreviewEvent(PaddockMatingPreviewCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockMatingPreviewCaseNone), "None")]
[JsonDerivedType(typeof(PaddockMatingPreviewCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockMatingPreviewCaseRefusal), "Refusal")]
public abstract record PaddockMatingPreviewCase;
public sealed record PaddockMatingPreviewCaseNone() : PaddockMatingPreviewCase;
public sealed record PaddockMatingPreviewCaseSuccess(PaddockMatingPreviewData Value) : PaddockMatingPreviewCase;
public sealed record PaddockMatingPreviewCaseRefusal(PaddockMatingPreviewError Value) : PaddockMatingPreviewCase;
public sealed record PaddockMatingPreviewRequest(string FirstRideId, string SecondRideId, int? MakinaItemUid) : GameRequest;
public sealed record PaddockMatingRequest(string FirstRideId, string SecondRideId, int? MakinaItemUid) : GameRequest;
public sealed record PaddockMatingResultData(int Tokens, IReadOnlyDictionary<string, PaddockRideData> Children, long Experience,
    bool TargetReached, IReadOnlyDictionary<string, PaddockRideData> Parents);
public sealed record PaddockMatingResultEvent(PaddockMatingResultCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockMatingResultCaseNone), "None")]
[JsonDerivedType(typeof(PaddockMatingResultCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockMatingResultCaseRefusal), "Refusal")]
public abstract record PaddockMatingResultCase;
public sealed record PaddockMatingResultCaseNone() : PaddockMatingResultCase;
public sealed record PaddockMatingResultCaseSuccess(PaddockMatingResultData Value) : PaddockMatingResultCase;
public sealed record PaddockMatingResultCaseRefusal(PaddockMatingError Value) : PaddockMatingResultCase;
public sealed record PaddockRideCloneData(PaddockRideData? Ride, string RideId);
public sealed record PaddockRideCloneRequest(string OriginalRideId, string SecondRideId) : GameRequest;
public sealed record PaddockRideCloneResponse(PaddockRideCloneCase Result) : GameResponse;
[JsonDerivedType(typeof(PaddockRideCloneCaseNone), "None")]
[JsonDerivedType(typeof(PaddockRideCloneCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockRideCloneCaseRefusal), "Refusal")]
public abstract record PaddockRideCloneCase;
public sealed record PaddockRideCloneCaseNone() : PaddockRideCloneCase;
public sealed record PaddockRideCloneCaseSuccess(PaddockRideCloneData Value) : PaddockRideCloneCase;
public sealed record PaddockRideCloneCaseRefusal(PaddockRideCloneError Value) : PaddockRideCloneCase;
public sealed record PaddockRideExtractData(IReadOnlyDictionary<int, int> QuantitiesByItemId, IReadOnlyList<string> RemovedRideIds);
public sealed record PaddockRideExtractRequest(IReadOnlyList<string> RideIds) : GameRequest;
public sealed record PaddockRideExtractResultEvent(PaddockRideExtractCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockRideExtractCaseNone), "None")]
[JsonDerivedType(typeof(PaddockRideExtractCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockRideExtractCaseRefusal), "Refusal")]
public abstract record PaddockRideExtractCase;
public sealed record PaddockRideExtractCaseNone() : PaddockRideExtractCase;
public sealed record PaddockRideExtractCaseSuccess(PaddockRideExtractData Value) : PaddockRideExtractCase;
public sealed record PaddockRideExtractCaseRefusal(PaddockRideExtractError Value) : PaddockRideExtractCase;
public sealed record PaddockRideInsertRequest(IReadOnlyList<int> ItemUids, PaddockLine DestinationLine) : GameRequest;
public sealed record PaddockRideInsertResponse(IReadOnlyDictionary<int,PaddockRideInsertData> InsertedRides, IReadOnlyDictionary<int,PaddockRideInsertError> Failures) : GameResponse;
public sealed record PaddockRideMoveRequest(IReadOnlyList<string> RideIds, PaddockLine DestinationLine) : GameRequest;
public sealed record PaddockRideMoveResponse(IReadOnlyDictionary<string,PaddockRideMoveResult> Results) : GameResponse;
public sealed record PaddockRideRenameRequest(string RideId, string NewName, PaddockLine RideLine) : GameRequest;
public sealed record PaddockRideRenameResponse(PaddockRideRenameResult Result) : GameResponse;
public sealed record PaddockRideReturnRequest(IReadOnlyList<string> RideIds, PaddockLine SourceLine) : GameRequest;
public sealed record PaddockRideReturnResponse(IReadOnlyDictionary<string,PaddockRideReturnResult> Results) : GameResponse;
public sealed record PaddockSelectRequest(PaddockSelectionCase Selection) : GameRequest;
[JsonDerivedType(typeof(PaddockSelectionCaseNone), "None")]
[JsonDerivedType(typeof(PaddockSelectionCasePaddockNumber), "PaddockNumber")]
public abstract record PaddockSelectionCase;
public sealed record PaddockSelectionCaseNone() : PaddockSelectionCase;
public sealed record PaddockSelectionCasePaddockNumber(int Value) : PaddockSelectionCase;
public sealed record PaddockTabCloseRequest() : GameRequest;
public sealed record PaddockTabOpenRequest() : GameRequest;

// Quests, documents and notices
public sealed record DocumentReadingBeginEvent(int DocumentId) : GameEvent;
public sealed record QuestStartRequest(int QuestId) : GameRequest;
public sealed record SystemMessageDisplayEvent(
    bool HangUp, int MessageId, IReadOnlyList<string> Parameters) : GameEvent;

// Storage, exchanges and professions
public sealed record ExchangeAcceptRequest() : GameRequest;
public sealed record ExchangeCraftCountModifiedEvent(int Count) : GameEvent;
public sealed record ExchangeCraftCountRequest(int Count) : GameRequest;
public sealed record ExchangeCraftPaymentModifiedEvent(long Kamas) : GameEvent;
public sealed record ExchangeDecraftRequest(bool Ready, int Step, int FocusActionId) : GameRequest;
public sealed record Rune(int RuneId, int Quantity);
public sealed record ExchangeDecraftResult(int ObjectUid, IReadOnlyList<Rune> Runes, float BonusMin, float BonusMax);
public sealed record ExchangeDecraftResultEvent(IReadOnlyList<ExchangeDecraftResult> Results) : GameEvent;
public sealed record ExchangeDecraftStartedEvent() : GameEvent;
public enum ExchangeError
{
    RequestImpossible, RequestCharacterOccupied, RequestCharacterJobNotEquipped, RequestCharacterToolTooFar,
    RequestCharacterOverloaded, RequestCharacterNotSubscriber, RequestCharacterGuest,
#if !JONDO_MODERN_PROTOCOL
    MountPaddockError,
#endif
    BidSearchError, SellError, BuyError
}
public sealed record ExchangeErrorEvent(ExchangeError ErrorType) : GameEvent;
public sealed record ExchangeMoveKamaRequest(long Quantity) : GameRequest;
public sealed record ExchangeMultiCraftParticipantStartedEvent(int CrafterJobLevel, int SkillId) : GameEvent;
public sealed record ExchangeMultiCraftRequest(long TargetId, int SkillId, ExchangeType ExchangeType) : GameRequest;
public sealed record ExchangeMultiCraftRequestedEvent(long OtherId, ExchangeType Role, long InitiatorId) : GameEvent;
public sealed record ExchangeMultiCraftSkillStartedEvent(int SkillId) : GameEvent;
public sealed record ExchangeObjectAddedToBagEvent(ObjectItemInventory? Object, bool Remote) : GameEvent;
public sealed record ExchangeObjectModifyPricedRequest(int ObjectUid, long Price, int Quantity) : GameRequest;
/// <summary>New prices for several lots at once: how 3.8.2.5 asks for it, even for a single one.</summary>
public sealed record ExchangeObjectsModifyPricedRequest(IReadOnlyList<PricedObject> Objects) : GameRequest;
public sealed record PricedObject(int ObjectUid, int Quantity, long Price);
public sealed record ExchangeObjectMoveFromBagRequest(int Quantity, int ObjectUid) : GameRequest;
public sealed record ExchangeObjectMovePricedRequest(long Price, int ObjectUid, int Quantity) : GameRequest;
public sealed record ExchangeObjectMoveRequest(int Quantity, int ObjectUid) : GameRequest;
/// <summary>Closes an <see cref="ExchangeObjectMoveRequest"/> (client 3.8 onwards).</summary>
public sealed record ExchangeObjectMoveResponse(bool Accepted) : GameResponse;
public sealed record ExchangeObjectMoveToTabRequest(int ObjectUid, int TabNumber, int Quantity) : GameRequest;
public sealed record ExchangeObjectsMoveRequest(IReadOnlyList<ObjectUidWithQuantity> Objects) : GameRequest;
public sealed record ExchangeObjectTransferAllFromInventoryRequest() : GameRequest;
public sealed record ExchangeObjectTransferAllToInventoryRequest() : GameRequest;
public sealed record ExchangeObjectTransferExistingFromInventoryRequest() : GameRequest;
public sealed record ExchangeObjectTransferExistingToInventoryRequest() : GameRequest;
public sealed record ExchangeObjectTransferListFromInventoryRequest(IReadOnlyList<int> ObjectsUid) : GameRequest;
public sealed record ExchangeObjectTransferListToInventoryRequest(IReadOnlyList<int> ObjectsUid) : GameRequest;
public sealed record ExchangeObjectsModifiedEvent(IReadOnlyList<ObjectItemInventory> Objects, bool Remote) : GameEvent;
public sealed record ExchangeReadyEvent(bool Ready, long CharacterId) : GameEvent;
public sealed record ExchangeReadyRequest(bool Ready) : GameRequest;
public sealed record ExchangeRecycleStartedEvent(int PercentToPlayer, int PercentToAlliance,
    IReadOnlyList<ObjectItemInventory> Items, IReadOnlyList<int> AdjacentSubareasPossessed,
    IReadOnlyList<int> AdjacentSubareasNotPossessed) : GameEvent;
public sealed record RecycleResultEvent(int AllianceNuggets, int PlayerNuggets) : GameEvent;
public sealed record ExchangeSetCraftRecipeRequest(int RecipeId) : GameRequest;
public sealed record ExchangeSmithMagicRuneRequest(int ObjectUid) : GameRequest;
/// <summary>The elements chosen for the draconic rune on the table (client 3.8 onwards).</summary>
public sealed record ExchangeDraconicRuneRequest(ExchangeDraconicRuneRequestCase Case) : GameRequest;
public abstract record ExchangeDraconicRuneRequestCase;
public sealed record ExchangeDraconicRuneRequestCaseNone : ExchangeDraconicRuneRequestCase;
public sealed record ExchangeDraconicRuneRequestCaseChoice(DraconicRuneChoice Value) : ExchangeDraconicRuneRequestCase;
public sealed record DraconicRuneChoice(DraconicRuneChoiceCase Case);
public abstract record DraconicRuneChoiceCase;
public sealed record DraconicRuneChoiceCaseNone : DraconicRuneChoiceCase;
public sealed record DraconicRuneChoiceCasePower(DraconicRunePower Value) : DraconicRuneChoiceCase;
public sealed record DraconicRuneChoiceCaseOffence(DraconicRuneOffence Value) : DraconicRuneChoiceCase;
public sealed record DraconicRuneChoiceCaseDefence(DraconicRuneDefence Value) : DraconicRuneChoiceCase;
public sealed record DraconicRunePower(bool? Confirmed);
public sealed record DraconicRuneOffence(int SourceElement);
public sealed record DraconicRuneDefence(int TargetElement, int SourceElement);
/// <summary>The magus of a commission wants to fuse a draconic rune: the customer is asked.</summary>
public sealed record ExchangeDraconicRuneProposalEvent(DraconicRuneChoice Choice, string ProposalId) : GameEvent;
/// <summary>The same question for a transcendence rune.</summary>
public sealed record ExchangeTranscendenceProposalEvent(string ProposalId) : GameEvent;
/// <summary>The other side of the commission took the question back, or said no to it.</summary>
public sealed record ExchangeRuneProposalCancelledEvent() : GameEvent;
/// <summary>The customer's answer; the magus who stops waiting sends a no, without an id.</summary>
public sealed record ExchangeRuneProposalAnswerRequest(string ProposalId, bool Accepted) : GameRequest;
public sealed record ExchangeObjectMoveAndSetReadyResponse() : GameResponse;
public sealed record ExchangeStartedWithMultiTabStorageEvent(
    ExchangeType ExchangeType, int TabNumber, int StorageMaxSlot) : GameEvent;
public sealed record ExchangeStartedWithStorageEvent(int StorageMaxSlot, ExchangeType ExchangeType) : GameEvent;
public enum ExchangeType
{
    NpcShop, PlayerTrade, NpcTrade, Craft, Storage, Unknown5, TaxCollector, Unknown7, BidhouseSell, BidhouseBuy,
    MulticraftCrafter, MulticraftCustomer, Unknown12, RunesTrade, Bank, AlliancePrism, Havenbag, Unknown20,
    GuildChest,
    // UnknownN labels identify slots in the active wire profile.
#if JONDO_MODERN_PROTOCOL
    Unknown14, Unknown19, Unknown22,
#else
    Unknown13, Unknown15, Trashbin, Unknown21, Unknown23,
#endif
}
public sealed record JobBookSubscriptionRequest(IReadOnlyList<int> JobsId) : GameRequest;
public sealed record JobCrafterDirectoryEntry(JobCrafterDirectoryJob? Job, JobCrafterDirectoryPlayer? Player);
public sealed record JobCrafterDirectoryJob(int JobId, int MinLevel, bool Free, int JobLevel);
public sealed record JobCrafterDirectoryPlayer(CharacterStatus? Status, string PlayerName, int BreedId, long PlayerId,
    bool CanCraftLegendary, bool ShowCoordinates, MapExtendedCoordinates? Coordinates, Gender Gender);
public sealed record JobCrafterDirectoryEntryRemoveEvent(long PlayerId) : GameEvent;
public sealed record JobCrafterDirectoryEntryUpdateEvent(JobCrafterDirectoryEntry? Entry) : GameEvent;
public sealed record JobCrafterDirectoryListEvent(IReadOnlyList<JobCrafterDirectoryEntry> Entries) : GameEvent;
public sealed record JobCrafterDirectoryListRequest(int JobId) : GameRequest;
public sealed record JobCrafterDirectoryOpenEvent(IReadOnlyList<int> Jobs) : GameEvent;
public sealed record JobCrafterDirectorySettingsRequest(JobCrafterDirectorySettings? Settings) : GameRequest;
public sealed record JobExperienceOtherPlayerUpdateEvent(JobExperience? Experience, long PlayerId) : GameEvent;
public sealed record JobLevelUpEvent(JobDescription? Job, int NewLevel) : GameEvent;
public sealed record PartyLeaderPositionEvent(MapExtendedCoordinates? Coordinates, int CellId) : GameEvent;
public sealed record PartyFollowLeaderEnabledEvent(bool Enabled) : GameEvent;
public sealed record QuestObjectiveValidatedEvent(int QuestId, int ObjectiveId) : GameEvent;
public sealed record MultiTabStorageEvent(IReadOnlyList<StorageTab> Tabs) : GameEvent;
public sealed record ObjectsAddedEvent(IReadOnlyList<ObjectItemInventory> Objects) : GameEvent;
public sealed record ObjectsQuantityEvent(IReadOnlyList<ObjectUidWithQuantity> Objects) : GameEvent;
public sealed record ObtainedItemEvent(int ObjectGid, int Quantity) : GameEvent;
public sealed record StorageInventoryContentEvent(IReadOnlyList<ObjectItemInventory> Objects, long Kamas) : GameEvent;
public sealed record StorageObjectRemovedEvent(int ObjectUid) : GameEvent;
public sealed record StorageObjectUpdateEvent(ObjectItemInventory? Object) : GameEvent;
public sealed record StorageTab(
    IReadOnlyList<int> DropTypeLimit, int TabNumber, int TakeRight, int DropRight, int Picto, int OpenRight,
    string Name);

// Treasure hunts
public sealed record PortalUseRequest(int PortalId) : GameRequest;
public sealed record TreasureHuntAnswerEvent(TreasureHuntType QuestType, TreasureHuntAnswerResult Result) : GameEvent;
public enum TreasureHuntAnswerResult
{
    ErrorUndefined, ErrorNoQuestFound, ErrorAlreadyHaveQuest, ErrorNotAvailable, ErrorDailyLimitExceeded, Ok,
}
public sealed record TreasureHuntDigAnswerEvent(
    TreasureHuntDigResult Result, int? WrongFlagCount, TreasureHuntType QuestType) : GameEvent;
public sealed record TreasureHuntDigRequest(TreasureHuntType QuestType) : GameRequest;
public enum TreasureHuntDigResult
{
    ErrorUndefined, NewHint, Finished, Wrong, Lost, ErrorImpossible, WrongAndYouKnowIt,
}
public sealed record TreasureHuntFinishedEvent(TreasureHuntType QuestType) : GameEvent;
public sealed record TreasureHuntFlagAnswerEvent(TreasureHuntFlagResult Result) : GameEvent;
public sealed record TreasureHuntFlagRemoveRequest(int Index, TreasureHuntType QuestType) : GameRequest;
public sealed record TreasureHuntFlagRequest(TreasureHuntType QuestType, int Index) : GameRequest;
public enum TreasureHuntFlagResult
{
    ErrorUndefined, Ok, Wrong, TooMany, ErrorImpossible, WrongIndex, SameMap,
}
public sealed record TreasureHuntGiveUpRequest(TreasureHuntType QuestType) : GameRequest;
public sealed record TreasureHuntLegendaryEvent(IReadOnlyList<int> AvailableLegendaryIds) : GameEvent;
public sealed record TreasureHuntLegendaryRequest(int LegendaryId) : GameRequest;
