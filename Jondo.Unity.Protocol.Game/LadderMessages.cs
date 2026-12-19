namespace Jondo.Unity.Protocol.Game;

public sealed record LadderCharacter(int ServerId, int BreedId, string Name, Gender Gender, int Level, int CharacterNumber);

public sealed record LadderExperienceEntry(long Rank, LadderCharacter Character, long Experience);
public sealed record LadderExperienceListRequest(int ServerId) : GameRequest;
public sealed record LadderExperienceListResponse(IReadOnlyList<LadderExperienceEntry> Entries) : GameResponse;
public sealed record LadderExperienceOwnRankRequest(int ServerId) : GameRequest;
public sealed record LadderExperienceOwnRankResponse(LadderExperienceEntry? Entry) : GameResponse;
public sealed record LadderExperienceSearchRequest(int ServerId, string Name) : GameRequest;
public sealed record LadderExperienceSearchResponse(IReadOnlyList<LadderExperienceEntry> Entries) : GameResponse;

public sealed record LadderAchievementEntry(long Rank, LadderCharacter Character, long AchievementPoints);
public sealed record LadderAchievementListRequest(int ServerId) : GameRequest;
public sealed record LadderAchievementListResponse(IReadOnlyList<LadderAchievementEntry> Entries) : GameResponse;
public sealed record LadderAchievementOwnRankRequest(int ServerId) : GameRequest;
public sealed record LadderAchievementOwnRankResponse(LadderAchievementEntry? Entry) : GameResponse;
public sealed record LadderAchievementSearchRequest(int ServerId, string Name) : GameRequest;
public sealed record LadderAchievementSearchResponse(IReadOnlyList<LadderAchievementEntry> Entries) : GameResponse;

public sealed record LadderKoliseoEntry(long Rank, LadderCharacter Character, int WinRate, int LeagueId, int Rating);
public sealed record LadderKoliseoListRequest(ArenaType ArenaType, int? LevelGroup, int? BreedId) : GameRequest;
public sealed record LadderKoliseoListResponse(IReadOnlyList<LadderKoliseoEntry> Entries) : GameResponse;
public sealed record LadderKoliseoOwnRankRequest(ArenaType ArenaType, int? LevelGroup, int? BreedId) : GameRequest;
public sealed record LadderKoliseoOwnRankResponse(LadderKoliseoEntry? Entry) : GameResponse;
public sealed record LadderKoliseoSearchRequest(ArenaType ArenaType, int? LevelGroup, int? BreedId, string Name) : GameRequest;
public sealed record LadderKoliseoSearchResponse(IReadOnlyList<LadderKoliseoEntry> Entries) : GameResponse;

public sealed record LadderInfiniteDreamsEntry(long Rank, LadderCharacter Character, int Intensity, int Turn,
    string CompletionDate, int Waves);
public sealed record LadderInfiniteDreamsListRequest(int ServerId) : GameRequest;
public sealed record LadderInfiniteDreamsListResponse(IReadOnlyList<LadderInfiniteDreamsEntry> Entries) : GameResponse;
public sealed record LadderInfiniteDreamsOwnRankRequest(int ServerId) : GameRequest;
public sealed record LadderInfiniteDreamsOwnRankResponse(LadderInfiniteDreamsEntry? Entry) : GameResponse;
public sealed record LadderInfiniteDreamsSearchRequest(int ServerId, string Name) : GameRequest;
public sealed record LadderInfiniteDreamsSearchResponse(IReadOnlyList<LadderInfiniteDreamsEntry> Entries) : GameResponse;

public sealed record LadderWorldEventInstance(string LadderUuid, int WorldEventId);
public sealed record LadderWorldEventInstancesRequest() : GameRequest;
public sealed record LadderWorldEventInstancesResponse(IReadOnlyList<LadderWorldEventInstance> Instances) : GameResponse;
public sealed record LadderWorldEventRewards(int WorldEventId);
public sealed record LadderWorldEventRewardsRequest() : GameRequest;
public sealed record LadderWorldEventRewardsEvent(IReadOnlyList<LadderWorldEventRewards> Events) : GameEvent;
