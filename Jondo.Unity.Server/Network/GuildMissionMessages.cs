using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class GuildMissionMessages
{
    internal static GuildMissionPreferences Preferences(byte[]? stored)
    {
        var (categories, ranks) = GuildMissions.PreferencesOf(stored ?? []);
        return new(categories, ranks);
    }

    internal static GuildWeeklyActivity Activity(GuildActivity.Week week, int cap, int tokens)
        => new(week.ActivityId, checked((int)week.Points), cap, tokens,
            week.PendingActivityId == 0 ? null : week.PendingActivityId);

    internal static GuildWeeklyActivityResponse Week(GuildActivity.Week? week, int cap, int tokens)
        => new(week?.HasActivity == true
            ? new GuildWeeklyActivityResponseCaseSuccess(new(Activity(week, cap, tokens)))
            : new GuildWeeklyActivityResponseCaseUnselected(new()));

    internal static GuildActivityTierSelectResponse Tier(GuildActivity.Week week, int cap, int tokens, GuildMissionPool pool)
        => new(new GuildActivityTierSelectResponseCaseSuccess(new(Preferences(week.Preferences), Activity(week, cap, tokens), pool)));

    internal static GuildMission Mission(GuildMissions.Drawn mission, GuildMissions.Standing standing = default,
        IReadOnlyList<GuildMissionSubscriber>? subscribers = null)
    {
        GuildMissionObjectiveCase state = standing switch
        {
            { Done: true } => new GuildMissionObjectiveCaseCompleted(new()),
            { Count: > 0 } => new GuildMissionObjectiveCaseProgress(new(standing.Count)),
            _ => new GuildMissionObjectiveCaseDefaultState(new()),
        };
        return new(mission.Uuid, subscribers ?? [], mission.MissionId, new(mission.ObjectiveId, state));
    }

    internal static GuildMissionPool Pool(IEnumerable<GuildMissions.Drawn> missions,
        IReadOnlyDictionary<int, GuildMissions.Standing>? standings = null,
        IReadOnlyDictionary<int, List<GuildMissionSubscriber>>? subscribers = null)
    {
        var regular = new List<GuildMission>();
        var events = new List<GuildMission>();
        foreach (var m in missions)
        {
            var list = m.MissionId == FossilAmber.Mission ? events : regular;
            list.Add(Mission(m, standings?.GetValueOrDefault(m.Slot) ?? GuildMissions.Standing.None,
                subscribers?.GetValueOrDefault(m.Slot)));
        }
#if !JONDO_MODERN_PROTOCOL
        return new(regular, events);
#else
        return new(regular);
#endif
    }

    internal static GuildMissionPoolResponse List(GuildMissionPool pool)
        => new(pool.Missions.Count == 0
#if !JONDO_MODERN_PROTOCOL
            && pool.EventMissions.Count == 0
#endif
            ? new GuildMissionPoolResponseCaseError(new())
            : new GuildMissionPoolResponseCaseSuccess(new(pool)));
}
