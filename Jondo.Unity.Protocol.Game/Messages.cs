// JondoEmu's stable semantic Game API, maintained independently of wire generation.
using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record AccountCapabilitiesEvent(CharacterCreationRights AccountType, bool IsSubscribed, Hierarchy SubscriptionType) : GameEvent;

public sealed record AccountRights(bool ShowConsole, bool UnlimitedAccess, bool InfiniteSubscription, bool UnknownFlag);

public sealed record AccountRightsEvent(AccountRights Rights) : GameEvent;

public sealed record AccountSubscriptionElapsedDurationUpdateEvent(long SubscriptionElapsedDuration) : GameEvent;

public sealed record ActorInformation(EntityLook Look, ActorInformationCase ActorCase);

[JsonDerivedType(typeof(ActorInformationCaseRolePlayActor), "RolePlayActor")]
[JsonDerivedType(typeof(ActorInformationCaseFightActor), "FightActor")]
public abstract record ActorInformationCase;
public sealed record ActorInformationCaseRolePlayActor(RolePlayActor Value) : ActorInformationCase;
public sealed record ActorInformationCaseFightActor(FightFighterInformation Value) : ActorInformationCase;

public sealed record ActorPositionInformation(EntityDisposition Disposition, ActorInformation? ActorInformation, long ActorId);

public enum Alignment { Unknown, Without, Neutral, Angel, Evil }

public sealed record AlignmentExtendedInformation(int Honor, AttackableStatus Attackable, int HonorNextGradeFloor, int HonorGradeFloor);

public sealed record AlignmentInformation(int AlignmentQuestNumber, Alignment Alignment, AlignmentExtendedInformation? ExtendedInformation, int AlignmentGrade, int CharacterLevel);

public sealed record AllianceInformation(string Name, SocialEmblem? Emblem, string Uid, string Tag, AllianceCardInformation? CardInformation);

public sealed record Alteration(long CreationTime, long AlterationId, IReadOnlyList<ObjectEffect> Effects, AlterationExpirationType ExpirationType, long ExpirationValue);

public enum AlterationExpirationType { Unknown, Infinite, Date, FightCount, FightsWonCount, FightsLostCount }

public sealed record AlterationAddedEvent(Alteration? Alteration) : GameEvent;

public sealed record AlterationsEvent(IReadOnlyList<Alteration> Alterations) : GameEvent;

public sealed record AlterationsUpdateEvent(IReadOnlyList<Alteration> Alterations) : GameEvent;

public sealed record AnomalySubareaInformationRequest() : GameRequest;

public sealed record AreaFightModifierUpdateEvent(IReadOnlyList<int> SpellPairs) : GameEvent;

public enum AttackableStatus { NonAttackable, PvpEnabledAttackable, PvpEnabledNonAttackable, AvaEnabledAttackable, AvaEnabledNonAttackable, AvaDisqualified, AvaPrequalifiedAttackable }

public sealed record AuthenticationTicketAcceptedEvent() : GameEvent;

public sealed record BakApiKeyEvent(string Token) : GameEvent;

public sealed record BakApiKeyTwinEvent(string Token) : GameEvent;

public sealed record BakApiTokenRequest() : GameRequest;

/// <summary>
/// What the kama exchange is asked to do. 1 and 2 are read in the client's own handling of a result (it
/// says the kamas were transferred, or asks again for the lists), 3, 4 and 6 were seen on the wire.
/// </summary>
public enum KamaExchangeAction { Unknown, CollectKamas, CancelOffer, OfferKamas, OfferOgrines, BuyKamas, BuyOgrines }

/// <summary>9 is the one result the client takes for a success; what each of the others says is not known.</summary>
public enum KamaExchangeResult
{
    Refused0, Refused1, Refused2, Refused3, Refused4, Refused5, Refused6, Refused7, Refused8, Success,
    Refused10, Refused11, Refused12, Refused13, Refused14, Refused15
}

/// <summary>Kamas of the account waiting to be collected in the exchange.</summary>
public sealed record KamaExchangeBuffer(long Id, long Amount);

/// <summary>Sent on opening the exchange: the kamas waiting.</summary>
public sealed record KamaExchangeBuffersRequest() : GameRequest;

public sealed record KamaExchangeBuffersEvent(IReadOnlyList<KamaExchangeBuffer> Buffers) : GameEvent;

/// <summary>The button that sends the kamas waiting to the bank.</summary>
public sealed record KamaExchangeCollectRequest() : GameRequest;

public sealed record KamaExchangeOrderRequest(long Kamas, KamaExchangeAction Action, int Rate, long Ogrines) : GameRequest;

/// <summary>How an order ended: a success makes the client ask again for the offers.</summary>
public sealed record KamaExchangeResultEvent(KamaExchangeAction Action, KamaExchangeResult Result) : GameEvent;

/// <summary>How a purchase ended, with what was bought.</summary>
public sealed record KamaExchangeBuyResultEvent(KamaExchangeResultEvent Outcome, long Amount, string Text) : GameEvent;

public sealed record BaseFightStatistics(int KillCount, int BlockedDamage, int DamageTaken, int HealDone, int DamageDone, int HealTaken, int AppliedShield);

public sealed record BidExchangerObject(int ObjectUid, IReadOnlyList<ObjectEffect> Effects, int ObjectGid, IReadOnlyList<long> Prices);

public sealed record CanCharacterBeCreatedResultEvent(CharacterCreationResult Result) : GameEvent;

public sealed record ChannelUpdateEvent(bool Enable, ChatChannel Channel) : GameEvent;

public sealed record Character(long Id, CharacterComplementCase ComplementCase);

public sealed record CharacterBaseInformation(Gender Gender, CharacterBaseInformationComplementCase ComplementCase);

[JsonDerivedType(typeof(CharacterBaseInformationComplementCaseNone), "None")]
[JsonDerivedType(typeof(CharacterBaseInformationComplementCasePartyMemberInformation), "PartyMemberInformation")]
[JsonDerivedType(typeof(CharacterBaseInformationComplementCaseEpicInformation), "EpicInformation")]
[JsonDerivedType(typeof(CharacterBaseInformationComplementCasePartyInvitationMemberInformation), "PartyInvitationMemberInformation")]
public abstract record CharacterBaseInformationComplementCase;
public sealed record CharacterBaseInformationComplementCaseNone() : CharacterBaseInformationComplementCase;
public sealed record CharacterBaseInformationComplementCasePartyMemberInformation(PartyMemberInformation Value) : CharacterBaseInformationComplementCase;
public sealed record CharacterBaseInformationComplementCaseEpicInformation(CharacterEpicInformation Value) : CharacterBaseInformationComplementCase;
public sealed record CharacterBaseInformationComplementCasePartyInvitationMemberInformation(PartyInvitationMemberInformation Value) : CharacterBaseInformationComplementCase;

public sealed record CharacterBasicInformation(string Name, int? Level, CharacterBasicInformationComplementCase ComplementCase);

[JsonDerivedType(typeof(CharacterBasicInformationComplementCaseNone), "None")]
[JsonDerivedType(typeof(CharacterBasicInformationComplementCaseCharacterLook), "CharacterLook")]
[JsonDerivedType(typeof(CharacterBasicInformationComplementCaseRank), "Rank")]
[JsonDerivedType(typeof(CharacterBasicInformationComplementCaseSocialMember), "SocialMember")]
public abstract record CharacterBasicInformationComplementCase;
public sealed record CharacterBasicInformationComplementCaseNone() : CharacterBasicInformationComplementCase;
public sealed record CharacterBasicInformationComplementCaseCharacterLook(CharacterLook Value) : CharacterBasicInformationComplementCase;
public sealed record CharacterBasicInformationComplementCaseRank(RankInformation Value) : CharacterBasicInformationComplementCase;
public sealed record CharacterBasicInformationComplementCaseSocialMember(SocialMember Value) : CharacterBasicInformationComplementCase;

public sealed record CharacterCharacteristic(int CharacteristicId, CharacterCharacteristicCase CharacteristicCase);

[JsonDerivedType(typeof(CharacterCharacteristicCaseValue), "Value")]
[JsonDerivedType(typeof(CharacterCharacteristicCaseDetailed), "Detailed")]
[JsonDerivedType(typeof(CharacterCharacteristicCaseUsable), "Usable")]
public abstract record CharacterCharacteristicCase;
public sealed record CharacterCharacteristicCaseValue(CharacterCharacteristicValue Value) : CharacterCharacteristicCase;
public sealed record CharacterCharacteristicCaseDetailed(CharacterCharacteristicDetailed Value) : CharacterCharacteristicCase;
public sealed record CharacterCharacteristicCaseUsable(CharacterCharacteristicDetailedUsable Value) : CharacterCharacteristicCase;

public sealed record CharacterCharacteristicDetailed(int Base, int Additional, int Temporary, int Alignment, int Equipment, int Context);

public sealed record CharacterCharacteristicDetailedUsable(int Base, int Context, int Equipment, int Used, int Temporary, int Additional, int Alignment);

public sealed record CharacterCharacteristicUpgradeRequest(int Intelligence, int Chance, int Vitality, int Wisdom, int Agility, int Strength) : GameRequest;

public sealed record CharacterCharacteristicValue(long Total);

public sealed record CharacterCharacteristics(long ExperienceNextLevelFloor, IReadOnlyList<GlobalSpellModifier> GlobalSpellModifiers, long ExperienceBonusLimit, int CriticalHitWeapon, IReadOnlyList<SpellModifier> SpellModifiers, long ExperienceLevelFloor, long Experience, AlignmentInformation AlignmentInformation, long Kamas, IReadOnlyList<CharacterCharacteristic> Characteristics);

public sealed record CharacterCharacteristicsEvent(CharacterCharacteristics Stats) : GameEvent;

[JsonDerivedType(typeof(CharacterComplementCaseCharacterBasicInformation), "CharacterBasicInformation")]
[JsonDerivedType(typeof(CharacterComplementCaseCharacterRemodelingInformation), "CharacterRemodelingInformation")]
public abstract record CharacterComplementCase;
public sealed record CharacterComplementCaseCharacterBasicInformation(CharacterBasicInformation Value) : CharacterComplementCase;
public sealed record CharacterComplementCaseCharacterRemodelingInformation(CharacterRemodelingInformation Value) : CharacterComplementCase;

public sealed record CharacterCreationRequest(CharacterRemodelingInformation ModelingInformation) : GameRequest;

public enum CharacterCreationResult
{
    CreateOk, CreateErrorNoReason, CreateErrorInvalidName, CreateErrorTooManyCharacters, CreateErrorNotAllowed,
    CreateErrorNewPlayerNotAllowed, Fallback6, Fallback7, Fallback8,
#if JONDO_MODERN_PROTOCOL
    Fallback9,
#endif
}

public sealed record CharacterCreationResultEvent(NameCompliance Reason, CharacterCreationResult Result) : GameEvent;

public enum CharacterCreationRights { Allowed, TooManyCharacters, CreationDisabled }

public sealed record CharacterDeletionCompletedRequest() : GameRequest;

public sealed record CharacterDeletionPrepareEvent(string Name, string SecretQuestion, bool NeedSecretAnswer) : GameEvent;

public sealed record CharacterDeletionRequest(long CharacterId, string SecretAnswerHash) : GameRequest;

public sealed record CharacterEpicInformation(int DeathCount, EpicDeathState DeathState, int DeathMaxLevel);

public sealed record CharacterFirstSelectionRequest(bool DoTutorial, long CharacterId) : GameRequest;

public sealed record CharacterForceSelectionEvent() : GameEvent;

public sealed record CharacterForceSelectionReadyRequest() : GameRequest;

public sealed record CharacterLevelUpEvent(int NewLevel) : GameEvent;

/// <summary>A lineage of a Beliade's (3.8): its experience, what it gains on top of it and its level.</summary>
public sealed record CharacterLineage(long Experience, int? ExperienceBonus, int Level);

/// <summary>The lineages of a Beliade and the one he follows now.</summary>
public sealed record CharacterLineagesEvent(IReadOnlyDictionary<int, CharacterLineage> Lineages, int CurrentLineageId) : GameEvent;

/// <summary>Experience for the lineage followed now: its new total and the level that makes.</summary>
public sealed record CharacterLineageExperienceEvent(long Experience, IReadOnlyDictionary<int, int> ExperienceBonuses, int Level) : GameEvent;

/// <summary>A Beliade picks another lineage.</summary>
public sealed record LineageSelectRequest(int LineageId) : GameRequest;

public enum LineageSelectResult { Success, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5 }

public sealed record LineageSelectResponse(LineageSelectResult Result) : GameResponse;

public sealed record CharacterListEvent(IReadOnlyList<Character> Characters) : GameEvent;

/// <summary>Ordinary selection cards plus separate purchased changes for the same character identities.</summary>
public sealed record CharacterListWithRemodelingEvent(IReadOnlyList<Character> Characters,
    IReadOnlyList<Character> CharactersToRemodel) : GameEvent;

public sealed record CharacterListRequest() : GameRequest;

public sealed record CharacterLook(EntityLook Look, int BreedId, string LastConnectionDate, string LastDisconnectionDate, CharacterLookComplementCase ComplementCase);

[JsonDerivedType(typeof(CharacterLookComplementCaseNone), "None")]
[JsonDerivedType(typeof(CharacterLookComplementCaseBaseInformation), "BaseInformation")]
[JsonDerivedType(typeof(CharacterLookComplementCaseGuild), "Guild")]
[JsonDerivedType(typeof(CharacterLookComplementCaseGrade), "Grade")]
public abstract record CharacterLookComplementCase;
public sealed record CharacterLookComplementCaseNone() : CharacterLookComplementCase;
public sealed record CharacterLookComplementCaseBaseInformation(CharacterBaseInformation Value) : CharacterLookComplementCase;
public sealed record CharacterLookComplementCaseGuild(GuildInformation Value) : CharacterLookComplementCase;
public sealed record CharacterLookComplementCaseGrade(AllianceInformation Value) : CharacterLookComplementCase;

public sealed record CharacterNameSuggestionEvent(string Suggestion) : GameEvent;

public sealed record CharacterRenameRequest(string NewName) : GameRequest;

public sealed record CharacterUpdatedNameEvent(string Name, NameCompliance Reason = NameCompliance.NameOk) : GameResponse;

public sealed record CharacterNameSuggestionRequest() : GameRequest;

/// <param name="LineageId">Which lineage a Beliade is made in (3.8).</param>
public sealed record CharacterRemodelingInformation(string Name, int Head, IReadOnlyList<int> Colors, CharacterToRemodelInformation? CharacterToRemodelInformation, int BodyId, Gender Gender, int BreedId, int? LineageId = null);

public sealed record CharacterRestrictionsEvent(long CharacterId, IReadOnlyList<Restriction> Restrictions) : GameEvent;

public sealed record CharacterSelectionError();

[JsonDerivedType(typeof(CharacterSelectionEventCaseSuccess), "Success")]
[JsonDerivedType(typeof(CharacterSelectionEventCaseError), "Error")]
public abstract record CharacterSelectionEvent : GameEvent;
public sealed record CharacterSelectionEventCaseSuccess(CharacterSelectionSuccess Value) : CharacterSelectionEvent;
public sealed record CharacterSelectionEventCaseError(CharacterSelectionError Value) : CharacterSelectionEvent;

public sealed record CharacterSelectionRequest(long CharacterId) : GameRequest;

/// <summary>The native selection screen returns the character's purchased remodel before entering the world.</summary>
public sealed record CharacterSelectionWithRemodelRequest(Character Character, long CharacterId) : GameRequest;

#if !JONDO_MODERN_PROTOCOL
/// <summary>An Epic server's dead character picked again, behind the client's «recommencer ce personnage ?».</summary>
public sealed record CharacterReplayRequest(long CharacterId) : GameRequest;

/// <summary>The same with a purchased remodel to apply first.</summary>
public sealed record CharacterReplayWithRemodelRequest(long CharacterId, Character Character) : GameRequest;
#endif

public sealed record CharacterSelectionSuccess(Character Character);

public enum CharacterState { NotConnected, InRolePlay, InFight, UnknownState }

public sealed record CharacterStatus(CharacterStatusStatus Status, string Message);

public enum CharacterStatusStatus { Offline, Available, Idle, Afk, Private, Solo, Unknown }

public sealed record CharacterToRemodelInformation(int MandatoryChangeMask, int PossibleChangeMask);

public enum ChatChannel { General, Team, Guild, Alliance, Group, Trade, Recruitment, Noob, Admin, Unknown9, Private, Fight, Promotional, Arena, Community, Unknown15, Unknown16, Unknown17, Unknown18, Unknown19 }

public sealed record ChatChannelMessageEvent(int? OriginServerId, string SenderPrefix, string Date, string SenderName, long SenderCharacterId, long SenderAccountId, string Content, ChatChannel Channel, bool FromAdmin, ChatLinks? Links = null) : GameEvent;

public sealed record ChatChannelMessageRequest(string Content, ChatChannel Channel, ChatLinks? Links = null) : GameRequest;
public sealed record ChatLinks(IReadOnlyList<ObjectItem> Object, IReadOnlyList<ChatMonsterGroupLink> MonsterGroups);
public sealed record ChatMonsterGroupLink(int LeaderId, long GroupId, int WavesCount, int WorldMapId, MapCoordinates? Coordinates, int ScaleMode, string GroupInfos);
public sealed record ChatPrivateMessageRequest(string Content, ChatLinks? Links, ChatPrivateMessageRequestCase TargetCase) : GameRequest;
[JsonDerivedType(typeof(ChatPrivateMessageRequestCaseNone), "None")]
[JsonDerivedType(typeof(ChatPrivateMessageRequestCaseName), "Name")]
[JsonDerivedType(typeof(ChatPrivateMessageRequestCaseTag), "Tag")]
public abstract record ChatPrivateMessageRequestCase;
public sealed record ChatPrivateMessageRequestCaseNone : ChatPrivateMessageRequestCase;
public sealed record ChatPrivateMessageRequestCaseName(string Value) : ChatPrivateMessageRequestCase;
public sealed record ChatPrivateMessageRequestCaseTag(AccountTag Value) : ChatPrivateMessageRequestCase;
public sealed record ChatPrivateCopyMessageEvent(string Date, ChatLinks? Links, long TargetCharacterId, string TargetName, string Content) : GameEvent;
public enum ChatErrorReason
{
    Unknown, ReceiverNotFound, InteriorMonologue, NoGuild, NoParty, Alliance, InvalidMap,
    NoPartyArena, NoTeam, MalformedContent, NoExchange, Unknown11,
#if JONDO_MODERN_PROTOCOL
    Unknown12,
#endif
}

