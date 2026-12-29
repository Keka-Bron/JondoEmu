using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public enum PlayerCardTab { General, Equipment, Ranking }

public sealed record PlayerCardVisibilityRequest(IReadOnlyList<PlayerCardTab> Tabs) : GameRequest;
public sealed record PlayerCardVisibilityEvent(PlayerCardVisibilityCase ResultCase) : GameEvent;
public sealed record PlayerCardVisibilitySuccess(IReadOnlyList<PlayerCardTab> Tabs);

[JsonDerivedType(typeof(PlayerCardVisibilityCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardVisibilityCaseSuccess), "Success")]
public abstract record PlayerCardVisibilityCase;
public sealed record PlayerCardVisibilityCaseNone() : PlayerCardVisibilityCase;
public sealed record PlayerCardVisibilityCaseSuccess(PlayerCardVisibilitySuccess Value) : PlayerCardVisibilityCase;
public enum PlayerCardErrorReason { Unknown0, Unknown1, Unknown2 }
public enum PlayerCardTabErrorReason { Unknown0, Unknown1, Unknown2 }
public enum PlayerCardBackgroundErrorReason
{
    Unknown0, Unknown1, Unknown2,
#if JONDO_MODERN_PROTOCOL
    Unknown3,
#endif
}

public sealed record PlayerCardRequest(long CharacterId) : GameRequest;
public sealed record PlayerCardResponse(PlayerCardResponseCase ResultCase) : GameResponse;
public sealed record PlayerCardError(PlayerCardErrorReason Reason);
public sealed record PlayerCardSuccess(IReadOnlyList<PlayerCardTab> AvailableTabs, string LastUpdated,
    CharacterCardInformation? Character);
public sealed record CharacterCardInformation(int? OrnamentId, int BreedId, int? TitleId, bool IsOnline,
    int Level, EntityLook? Look, int BackgroundId, Gender Gender, string Name, int? AuraId, EntityLook? LookWithOutfit,
    CharacterStatus? Status = null);

[JsonDerivedType(typeof(PlayerCardResponseCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardResponseCaseError), "Error")]
[JsonDerivedType(typeof(PlayerCardResponseCaseSuccess), "Success")]
public abstract record PlayerCardResponseCase;
public sealed record PlayerCardResponseCaseNone() : PlayerCardResponseCase;
public sealed record PlayerCardResponseCaseError(PlayerCardError Value) : PlayerCardResponseCase;
public sealed record PlayerCardResponseCaseSuccess(PlayerCardSuccess Value) : PlayerCardResponseCase;

public sealed record PlayerCardTabRequest(PlayerCardTab Tab, long CharacterId) : GameRequest;
public sealed record PlayerCardTabResponse(PlayerCardTabResponseCase ResultCase) : GameResponse;
public sealed record PlayerCardTabError(PlayerCardTabErrorReason Reason);
public sealed record PlayerCardTabSuccess(PlayerCardTabSuccessCase TabCase);

[JsonDerivedType(typeof(PlayerCardTabResponseCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardTabResponseCaseError), "Error")]
[JsonDerivedType(typeof(PlayerCardTabResponseCaseSuccess), "Success")]
public abstract record PlayerCardTabResponseCase;
public sealed record PlayerCardTabResponseCaseNone() : PlayerCardTabResponseCase;
public sealed record PlayerCardTabResponseCaseError(PlayerCardTabError Value) : PlayerCardTabResponseCase;
public sealed record PlayerCardTabResponseCaseSuccess(PlayerCardTabSuccess Value) : PlayerCardTabResponseCase;

[JsonDerivedType(typeof(PlayerCardTabSuccessCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardTabSuccessCaseGeneral), "General")]
[JsonDerivedType(typeof(PlayerCardTabSuccessCaseEquipment), "Equipment")]
[JsonDerivedType(typeof(PlayerCardTabSuccessCaseRanking), "Ranking")]
public abstract record PlayerCardTabSuccessCase;
public sealed record PlayerCardTabSuccessCaseNone() : PlayerCardTabSuccessCase;
public sealed record PlayerCardTabSuccessCaseGeneral(PlayerCardGeneralInformation Value) : PlayerCardTabSuccessCase;
public sealed record PlayerCardTabSuccessCaseEquipment(PlayerCardEquipmentInformation Value) : PlayerCardTabSuccessCase;
public sealed record PlayerCardTabSuccessCaseRanking(PlayerCardRankingInformation Value) : PlayerCardTabSuccessCase;

