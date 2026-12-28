using System.Reflection;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Quests;

namespace Heroes.Server;

internal sealed partial class HeroGroups
{
    // API 2 wraps the original server callback in a SessionContext scope. Its source
    // method identifies the action. Keep this compatibility check in one place.
    private bool SharesAction(HeroesSettings settings, Delegate wrapper)
    {
        if (settings.SyncQuestStarts && settings.SyncNpcDialogue && settings.SyncInteractives
            && settings.SyncBooks && settings.SyncLocations && !settings.DebugSync) return true;
        var target = wrapper.Target;
        var action = target?.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .FirstOrDefault(f => f.Name is "apply" or "follows")?.GetValue(target) as Delegate ?? wrapper;
        string name = action.Method.Name;
        if (settings.DebugSync) log($"Quest action {name}");
        if (name.Contains("StartSharedQuestAsync")) return settings.SyncQuestStarts && settings.SyncNpcDialogue;
        if (name.Contains("StartSharedAsync")) return settings.SyncQuestStarts;
        if (name.Contains("OnTalkingToAsync") || name.Contains("CompleteQuestFromReplyAsync")) return settings.SyncNpcDialogue;
        if (name.Contains("OnMapEnteredAsync")) return settings.SyncLocations;
        if (name.Contains("ShareReadingAsync")) return settings.SyncBooks;
        if (name.Contains("CloseSharedAsync") || name.Contains("OnItemAsync"))
        {
            var binding = action.Target?.GetType().GetField("binding")?.GetValue(action.Target) as QuestBinding;
            if (binding?.Starts > 0 && !settings.SyncQuestStarts) return false;
            return binding?.Kind == QuestBindingKind.Read ? settings.SyncBooks : settings.SyncInteractives;
        }
        // Unclassified actions retain Jondo's original eligibility rules.
        return true;
    }

    // The host applies the final objective and its rewards in one call. In journal
    // mode mirror just a matching last step and never run its side effects twice.
    private static bool HandleQuestFinish(ICharacterSession master, ICharacterSession follower,
        IReadOnlyCollection<int>? quests, HeroesSettings settings)
    {
        if (settings.QuestFinish == "Normal" || quests == null || master is not GameSession leader
            || follower is not GameSession hero || leader.State.Quests is not { } source
            || hero.State.Quests is not { } journal || !quests.Any(source.Finished)) return false;
        if (settings.QuestFinish == "Journal")
        {
            using var context = SessionContext.Push(hero);
            foreach (int id in quests.Where(source.Finished).Distinct())
            {
                if (journal.Run(id) is not { Finished: false, AttemptStartedAt: 0 } run
                    || Quests.Book?.Of(id)?.Steps.LastOrDefault()?.Id != run.StepId) continue;
                journal.FinishStep(id);
                if (!run.Finished) continue;
                long at = run.FinishedAt == default ? 0 : new DateTimeOffset(run.FinishedAt).ToUnixTimeSeconds();
                DatabaseManager.SaveQuestProgress(hero.CharacterId, new(id, run.StepId, QuestLog.Pack(run), true, at));
                FollowedQuests.Unfollow(hero.CharacterId, id);
            }
        }
        return true;
    }

    // Only advance an active, compatible journal. Never rewind, overwrite a finished
    // quest or replay the rewards and item side effects of skipped steps.
    private async Task CatchUpAsync(ICharacterSession master, ICharacterSession follower,
        IReadOnlyCollection<int> quests, HeroesSettings settings)
    {
        if (master is not GameSession leader || follower is not GameSession hero
            || hero.State.Quests is not { } journal || leader.State.Quests is not { } source) return;
        using var context = SessionContext.Push(hero);
        foreach (int id in quests.Distinct())
        {
            if (source.Run(id) is not { Finished: false, AttemptStartedAt: 0 } ahead || journal.Finished(id)) continue;
            if (!journal.Active(id) && (!settings.SyncQuestStarts
                || !await Quests.StartAsync(hero, id, settings.IgnorePrerequisites))) continue;
            if (journal.Run(id) is not { Finished: false, AttemptStartedAt: 0 } current) continue;
            int gap = questWorld.QuestProgress(master, id) - questWorld.QuestProgress(follower, id);
            if (gap < 0 || current.PreviousCompletion != 0 || ahead.PreviousCompletion != 0) continue;
            var step = Quests.Book?.Step(ahead.StepId);
            if (step == null || step.QuestId != id || step.Objectives.Any(o =>
                current.IncludesObjective(o.Id) != ahead.IncludesObjective(o.Id))) continue;
            if (current.StepId == ahead.StepId && current.Done.Any(key => !ahead.Done.Contains(key))) continue;
            bool changed = false;
            if (current.StepId != ahead.StepId)
            {
                if (gap == 0) continue;
                int seed = current.Seed;
                current = journal.Restore(id, ahead.StepId, null, false);
                current.Seed = seed;
                changed = true;
            }
            foreach (var objective in step.Objectives)
            {
                int key = objective.Id;
                if (!current.IncludesObjective(key) || current.Done.Contains(key)) continue;
                if (ahead.Done.Contains(key))
                {
                    current.Done.Add(key);
                    current.Counted.Remove(key);
                    changed = true;
                }
                else if (ahead.Counted.TryGetValue(key, out int count) && current.Counted.GetValueOrDefault(key) < count)
                {
                    current.Counted[key] = count;
                    changed = true;
                }
            }
            if (!changed) continue;
            DatabaseManager.SaveQuestProgress(hero.CharacterId, new(id, current.StepId, QuestLog.Pack(current), false));
            if (settings.DebugSync) log($"Caught up {hero.CharacterId} on quest {id}, step {current.StepId}.");
        }
    }
}