public sealed record ChatErrorEvent(ChatErrorReason Error) : GameEvent;
public sealed record PlayerStatusUpdateRequest(CharacterStatus? Status) : GameRequest;
public sealed record PlayerStatusUpdatedEvent(long PlayerId, CharacterStatus? Status) : GameEvent;
public sealed record PlayerStatusUpdateErrorEvent : GameEvent;

public sealed record ChatChannelSubscriptionRequest(IReadOnlyList<ChatChannel> ActiveChannels, IReadOnlyList<ChatChannel> DisabledChannels) : GameRequest;

public sealed record ChatCommunitySelectionRequest(int Community) : GameRequest;

public sealed record ContactWarnOnAchievementCompleteSetRequest(bool Enable) : GameRequest;

public sealed record ContactWarnOnPermanentDeathSetRequest(bool Enable) : GameRequest;

public sealed record ContextCreationEvent(GameContext Context) : GameEvent;

public sealed record ContextCreationRequest() : GameRequest;

public sealed record ContextDestroyEvent() : GameEvent;

public sealed record ContextQuitRequest() : GameRequest;

public sealed record ContextReadyRequest(long MapId) : GameRequest;

public sealed record ContextRemoveElementEvent(long ElementId) : GameEvent;

public enum CraftResult { Impossible, Failed, Success, Neutral, Forbidden }

public enum DelayedActionType { Disconnect, ObjectUse, JoinCharacter, AggressionImmune }

public sealed record DialogLeaveRequest() : GameRequest;

public enum DialogType { DialogBook, DialogDialog, DialogLockable, DialogPurchasable, DialogGuildInvitation, DialogGuildCreate, DialogGuildRename, DialogMarriage, DialogDungeonMeeting, DialogSpellForget, DialogTeleporter, DialogExchange, DialogAllianceInvitation, DialogAllianceCreate, DialogAllianceRename, DialogHavenbagMeeting }

public enum Direction { East, SouthEast, South, SouthWest, West, NorthWest, North, NorthEast }

public enum EffectDissipationState { Dissipated, DissipatedByDeath, DissipatedByStrongDispel, ReallyNotDissipated }

public sealed record EntitiesDispositionEvent(IReadOnlyList<EntityDisposition> Added) : GameEvent;

public sealed record EntityDisposition(int? CellId, Direction Direction, long? EntityId, long? CarryingCharacterId);

public sealed record EntityFighterInformation(long MasterId, string MasterName, int EntityModelId, int Level);

public sealed record EntityLook(IReadOnlyList<int> Colors, int LookType, int Bones, IReadOnlyList<int> Scales, IReadOnlyList<int> Skins, IReadOnlyList<SubEntityInformation> SubEntities);

public sealed record EntitySpawnCharacter(string Name);

public sealed record EntitySpawnCompanion();

public sealed record EntitySpawnInformation(EntitySpawnInformationCase SpawnInformationCase);

[JsonDerivedType(typeof(EntitySpawnInformationCaseCompanion), "Companion")]
[JsonDerivedType(typeof(EntitySpawnInformationCaseCharacter), "Character")]
[JsonDerivedType(typeof(EntitySpawnInformationCaseMonster), "Monster")]
public abstract record EntitySpawnInformationCase;
public sealed record EntitySpawnInformationCaseCompanion(EntitySpawnCompanion Value) : EntitySpawnInformationCase;
public sealed record EntitySpawnInformationCaseCharacter(EntitySpawnCharacter Value) : EntitySpawnInformationCase;
public sealed record EntitySpawnInformationCaseMonster(EntitySpawnMonsterInformation Value) : EntitySpawnInformationCase;

public sealed record EntitySpawnMonsterInformation(int MonsterGid, EntitySpawnMonsterInformationCase InvocationInformationCase);

[JsonDerivedType(typeof(EntitySpawnMonsterInformationCaseLevel), "Level")]
[JsonDerivedType(typeof(EntitySpawnMonsterInformationCaseGrade), "Grade")]
public abstract record EntitySpawnMonsterInformationCase;
public sealed record EntitySpawnMonsterInformationCaseLevel(int Value) : EntitySpawnMonsterInformationCase;
public sealed record EntitySpawnMonsterInformationCaseGrade(int Value) : EntitySpawnMonsterInformationCase;

public enum EpicDeathState { DeathStateAlive, DeathStateDead, DeathStateWaitingConfirmation }

public sealed record ExchangeBidBuyerStartedEvent(SellingConditions SellingConditions) : GameEvent;

public sealed record ExchangeBidHouseInListUpdatedEvent(IReadOnlyList<long> Prices, int ObjectUid, IReadOnlyList<ObjectEffect> Effects, int ObjectGid, int ObjectType) : GameEvent;

public sealed record ExchangeBidHouseItemListEvent(int ObjectType, int ObjectGid, IReadOnlyList<BidExchangerObject> ItemDescriptions) : GameEvent;

public sealed record ExchangeBoughtEvent() : GameEvent;

public sealed record ExchangeBuyRequest(int ObjectGid, int Quantity) : GameRequest;

public sealed record ExchangeCraftResultEvent(CraftResult Result, ExchangeCraftResultEventComplementCase ComplementCase) : GameEvent;

[JsonDerivedType(typeof(ExchangeCraftResultEventComplementCaseNone), "None")]
[JsonDerivedType(typeof(ExchangeCraftResultEventComplementCaseObjectGid), "ObjectGid")]
[JsonDerivedType(typeof(ExchangeCraftResultEventComplementCaseObject), "Object")]
public abstract record ExchangeCraftResultEventComplementCase;
public sealed record ExchangeCraftResultEventComplementCaseNone : ExchangeCraftResultEventComplementCase;
public sealed record ExchangeCraftResultEventComplementCaseObjectGid(int Value) : ExchangeCraftResultEventComplementCase;
public sealed record ExchangeCraftResultEventComplementCaseObject(ExchangeCraftResultWithObjectDescription Value) : ExchangeCraftResultEventComplementCase;

public sealed record ExchangeCraftResultWithObjectDescription(MagicPoolStatus? MagicPoolStatus, float FmPower, ObjectItem Object);

public sealed record ExchangeCraftStartedEvent(int? SkillId) : GameEvent;

public sealed record ExchangeLeaveEvent(bool Success, DialogType DialogType) : GameEvent;

public sealed record ExchangeNpcShopStartedEvent(IReadOnlyList<ItemMinimalInformation> Objects, long SellerId, int TokenId = 0) : GameEvent;

public sealed record ExchangeNpcTradeStartedEvent(long NpcId) : GameEvent;
public sealed record ExchangeKamaModifiedEvent(long Quantity, bool Remote) : GameEvent;
public sealed record ExchangePodsModifiedEvent(int CurrentWeight, int MaxWeight, bool Remote) : GameEvent;
public sealed record DelayedActionEvent(long CharacterId, DelayedActionType DelayedActionType, long DelayedEndTime, int? ObjectGid) : GameEvent;
public sealed record DelayedActionFinishedEvent(long CharacterId) : GameEvent;

public sealed record ExchangeObjectRemovedEvent(int ObjectUid, bool Remote) : GameEvent;

public sealed record ExchangeObjectRemovedFromBagEvent(int ObjectUid, bool Remote) : GameEvent;

#if JONDO_MODERN_PROTOCOL
public sealed record ExchangeObjectsAddedEvent(IReadOnlyList<ObjectItemInventory> Objects, bool Remote, float FmPower) : GameEvent;
#else
public sealed record ExchangeObjectsAddedEvent(IReadOnlyList<ObjectItemInventory> Objects, bool Remote, float? FmPower) : GameEvent;
#endif

public sealed record FightAIFighterInformation(FightAIFighterInformationCase FighterCase);

[JsonDerivedType(typeof(FightAIFighterInformationCaseTaxCollector), "TaxCollector")]
[JsonDerivedType(typeof(FightAIFighterInformationCaseMonster), "Monster")]
public abstract record FightAIFighterInformationCase;
public sealed record FightAIFighterInformationCaseTaxCollector(FightTaxCollectorInformation Value) : FightAIFighterInformationCase;
public sealed record FightAIFighterInformationCaseMonster(FightMonsterInformation Value) : FightAIFighterInformationCase;

[JsonDerivedType(typeof(FightActionCaseSummons), "Summons")]
[JsonDerivedType(typeof(FightActionCaseExchangePositions), "ExchangePositions")]
[JsonDerivedType(typeof(FightActionCaseLifePointsGain), "LifePointsGain")]
[JsonDerivedType(typeof(FightActionCaseTargetedAbility), "TargetedAbility")]
[JsonDerivedType(typeof(FightActionCaseDeath), "Death")]
[JsonDerivedType(typeof(FightActionCaseTriggerGlyphTrap), "TriggerGlyphTrap")]
[JsonDerivedType(typeof(FightActionCaseVanish), "Vanish")]
[JsonDerivedType(typeof(FightActionCaseTackled), "Tackled")]
[JsonDerivedType(typeof(FightActionCaseReduceDamages), "ReduceDamages")]
[JsonDerivedType(typeof(FightActionCaseKill), "Kill")]
[JsonDerivedType(typeof(FightActionCasePlaySequence), "PlaySequence")]
[JsonDerivedType(typeof(FightActionCaseStealKama), "StealKama")]
[JsonDerivedType(typeof(FightActionCaseActivateGlyphTrap), "ActivateGlyphTrap")]
[JsonDerivedType(typeof(FightActionCaseCarryCharacter), "CarryCharacter")]
[JsonDerivedType(typeof(FightActionCaseModifyEffectsDuration), "ModifyEffectsDuration")]
[JsonDerivedType(typeof(FightActionCasePointsVariation), "PointsVariation")]
[JsonDerivedType(typeof(FightActionCaseNoChange), "NoChange")]
[JsonDerivedType(typeof(FightActionCaseUnmarkCells), "UnmarkCells")]
[JsonDerivedType(typeof(FightActionCaseSpellRemove), "SpellRemove")]
[JsonDerivedType(typeof(FightActionCaseThrowCharacter), "ThrowCharacter")]
[JsonDerivedType(typeof(FightActionCaseExecuteScript), "ExecuteScript")]
[JsonDerivedType(typeof(FightActionCaseChangeLook), "ChangeLook")]
[JsonDerivedType(typeof(FightActionCaseDropCharacter), "DropCharacter")]
[JsonDerivedType(typeof(FightActionCaseDodgePointLoss), "DodgePointLoss")]
[JsonDerivedType(typeof(FightActionCaseRemoveHitbox), "RemoveHitbox")]
[JsonDerivedType(typeof(FightActionCaseCreateHitbox), "CreateHitbox")]
[JsonDerivedType(typeof(FightActionCaseReflectSpell), "ReflectSpell")]
[JsonDerivedType(typeof(FightActionCaseMarkCells), "MarkCells")]
[JsonDerivedType(typeof(FightActionCaseDispelSpell), "DispelSpell")]
[JsonDerivedType(typeof(FightActionCaseInvisibility), "Invisibility")]
[JsonDerivedType(typeof(FightActionCaseTeleportOnSameMap), "TeleportOnSameMap")]
[JsonDerivedType(typeof(FightActionCaseInvisibleDetected), "InvisibleDetected")]
[JsonDerivedType(typeof(FightActionCaseReflectDamages), "ReflectDamages")]
[JsonDerivedType(typeof(FightActionCaseSlide), "Slide")]
[JsonDerivedType(typeof(FightActionCaseChangeTeam), "ChangeTeam")]
[JsonDerivedType(typeof(FightActionCaseLifePointsLost), "LifePointsLost")]
public abstract record FightAction;
public sealed record FightActionCaseSummons(FightActionSummons Value) : FightAction;
public sealed record FightActionCaseExchangePositions(FightActionExchangePositions Value) : FightAction;
public sealed record FightActionCaseLifePointsGain(FightActionLifePointsGain Value) : FightAction;
public sealed record FightActionCaseTargetedAbility(FightActionTargetedAbility Value) : FightAction;
public sealed record FightActionCaseDeath(FightActionDeath Value) : FightAction;
public sealed record FightActionCaseTriggerGlyphTrap(FightActionTriggerGlyphTrap Value) : FightAction;
public sealed record FightActionCaseVanish(FightActionVanish Value) : FightAction;
public sealed record FightActionCaseTackled(FightActionTackled Value) : FightAction;
public sealed record FightActionCaseReduceDamages(FightActionReduceDamages Value) : FightAction;
public sealed record FightActionCaseKill(FightActionKill Value) : FightAction;
public sealed record FightActionCasePlaySequence(FightActionPlaySequence Value) : FightAction;
public sealed record FightActionCaseStealKama(FightActionStealKama Value) : FightAction;
public sealed record FightActionCaseActivateGlyphTrap(FightActionActivateGlyphTrap Value) : FightAction;
public sealed record FightActionCaseCarryCharacter(FightActionCarryCharacter Value) : FightAction;
public sealed record FightActionCaseModifyEffectsDuration(FightActionModifyEffectsDuration Value) : FightAction;
public sealed record FightActionCasePointsVariation(FightActionPointsVariation Value) : FightAction;
public sealed record FightActionCaseNoChange(FightActionNoChange Value) : FightAction;
public sealed record FightActionCaseUnmarkCells(FightActionUnmarkCells Value) : FightAction;
public sealed record FightActionCaseSpellRemove(FightActionSpellRemove Value) : FightAction;
public sealed record FightActionCaseThrowCharacter(FightActionThrowCharacter Value) : FightAction;
public sealed record FightActionCaseExecuteScript(FightActionExecuteScript Value) : FightAction;
public sealed record FightActionCaseChangeLook(FightActionChangeLook Value) : FightAction;
public sealed record FightActionCaseDropCharacter(FightActionDropCharacter Value) : FightAction;
public sealed record FightActionCaseDodgePointLoss(FightActionDodgePointLoss Value) : FightAction;
public sealed record FightActionCaseRemoveHitbox(FightActionRemoveHitbox Value) : FightAction;
public sealed record FightActionCaseCreateHitbox(FightActionCreateHitbox Value) : FightAction;
public sealed record FightActionCaseReflectSpell(FightActionReflectSpell Value) : FightAction;
public sealed record FightActionCaseMarkCells(FightActionMarkCells Value) : FightAction;
public sealed record FightActionCaseDispelSpell(FightActionDispelSpell Value) : FightAction;
public sealed record FightActionCaseInvisibility(FightActionInvisibility Value) : FightAction;
public sealed record FightActionCaseTeleportOnSameMap(FightActionTeleportOnSameMap Value) : FightAction;
public sealed record FightActionCaseInvisibleDetected(FightActionInvisibleDetected Value) : FightAction;
public sealed record FightActionCaseReflectDamages(FightActionReflectDamages Value) : FightAction;
public sealed record FightActionCaseSlide(FightActionSlide Value) : FightAction;
public sealed record FightActionCaseChangeTeam(FightActionChangeTeam Value) : FightAction;
public sealed record FightActionCaseLifePointsLost(FightActionLifePointsLost Value) : FightAction;

public sealed record FightActionActivateGlyphTrap(int MarkId, bool Active);

public sealed record FightActionCarryCharacter(int Cell, long TargetId);

public sealed record FightActionChangeLook(long TargetId, EntityLook Look);

public sealed record FightActionChangeTeam(Team Team);

public sealed record FightActionCreateHitbox(int Cell);

public sealed record FightActionDeath(long TargetId);

public sealed record FightActionDispelSpell(int SpellId, int SpellRank, long TargetId, bool VerboseCast);

public sealed record FightActionDodgePointLoss(int Amount, long TargetId);

public sealed record FightActionDropCharacter(long TargetId, int Cell);

public sealed record FightActionExchangePositions(int TargetCellId, long TargetId, int CasterCellId);

public sealed record FightActionExecuteScript(bool Critical, int SpellRank, int Cell, int SpellId, int ScriptUsageId);

public sealed record FightActionInvisibility(FightInvisibilityState InvisibilityState, long TargetId);

public sealed record FightActionInvisibleDetected(int Cell, long TargetId);

public sealed record FightActionKill(long TargetId);

public sealed record FightActionLifePointsGain(int Delta, long TargetId);

public sealed record FightActionLifePointsLost(long TargetId, int Loss, int ElementId, int PermanentDamages, int? ShieldLoss);

public sealed record FightActionMarkCells(FightMark Mark);

public sealed record FightActionModifyEffectsDuration(int Delta, long TargetId);

public sealed record FightActionNoChange(long TargetId);

public sealed record FightActionPlaySequence(int IntensityMultiplier, bool IsBlocking, int SequenceId);

public sealed record FightActionPointsVariation(int Delta, long TargetId);

public sealed record FightActionReduceDamages(int Amount, long TargetId);

public sealed record FightActionReflectDamages();

public sealed record FightActionReflectSpell(long TargetId);

public sealed record FightActionRemoveHitbox(int Cell);

public sealed record FightActionSlide(int StartCell, long TargetId, int EndCell);

public sealed record FightActionSpellCast(IReadOnlyList<int> PortalsId, int SpellId, int SpellLevel);

public sealed record FightActionSpellRemove(long TargetId, FightActionSpellRemoveComplementCase ComplementCase);

[JsonDerivedType(typeof(FightActionSpellRemoveComplementCaseBuffId), "BuffId")]
[JsonDerivedType(typeof(FightActionSpellRemoveComplementCaseEffectUid), "EffectUid")]
public abstract record FightActionSpellRemoveComplementCase;
public sealed record FightActionSpellRemoveComplementCaseBuffId(int Value) : FightActionSpellRemoveComplementCase;
public sealed record FightActionSpellRemoveComplementCaseEffectUid(int Value) : FightActionSpellRemoveComplementCase;