public sealed record PlayerCardGeneralInformation(PlayerCardAlignment? Alignment, PlayerCardGuild? Guild,
    IReadOnlyDictionary<int, int> JobLevels, PlayerCardSpouse? Spouse, IReadOnlyList<int> DisplayedJobIds,
    PlayerCardHouse? House, PlayerCardAlliance? Alliance, int AchievementPoints);
public sealed record PlayerCardAlignment(int Level, int Grade, Alignment Side);
public sealed record PlayerCardGuild(int Id, SocialEmblem? Emblem, string Name);
public sealed record PlayerCardSpouse(long CharacterId, string Name);
public sealed record PlayerCardHouse(MapExtendedCoordinates? Coordinates);
public sealed record PlayerCardAlliance(string Uid, string Name, SocialEmblem? Emblem);

public sealed record PlayerCardEquipmentInformation(IReadOnlyDictionary<int, PresetEquipment> EquipmentByPosition,
    IReadOnlyDictionary<int, PlayerCardCosmeticInformation> CosmeticsByPosition, PresetCharacteristicsInfo? Characteristics);
public sealed record PlayerCardCosmeticInformation(int CosmeticId, bool Visibility);

public sealed record PlayerCardRankingInformation(IReadOnlyList<PlayerCardRankingEntry> Rankings);
public sealed record PlayerCardRankingEntry(PlayerCardRankingEntryCase RankingCase);
#if !JONDO_PROTOCOL_3_8_1_2
public sealed record PlayerCardDreamRanking(int Turn, int Waves, long Rank, int Intensity);
public sealed record PlayerCardArenaRankings(IReadOnlyList<PlayerCardArenaRanking> Modes);
public sealed record PlayerCardArenaRanking(ArenaType Mode, int Rating, long Rank, int WinRate);
#endif
public sealed record PlayerCardExperienceRanking(long Experience, long Rank);
public sealed record PlayerCardAchievementRanking(long AchievementPoints, long Rank);

#if !JONDO_PROTOCOL_3_8_1_2   // that client has both too, with fields that are not known yet
[JsonDerivedType(typeof(PlayerCardRankingEntryCaseDreams), "Dreams")]
[JsonDerivedType(typeof(PlayerCardRankingEntryCaseArena), "Arena")]
#endif
[JsonDerivedType(typeof(PlayerCardRankingEntryCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardRankingEntryCaseExperience), "Experience")]
[JsonDerivedType(typeof(PlayerCardRankingEntryCaseAchievements), "Achievements")]
public abstract record PlayerCardRankingEntryCase;
#if !JONDO_PROTOCOL_3_8_1_2
public sealed record PlayerCardRankingEntryCaseDreams(PlayerCardDreamRanking Value) : PlayerCardRankingEntryCase;
public sealed record PlayerCardRankingEntryCaseArena(PlayerCardArenaRankings Value) : PlayerCardRankingEntryCase;
#endif
public sealed record PlayerCardRankingEntryCaseNone() : PlayerCardRankingEntryCase;
public sealed record PlayerCardRankingEntryCaseExperience(PlayerCardExperienceRanking Value) : PlayerCardRankingEntryCase;
public sealed record PlayerCardRankingEntryCaseAchievements(PlayerCardAchievementRanking Value) : PlayerCardRankingEntryCase;

public sealed record PlayerCardSetJobsRequest(IReadOnlyList<int> JobIds) : GameRequest;
public sealed record PlayerCardSetBackgroundRequest(int BackgroundId) : GameRequest;
public sealed record PlayerCardBackgroundUpdateEvent(PlayerCardBackgroundUpdateEventCase ResultCase) : GameEvent;
public sealed record PlayerCardBackgroundError(IReadOnlyList<PlayerCardBackgroundErrorReason> Reasons);
public sealed record PlayerCardBackgroundSuccess(int BackgroundId);

[JsonDerivedType(typeof(PlayerCardBackgroundUpdateEventCaseNone), "None")]
[JsonDerivedType(typeof(PlayerCardBackgroundUpdateEventCaseError), "Error")]
[JsonDerivedType(typeof(PlayerCardBackgroundUpdateEventCaseSuccess), "Success")]
public abstract record PlayerCardBackgroundUpdateEventCase;
public sealed record PlayerCardBackgroundUpdateEventCaseNone() : PlayerCardBackgroundUpdateEventCase;
public sealed record PlayerCardBackgroundUpdateEventCaseError(PlayerCardBackgroundError Value) : PlayerCardBackgroundUpdateEventCase;
public sealed record PlayerCardBackgroundUpdateEventCaseSuccess(PlayerCardBackgroundSuccess Value) : PlayerCardBackgroundUpdateEventCase;
