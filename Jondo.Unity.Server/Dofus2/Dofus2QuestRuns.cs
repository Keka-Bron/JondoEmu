namespace Jondo.Unity.Server.Dofus2;

/// <summary>Where a character is in its quests, as the quests' conditions and their watch ask it.</summary>
internal static partial class Dofus2Quests
{
    private static Dictionary<int, int> _questOfObjective = [];

    /// <summary>The quest an objective belongs to in the client's data, or 0.</summary>
    public static int QuestOfObjective(int objectiveId) => _questOfObjective.GetValueOrDefault(objectiveId);

    private static Dictionary<int, (int Item, int Count)> _brings = [];

    /// <summary>What an objective asks to bring to somebody, or null.</summary>
    public static (int Item, int Count)? BroughtFor(int objectiveId) => _brings.TryGetValue(objectiveId, out var asked) ? asked : null;

    /// <summary>The monster whose souls each hand-over of soul stones asks for, and how many.</summary>
    private static Dictionary<int, (int Monster, int Count)> _souls = [];

    private static Dictionary<int, (int Item, int Count)> _shows = [];

    /// <summary>What an objective asks to be shown, which its NPC looks at and does not keep.</summary>
    internal static (int Item, int Count)? ShownFor(int objectiveId) => _shows.TryGetValue(objectiveId, out var asked) ? asked : null;

    internal static (int Monster, int Count)? SoulsFor(int objectiveId) => _souls.TryGetValue(objectiveId, out var asked) ? asked : null;

    /// <summary>The steps of a quest in their order, each with its objectives.</summary>
    internal static IReadOnlyList<(int Step, IReadOnlyList<int> Objectives)> StepsOf(int questId) =>
        _quests.TryGetValue(questId, out var quest) ? quest.Steps.Where(_steps.ContainsKey).Select(s => (s, _steps[s].Objectives)).ToList() : [];

    /// <summary>The quest a step belongs to, or 0.</summary>
    internal static int QuestOfStep(int stepId) => _steps.GetValueOrDefault(stepId)?.QuestId ?? 0;

    /// <summary>Every item that some step gives.</summary>
    internal static IEnumerable<int> RewardItems => _rewards.Values.SelectMany(r => r.Items).Select(i => i.Item1).Distinct();

    public static bool IsRepeatable(int questId) => _quests.TryGetValue(questId, out var quest) && quest.Repeatable;

    /// <summary>
    /// Whether an objective is behind the character: done in the quest it is on, a repeated one counted from its new
    /// start, or belonging to a quest that is over.
    /// </summary>
    public static bool Behind(Dofus2Player player, int objectiveId)
    {
        int quest = QuestOfObjective(objectiveId);
        if (Of(player, quest) is not { } progress) return false;
        if (progress.StepId <= 0) return progress.Finished > 0;
        return progress.Done.Contains(objectiveId)
            || _quests[quest].Steps.TakeWhile(s => s != progress.StepId).Any(s => _steps.TryGetValue(s, out var step) && step.Objectives.Contains(objectiveId));
    }

    /// <summary>Whether a step is the one its quest is on.</summary>
    public static bool IsOn(Dofus2Player player, int stepId) =>
        _steps.TryGetValue(stepId, out var step) && StepOf(player, step.QuestId) == stepId;

    /// <summary>A quest has moved: its marks over the NPCs, who stands on the map, and what the next objective already has.</summary>
    private static async Task ChangedAsync(Dofus2Player player)
    {
        await Dofus2QuestMarks.RefreshAsync(player);
        await Dofus2QuestWatch.MovedAsync(player);
    }
}