public sealed record FightActionStealKama(long TargetId, long Amount);

public sealed record FightActionSummons(FightActionSummonsCase SummonsCase);

public sealed record FightActionSummonsByActor(IReadOnlyList<ActorPositionInformation> Actors);

public sealed record FightActionSummonsByContextInformation(IReadOnlyList<FightSummonContextInformation> Summons);

[JsonDerivedType(typeof(FightActionSummonsCaseSummonsByActor), "SummonsByActor")]
[JsonDerivedType(typeof(FightActionSummonsCaseSummonsByContextInformation), "SummonsByContextInformation")]
public abstract record FightActionSummonsCase;
public sealed record FightActionSummonsCaseSummonsByActor(FightActionSummonsByActor Value) : FightActionSummonsCase;
public sealed record FightActionSummonsCaseSummonsByContextInformation(FightActionSummonsByContextInformation Value) : FightActionSummonsCase;

public sealed record FightActionTackled();

public sealed record FightActionTargetedAbility(bool SilentCast, long TargetId, IReadOnlyList<SpellCastCount> SpellCastCounts, FightSpellCastCritical Critical, int DestinationCell, bool VerboseCast, SpellGlobalCastCount? GlobalCastCount, FightActionTargetedAbilityCase FightCase);

[JsonDerivedType(typeof(FightActionTargetedAbilityCaseSpellCast), "SpellCast")]
[JsonDerivedType(typeof(FightActionTargetedAbilityCaseWeaponGenericId), "WeaponGenericId")]
public abstract record FightActionTargetedAbilityCase;
public sealed record FightActionTargetedAbilityCaseSpellCast(FightActionSpellCast Value) : FightActionTargetedAbilityCase;
public sealed record FightActionTargetedAbilityCaseWeaponGenericId(int Value) : FightActionTargetedAbilityCase;

public sealed record FightActionTeleportOnSameMap(int Cell, long TargetId, Direction? Direction);

public sealed record FightActionThrowCharacter(long TargetId, int Cell);

public sealed record FightActionTriggerGlyphTrap(int MarkImpactCell, long TriggeringCharacterId, int MarkId);

public sealed record FightActionUnmarkCells(int MarkId);

public sealed record FightActionVanish(long TargetId);

public sealed record FightActorContextEvent(long ActorId, long? ContextId, IReadOnlyList<SpellItem> Spells, IReadOnlyList<Shortcut> Shortcuts) : GameEvent;

public sealed record FightCharacterResult(IReadOnlyList<FightResultAdditionalData> Additional, int Level);

public sealed record FightCharacteristics(long Summoner, FightInvisibilityState InvisibilityState, bool Summoned, IReadOnlyList<CharacterCharacteristic> Characteristics);

public sealed record FightCommonInformation(int FightId, FightType Type, IReadOnlyList<FightTeamInformation> TeamsInformation, IReadOnlyList<int> TeamsPosition, IReadOnlyList<FightOptionsInformation> TeamsOptions);

public sealed record FightDamageDoneStatistics(int PoisonDamage, int SummonDamage, float DamagePerActionPoint, int Total, int PushDamage, float DamagePerTurn, int ObjectDamage, int ShieldDamage, int DirectDamage, int ErosionDone);

public sealed record FightDamageTakenStatistics(int ObjectDamage, int ErosionTaken, float DamagePerTurn, int SummonDamage, int ShieldDamage, int PushDamage, int PoisonDamage, int Total);

public sealed record FightEffectAddedEvent(FightRemovableEffectExtendedInformation Effect) : GameEvent;

public enum FightEffectKind
{
    Unknown0, Unknown1, State, WorldBossPhase, Unknown4, NoFlags, FightLog, Triggered,
#if JONDO_MODERN_PROTOCOL
    Unknown8, Unknown9, Unknown10,
#endif
}

public sealed record FightEffectRemovedEvent(long TargetId, int EffectUid) : GameEvent;

public sealed record FightEffectsRefreshEvent(IReadOnlyList<FightRemovableEffectExtendedInformation> Effects) : GameEvent;

/// <summary>The fight in progress, for a client that joins it late; StartedAt in Unix seconds.</summary>
public sealed record FightResumeEvent(IReadOnlyList<FightMark> Marks, IReadOnlyList<FightRemovableEffectExtendedInformation> Effects,
    int Round, int StartedAt) : GameEvent;

public sealed record FightEndEvent(int? Budget, IReadOnlyList<FightResultListEntry> Results, IReadOnlyList<NamedPartyTeamWithOutcome> NamedPartyTeamsOutcomes, long Duration, int RewardRate, int? Score, int LootShareLimitMalus) : GameEvent;

public sealed record FightExternalInformation(int FightId, FightType FightType, string FightStart,
    bool FightSpectatorLocked, IReadOnlyList<FightTeamsWithOptions> FightTeamsWithOptions);

public sealed record FightTeamsWithOptions(FightTeamInformation? FightTeam, FightOptionsInformation? FightTeamOptions);

public sealed record RunningFightInformation(ArenaType? ArenaType, FightExternalInformation? FightExternalInformation);

public sealed record FighterLightInformation(Gender Gender, bool Alive, long Id, int BreedId, int Level, int Wave,
    FighterLightInformationCase FighterInfoCase);

[JsonDerivedType(typeof(FighterLightInformationCaseNone), "None")]
[JsonDerivedType(typeof(FighterLightInformationCaseTaxCollectorInformation), "TaxCollectorInformation")]
[JsonDerivedType(typeof(FighterLightInformationCaseNamedInformation), "NamedInformation")]
[JsonDerivedType(typeof(FighterLightInformationCaseMonsterInformation), "MonsterInformation")]
[JsonDerivedType(typeof(FighterLightInformationCaseEntityInformation), "EntityInformation")]
public abstract record FighterLightInformationCase;
public sealed record FighterLightInformationCaseNone() : FighterLightInformationCase;
public sealed record FighterLightInformationCaseTaxCollectorInformation(FighterTaxCollectorLightInformation Value) : FighterLightInformationCase;
public sealed record FighterLightInformationCaseNamedInformation(FighterNamedLightInformation Value) : FighterLightInformationCase;
public sealed record FighterLightInformationCaseMonsterInformation(FighterMonsterLightInformation Value) : FighterLightInformationCase;
public sealed record FighterLightInformationCaseEntityInformation(FighterEntityLightInformation Value) : FighterLightInformationCase;

public sealed record FighterTaxCollectorLightInformation(int FirstNameId, int LastNameId);
public sealed record FighterNamedLightInformation(string Name);
public sealed record FighterMonsterLightInformation(int MonsterGid);
public sealed record FighterEntityLightInformation(long MasterId, int EntityModelId);

public sealed record FightExperienceData(long ExperienceFightDelta, long ExperienceNextLevelFloor, int ReRollExperienceMultiplier, bool ShowExperience, long Experience, long ExperienceLevelFloor, bool ShowExperienceFightDelta, FightLineageExperienceData? Lineage = null);

/// <summary>What the lineage a Beliade follows took from a fight (3.8).</summary>
public sealed record FightLineageExperienceData(int LineageId, int Level, long PreviousExperience, long Experience);

public sealed record FightFighterInformation(long? FighterId, FightCharacteristics FightCharacteristics,
    SpawnInformation SpawnInformation, FightFighterInformationCase FighterCase, int Wave);

[JsonDerivedType(typeof(FightFighterInformationCaseNone), "None")]
[JsonDerivedType(typeof(FightFighterInformationCaseAiFighter), "AiFighter")]
[JsonDerivedType(typeof(FightFighterInformationCaseNamedFighter), "NamedFighter")]
[JsonDerivedType(typeof(FightFighterInformationCaseEntityFighter), "EntityFighter")]
public abstract record FightFighterInformationCase;
public sealed record FightFighterInformationCaseNone() : FightFighterInformationCase;
public sealed record FightFighterInformationCaseAiFighter(FightAIFighterInformation Value) : FightFighterInformationCase;
public sealed record FightFighterInformationCaseNamedFighter(FightNamedFighterInformation Value) : FightFighterInformationCase;
public sealed record FightFighterInformationCaseEntityFighter(EntityFighterInformation Value) : FightFighterInformationCase;

public sealed record FightFighterShowEvent(ActorPositionInformation Information) : GameEvent;

public sealed record FightHealingDoneStatistics(float HealingPerActionPoint, float HealingPerTurn, int SummonHealing, int Total);

public sealed record FightHealingReceivedStatistics(float HealingPerTurn, int Total, int SummonHealing);

public sealed record FightHumanReadyStateEvent(long CharacterId, bool IsReady) : GameEvent;

public enum FightInvisibilityState { Invisible, Detected, Visible }

public sealed record FightIsTurnReadyEvent() : GameEvent;

public sealed record FightJoinEvent(bool IsTeamPhase, bool IsFightStarted,
#if JONDO_MODERN_PROTOCOL
    int TimeMaxBeforeFightStart,
#else
    long TimeMaxBeforeFightStart,
#endif
    FightType FightType) : GameEvent;

public sealed record FightKillStatistics(int Total, int EnemiesKilled, int SummonsKilled);

public sealed record FightLoot(long Kamas, IReadOnlyList<FightLootGroup> LootGroups);

public sealed record FightLootGroup(IReadOnlyList<FightLootObject> Objects, IReadOnlyList<FightLootObject> InventoryObjects, int MonsterId);

public sealed record FightLootObject(int PriorityHint, int Quantity, int Id);

public sealed record FightMapInformation(int Param, long MapId, FightMapInformationPositionCase PositionCase) : GameEvent;

[JsonDerivedType(typeof(FightMapInformationPositionCaseAnomaly), "Anomaly")]
[JsonDerivedType(typeof(FightMapInformationPositionCaseCoords), "Coords")]
public abstract record FightMapInformationPositionCase;
public sealed record FightMapInformationPositionCaseAnomaly(MapComplementaryAnomalyInformation Value) : FightMapInformationPositionCase;
public sealed record FightMapInformationPositionCaseCoords(MapCoordinates Value) : FightMapInformationPositionCase;

public sealed record FightPingsRequest() : GameRequest;

public sealed record FightMark(IReadOnlyList<FightMarkedCell> Cells, int MarkId, int SpellLevel, int SpellId,
    int MarkImpactCell, bool Active, long AuthorId, FightMarkType MarkType, Team Team, int Param1, int Param2, int Param3, int MarkDataId = 0);

public sealed record FightMonsterInformation(int CreatureGrade, int MonsterGid, int CreatureLevel);

public sealed record FightMutantInformation(int MonsterId, int PowerLevel);

public sealed record FightMutantResult(int Level);

public sealed record FightNamedFighterCharacterInformation(int BreedId, Gender Gender, int Level, AlignmentInformation AlignmentInformation);

public sealed record FightNamedFighterInformation(int Status, string Name, CharacterStatus StatusInformation, FightNamedFighterInformationCharacterCase CharacterCase);

[JsonDerivedType(typeof(FightNamedFighterInformationCharacterCaseCharacter), "Character")]
[JsonDerivedType(typeof(FightNamedFighterInformationCharacterCaseMutantInformation), "MutantInformation")]
public abstract record FightNamedFighterInformationCharacterCase;
public sealed record FightNamedFighterInformationCharacterCaseCharacter(FightNamedFighterCharacterInformation Value) : FightNamedFighterInformationCharacterCase;
public sealed record FightNamedFighterInformationCharacterCaseMutantInformation(FightMutantInformation Value) : FightNamedFighterInformationCharacterCase;

public sealed record FightNewRoundEvent(int TurnOrder, int RoundNumber) : GameEvent;

public enum FightOption { Unknown0, Unknown1, Unknown2, Unknown3 }

public sealed record FightOptionUpdateEvent(Team Team, FightOption Option, bool State, int FightId) : GameEvent;

public sealed record FightOptionsInformation(bool IsSecret, bool IsRestrictedToParty, bool IsClosed, bool IsAskingForHelp);

public enum FightOutcome { ResultLost, ResultDraw, ResultVictory, ResultTax, ResultDefenderGroup }

public sealed record FightPingsEvent(IReadOnlyDictionary<int, int> PingsByCells, IReadOnlyDictionary<long, int> PingsByEntities) : GameEvent;

public sealed record FightPlacementPositionRequest(long EntityId, int CellId) : GameRequest;

public sealed record FightPlacementPossiblePositionsEvent(FightStartingPositions StartingPositions, Team Team) : GameEvent;

public sealed record FightPointStatistics(int Removed, float RemovedPerTurn, float DodgedPerTurn, float SpentPerTurn, int RemovedByTackle, int Dodged, int NotDodged, float NotDodgedPerTurn);

public sealed record FightPvpData(int UnknownResultValue, int ArenaLeagueId);

public sealed record FightReadyRequest(bool IsReady) : GameRequest;

public sealed record FightRefreshCharacterStatsEvent(long FighterId, FightCharacteristics Stats) : GameEvent;

public sealed record FightRemovableEffect(int Param1, long TargetId, int BuffId, int SpellGrade, FightTurn EndTurn,
#if JONDO_MODERN_PROTOCOL
    FightEffectTrigger? Trigger,
#else
    string Trigger,
#endif
    int SpellEffectUid, bool Critical, int Param3, FightTurn StartTurn, int Param2, int SpellId, FightEffectKind Kind, EffectDissipationState DissipationState);

#if JONDO_MODERN_PROTOCOL
public sealed record FightEffectTrigger(FightEffectTriggerDetails? Details, IReadOnlyList<int> Parameters, string Name);
public sealed record FightEffectTriggerDetails(int FormatArg1, string FormatArg2, int FormatArg3);
#endif

public sealed record FightRemovableEffectExtendedInformation(FightRemovableEffect Effect, long SourceId, int ActionId);

public sealed record FightResultAdditionalData(FightResultAdditionalDataCase AdditionalData);

[JsonDerivedType(typeof(FightResultAdditionalDataCasePvpData), "PvpData")]
[JsonDerivedType(typeof(FightResultAdditionalDataCaseExperienceData), "ExperienceData")]
public abstract record FightResultAdditionalDataCase;
public sealed record FightResultAdditionalDataCasePvpData(FightPvpData Value) : FightResultAdditionalDataCase;
public sealed record FightResultAdditionalDataCaseExperienceData(FightExperienceData Value) : FightResultAdditionalDataCase;

public sealed record FightResultListEntry(FightLoot Rewards, FighterListEntry Fighter, FightOutcome Outcome);

public sealed record FightShieldingAppliedStatistics(int Total, int SummonShielding, float ShieldingPerTurn);

public sealed record FightShieldingReceivedStatistics(int Total, float ShieldingPerTurn, int SummonShielding);

public enum FightSpellCastCritical { Normal, CriticalHit, CriticalFail }

public sealed record FightSpellCooldown(int SpellId, int Cooldown);

public sealed record FightSpellCooldownEvent(IReadOnlyList<FightSpellCooldown> Cooldowns, long CharacterId) : GameEvent;

public sealed record FightStartEvent() : GameEvent;

public sealed record FightStartingEvent(bool ContainBoss, FightType FightType, IReadOnlyList<int> MonsterIds, int FightId, long AttackerId) : GameEvent;

public sealed record FightStartingPositions(IReadOnlyList<int> ChallengersPositions, IReadOnlyList<int> DefendersPositions);

public sealed record FightStatisticsCompanionInformation(FightStatisticsFighterInformation? Owner, int CompanionId);

public sealed record FightStatisticsEvent(IReadOnlyDictionary<long, FighterFightStatistics> StatisticsByFighter, BaseFightStatistics? BaseFightStatistics) : GameEvent;

public sealed record FightStatisticsFighterInformation(Team Team, long FighterId, FightStatisticsFighterKind FighterKind);

[JsonDerivedType(typeof(FightStatisticsFighterKindCasePlayer), "Player")]
[JsonDerivedType(typeof(FightStatisticsFighterKindCaseMonster), "Monster")]
[JsonDerivedType(typeof(FightStatisticsFighterKindCaseCompanion), "Companion")]
[JsonDerivedType(typeof(FightStatisticsFighterKindCaseSummon), "Summon")]
public abstract record FightStatisticsFighterKind;
public sealed record FightStatisticsFighterKindCasePlayer(FightStatisticsPlayerInformation Value) : FightStatisticsFighterKind;
public sealed record FightStatisticsFighterKindCaseMonster(FightStatisticsMonsterInformation Value) : FightStatisticsFighterKind;
public sealed record FightStatisticsFighterKindCaseCompanion(FightStatisticsCompanionInformation Value) : FightStatisticsFighterKind;
public sealed record FightStatisticsFighterKindCaseSummon(FightStatisticsSummonInformation Value) : FightStatisticsFighterKind;

public sealed record FightStatisticsMonsterInformation(int MonsterId);

public sealed record FightStatisticsPlayerInformation();

public sealed record FightStatisticsSummonInformation(FightStatisticsFighterInformation? Owner, int MonsterId);

public sealed record FightSummonContextInformation(IReadOnlyList<SpawnInformation> Summons, EntityLook Look, EntitySpawnInformation SpawnInformation, FightCharacteristics Characteristics);

public sealed record FightSynchronizeEvent(IReadOnlyList<ActorPositionInformation> Fighters) : GameEvent;

public sealed record FightTaxCollectorInformation(int FirstNameId, int LastNameId, int MonsterGid);

public sealed record FightTaxCollectorResult(AllianceInformation AllianceInformation);

public sealed record FightTeamInformation(TeamType TeamType, long LeaderId, Alignment Side, Team Team, int Waves, FightTeamInformationCase TeamInformationCase);

[JsonDerivedType(typeof(FightTeamInformationCaseLightInformation), "LightInformation")]
[JsonDerivedType(typeof(FightTeamInformationCaseMembers), "Members")]
public abstract record FightTeamInformationCase;
public sealed record FightTeamInformationCaseLightInformation(FightTeamLightInformation Value) : FightTeamInformationCase;
public sealed record FightTeamInformationCaseMembers(FightTeamMembersInformation Value) : FightTeamInformationCase;

