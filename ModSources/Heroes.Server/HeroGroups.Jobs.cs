using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    internal bool AiAllowed => _settings.AllowAi;

    // Keep an independent starting point per follower. Never copy XP earned before joining,
    // from a previous leader, or while sharing was disabled.
    private void StartJobTracking(Member member)
    {
        member.JobLeader = member.Owner.CharacterId;
        member.ObservedJobs = _settings.SyncJobXp && member.Owner is GameSession master
            ? master.State.Jobs.ToDictionary(j => j.Key, j => j.Value.Experience) : null;
    }

    private void SyncJobs(Member member)
    {
        if (!_settings.SyncJobXp || member.Owner is not GameSession master
            || member.Session is not GameSession hero || member.Session.IsInFight) return;
        try
        {
            if (member.JobLeader != master.CharacterId || member.ObservedJobs is not { } previous)
            {
                StartJobTracking(member);
                return;
            }
            foreach (var (job, progress) in master.State.Jobs)
            {
                long current = progress.Experience;
                long gain = current - previous.GetValueOrDefault(job);
                previous[job] = current;
                if (gain <= 0 || !SharesRewards(member.CharacterId)) continue;
                hero.State.AddJobExperience(job, gain, out long total, out _);
                DatabaseManager.SaveJobExperience(member.CharacterId, job, total);
            }
        }
        catch (Exception ex) { log($"Could not share profession XP with {member.CharacterId}. {ex.Message}"); }
    }
}
