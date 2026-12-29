using System.Globalization;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Each ladder tab requests a list or name search and a separate, uncapped personal rank.</summary>
internal static class LadderHandler
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (LadderExperienceListRequest or LadderExperienceOwnRankRequest or LadderExperienceSearchRequest
            or LadderAchievementListRequest or LadderAchievementOwnRankRequest or LadderAchievementSearchRequest
            or LadderKoliseoListRequest or LadderKoliseoOwnRankRequest or LadderKoliseoSearchRequest
            or LadderInfiniteDreamsListRequest or LadderInfiniteDreamsOwnRankRequest or LadderInfiniteDreamsSearchRequest
            or LadderWorldEventRewardsRequest or LadderWorldEventInstancesRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        // No world event is active. Only the instance list is a correlated reply.
        if (request is LadderWorldEventRewardsRequest)
        {
            await session.SendAsync(new LadderWorldEventRewardsEvent([]));
            return true;
        }

        long me = session.CharacterId;
        GameResponse response = request switch
        {
            LadderExperienceListRequest q => new LadderExperienceListResponse(
                Ladders.Top(Ladders.Experience(q.ServerId)).Select(Entry).ToArray()),
            LadderExperienceOwnRankRequest q => new LadderExperienceOwnRankResponse(
                Ladders.Experience(q.ServerId).Where(l => l.Who.Id == me).Select(Entry).FirstOrDefault()),
            LadderExperienceSearchRequest q => new LadderExperienceSearchResponse(
                Ladders.Named(Ladders.Experience(q.ServerId), l => l.Who, q.Name).Select(Entry).ToArray()),

            LadderAchievementListRequest q => new LadderAchievementListResponse(
                Ladders.Top(Ladders.Achievement(q.ServerId)).Select(Entry).ToArray()),
            LadderAchievementOwnRankRequest q => new LadderAchievementOwnRankResponse(
                Ladders.Achievement(q.ServerId).Where(l => l.Who.Id == me).Select(Entry).FirstOrDefault()),
            LadderAchievementSearchRequest q => new LadderAchievementSearchResponse(
                Ladders.Named(Ladders.Achievement(q.ServerId), l => l.Who, q.Name).Select(Entry).ToArray()),

            LadderKoliseoListRequest q => new LadderKoliseoListResponse(
                Ladders.Top(Koliseo(q.ArenaType, q.LevelGroup, q.BreedId)).Select(Entry).ToArray()),
            LadderKoliseoOwnRankRequest q => new LadderKoliseoOwnRankResponse(
                Koliseo(q.ArenaType, q.LevelGroup, q.BreedId).Where(l => !l.Remote && l.Who.Id == me).Select(Entry).FirstOrDefault()),
            LadderKoliseoSearchRequest q => new LadderKoliseoSearchResponse(
                Ladders.Named(Koliseo(q.ArenaType, q.LevelGroup, q.BreedId), l => l.Who, q.Name).Select(Entry).ToArray()),

            LadderInfiniteDreamsListRequest q => new LadderInfiniteDreamsListResponse(
                Ladders.Top(Ladders.Dreams(q.ServerId)).Select(Entry).ToArray()),
            LadderInfiniteDreamsOwnRankRequest q => new LadderInfiniteDreamsOwnRankResponse(
                Ladders.Dreams(q.ServerId).Where(l => l.Who.Id == me).Select(Entry).FirstOrDefault()),
            LadderInfiniteDreamsSearchRequest q => new LadderInfiniteDreamsSearchResponse(
                Ladders.Named(Ladders.Dreams(q.ServerId), l => l.Who, q.Name).Select(Entry).ToArray()),

            LadderWorldEventInstancesRequest => new LadderWorldEventInstancesResponse([]),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
        await session.SendAsync(response, uid);
        return true;
    }

    private static List<Ladders.KoliseoLine> Koliseo(ArenaType type, int? levelGroup, int? breedId)
    {
        var mode = KoliseoHandler.Modes.Single(m => ArenaMessages.TypeFor(m.Index) == type);
        return Ladders.Koliseo(mode.Index, breed: breedId ?? 0, firstLevel: levelGroup ?? 0);
    }

    // The client read the old varint as int32, including for local IDs wider than 32 bits.
    // Project only for display, after all identity comparisons and ranking are complete.
    private static LadderCharacter Character(Ladders.Person who) => new(who.Server, who.Breed, who.Name,
        who.Sex == 1 ? Gender.Female : Gender.Male, who.Level, unchecked((int)who.Id));

    internal static LadderExperienceEntry Entry(Ladders.ExperienceLine line)
        => new(line.Rank, Character(line.Who), line.Experience);

    internal static LadderAchievementEntry Entry(Ladders.AchievementLine line)
        => new(line.Rank, Character(line.Who), line.Points);

    internal static LadderKoliseoEntry Entry(Ladders.KoliseoLine line)
        => new(line.Rank, Character(line.Who), line.WinRate, line.League, line.Rating);

    internal static LadderInfiniteDreamsEntry Entry(Ladders.DreamLine line)
        => new(line.Rank, Character(line.Who), line.Intensity, line.Turn,
            line.DoneUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture), line.Waves);
}