public sealed record FightTeamLightInformation(bool HasFriend, bool HasAllianceMember, int TeamMembersCount, bool HasMyTaxCollector, bool HasGuildMember, bool HasGroupMember, int AverageLevel);

public sealed record FightTeamMemberCharacterInformation(int BreedOrLevel, string Name);

public sealed record FightTeamMemberEntity(int EntityModelId, int Level, long MasterId);

public sealed record FightTeamMemberInformation(long CharacterId, FightTeamMemberInformationCase MemberCase);

[JsonDerivedType(typeof(FightTeamMemberInformationCaseCharacter), "Character")]
[JsonDerivedType(typeof(FightTeamMemberInformationCaseTaxCollectorMember), "TaxCollectorMember")]
[JsonDerivedType(typeof(FightTeamMemberInformationCaseMonsterMember), "MonsterMember")]
[JsonDerivedType(typeof(FightTeamMemberInformationCaseEntityMember), "EntityMember")]
public abstract record FightTeamMemberInformationCase;
public sealed record FightTeamMemberInformationCaseCharacter(FightTeamMemberCharacterInformation Value) : FightTeamMemberInformationCase;
public sealed record FightTeamMemberInformationCaseTaxCollectorMember(FightTeamMemberTaxCollector Value) : FightTeamMemberInformationCase;
public sealed record FightTeamMemberInformationCaseMonsterMember(FightTeamMemberMonster Value) : FightTeamMemberInformationCase;
public sealed record FightTeamMemberInformationCaseEntityMember(FightTeamMemberEntity Value) : FightTeamMemberInformationCase;

public sealed record FightTeamMemberMonster(int MonsterId, int Grade);

public sealed record FightTeamMemberTaxCollector(int FirstNameId, int LastNameId);

public sealed record FightTeamMembersInformation(IReadOnlyList<FightTeamMemberInformation> Members);

public sealed record FightTeamUpdateEvent(FightTeamInformation Team, int FightId) : GameEvent;

public sealed record FightTurn(int Round, int Order);

public sealed record FightTurnEndEvent(int SavedDeciseconds, long CharacterId) : GameEvent;

[JsonDerivedType(typeof(FightTurnEntityCaseWithAdditionalId), "WithAdditionalId")]
[JsonDerivedType(typeof(FightTurnEntityCaseWithFlag), "WithFlag")]
public abstract record FightTurnEntity;
public sealed record FightTurnEntityCaseWithAdditionalId(FightTurnWithAdditionalId Value) : FightTurnEntity;
public sealed record FightTurnEntityCaseWithFlag(FightTurnWithFlag Value) : FightTurnEntity;

public sealed record FightTurnEvent(long CharacterId, int WaitDeciseconds, string AdditionalId,
    int RemainingDeciseconds, int? TurnTimeOverrideDeciseconds, int TurnOrder) : GameEvent;

public sealed record FightTurnFinishRequest(bool IsAfk) : GameRequest;

public sealed record FightTurnListEvent(IReadOnlyList<FightTurnEntity> Turns) : GameEvent;

public sealed record FightTurnReadyRequest(bool IsReady) : GameRequest;

public sealed record FightTurnStartPlayingEvent() : GameEvent;

public sealed record FightTurnWithAdditionalId(long EntityId, string AdditionalTurnId);

public sealed record FightTurnWithFlag(bool UndefinedFlags, long EntityId);

public enum FightType { Challenge, Aggression, PvMa, MxvM, PvM, PvT, PvMu, PvpArena, Koh, PvPr, Breach }

public sealed record FighterFightStatistics(FightStatisticsFighterInformation? FighterInformation, FightKillStatistics? Kills, FightPointStatistics? ActionPoints, FightHealingReceivedStatistics? HealingReceived, FightDamageTakenStatistics? DamageTaken, FightShieldingAppliedStatistics? ShieldingApplied, FightPointStatistics? MovementPoints, FightShieldingReceivedStatistics? ShieldingReceived, FightHealingDoneStatistics? HealingDone, FightDamageDoneStatistics? DamageDone);

public sealed record FighterListEntry(long FighterId, bool Alive, FighterListEntryCase FighterCase);

[JsonDerivedType(typeof(FighterListEntryCaseNone), "None")]
[JsonDerivedType(typeof(FighterListEntryCaseCharacter), "Character")]
[JsonDerivedType(typeof(FighterListEntryCaseTaxCollector), "TaxCollector")]
[JsonDerivedType(typeof(FighterListEntryCaseMutant), "Mutant")]
public abstract record FighterListEntryCase;
public sealed record FighterListEntryCaseNone() : FighterListEntryCase;
public sealed record FighterListEntryCaseCharacter(FightCharacterResult Value) : FighterListEntryCase;
public sealed record FighterListEntryCaseTaxCollector(FightTaxCollectorResult Value) : FighterListEntryCase;
public sealed record FighterListEntryCaseMutant(FightMutantResult Value) : FighterListEntryCase;

public enum ForgettableSpellAction { Forget, Equip, Remove }

public sealed record ForgettableSpellActionRequest(int SpellId, ForgettableSpellAction Action) : GameRequest;

public sealed record FriendAddRequest(PlayerSearch? Target) : GameRequest;

public sealed record FriendSetStatusShareRequest(bool Share) : GameRequest;

public sealed record FriendSetWarnOnConnectionRequest(bool Enable) : GameRequest;

public sealed record FriendSetWarnOnLevelGainRequest(bool Enable) : GameRequest;

public sealed record GameActionAcknowledgementRequest(bool Valid, int ActionId) : GameRequest;

public sealed record GameActionFightCastRequest(int Cell, int SpellId) : GameRequest;

public sealed record GameActionFightEvent(long SourceId, int ActionType, FightAction Payload) : GameEvent;

public enum GameContext { RolePlay, Fight }

public sealed record GameMapMovementEvent(IReadOnlyList<int> Cells, long CharacterId, bool Cautious) : GameEvent;

public sealed record GameRolePlayShowActorsEvent(IReadOnlyList<ActorPositionInformation> Actors) : GameEvent;

public enum Gender { Male, Female }

public sealed record GlobalSpellModifier(int Context, SpellModifierType ModifierType, SpellModifierActionType ActionType);

public sealed record GuildHallThemeInformation(int ThemeId, IReadOnlyList<int> AvailableThemeIds);

public sealed record GuildInformation(int Id, string Name, int Level, GuildSocialInformation? SocialInformation);

public sealed record GuildInformationRequest(GuildInformationType InformationType) : GameRequest;

public enum GuildInformationType { InfoGeneral, InfoMembers, InfoBoosts, InfoPaddocks, InfoHouses, InfoRecruitment, InfoLogbook }

public sealed record GuildMember(int AchievementPoints, GuildMemberHistory? History, int MoodSmileyId, bool HavenBagShared, PlayerNote? Note);

public sealed record GuildMemberHistory(int WeeklyGuildatons, int TotalGuildatons);

public sealed record PlayerNote(string Content, long LastEditDate);

public sealed record GuildMemberWarnOnConnectionStartRequest() : GameRequest;

public sealed record GuildMemberWarnOnConnectionStopRequest() : GameRequest;

public sealed record GuildWeeklyResetDateRequest() : GameRequest;

public sealed record GuildWeeklyResetDateResponse(string ResetDate) : GameResponse;

public enum Hierarchy { RoleUnavailable, RolePlayer, RoleModerator, RoleGameMasterPadawan, RoleGameMaster, RoleAdmin, RoleUnknownSpecialUser }

public sealed record House(int HouseId, int ModelId, HouseInformationCase InformationCase);

[JsonDerivedType(typeof(HouseInformationCaseHouseInside), "HouseInside")]
[JsonDerivedType(typeof(HouseInformationCaseHouseOnMap), "HouseOnMap")]
[JsonDerivedType(typeof(HouseInformationCaseHouseAccount), "HouseAccount")]
[JsonDerivedType(typeof(HouseInformationCaseHouseGuild), "HouseGuild")]
public abstract record HouseInformationCase;
public sealed record HouseInformationCaseHouseInside(HouseInside Value) : HouseInformationCase;
public sealed record HouseInformationCaseHouseOnMap(HouseOnMap Value) : HouseInformationCase;
public sealed record HouseInformationCaseHouseAccount(HouseAccount Value) : HouseInformationCase;
public sealed record HouseInformationCaseHouseGuild(HouseGuild Value) : HouseInformationCase;

public sealed record HouseInside(MapCoordinates Coordinates, HouseInstance HouseInformation);

public sealed record HouseOnMap(IReadOnlyList<int> DoorsOnMap, IReadOnlyList<HouseInstance> HousesInformation);

public sealed record HouseAccount(MapExtendedCoordinates Coordinates, HouseInstance HouseInformation);

public sealed record HouseGuild(MapExtendedCoordinates Coordinates, HouseInstance HouseInformation, long GuildShareParams);

public sealed record HouseInstance(bool IsSaleLocked, GuildInformation? GuildInformation, bool HasOwner, bool IsAdminLocked, int RoomsCount, long? Price, AccountTag? AccountTag, bool IsLocked, int ChestsCount, IReadOnlyList<int> SkillsId, int InstanceId);

public sealed record HumanAllianceOption(AttackableStatus AttackableStatus, AllianceInformation AllianceInformation);

public sealed record HumanEmoteOption(int EmoteId);

public sealed record HumanFollowingCharactersOption(IReadOnlyList<HumanIndexedEntityLook> FollowingCharactersLooks);

public sealed record HumanIndexedEntityLook(EntityLook Look, int Index);

public sealed record HumanObjectUseOption(int ObjectGid, DelayedActionType DelayedActionType, string EndDelay);

public sealed record HumanOption(HumanOptionCase OptionCase);

[JsonDerivedType(typeof(HumanOptionCaseEmoteOption), "EmoteOption")]
[JsonDerivedType(typeof(HumanOptionCaseTitleOption), "TitleOption")]
[JsonDerivedType(typeof(HumanOptionCaseObjectUseOption), "ObjectUseOption")]
[JsonDerivedType(typeof(HumanOptionCaseGuildInformation), "GuildInformation")]
[JsonDerivedType(typeof(HumanOptionCaseAllianceInformation), "AllianceInformation")]
[JsonDerivedType(typeof(HumanOptionCaseFollowers), "Followers")]
[JsonDerivedType(typeof(HumanOptionCaseSpeedMultiplier), "SpeedMultiplier")]
[JsonDerivedType(typeof(HumanOptionCaseSkillUseOption), "SkillUseOption")]
[JsonDerivedType(typeof(HumanOptionCaseOrnamentOption), "OrnamentOption")]
public abstract record HumanOptionCase;
public sealed record HumanOptionCaseEmoteOption(HumanEmoteOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseTitleOption(HumanTitleOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseObjectUseOption(HumanObjectUseOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseGuildInformation(GuildInformation Value) : HumanOptionCase;
public sealed record HumanOptionCaseAllianceInformation(HumanAllianceOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseFollowers(HumanFollowingCharactersOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseSpeedMultiplier(int Value) : HumanOptionCase;
public sealed record HumanOptionCaseSkillUseOption(HumanSkillUseOption Value) : HumanOptionCase;
public sealed record HumanOptionCaseOrnamentOption(HumanOrnamentOption Value) : HumanOptionCase;

public sealed record HumanOrnamentOption(int PlayerLevel, int? LeagueId, int? LadderPosition, int? OrnamentId);

public sealed record HumanSkillUseOption(string SkillEndTime, int SkillId, int ElementId);

public sealed record HumanTitleOption(string TitleParameter, int? TitleId);

public sealed record HumanoidInformation(AlignmentInformation? AlignmentInformation, MutantInformation? MutantInformation, long AccountId, IReadOnlyList<HumanOption> Options, Hierarchy Role, IReadOnlyList<Restriction> Restrictions, Gender Gender);

public sealed record IdentificationRequest(string TicketKey, string LanguageCode) : GameRequest;
public sealed record ModdedClientFlagRequest : GameRequest;

public sealed record InteractiveElement(int ElementId, int ElementTypeId, IReadOnlyList<InteractiveElementSkill> EnabledSkills, IReadOnlyList<InteractiveElementSkill> DisabledSkills, bool OnCurrentMap, int? AgeBonus);

public sealed record InteractiveElementSkill(int SkillId, int SkillInstanceUid, int? NameId);

public sealed record InventoryContentEvent(long Kamas, IReadOnlyList<ObjectItemInventory> Objects) : GameEvent;

public enum InventorySourceContext { Unknown0, BidHouse, Craft }

public sealed record InventorySourceSelectionRequest(IReadOnlyList<ObjectStorage> AdditionalSources, InventorySourceContext Context) : GameRequest;

public sealed record ExitRequest() : GameRequest;
public sealed record ExperienceLimitRequest(int ExperienceLimitPercentage) : GameRequest;
public sealed record ActivitySuggestionsRequest(int MinLevel, int MaxLevel, int AreaId, int ActivityCategoryId, int CardsNumber) : GameRequest;
public sealed record ActivitySuggestionsEvent(IReadOnlyList<int> LockedActivities, IReadOnlyList<int> UnlockedActivities) : GameEvent;
public sealed record ActivityLockRequest(int ActivityId) : GameRequest;
public sealed record QuestObjectiveUnfollowRequest(int QuestId, int ObjectiveId) : GameRequest;
public sealed record QuestObjectiveFollowRequest(int QuestId, int ObjectiveId) : GameRequest;
public sealed record QuestObjectiveValidationRequest(int QuestId, int ObjectiveId) : GameRequest;
public sealed record QuestsFollowedOrderRefreshRequest(IReadOnlyList<int> Quests) : GameRequest;
public sealed record GameActionItemConsumeRequest(int ActionId, long PlayerId) : GameRequest;
public sealed record GameActionItemConsumeAllRequest(long PlayerId) : GameRequest;
public sealed record GameActionItemConsumedEvent(int ActionId) : GameEvent;

public sealed record InventoryWeightEvent(int InventoryWeight, int WeightMax) : GameEvent;

public sealed record ItemMinimalInformation(int ObjectGid, IReadOnlyList<ObjectEffect> Effects, ItemMinimalInformationComplementCase ComplementCase);

[JsonDerivedType(typeof(ItemMinimalInformationComplementCaseQuantity), "Quantity")]
[JsonDerivedType(typeof(ItemMinimalInformationComplementCaseItemToSellInNpcShop), "ItemToSellInNpcShop")]
public abstract record ItemMinimalInformationComplementCase;
public sealed record ItemMinimalInformationComplementCaseQuantity(int Value) : ItemMinimalInformationComplementCase;
public sealed record ItemMinimalInformationComplementCaseItemToSellInNpcShop(ItemToSellInNpcShop Value) : ItemMinimalInformationComplementCase;

public sealed record ItemToSellInNpcShop(long Price, int Quantity, string BuyCriterion);

public sealed record KamasUpdateEvent(long Quantity) : GameEvent;

public enum MagicPoolStatus { NoChange, Increase, Loss }

public sealed record MapCellColor(uint CellId, MapCellColorValue Color);

public sealed record MapCellColorValue(uint Red, uint Green, uint Blue, uint Alpha);

public sealed record MapChangeOrientationEvent(long ActorId, Direction Direction) : GameEvent;

public sealed record MapChangeOrientationRequest(Direction Direction) : GameRequest;

public sealed record MapChangeRequest(int MapId, bool AutoPilot) : GameRequest;

public sealed record MapComplementaryAnomalyInformation();

public sealed record MapComplementaryGuildHallInformation(GuildHallThemeInformation? ThemeInformation);

public sealed record MapComplementaryGuildHallCustomizationInformation(int SkinId, int Color7, int Color8);

public sealed record MapComplementaryGuildHallSelectionInformation();

public sealed record MapComplementaryGuildInformation(MapComplementaryGuildInformationCase ComplementaryInformationCase);

[JsonDerivedType(typeof(MapComplementaryGuildInformationCaseGuildHallInformation), "GuildHallInformation")]
[JsonDerivedType(typeof(MapComplementaryGuildInformationCaseGuildHallCustomizationInformation), "GuildHallCustomizationInformation")]
[JsonDerivedType(typeof(MapComplementaryGuildInformationCaseGuildHallSelectionInformation), "GuildHallSelectionInformation")]
public abstract record MapComplementaryGuildInformationCase;
public sealed record MapComplementaryGuildInformationCaseGuildHallInformation(MapComplementaryGuildHallInformation Value) : MapComplementaryGuildInformationCase;
public sealed record MapComplementaryGuildInformationCaseGuildHallCustomizationInformation(MapComplementaryGuildHallCustomizationInformation Value) : MapComplementaryGuildInformationCase;
public sealed record MapComplementaryGuildInformationCaseGuildHallSelectionInformation(MapComplementaryGuildHallSelectionInformation Value) : MapComplementaryGuildInformationCase;

public sealed record MapComplementaryHavenBagInformation(int Theme, int RoomId, Character OwnerInformation);

public sealed record MapComplementaryInHouseInformation(House CurrentHouse);

public sealed record MapComplementaryInformationEvent(long MapId, IReadOnlyList<ActorPositionInformation> Actors, int SubareaId, IReadOnlyList<MapObstacle> Obstacles, IReadOnlyList<House> Houses, IReadOnlyList<MapCellColor> CellColors, IReadOnlyList<InteractiveElement> InteractiveElements, IReadOnlyList<FightCommonInformation> Fights, IReadOnlyList<StatedElement> StatedElements, MapSpecificComplementaryInformationCase SpecificCase) : GameEvent;

public sealed record MapCoordinates(int X, int Y);

public enum CompassType { Simple, Spouse, Party, PvpSeek, Quest }
public sealed record CompassPartyMember(long MemberId, bool Active);
public sealed record CompassUpdateEvent(CompassType Type, MapCoordinates? Coordinates,
    CompassUpdateEventCase ComplementCase) : GameEvent;

[JsonDerivedType(typeof(CompassUpdateEventCaseNone), "None")]
[JsonDerivedType(typeof(CompassUpdateEventCasePartyMember), "PartyMember")]
public abstract record CompassUpdateEventCase;
public sealed record CompassUpdateEventCaseNone() : CompassUpdateEventCase;
public sealed record CompassUpdateEventCasePartyMember(CompassPartyMember Value) : CompassUpdateEventCase;

public sealed record MapCurrentEvent(long MapId) : GameEvent;

public sealed record MapExtendedCoordinates(long MapId, int WorldX, int SubAreaId, int WorldY);

public sealed record MapInformationRequest(int MapId) : GameRequest;

public sealed record MapMovementCancelRequest(int CellId) : GameRequest;

public sealed record MapMovementConfirmRequest() : GameRequest;

public sealed record MapMovementConfirmedResponse() : GameResponse;

public sealed record MapMovementRefusedEvent(int CellX, int CellY) : GameEvent;

public sealed record MapMovementRequest(long MapId, IReadOnlyList<int> KeyCells, bool Cautious) : GameRequest;

public sealed record MapRunningFightsResponse(IReadOnlyList<RunningFightInformation> Fights) : GameResponse;

public sealed record MapRunningFightDetailsResponse(IReadOnlyList<FighterLightInformation> Defenders,
    IReadOnlyList<FighterLightInformation> Attackers) : GameResponse;

public sealed record MapObstacle(int CellId, MapObstacleState State);

public enum MapObstacleState { ObstacleOpened, ObstacleClosed }

[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseNone), "None")]
[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseAnomaly), "Anomaly")]
[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseGuildInformation), "GuildInformation")]
[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseInHouseInformation), "InHouseInformation")]
[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseHavenBagInformation), "HavenBagInformation")]
[JsonDerivedType(typeof(MapSpecificComplementaryInformationCaseCoords), "Coords")]
public abstract record MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseNone() : MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseAnomaly(MapComplementaryAnomalyInformation Value) : MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseGuildInformation(MapComplementaryGuildInformation Value) : MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseInHouseInformation(MapComplementaryInHouseInformation Value) : MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseHavenBagInformation(MapComplementaryHavenBagInformation Value) : MapSpecificComplementaryInformationCase;
public sealed record MapSpecificComplementaryInformationCaseCoords(MapCoordinates Value) : MapSpecificComplementaryInformationCase;

public sealed record MonsterGroupActor(Alignment Alignment, MonsterGroupStaticInformation Identification, MonsterGroupWaveInformation? WaveInformation, int LootShare);

public sealed record MonsterGroupStaticInformation(IReadOnlyList<MonsterInGroupInformation> Underlings, MonsterInGroupInformation MainCreature, IReadOnlyList<MonstersInGroupAlternativeInformation> Alternatives);

public sealed record MonsterGroupWaveInformation(IReadOnlyList<MonsterGroupStaticInformation> Alternatives, int? WaveCount);

public sealed record MonsterInGroupInformation(int Gid, int Level, EntityLook? Look, int Grade);

public sealed record MonstersInGroupAlternativeInformation(IReadOnlyList<MonsterInGroupInformation> Monsters, int PlayerCount);

public sealed record MarketPriceHistoryEntry(int Quantity, long AveragePrice, string DateIso);

public sealed record MarketPriceHistoryRequest(int ObjectGid) : GameRequest;

public sealed record MarketPriceHistoryResponse(IReadOnlyList<MarketPriceHistoryEntry> HourlyHistory,
    IReadOnlyList<MarketPriceHistoryEntry> DailyHistory, IReadOnlyList<MarketPriceHistoryEntry> YearlyHistory) : GameResponse;

public sealed record Mount();

public sealed record MutantInformation(int PowerLevel, int MonsterId);

public enum NameCompliance { NameOk, NameErrorServiceUnavailable, NameErrorAlreadyExists, NameErrorBadAlphabet, NameErrorBadLength, NameErrorBadChar, NameErrorInvalidDashPosition, NameErrorNameWithBadCase, NameErrorTooManyConsecutiveIdentical, NameErrorTooManySpecial, NameErrorForbidden, NameErrorReserved }

public sealed record NamedActor(string Name, NamedActorCase ActorCase);

[JsonDerivedType(typeof(NamedActorCaseMountInformation), "MountInformation")]
[JsonDerivedType(typeof(NamedActorCaseHumanoidInformation), "HumanoidInformation")]
public abstract record NamedActorCase;
public sealed record NamedActorCaseMountInformation(Mount Value) : NamedActorCase;
public sealed record NamedActorCaseHumanoidInformation(HumanoidInformation Value) : NamedActorCase;

public sealed record NamedPartyTeam(Team Team, string Name);

public sealed record NamedPartyTeamWithOutcome(NamedPartyTeam NamedPartyTeam, FightOutcome Outcome);

public sealed record NpcQuests(IReadOnlyList<int> QuestsToValid, IReadOnlyList<int> QuestsToStart);

public sealed record NpcStaticInformation(string Name, NpcQuests? Quests, Gender Gender, int SpecialArtworkId, int NpcId, IReadOnlyList<int> Actions);

public sealed record ObjectAddedEvent(ObjectOrigin Origin, ObjectItemInventory Object) : GameEvent;

public sealed record ObjectAveragePrice(int ObjectGid, long AveragePrice);

public sealed record ObjectAveragePricesEvent(IReadOnlyList<ObjectAveragePrice> ObjectsAveragePrices) : GameEvent;

public sealed record ObjectAveragePricesRequest() : GameRequest;

public sealed record ObjectDeleteRequest(ObjectUidWithQuantity Object) : GameRequest;

#if !JONDO_MODERN_PROTOCOL
/// <summary>An item dragged out of the bag onto the map. The 3.8 clients no longer have any of these messages.</summary>
public sealed record ObjectDropRequest(ObjectUidWithQuantity Object) : GameRequest;

public sealed record ObjectOnGround(int Gid, int CellId);

public sealed record ObjectGroundAddedEvent(ObjectOnGround Object) : GameEvent;

public sealed record ObjectGroundRemovedEvent(int CellId) : GameEvent;

public sealed record ObjectsGroundListEvent(IReadOnlyList<ObjectOnGround> Objects) : GameEvent;
#endif

public sealed record ObjectDeletedEvent(int ObjectUid) : GameEvent;

public sealed record ObjectEffect(int Action, ObjectEffectCase EffectCase);

[JsonDerivedType(typeof(ObjectEffectCaseNone), "None")]
[JsonDerivedType(typeof(ObjectEffectCaseValueString), "ValueString")]
[JsonDerivedType(typeof(ObjectEffectCaseValueDate), "ValueDate")]
[JsonDerivedType(typeof(ObjectEffectCaseValueDurationMinutes), "ValueDurationMinutes")]
[JsonDerivedType(typeof(ObjectEffectCaseValueInt), "ValueInt")]
[JsonDerivedType(typeof(ObjectEffectCaseValueMinMax), "ValueMinMax")]
[JsonDerivedType(typeof(ObjectEffectCaseValueDice), "ValueDice")]
[JsonDerivedType(typeof(ObjectEffectCaseValueRideParents), "ValueRideParents")]
[JsonDerivedType(typeof(ObjectEffectCaseValuePaddockGauge), "ValuePaddockGauge")]
[JsonDerivedType(typeof(ObjectEffectCaseValueCreatureFamily), "ValueCreatureFamily")]
[JsonDerivedType(typeof(ObjectEffectCaseValueMonsterCount), "ValueMonsterCount")]
public abstract record ObjectEffectCase;
public sealed record ObjectEffectCaseNone() : ObjectEffectCase;
public sealed record ObjectEffectCaseValueString(string Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueDate(ObjectEffectDateValue Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueDurationMinutes(long Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueInt(int Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueMinMax(ObjectEffectMinMaxValue Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueDice(ObjectEffectDiceValue Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueRideParents(ObjectEffectRideParentsValue Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValuePaddockGauge(ObjectEffectPaddockGaugeValue Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueCreatureFamily(int Value) : ObjectEffectCase;
public sealed record ObjectEffectCaseValueMonsterCount(ObjectEffectMonsterCount Value) : ObjectEffectCase;

public sealed record ObjectEffectDateValue(int Day, int Year, int Month, int Minute, int Hour);

public sealed record ObjectEffectDiceValue(int Const, long Num, int Side);

public sealed record ObjectEffectMinMaxValue(int Max, int Min);

public sealed record ObjectEffectMonsterCount(int CreatureFamily, int Count);

public sealed record ObjectEffectPaddockGaugeValue(int Cap, int GaugeValue);

public sealed record ObjectEffectRideParentsValue(int FirstParent, int SecondParent);

public enum ObjectError
{
    InventoryFull, CannotEquipTwice, NotTradable, CannotDrop,
#if !JONDO_MODERN_PROTOCOL
    CannotDropNoPlace,
#endif
    CannotDestroy = 5, LevelTooLow, CannotUnequip, CannotEquipHere, Criterions, SymbioticObjectError, EvolutiveObjectRefusedFood
}

public sealed record ObjectErrorEvent(ObjectError Reason) : GameEvent;

public sealed record ObjectItem(int Gid, IReadOnlyList<ObjectEffect> Effects, int Quantity, int Uid, IReadOnlyList<ObjectStorageQuantity> StorageQuantities);

public sealed record ObjectItemInventory(int Position, bool Favorite, ObjectItem Item);

public sealed record ObjectMovementEvent(int ObjectUid, int Position) : GameEvent;

public enum ObjectOrigin { OriginUndefined, OriginQuest, Unknown2, Unknown3 }

public sealed record ObjectQuantityEvent(ObjectOrigin Origin, ObjectUidWithQuantity Object, IReadOnlyList<ObjectStorageQuantity> StorageQuantities) : GameEvent;

public sealed record ObjectSetPositionRequest(int Quantity, int ObjectUid, int Position) : GameRequest;

public enum ObjectStorage { Unknown0, Inventory, Bank, HavenBag }

public sealed record ObjectStorageQuantity(int Quantity, ObjectStorage Storage);

public sealed record ObjectUidWithQuantity(int ObjectUid, int Quantity);

public sealed record ObjectUseRequest(int ObjectUid) : GameRequest;
public sealed record ObjectUseMultipleRequest(int ObjectUid, int Quantity) : GameRequest;
public sealed record ObjectUseOnCharacterRequest(long PlayerId, int ObjectUid) : GameRequest;
public sealed record ObjectFeedRequest(int ObjectUid, IReadOnlyList<ObjectUidWithQuantity> Meal) : GameRequest;

public sealed record OptionalFeaturesEvent(IReadOnlyList<int> Features) : GameEvent;

public sealed record PartyEntity();

public sealed record PartyInvitationMemberInformation(IReadOnlyList<PartyEntity> Entities, MapExtendedCoordinates? Coordinates);

public sealed record PartyMemberInformation(CharacterStatus? Status, IReadOnlyList<PartyEntity> Entities, MapExtendedCoordinates? Coordinates, int? Rank, PartyUpdateCommonsInformation? CommonsInformation, int Initiative);

public sealed record PartyUpdateCommonsInformation(int RegenRate, int Prospecting, int LifePoint, int MaxLifePoints);

public sealed record PingRequest(bool Quiet) : GameRequest;

public sealed record PlayerFightFriendlyAnswerRequest(int FightId, bool Accept) : GameRequest;

public sealed record PlayerFightFriendlyAnsweredEvent(int FightId) : GameEvent;

public sealed record PlayerFightFriendlyRequestedEvent(long SourceId, long TargetId, int FightId) : GameEvent;

public sealed record PlayerFightRequest(long TargetId, bool Friendly, int TargetCellId) : GameRequest;

public sealed record PvpEnableSetRequest(bool Enable) : GameRequest;

public sealed record PongEvent(bool Quiet) : GameEvent;

public sealed record PortalInformation(int PortalId, int AreaId);

public sealed record PrepareCharacterDeletionRequest(long CharacterId) : GameRequest;

public sealed record PrismCristal(ObjectItemInventory CristalObject, PrismCristalType Type);

public enum PrismCristalType { NoCristal, Protective }

public sealed record PrismInformation(int? CristalNumberLeft, long NextEvolutionDate, PrismState State, long PlacementDate, AllianceInformation? AllianceInformation, PrismCristal? Cristal);

public enum PrismState { Normal, Weakened, Vulnerable, Protected }

public sealed record QueueStatusEvent(int Position, int Total) : GameEvent;

public sealed record RankInformation(string Name, RankInformationPrivateInformation? PrivateInformation, RankInformationOrderAndGfx? OrderAndGfx, int Id);

public sealed record ResetCharacterCharacteristicsRequest() : GameRequest;

public enum Restriction { CannotBeAttacked, CannotBeChallenged, CannotTrade, CannotBeAttackedByMutant, CannotRun, ForceSlowWalk, CannotMinimize, CannotMove, CannotAttack, CannotChallenge, CannotExchange, CannotAttackAsMutant, CannotChat, CannotUseObject, CannotUseTaxCollector, CannotUseInteractive, CannotSpeakToNpc, CannotChangeZone, CannotAttackMonster }

public sealed record RolePlayActor(RolePlayActorCase ActorCase);

[JsonDerivedType(typeof(RolePlayActorCaseTreasureHuntNpcId), "TreasureHuntNpcId")]
[JsonDerivedType(typeof(RolePlayActorCasePrismActor), "PrismActor")]
[JsonDerivedType(typeof(RolePlayActorCasePortalActor), "PortalActor")]
[JsonDerivedType(typeof(RolePlayActorCaseMonsterGroupActor), "MonsterGroupActor")]
[JsonDerivedType(typeof(RolePlayActorCaseNamedActor), "NamedActor")]
[JsonDerivedType(typeof(RolePlayActorCaseTaxCollectorActor), "TaxCollectorActor")]
[JsonDerivedType(typeof(RolePlayActorCaseNpcStaticInformation), "NpcStaticInformation")]
public abstract record RolePlayActorCase;
public sealed record RolePlayActorCaseTreasureHuntNpcId(int Value) : RolePlayActorCase;
public sealed record RolePlayActorCasePrismActor(PrismInformation Value) : RolePlayActorCase;
public sealed record RolePlayActorCasePortalActor(PortalInformation Value) : RolePlayActorCase;
public sealed record RolePlayActorCaseMonsterGroupActor(MonsterGroupActor Value) : RolePlayActorCase;
public sealed record RolePlayActorCaseNamedActor(NamedActor Value) : RolePlayActorCase;
public sealed record RolePlayActorCaseTaxCollectorActor(TaxCollectorActor Value) : RolePlayActorCase;
public sealed record RolePlayActorCaseNpcStaticInformation(NpcStaticInformation Value) : RolePlayActorCase;

public sealed record SellingConditions(int NpcContextualId, int MaxItemLevel, int MaxItemPerAccount, int BidId, float TaxPercentage, int UnsoldDelay, float TaxModificationPercentage, IReadOnlyList<int> Types, IReadOnlyList<int> Quantities);

public sealed record SequenceEndEvent(int ActionId, long AuthorId) : GameEvent;

public sealed record SequenceNumberEvent() : GameEvent;

public sealed record SequenceNumberRequest(int Number) : GameRequest;

public sealed record SequenceStartEvent(SequenceType SequenceType) : GameEvent;

public enum SequenceType { Spell, Weapon, GlyphTrap, Triggered, Move, CharacterDeath, TurnStart, TurnEnd, FightStart, Unknown9, Unknown10 }

public sealed record ServerSessionReadyEvent() : GameEvent;

public sealed record ServerSettingsEvent(int ArenaLeaveBanTime, ServerType GameType, bool HasFreeAutopilot, bool IsMonoAccount, int Community, string Language) : GameEvent;

public enum ServerType { Undefined, Classical, Kolizeum, Tournament, Epic, Temporis }

public sealed record Shortcut(int SlotId, ShortcutCase ShortcutCase);

public enum ShortcutBar { General, Spell }

public sealed record ShortcutBarAddRequest(Shortcut Shortcut, ShortcutBar BarType) : GameRequest;
public sealed record ShortcutBarClearRequest(ShortcutBar BarType) : GameRequest;

public sealed record SpellVariantActivationRequest(int SpellId) : GameRequest;
public sealed record SpellVariantActivationEvent(int SpellId, bool Effective) : GameEvent;

public sealed record ShortcutBarContentEvent(IReadOnlyList<Shortcut> Shortcuts, ShortcutBar BarType) : GameEvent;

public sealed record ShortcutBarRefreshEvent(Shortcut Shortcut, ShortcutBar BarType) : GameEvent;

public sealed record ShortcutBarRemoveRequest(ShortcutBar BarType, int SlotId) : GameRequest;

public sealed record ShortcutBarRemovedEvent(ShortcutBar BarType, int SlotId) : GameEvent;

public sealed record ShortcutBarReplacedEvent(Shortcut Shortcut, ShortcutBar BarType) : GameEvent;

public sealed record ShortcutBarSwapRequest(int FirstSlotId, int SecondSlotId, ShortcutBar BarType) : GameRequest;

[JsonDerivedType(typeof(ShortcutCaseNone), "None")]
[JsonDerivedType(typeof(ShortcutCaseShortcutObjectItem), "ShortcutObjectItem")]
[JsonDerivedType(typeof(ShortcutCaseShortcutPreset), "ShortcutPreset")]
[JsonDerivedType(typeof(ShortcutCaseShortcutSpell), "ShortcutSpell")]
[JsonDerivedType(typeof(ShortcutCaseShortcutSmiley), "ShortcutSmiley")]
[JsonDerivedType(typeof(ShortcutCaseShortcutEmote), "ShortcutEmote")]
[JsonDerivedType(typeof(ShortcutCaseShortcutCosmeticObject), "ShortcutCosmeticObject")]
[JsonDerivedType(typeof(ShortcutCaseShortcutOutfit), "ShortcutOutfit")]
public abstract record ShortcutCase;
public sealed record ShortcutCaseNone : ShortcutCase;
public sealed record ShortcutCaseShortcutObjectItem(ShortcutObjectItem Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutPreset(ShortcutPreset Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutSpell(ShortcutSpell Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutSmiley(ShortcutSmiley Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutEmote(ShortcutEmote Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutCosmeticObject(ShortcutCosmeticObject Value) : ShortcutCase;
public sealed record ShortcutCaseShortcutOutfit(ShortcutOutfit Value) : ShortcutCase;

public sealed record ShortcutCosmeticObject(bool Enable, int ObjectGid);

public sealed record ShortcutEmote(int EmoteId);

public sealed record ShortcutObjectItem(int ItemGid, int ItemUid);

public sealed record ShortcutOutfit(string OutfitUuid);

public sealed record ShortcutPreset(string PresetUuid);

public sealed record ShortcutSmiley(int SmileyId);

public sealed record ShortcutSpell(int SpellId);

public sealed record SocialMember(long HoursSinceLastConnection, int RankId, CharacterState State, long AccountId, int BreedId, GuildMember? GuildMember, CharacterStatus? Status, Gender Gender, long EnrollmentDate);

public sealed record SpawnInformation(Team Team, bool Alive, ActorPositionInformation? Position);

public sealed record SpellCastCount(IReadOnlyList<SpellCastPerTargetCount> PerTargetCounts, int Count, long EntityId);

public sealed record SpellCastPerTargetCount(int Count, long TargetId);

public sealed record SpellGlobalCastCount(IReadOnlyList<SpellCastPerTargetCount> PerTargetCounts, int Count);

public sealed record SpellItem(int SpellLevel, int SpellId, SpellType SpellType);

public sealed record SpellModifier(int Equipment, SpellModifierActionType ActionType, int Context, SpellModifierType ModifierType, int SpellId);

public enum SpellModifierActionType { ActionInvalid, ActionBoost, ActionRemoveBoost, ActionSet }

public enum SpellModifierType { InvalidModification, Range, Damage, BaseDamage, HealBonus, ApCost, CastInterval, CriticalHitBonus, CastLine, Los, MaxCastPerTurn, MaxCastPerTarget, RangeMax, RangeMin, OccupiedCell, FreeCell, VisibleTarget, PortalFreeCell, PortalProjection, Unknown19, Unknown20 }

public enum SpellType
{
    Unknown0, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5, Unknown6, Unknown7, Unknown8, Unknown9,
#if JONDO_MODERN_PROTOCOL
    Unknown10,
#endif
}

/// <param name="AsHuman">
/// Whether the character has his own spells: true in the 29 recorded lists with none of a monster, unset in the 17 of a transformation.
/// A client told of a transformation and not of its end leaves his bar empty.
/// </param>
public sealed record SpellsEvent(IReadOnlyList<SpellItem> HumanSpells, IReadOnlyList<SpellItem> MutantSpells, bool AsHuman) : GameEvent;

public sealed record StatedElement(int ElementId, int CellId, int State, bool OnCurrentMap);

// Stable ordinals are independent of the explicitly bound, non-contiguous wire values.
public enum SubEntityBindingPointCategory
{
    HookPointCategoryUnused, HookPointCategoryPet, HookPointCategoryMountDriver,
    HookPointCategoryLiftedEntity, HookPointCategoryBaseBackground, HookPointCategoryBaseForeground,
    HookPointCategoryUnderwaterBubbles, Unknown9, Unknown10, Unknown11, Unknown12, Unknown13, Unknown14
}

public sealed record SubEntityInformation(EntityLook SubEntityLook, int BindingPointIndex,
#if JONDO_MODERN_PROTOCOL
    SubEntityBindingPointCategory? BindingPointCategory, int BindingPointCategoryValue = 0);
#else
    SubEntityBindingPointCategory BindingPointCategory);
#endif

public sealed record TaxCollectorActor(TaxCollectorStaticInformation Identification, int Attack);

public sealed record TaxCollectorStaticInformation(AllianceInformation? Alliance, int LastNameId, string Uid, long CallerId, int FirstNameId);

public enum Team { Challenger, Defender, Spectator, Unknown3 }

public enum TeamType { Player, Monster, Mutant, TaxCollector, BadPlayer, Prism }

public sealed record TextInformationEvent(TextInformationType MessageType, int MessageId, IReadOnlyList<string> Parameters) : GameEvent;

public enum TextInformationType { TextInformationMessage, TextInformationError, TextInformationPvp, TextInformationFightLog, TextInformationPopup, TextLivingObject, TextEntityTalk, TextInformationFight, TextInformationEvent, TextInformationWorldEventUpcoming, TextInformationWorldEventStarted, TextInformationWorldEventEnded, Unknown13 }

public sealed record TimeEvent(int TimezoneOffset, long Timestamp) : GameEvent;

public sealed record TokenValidationRequest(string Token) : GameRequest;

public sealed record TrustStatusEvent(bool Certified) : GameEvent;

// Reviewed entry payloads and dependencies. Nullable messages preserve absence;
// type-only records do not imply coverage of their populated raw fields.
public sealed record AccountTag(string Nickname, string Tag);

public sealed record FriendListEvent(IReadOnlyList<FriendInformation> Friends) : GameEvent;

public sealed record FriendInformation(long AccountId, int LeagueId, long DurationSinceLastConnectionHours,
    FriendOnlineInformation? OnlineInformation, CharacterState State, AccountTag? AccountTag);

public sealed record FriendOnlineInformation(CharacterStatus? Status, int LadderPosition, AllianceInformation? Alliance,
    int CharacterLevel, GuildInformation? Guild, int AchievementPoints, int BreedId, int MoodSmileyId,
    long CharacterId, bool HavenBagShared, Gender Gender, string CharacterName);

public sealed record AcquaintanceListEvent(IReadOnlyList<AcquaintanceInformation> Acquaintances) : GameEvent;

public sealed record AcquaintanceInformation(AcquaintanceOnlineInformation? Online, long AccountId, AccountTag? AccountTag, CharacterState State);

public sealed record AcquaintanceOnlineInformation(int MoodSmileyId, string CharacterName, long CharacterId, CharacterStatus? Status);

public sealed record AchievedAchievement(int? FinishedLevel, long AchievedBy, int AchievementId, int PioneerRank);

public sealed record Achievement(int AchievementId, IReadOnlyList<AchievementObjective> AchievementObjectives);

public sealed record AchievementDetailsEvent(Achievement? Achievement) : GameEvent;

public sealed record AchievementDetailsRequest(int AchievementId) : GameRequest;

public sealed record AchievementFinishedEvent(AchievedAchievement? Achievement) : GameEvent;

public sealed record AchievementFinishedInformationEvent(long PlayerId, string PlayerName, AchievedAchievement? Achievement) : GameEvent;

public sealed record AchievementObjective(int ObjectiveId, long MaxValue, long? CurrentValue);

public sealed record AchievementPioneerRank(int PioneerRank, int AchievementId);

public sealed record AchievementRewardRequest(int AchievementId) : GameRequest;

public sealed record AchievementRewardResultEvent(bool Success, int AchievementId) : GameEvent;

public sealed record AchievementsAlmostFinishedDetailedEvent(IReadOnlyList<Achievement> AlmostFinishedAchievements) : GameEvent;

public sealed record AchievementsAlmostFinishedDetailedRequest() : GameRequest;

public sealed record AchievementsDetailedEvent(IReadOnlyList<Achievement> Achievements) : GameEvent;

public sealed record AchievementsDetailedRequest(int CategoryId) : GameRequest;

public sealed record AchievementsEvent(IReadOnlyList<AchievedAchievement> AchievedAchievements) : GameEvent;

public sealed record AchievementsPioneerRanksResponse(IReadOnlyList<AchievementPioneerRank> AchievementsPioneerRanks) : GameResponse;

public sealed record AchievementsPioneerRanksRequest() : GameRequest;

public sealed record AlignmentRankUpdateEvent(int AlignmentRank) : GameEvent;

public sealed record AllianceApplicationInformationEvent(SocialApplicationInformation? ApplicationInformation, AllianceInformation? Alliance) : GameEvent;

public sealed record AllianceBulletinEvent(SocialNoticeInformation? BulletinInfo) : GameEvent;

public sealed record AllianceCardInformation(AllianceRecruitmentInformation? Recruitment, long CreationDate, int SubareaNumber, int MembersNumber, int TaxCollectorNumber = 0);

public sealed record AllianceInsiderInformationEvent(IReadOnlyList<TaxCollectorInformation> TaxCollectors, IReadOnlyList<PrismLocalizedInformation> Prisms, AllianceInformation? Information, IReadOnlyList<AllianceMemberInformation> Members) : GameEvent;

public sealed record AllianceMemberInformation(int AvaRoleId, Character? Information);

public sealed record AllianceMemberUpdateEvent(AllianceMemberInformation? Member) : GameEvent;

public sealed record AllianceMembershipEvent(int RankId, AllianceInformation? AllianceInformation) : GameEvent;

public sealed record AllianceMotdEvent(SocialNoticeInformation? MotdInfo) : GameEvent;

public sealed record AllianceRanksEvent(IReadOnlyList<RankInformation> Ranks) : GameEvent;

public sealed record AllianceRecruitmentInformation(string LastEditPlayerName, SocialRecruitmentType RecruitmentType, int MinLevel, string Text, IReadOnlyList<int> SelectedCriterion, bool MinLevelFacultative, bool TextInError, string Title, long LastEditDate, bool AutoLocked, string SocialUid, IReadOnlyList<int> SelectedLanguages);

public sealed record AlmanachCalendarDateEvent(int DateId) : GameEvent;

public sealed record AnomalyStateEvent(int SubAreaId, bool Active, long ClosingTimeMs) : GameEvent;

public sealed record ArenaLeagueRanking(int LeagueId, int Rating, int LadderPosition);

public sealed record ArenaRank(ArenaType ArenaType, int BestRating, int BestLeagueId, int FightNeededForLadder, int SeasonVictoryCount, int SeasonFightCount, int DailyVictoryCount, ArenaLeagueRanking? LeagueRanking, int DailyFightCount);

public sealed record ArenaUpdatePlayerInformationEvent(string BanEndDate, IReadOnlyList<ArenaRank> ArenaRanks) : GameEvent;

public sealed record ArenaStateModeResponse(IReadOnlyList<ArenaStateMode> Modes) : GameResponse;

public sealed record ArenaStateMode(ArenaType ArenaType, ArenaStateModeConfiguration? Configuration, bool Enabled);

public sealed record ArenaStateModeConfiguration(bool IsDefault, string Start, string End, int TeamSize);

public sealed record Bonus(int Value, BonusType Type);

public sealed record BonusesEvent(IReadOnlyList<Bonus> Bonuses) : GameEvent;

public sealed record ChallengeInformation(int DropBonus, int ChallengeId, IReadOnlyList<ChallengeTarget> Targets, int ExperienceBonus, ChallengeState State);

public sealed record ChallengeListEvent(IReadOnlyList<ChallengeInformation> Challenges) : GameEvent;

public sealed record ChallengeModSelectedEvent(ChallengeMod ChallengeMod) : GameEvent;

public sealed record ChallengeNumberEvent(int ChallengeNumber) : GameEvent;

public sealed record ChallengeTarget(int CellId, long FighterId, IReadOnlyList<long> AttackersId);

public sealed record CharacterAppearanceCollectionEvent(CharacterColors? CharacterColors) : GameEvent;

public sealed record CharacterCapabilitiesEvent(int GuildEmblemSymbolCategory) : GameEvent;

public sealed record CharacterColors(int SlotsUnlocked, IReadOnlyList<ColorPalette> ColorPalettes, int SlotsTotal);

public sealed record CharacterExperienceGainEvent(long CharacterExperience) : GameEvent;

public sealed record CharacterLoadingCompleteEvent() : GameEvent;

public sealed record CharacterPresetInfo(PresetLook? PresetLook, int SymbolId, PresetCharacteristicsInfo? CharacteristicsInfo, string Name, IReadOnlyDictionary<int, PresetEquipment> EquipmentByPosition, string LastModificationDate, SpellPreset? SpellPreset, bool IsFavorite, string OutfitUuid, string Uuid);

public sealed record ChatChannelsEnabledEvent(IReadOnlyList<ChatChannel> ActiveChannels, IReadOnlyList<ChatChannel> DisabledChannels) : GameEvent;

public sealed record ColorPalette(IReadOnlyList<int> Colors);

public sealed record CommunityChannelEvent() : GameEvent;

public sealed record ConfigurationEvent(GuildConfiguration? GuildConfiguration) : GameEvent;

public sealed record CosmeticInventoryLoadedEvent(IReadOnlyList<int> Heads, IReadOnlyList<int> Idles, IReadOnlyList<int> Bodies, IReadOnlyList<ObjectItem> Objects) : GameEvent;

public sealed record EmoteAddedEvent(int EmoteId) : GameEvent;

public sealed record EmotePlayRequest(int EmoteId, bool Automatic) : GameRequest;

public sealed record EmotesEvent(IReadOnlyList<int> EmotesId) : GameEvent;

public sealed record FightSpectatorJoinEvent(FightJoinEvent? Join) : GameEvent;

public sealed record ForgettableSpellPresetInfo();

public sealed record GameActionItem(GameActionItemContent? Content, IReadOnlyList<long> ItemUids);

public sealed record GameActionItemContent(string Title, IReadOnlyList<GameActionItemObject> Items);

public sealed record GameActionItemListEvent(IReadOnlyList<GameActionItem> Actions) : GameEvent;

public sealed record GameActionItemObject(int Quantity, int ObjectGid, IReadOnlyList<ObjectEffect> Effects);

public sealed record GuildActivityConfiguration(int GuildatonItemId, int MissionCapacity, int MaxExcludedRanks, int MaxExcludedCategories, int WeeklyTokenItemId, int WeeklyTokenLimit);

public sealed record GuildConfiguration(GuildActivityConfiguration? Activity, long ActivityDelayMs, GuildContributionConfiguration? Contribution);

public sealed record GuildContributionConfiguration(long KamasCost, int GuildatonReward, int GuildActivityReward, int GuildKamasReward);

public sealed record GuildContributionLeftEvent(int ContributionLeft) : GameEvent;

public sealed record GuildDetailedInformation(long LeaderId, int PendingApplicationsCount, int LastActivityDay, GuildRecruitmentInformation? Recruitment, int MembersCount);

public sealed record GuildGeneralInformationEvent(string CreationDate, int? HallId, int Level, int Score, long ExpLevelFloor, long Experience, long GuildKamas, long ExpLevelNextFloor, int MembersCount) : GameEvent;

public sealed record GuildHousesEvent(IReadOnlyList<House> Houses) : GameEvent;

public sealed record GuildMemberOnlineStatusEvent(long MemberId, bool Online) : GameEvent;

public sealed record GuildMemberUpdateEvent(Character? Member) : GameEvent;

public sealed record GuildMembersEvent(IReadOnlyList<Character> Members) : GameEvent;

public sealed record GuildMembershipEvent(GuildInformation? GuildInformation, int RankId, int GuildTokens, int SkinId) : GameEvent;

public sealed record GuildRanksEvent(IReadOnlyList<RankInformation> Ranks) : GameEvent;

public sealed record GuildRecruitmentInformation(long LastEditDate, string Text, int MinLevel, IReadOnlyList<int> SelectedCriterion, SocialRecruitmentType RecruitmentType, IReadOnlyList<int> SelectedLanguages, bool AutoLocked, string LastEditPlayerName, int MinSuccess, int SocialId, bool MinSuccessFacultative, bool MinLevelFacultative, string Title, bool TextInError);

public sealed record GuildSocialInformation(SocialEmblem? Emblem, GuildDetailedInformation? DetailedInformation = null);

public sealed record HaapiSessionEvent(string SessionUid) : GameEvent;

public sealed record HavenBagElement(int CellId, int ElementId, int Orientation);

public sealed record HavenBagFurnitureEvent(IReadOnlyList<HavenBagElement> Furniture) : GameEvent;

public sealed record HavenBagPackListEvent(IReadOnlyList<int> PacksId) : GameEvent;

public sealed record HavenBagPermissionsUpdateEvent(int Permissions) : GameEvent;

public sealed record HavenBagRoomPreview(int ThemeId, int RoomId);

public sealed record HavenBagRoomUpdateEvent(IReadOnlyList<HavenBagRoomPreview> Preview, HavenBagRoomAction Action) : GameEvent;

public sealed record HouseAccountEvent(IReadOnlyList<House> Houses) : GameEvent;

public sealed record InfiniteDreamBonus(ObjectEffect? Effect, int Count);

public sealed record InfiniteDreamCharacter(string Name, Gender Gender, long CharacterId, int Breed);

public sealed record InfiniteDreamDoor(string RoomId, long ElementId, InfiniteDreamDoorPosition Position, InfiniteDreamPortalType PortalType);

public sealed record InfiniteDreamMap(IReadOnlyDictionary<string, InfiniteDreamRoom> Rooms, InfiniteDreamStage Stage, IReadOnlyList<string> VisitedRoomIds, IReadOnlyDictionary<string, InfiniteDreamRoomLinks> RoomLinks);

public sealed record InfiniteDreamMonster(int CellId, int MonsterId, InfiniteDreamMonsterKind Kind, IReadOnlyDictionary<int, int> Characteristics);

public sealed record InfiniteDreamReward(int? Rerolls, int? Life, IReadOnlyList<InfiniteDreamBonus> Bonuses, int? BonusLevels, int? DreamPoints, InfiniteDreamRewardRarity Rarity, int? Price, int IconId, int RewardId, bool? Unavailable);

public sealed record InfiniteDreamRoom(int Score, int DreamPoints, InfiniteDreamReward? Reward, InfiniteDreamRoomType RoomType, int Floor, InfiniteDreamRoomDifficulty? Difficulty);

public sealed record InfiniteDreamRoomLinks(IReadOnlyList<string> RoomIds);

public sealed record InfiniteDreamStateEvent(InfiniteDreamCharacter? Dreamer, int Intensity, IReadOnlyList<InfiniteDreamMonster> Monsters, IReadOnlyList<InfiniteDreamDoor> Doors, IReadOnlyList<InfiniteDreamCharacter> Party, IReadOnlyList<InfiniteDreamReward> Rewards, int Rerolls, int LootBonusPercent, int DreamPoints, InfiniteDreamStage Stage, string CurrentRoomId, int BonusLevels, IReadOnlyList<InfiniteDreamBonus> Bonuses, IReadOnlyList<InfiniteDreamMap> Maps, int Life, bool CanReroll, bool RoomCleared, int ScaledLevel, bool Training, int ExperienceBonusPercent) : GameEvent;

public sealed record JobBookSubscription(int JobId, bool Subscribed);

public sealed record JobBookSubscriptionEvent(IReadOnlyList<JobBookSubscription> Subscriptions) : GameEvent;

public sealed record JobCrafterDirectorySettings(int JobId, bool Free, int MinLevel);

public sealed record JobCrafterDirectorySettingsEvent(IReadOnlyList<JobCrafterDirectorySettings> Settings) : GameEvent;

public sealed record JobDescription(int JobId, IReadOnlyList<JobSkillAction> Skills);

public sealed record JobDescriptionEvent(IReadOnlyList<JobDescription> Jobs) : GameEvent;

public sealed record JobExperience(int JobId, long JobXpNextLevelFloor, int JobLevel, long JobXpLevelFloor, long JobXp);

public sealed record JobExperiencesUpdateEvent(IReadOnlyList<JobExperience> Experiences) : GameEvent;

public sealed record JobSkillAction(int SkillId, JobSkillActionCase ActionCase);

[JsonDerivedType(typeof(JobSkillActionCaseNone), "None")]
[JsonDerivedType(typeof(JobSkillActionCaseTimed), "Timed")]
[JsonDerivedType(typeof(JobSkillActionCaseCraft), "Craft")]
public abstract record JobSkillActionCase;
public sealed record JobSkillActionCaseNone() : JobSkillActionCase;
public sealed record JobSkillActionCaseTimed(JobSkillActionTimed Value) : JobSkillActionCase;
public sealed record JobSkillActionCaseCraft(JobSkillActionCraft Value) : JobSkillActionCase;

public sealed record JobSkillActionCollect(int Max, int Min);

public sealed record JobSkillActionCraft(int Probability);

public sealed record JobSkillActionTimed(JobSkillActionCollect? Collect, int Time);

// Wire units are 100 ms per HP, not HP per second.
public sealed record LifePointsRegenBeginEvent(int RegenRate) : GameEvent;

public sealed record MapFightCountEvent(int FightCount) : GameEvent;

public sealed record ShowChallengeEvent(FightCommonInformation FightInformation) : GameEvent;

public sealed record RemoveChallengeEvent(int FightId) : GameEvent;

public sealed record FightTeamRemoveMemberEvent(int FightId, Team Team, long CharacterId) : GameEvent;

public sealed record MapNpcQuest(IReadOnlyList<NpcWithQuest> NpcsWithQuests, long MapId);

public sealed record NotificationsEvent(IReadOnlyList<int> Flags) : GameEvent;

public sealed record NpcWithQuest(IReadOnlyList<int> QuestsToStart, IReadOnlyList<int> QuestsToValidate, int NpcId);

public sealed record NpcsMapQuestStatusUpdateEvent(IReadOnlyList<MapNpcQuest> MapInformation) : GameEvent;

public sealed record OrnamentSelectedEvent() : GameEvent;

public sealed record Outfit(ColorPalette? Colors, bool HarnessColorsEnabled, string LastModified, int BodyId, bool Favorite, string Uuid, int IdleId, int? AuraEmoteId, int? TitleId, int HeadId, EntityLook? EntityLook, string Name, IReadOnlyList<ObjectSlot> HiddenSlots, int PictogramId, int? OrnamentId, IReadOnlyDictionary<int, SkinOutfit> Objects);

public sealed record OutfitAuraChangedEvent(int? AuraEmoteId) : GameEvent;

public sealed record OutfitLookUpdatedEvent(string OutfitId, EntityLook? Look) : GameEvent;

public sealed record OutfitsLoadedEvent(IReadOnlyList<Outfit> Outfits, Outfit? Current) : GameEvent;

public enum OutfitDraftTarget { ExistingOutfit, Draft }
public sealed record OutfitDraftRequest(OutfitDraftTarget Target) : GameRequest;
public sealed record OutfitDraftResponse(Outfit? Outfit) : GameEvent;
public sealed record OutfitCreateEmptyRequest(int HeadId, int PictogramId, string Name, ColorPalette? Colors) : GameRequest;
public sealed record OutfitDuplicateRequest(string OutfitUuid, string Name, int PictogramId) : GameRequest;
#if JONDO_MODERN_PROTOCOL
public sealed record OutfitCreationResponse(bool Success, Outfit? OutfitCreated) : GameResponse;
#else
public sealed record OutfitCreationResponse(bool Success, Outfit? OutfitCreated, string OutfitUuid) : GameResponse;
#endif
public sealed record OutfitSaveRequest(string Name = "", OutfitDraftTarget Target = OutfitDraftTarget.ExistingOutfit) : GameRequest;
public sealed record OutfitSaveResponse(bool Success) : GameResponse;
public sealed record OutfitUpdateRequest(string OutfitUuid, string Name, int PictogramId, bool Favorite) : GameRequest;
public sealed record OutfitUpdateResponse(bool Success) : GameResponse;
public sealed record OutfitRemoveRequest(string OutfitUuid) : GameRequest;
public sealed record OutfitRemoveResponse(bool Success) : GameResponse;
public sealed record OutfitRefreshLookRequest() : GameRequest;
public sealed record OutfitEquipRequest(string OutfitUuid) : GameRequest;
public enum OutfitEquipError { Cooldown, Unknown1, InvalidState, Unknown3, Unknown4 }
public sealed record OutfitEquipResponse(bool Success, Outfit? Outfit, OutfitEquipError? Error = null) : GameResponse;
public sealed record OutfitEquipFaceRequest(int HeadId) : GameRequest;
public sealed record OutfitEquipFaceResponse(bool Success) : GameResponse;
public sealed record OutfitEquipBodyRequest(int BodyId) : GameRequest;
public sealed record OutfitEquipBodyResponse(bool Success) : GameResponse;
public sealed record OutfitEquipColorsRequest(ColorPalette? Colors) : GameRequest;
public sealed record OutfitEquipColorsResponse(bool Success) : GameResponse;
public sealed record OutfitEquipAuraRequest(int? EmoteId) : GameRequest;
public sealed record OutfitEquipAuraResponse(bool Success) : GameResponse;
public sealed record OutfitEquipIdleRequest(int IdleId) : GameRequest;
public sealed record OutfitEquipIdleResponse(bool Success) : GameResponse;
public sealed record OutfitEquipTitleRequest(int? TitleId) : GameRequest;
public sealed record OutfitEquipTitleResponse(bool Success) : GameResponse;
public sealed record OutfitEquipOrnamentRequest(int? OrnamentId) : GameRequest;
public sealed record OutfitEquipOrnamentResponse(bool Success) : GameResponse;
public sealed record OutfitEquipObjectRequest(ObjectSlot Slot, int? Gid, int? SkinId) : GameRequest;
public sealed record OutfitEquipObjectResponse(bool Success) : GameResponse;
public sealed record OutfitEquipObjectBestSlotRequest(int Gid, int? SkinId) : GameRequest;
public sealed record OutfitEquipObjectBestSlotResponse(bool Success, ObjectSlot? Slot) : GameResponse;
public sealed record OutfitInvisibilityActivationRequest(ObjectSlot Slot, bool Hidden) : GameRequest;
public sealed record OutfitInvisibilityActivationResponse(bool Success) : GameResponse;

public enum CosmeticInventoryAddResult { Error, Duplicate, Success }
public enum CosmeticCollectionKind { Cosmetic, Head, Body, Idle }
#if JONDO_PROTOCOL_DECEMBER
public sealed record CosmeticInventoryAddObjectsRequest(IReadOnlyList<int> Uids) : GameRequest;
#else
public sealed record CosmeticInventoryAddObjectsRequest(IReadOnlyList<int> Uids, CosmeticCollectionKind CollectionKind = CosmeticCollectionKind.Cosmetic) : GameRequest;
#endif
public sealed record CosmeticInventoryAddObjectsResponse(IReadOnlyDictionary<int, CosmeticInventoryAddResult> ResultByUid) : GameEvent;
public sealed record CosmeticInventoryAddedEvent(IReadOnlyList<int> AddedIds, ObjectItem? Object, CosmeticCollectionKind CollectionKind) : GameEvent;
public sealed record CosmeticInventoryPopObjectsRequest(IReadOnlyList<int> Gids, CosmeticCollectionKind CollectionKind = CosmeticCollectionKind.Cosmetic) : GameRequest;
public sealed record CosmeticRemoval(IReadOnlyList<int> RemovedIds);
public sealed record CosmeticInventoryPopObjectsResponse(IReadOnlyDictionary<int, CosmeticRemoval> RemovedByGid, CosmeticCollectionKind CollectionKind = CosmeticCollectionKind.Cosmetic) : GameEvent;

public enum ClientUIType { Undefined, TeleportGuildHouse, TeleportGuildPaddock, ObjectMimicry, LegendaryTreasureQuest, TeleportHouse }
public sealed record ClientUIOpenedEvent(ClientUIType Type, int? ObjectUid) : GameEvent;
public enum MimicryResult { Error, PlayerBusy, HostNotMimickable, HostWrapped, Duplicate, Success }
public sealed record MimicryRequest(int SymbiontUid, int HostUid) : GameRequest;
public sealed record MimicryResponse(MimicryResult Result) : GameEvent;

public sealed record PresetCharacteristicsDetails(int FromInitialBonus, int FromAllocated, int FromBonus, int FromBase, int? Limit, int FromEquipment);

public sealed record PresetCharacteristicsInfo(IReadOnlyDictionary<int, PresetCharacteristicsDetails> CharacteristicDetailsById);

public sealed record PresetEquipment(int Gid, int? Uid, IReadOnlyList<ObjectEffect> Effects);

public sealed record PresetListEvent(IReadOnlyDictionary<string, CharacterPresetInfo> CharacterPresetInfoById, IReadOnlyDictionary<string, ForgettableSpellPresetInfo> ForgettableSpellPresetInfoById) : GameEvent;

public sealed record CharacterPresetCurrentStateRequest : GameRequest;
public sealed record CharacterPresetCurrentStateResponse(CharacterPresetInfo? Preset) : GameResponse;
public sealed record CharacterPresetCreateRequest(PresetOrigin? Origin, int SymbolId, string Name) : GameRequest;
public sealed record PresetOrigin(PresetOriginCase OriginCase);
[JsonDerivedType(typeof(PresetOriginCaseNone), "None")]
[JsonDerivedType(typeof(PresetOriginCaseClone), "Clone")]
[JsonDerivedType(typeof(PresetOriginCaseEmpty), "Empty")]
[JsonDerivedType(typeof(PresetOriginCasePlayer), "Player")]
public abstract record PresetOriginCase;
public sealed record PresetOriginCaseNone : PresetOriginCase;
public sealed record PresetOriginCaseClone(PresetClone Value) : PresetOriginCase;
public sealed record PresetOriginCaseEmpty(EmptyPreset Value) : PresetOriginCase;
public sealed record PresetOriginCasePlayer(PlayerCopy Value) : PresetOriginCase;
public sealed record PresetClone(string PresetUuidToClone);
public sealed record EmptyPreset;
public sealed record PlayerCopy;

public sealed record CharacterPresetCreateResponse(CharacterPresetCreateResult ResultCase) : GameResponse;
[JsonDerivedType(typeof(CharacterPresetCreateResultNone), "None")]
[JsonDerivedType(typeof(CharacterPresetCreateResultSuccess), "Success")]
[JsonDerivedType(typeof(CharacterPresetCreateResultError), "Error")]
public abstract record CharacterPresetCreateResult;
public sealed record CharacterPresetCreateResultNone : CharacterPresetCreateResult;
public sealed record CharacterPresetCreateResultSuccess(CharacterPresetCreateSuccess Value) : CharacterPresetCreateResult;
public sealed record CharacterPresetCreateResultError(CharacterPresetCreateError Value) : CharacterPresetCreateResult;
public enum CharacterPresetCreateError { MaxQuantity, InvalidNameSize, PresetNotFound, Unknown }
public sealed record CharacterPresetCreateSuccess(CharacterPresetInfo? PresetInfo);

public enum PresetType { Character, ForgettableSpell }
public enum PresetRenameResult { Success, PresetNotFound, ErrorNameSize, UnknownError, FeatureDisabled }
public sealed record PresetRenameRequest(string PresetUuid, string Name, PresetType PresetType = PresetType.Character) : GameRequest;
public sealed record PresetRenameResponse(PresetRenameResult Result = PresetRenameResult.Success) : GameResponse;
public sealed record PresetSymbolUpdateRequest(string PresetUuid, int SymbolId, PresetType PresetType = PresetType.Character) : GameRequest;
public sealed record PresetSymbolUpdateResponse(bool IsSuccess) : GameResponse;
public enum PresetSpellUpdateTarget { Character, ForgettableBase, ForgettableSpell }
public sealed record PresetSpellUpdateRequest(SpellPreset? SpellPreset, string PresetUuid, PresetSpellUpdateTarget Target = PresetSpellUpdateTarget.Character) : GameRequest;
public sealed record PresetSpellUpdateResponse(bool IsSuccess) : GameResponse;
public sealed record PresetStatUpdateRequest(string PresetUuid, IReadOnlyDictionary<int, int> StatById) : GameRequest;
public sealed record PresetStatUpdateResponse(PresetCharacteristicsInfo? CharacteristicsInfo, bool IsSuccess) : GameResponse;
public sealed record PresetEquipmentUpdateRequest(string CharacterPresetUuid, PresetEquipmentAction ActionCase) : GameRequest;
[JsonDerivedType(typeof(PresetEquipmentActionNone), "None")]
[JsonDerivedType(typeof(PresetEquipmentActionSetItem), "SetItem")]
[JsonDerivedType(typeof(PresetEquipmentActionRemoveItem), "RemoveItem")]
public abstract record PresetEquipmentAction;
public sealed record PresetEquipmentActionNone : PresetEquipmentAction;
public sealed record PresetEquipmentActionSetItem(PresetSetItem Value) : PresetEquipmentAction;
public sealed record PresetSetItem(int Position, int ItemUid);
public sealed record PresetEquipmentActionRemoveItem(PresetRemoveItem Value) : PresetEquipmentAction;
public sealed record PresetRemoveItem(int Position);
public sealed record PresetEquipmentUpdateResponse(PresetEquipmentRefresh? EquipmentRefresh, bool IsSuccess) : GameResponse;
public sealed record PresetEquipmentRefresh(PresetCharacteristicsInfo? CharacteristicsInfo, PresetLook? PresetLook);
public sealed record PresetSaveRequest(string Uuid, PresetType Type = PresetType.Character) : GameRequest;
public sealed record PresetSaveResponse(bool IsSuccess) : GameResponse;
public sealed record CharacterPresetResetRequest(string Uuid) : GameRequest;
public sealed record CharacterPresetResetResponse(CharacterPresetInfo? PresetInfo, bool IsSuccess) : GameResponse;
public sealed record CharacterPresetSetResponse(bool IsSuccess, CharacterPresetInfo? PresetInfo) : GameResponse;
public sealed record CharacterPresetInfoRequest(string PresetUuid) : GameRequest;
public sealed record CharacterPresetInfoResponse(bool IsSuccess, CharacterPresetInfo? Info) : GameResponse;
public sealed record PresetDeleteRequest(string PresetUuid, PresetType PresetType = PresetType.Character) : GameRequest;
public sealed record PresetDeleteResponse(bool IsSuccess) : GameResponse;
public sealed record PresetOutfitUpdateRequest(string OutfitUuid, string PresetUuid) : GameRequest;
public sealed record PresetOutfitUpdateResponse(bool IsSuccess, PresetLook? UpdatedLook) : GameResponse;
public sealed record PresetUseRequest(string PresetUuid, PresetType PresetType = PresetType.Character) : GameRequest;
public sealed record PresetUseResponse(PresetUseResult ResultCase) : GameResponse;
[JsonDerivedType(typeof(PresetUseResultNone), "None")]
[JsonDerivedType(typeof(PresetUseResultCode), "ResultEnum")]
[JsonDerivedType(typeof(PresetUseResultMissingEquipments), "MissingEquipments")]
public abstract record PresetUseResult;
public sealed record PresetUseResultNone : PresetUseResult;
public sealed record PresetUseResultCode(PresetUseResultEnum Value) : PresetUseResult;
public sealed record PresetUseResultMissingEquipments(PresetMissingEquipments Value) : PresetUseResult;
public sealed record PresetMissingEquipments(IReadOnlyList<int> MissingItemGids);
public enum PresetUseResultEnum { Ok, ErrorCooldown, ErrorBadPresetUuid, ErrorInvalidState, ErrorUnknown, ErrorInvalidData, MissingSpells }

public sealed record PresetLook(EntityLook? LookWithoutOutfit, EntityLook? LookWithOutfit);

public sealed record PrismListEvent(IReadOnlyList<PrismLocalizedInformation> Prisms) : GameEvent;

public sealed record PrismLocalizedInformation(long MapId, MapCoordinates? MapCoordinates, int SubAreaId, PrismInformation? Prism);

public sealed record ReloginRequest() : GameRequest;

public sealed record ReloginTokenEvent(string Token, bool ValidToken) : GameEvent;

public sealed record QuestActive(QuestActiveDetails? Details, int QuestId);

public sealed record QuestStartedEvent(int QuestId) : GameEvent;
public sealed record QuestStepInformationRequest(int QuestId) : GameRequest;
public sealed record QuestStepInformationEvent(QuestActive Information) : GameEvent;
public sealed record QuestStepValidatedEvent(int QuestId, int StepId) : GameEvent;
public sealed record QuestValidatedEvent(int QuestId) : GameEvent;
public sealed record GuideModQuitRequest() : GameRequest;

public sealed record NpcGenericActionRequest(int NpcActionId, long NpcMapId, int NpcId) : GameRequest;
public sealed record NpcDialogReplyRequest(int ReplyId) : GameRequest;
public enum NpcDialogPortalType { Unsupported, Enutrosor, Srambad, Xelorium, Ecaflipus }
public sealed record NpcDialogCreationEvent(long MapId, int NpcId, NpcDialogPortalType? PortalType = null) : GameEvent;
public sealed record ActionInformation(int Id, IReadOnlyList<int> Parameters);
public sealed record VisibleReply(int ReplyId, IReadOnlyList<ActionInformation> Actions);
public sealed record NpcDialogQuestionEvent(int MessageId, IReadOnlyList<VisibleReply> VisibleReplies, IReadOnlyList<string> DialogParams) : GameEvent;
public sealed record DialogLeaveEvent(DialogType DialogType) : GameEvent;

public sealed record FriendListRequest() : GameRequest;
public sealed record AcquaintanceListRequest() : GameRequest;
public sealed record AnomalySubareaInformation(int RewardRate, int SubareaId, bool HasAnomaly, long AnomalyClosingTime);
public sealed record AnomalySubareaInformationEvent(IReadOnlyList<AnomalySubareaInformation> Subareas) : GameEvent;

public sealed record QuestActiveDetails(IReadOnlyList<QuestObjective> Objectives, int StepId);

public sealed record QuestFinished(int QuestId);

public sealed record QuestObjective(IReadOnlyList<string> DialogParams, int ObjectiveId, QuestObjectiveCompletion? Completion, bool ObjectivePending);

public sealed record QuestObjectiveCompletion(long MaxCompletion, long CurrentCompletion);

public sealed record QuestObjectiveUpdatedEvent(int ObjectiveId, QuestObjectiveCompletion? Completion, int QuestId) : GameEvent;

public sealed record QuestsEvent(IReadOnlyList<QuestActive> ActiveQuests, IReadOnlyList<QuestFinished> FinishedQuests, IReadOnlyList<int> ReinitializedDoneQuestsId) : GameEvent;

public sealed record QuestsFollowedEvent(IReadOnlyList<QuestActive> Quests) : GameEvent;

public sealed record RaidGoalCompleted();

public sealed record RaidGoalProgress(int Value);

public sealed record RaidGoalState(RaidGoalStateCase State);

[JsonDerivedType(typeof(RaidGoalStateCaseNone), "None")]
[JsonDerivedType(typeof(RaidGoalStateCaseCompleted), "Completed")]
[JsonDerivedType(typeof(RaidGoalStateCaseInProgress), "InProgress")]
public abstract record RaidGoalStateCase;
public sealed record RaidGoalStateCaseNone() : RaidGoalStateCase;
public sealed record RaidGoalStateCaseCompleted(RaidGoalCompleted Value) : RaidGoalStateCase;
public sealed record RaidGoalStateCaseInProgress(RaidGoalProgress Value) : RaidGoalStateCase;

public sealed record RaidLadderReward(int RaidId);

public sealed record RaidLadderRewardsObtainedEvent(IReadOnlyList<RaidLadderReward> Rewards) : GameEvent;

public sealed record RaidParticipantStatusUpdatedEvent(string RaidUuid, string ParticipantKey, CharacterStatus? Status) : GameEvent;

public sealed record RaidPendingRewardEvent(IReadOnlyList<int> RewardStepIds) : GameEvent;

public sealed record RaidPlayerInformation(int Level, Gender Gender, long CharacterId, int Breed, string ParticipantKey, CharacterStatus? Status, string Name);

public sealed record RankInformationOrderAndGfx(int GfxId, int Order);

public sealed record RankInformationPrivateInformation(bool Modifiable, IReadOnlyList<int> Rights);

public sealed record RunningRaid(IReadOnlyDictionary<string, RunningRaidParticipant> Participants, int RaidId, string EndDate, string CaptainKey, RunningRaidState? State);

public sealed record RunningRaidJoinedEvent(RunningRaid? Raid, string RaidUuid) : GameEvent;

public sealed record RunningRaidParticipant(int? Group, int? Health, RaidPlayerInformation? Player, RunningRaidParticipantState State);

public sealed record RunningRaidParticipantStateUpdatedEvent(string ParticipantKey, string RaidUuid, RunningRaidParticipantState State) : GameEvent;

public sealed record RunningRaidState(int Score, IReadOnlyDictionary<int, RaidGoalState> Goals, int? Health, IReadOnlyDictionary<int, int> Variables);

public sealed record SalesHistoryEntry(long Kamas, string Date, SalesHistoryStatus Status, ItemMinimalInformation? Item, int AuctionHouseId);

public sealed record SalesHistoryEvent(IReadOnlyList<SalesHistoryEntry> Entries) : GameEvent;

public sealed record ServerExperienceModifierEvent(int ExperiencePercentage, int SecondaryPercentage, int ExperienceLimitPercentage) : GameEvent;

public sealed record SetUpdateEvent(IReadOnlyList<ObjectEffect> Effects, int SetId, IReadOnlyList<int> ObjectsUid) : GameEvent;

public sealed record SkinOutfit(int? Skin, int Gid);

public sealed record SocialApplicationInformation(long CreationDate, string Content, SocialApplicationPlayerInformation? PlayerInformation);

public sealed record SocialApplicationPlayerInformation(int BreedId, Gender Gender, long AccountId, string Name, string AccountTag, long CharacterId, string AccountNickname, CharacterStatus? Status, int Level);

public sealed record SocialEmblem(int SymbolShapeId, int BackgroundShapeId, int BackgroundColor, int SymbolColor);

public sealed record SocialNoticeInformation(string Content, long LastModifiedTimestampSeconds, string AuthorName, long MemberId);

public sealed record SpellPositions(IReadOnlyList<int> Positions);

public sealed record SpellPreset(IReadOnlyDictionary<int, SpellPositions> SpellPositionsById);

public sealed record SpouseStatusEvent(bool HasSpouse) : GameEvent;
public sealed record SpouseInformationRequest() : GameRequest;
public sealed record SpouseJoinRequest() : GameRequest;
public sealed record SpouseFollowRequest(bool Enabled) : GameRequest;
public sealed record CompassResetEvent(CompassType Type, CompassType SecondaryType = CompassType.Simple) : GameEvent;
public sealed record SpouseOnlineInformation(int SubAreaId, bool Following, int PvpGrade, long MapId, bool InFight);
public sealed record SpouseInformationEvent(Alignment Alignment, SpouseOnlineInformation? Online, string Name,
    EntityLook Look, int BreedId, Gender Gender, long CharacterId, AllianceInformation? Alliance, int Level,
    long AccountId, GuildInformation? Guild) : GameEvent;

public sealed record StagingEvent(int Progression, int Intensity, int StagingId) : GameEvent;

public sealed record StorageKamasUpdateEvent(long Kamas) : GameEvent;

public sealed record SurrenderStateEvent(bool HasSurrenderPopup, bool CanLeave) : GameEvent;

public sealed record TagInformation(TagObjectData? TagObjectData, TagStorageData? TagStorageData);

/// <summary>One item of the bag and the sorting box it goes into or comes out of.</summary>
public sealed record TagObject(int ObjectUid, string TagStorageUuid);

public sealed record TagObjectData(IReadOnlyList<int> TagObjectUuids);

public sealed record TagObjectsAddRequest(IReadOnlyList<TagObject> TagObjects) : GameRequest;

/// <summary>The items that went into the box; none is a refusal.</summary>
public sealed record TagObjectsAddResponse(IReadOnlyList<int> ObjectUids) : GameResponse;

public sealed record TagObjectsRemoveRequest(IReadOnlyList<TagObject> TagObjects) : GameRequest;

/// <summary>The items that came out of the box; none is a refusal.</summary>
public sealed record TagObjectsRemoveResponse(IReadOnlyList<int> ObjectUids) : GameResponse;

public sealed record TagStorageCreateRequest(string Name, int Picto) : GameRequest;

/// <summary>The new box; an empty uuid is a refusal, as in the two answers below.</summary>
public sealed record TagStorageCreateResponse(string TagStorageUuid) : GameResponse;

public sealed record TagStorageData(string TagStorageUuid, string Name, int Picto);

public sealed record TagStorageDeleteRequest(string TagStorageUuid) : GameRequest;

public sealed record TagStorageDeleteResponse(string TagStorageUuid) : GameResponse;

public sealed record TagStorageUpdateRequest(TagStorageData? TagStorageData) : GameRequest;

public sealed record TagStorageUpdateResponse(string TagStorageUuid) : GameResponse;

public sealed record TagStoragesRefreshEvent(IReadOnlyList<TagInformation> TagInformation) : GameEvent;

public sealed record TaxCollectorMovement(long PlayerId, int LastNameId, MapExtendedCoordinates? MapCoordinates, int FirstNameId, string PlayerName, TaxCollectorMovementType MovementType);

public sealed record TaxCollectorMovementsOfflineEvent(IReadOnlyList<TaxCollectorMovement> Movements) : GameEvent;

public sealed record TitleSelectedEvent() : GameEvent;

public enum TinselSelectError { Undefined, Invalid, Already }
public sealed record TitleSelectionErrorEvent(TinselSelectError Reason) : GameEvent;
public sealed record OrnamentSelectErrorEvent(TinselSelectError Reason) : GameEvent;

public sealed record TitlesAndOrnamentsEvent(IReadOnlyList<int> Titles, IReadOnlyList<int> Ornaments) : GameEvent;

public sealed record TreasureHuntEvent(int CurrentCheckPoint, TreasureHuntPortalInformation? PortalInformation, int TotalCheckPoint, IReadOnlyList<TreasureHuntFlag> Flags, int AvailableRetryCount, long StartMapId, int TotalStepCount, TreasureHuntType QuestType, IReadOnlyList<TreasureHuntStep> KnownSteps) : GameEvent;

public sealed record TreasureHuntFlag(TreasureHuntFlagState State, long MapId);

public sealed record TreasureHuntPortalInformation(TreasureHuntPortalType PortalType);

public sealed record TreasureHuntStep(TreasureHuntStepCase Step);

[JsonDerivedType(typeof(TreasureHuntStepCaseNone), "None")]
[JsonDerivedType(typeof(TreasureHuntStepCaseFollowDirectionToPoi), "FollowDirectionToPoi")]
[JsonDerivedType(typeof(TreasureHuntStepCaseFollowDirectionToHint), "FollowDirectionToHint")]
[JsonDerivedType(typeof(TreasureHuntStepCaseFollowDirection), "FollowDirection")]
public abstract record TreasureHuntStepCase;
public sealed record TreasureHuntStepCaseNone() : TreasureHuntStepCase;
public sealed record TreasureHuntStepCaseFollowDirectionToPoi(TreasureHuntStepFollowDirectionToPoi Value) : TreasureHuntStepCase;
public sealed record TreasureHuntStepCaseFollowDirectionToHint(TreasureHuntStepFollowDirectionToHint Value) : TreasureHuntStepCase;
public sealed record TreasureHuntStepCaseFollowDirection(TreasureHuntStepFollowDirection Value) : TreasureHuntStepCase;

public sealed record TreasureHuntStepFollowDirection(int MapCount, Direction Direction);

public sealed record TreasureHuntStepFollowDirectionToHint(int HintId, Direction Direction);

public sealed record TreasureHuntStepFollowDirectionToPoi(int PoiLabelId, Direction Direction);

public sealed record ZaapKnownListEvent(IReadOnlyList<long> Destinations) : GameEvent;

public enum ArenaType { OneVsOne, TwoVsTwo, ThreeVsThree, Event }

public enum BonusType { Unknown0, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5, Unknown6, Unknown7, Unknown8, Unknown9, Unknown10, Unknown11, Unknown12, Unknown13, Unknown14, Unknown15, Unknown16, Unknown17, Unknown18, Unknown19, Unknown20, Unknown21, Unknown22, Unknown23, Unknown24, Unknown25, Unknown26, Unknown27, Unknown28, Unknown29, Unknown30, Unknown31, Unknown32, Unknown33, Unknown34, Unknown35, Unknown36 }

public enum ChallengeMod { Choice, Random }

public enum ChallengeState { Completed, Failed, InProgress }

public enum HavenBagRoomAction { HavenBagRoomDispatch, HavenBagRoomUpdate }

public enum InfiniteDreamDoorPosition { First, Second, Third }

public enum InfiniteDreamMonsterKind { Normal, Boss, MiniBoss }

public enum InfiniteDreamPortalType { None, Fountain, Favor, Fight, HardFight, Boss, Exit }

public enum InfiniteDreamRewardRarity { Common, Rare, Epic, Legendary }

public enum InfiniteDreamRoomDifficulty { Normal, Hard }

public enum InfiniteDreamRoomType { Start, Fight, Favor, Fountain, Boss }

public enum InfiniteDreamStage { Stage1, Stage2, Stage3, Stage4, Stage5 }

public enum ObjectSlot { Amulet, RingLeft, RingRight, Belt, Boots, Petmount, Dragoturkey, Rhineetle, Seemyool, Cape, Hat, Pet, Shield, Bow, Wand, Staff, Dagger, Scythe, Axe, Lance, Hammer, Shovel, Sword, Disguise, Wings, Shoulders }

public enum RunningRaidParticipantState { Left, Offline, Fighting, Present }

public enum SalesHistoryStatus { Sold, Unsold }

public enum SocialRecruitmentType { Blocked, Automatic, Manual }

public enum TaxCollectorMovementType { TaxCollectorUnknownAction, TaxCollectorHired, TaxCollectorHarvested, TaxCollectorDefeated, TaxCollectorDestroyed }

public enum TreasureHuntFlagState { Unknown, Ok, Wrong }

public enum TreasureHuntPortalType { Unknown, Enutrosor, Srambad, Xelorium, Ecaflipus }

public enum TreasureHuntType { Classic, Portal, Legendary }

public sealed record UpdateLifePointsEvent() : GameEvent;

public sealed record CharacterLifeStatusEvent(CharacterLifeStatus State, long PhoenixMapId) : GameEvent;

#if !JONDO_MODERN_PROTOCOL
/// <summary>The character died for good: the client opens its «Vous êtes mort !» window.</summary>
public sealed record GameOverEvent() : GameEvent;
#endif

public enum CharacterLifeStatus { AliveAndKicking, Tombstone, Phantom }

public sealed record ContextRefreshEntityLookEvent(EntityLook? Look, long EntityId) : GameEvent;

public sealed record InfiniteDreamClearEvent() : GameEvent;

public sealed record KothUpdateEvent(IReadOnlyList<KothAllianceInformation> Alliances, long NextTickTimeMs, string StartingAvaTimestamp) : GameEvent;

public sealed record KothAllianceInformation(AllianceInformation? Alliance, IReadOnlyList<KothAllianceRoleNumber> KothRoles, int DominationScore, IReadOnlyList<KothScore> Scores, long MemberCount);

public sealed record KothAllianceRoleNumber(long MemberCount, int KothRole);

public sealed record KothScore(int CumulativePoints, KothScoreType ScoreType);

public enum KothScoreType { Fight, Domination, Prism }

public sealed record MapPlayerAttackableStatus(int KothRole, AttackableStatus Status, long CharacterId);

public sealed record PartyMemberInFightEvent(long MemberId, int TimeBeforeFightStart, string MemberName, int FightId, PartyMemberInFightCause Reason, MapExtendedCoordinates? StandardFightMap) : GameEvent;

public enum PartyMemberInFightCause { Unknown, MonsterAttack, PlayerAttack, MemberAttackedPlayers, MemberChallenge }

public sealed record PlayersMapAttackableStatusUpdateEvent(IReadOnlyList<MapPlayerAttackableStatus> PvpPlayers) : GameEvent;

public sealed record PrismAddOrUpdateEvent(PrismLocalizedInformation? PrismLocalizedInformation) : GameEvent;

public sealed record SelfAttackableStatusUpdateEvent(long ProbationEndMs, int KothRole, AttackableStatus Status) : GameEvent;

public sealed record SubareaRewardRateEvent(int SubareaRate) : GameEvent;

public sealed record TaxCollectorInformation(long CallerId, IReadOnlyList<TaxCollectorComplementaryInformation> ComplementaryInformation, MapCoordinates? Coordinates, int FirstNameId, IReadOnlyList<ObjectItemInventory> Equipments, string CallerName, IReadOnlyList<TaxCollectorOrderedSpell> Spells, long HiredDate, TaxCollectorState State, int LastNameId, int SubAreaId, string Uid, EntityLook? EntityLook, AllianceInformation? Alliance, long MapId, IReadOnlyList<CharacterCharacteristic> CharacterCharacteristics);

public sealed record TaxCollectorComplementaryInformation(TaxCollectorComplementaryInformationCase ComplementaryInformationCase);

[JsonDerivedType(typeof(TaxCollectorComplementaryInformationCaseNone), "None")]
[JsonDerivedType(typeof(TaxCollectorComplementaryInformationCaseLootInformation), "LootInformation")]
public abstract record TaxCollectorComplementaryInformationCase;
public sealed record TaxCollectorComplementaryInformationCaseNone() : TaxCollectorComplementaryInformationCase;
public sealed record TaxCollectorComplementaryInformationCaseLootInformation(TaxCollectorLootInformation Value) : TaxCollectorComplementaryInformationCase;

public sealed record TaxCollectorLootInformation(int Pods, long ItemsKamasValue);

public sealed record TaxCollectorOrderedSpell(int SpellLevelId, int SlotId);

public enum TaxCollectorState { StateCollecting, StateWaitingForHelp, StateFighting }

// Reviewed against the native 3.6.10.11 and 3.8.2.5 consumers. Unresolved
// result codes and secondary bulletin data stay available in the raw payload.
public sealed record EquipmentViewContentEvent(IReadOnlyList<ObjectItemInventory> Objects, long Kamas) : GameEvent;
public sealed record InventoryObjectsModifiedEvent(IReadOnlyList<ObjectItemInventory> Objects) : GameEvent;
public sealed record ContactRemovedEvent(bool Success, AccountTag? Contact) : GameEvent;
public sealed record GuildBulletinEvent(SocialNoticeInformation? BulletinInfo) : GameEvent;
public sealed record GuildContributionResultEvent(long Kamas, int ContributionLeft) : GameEvent;
public sealed record GuildBulletinSetRequest(string Content) : GameRequest;
