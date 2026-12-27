using System.Collections;
using System.Collections.Concurrent;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Quests of 2.07 characters. The quests, their steps, objectives and item rewards are the 2.07 client's own
/// (Quests.d2o, QuestSteps.d2o, QuestStepRewards.d2o); the experience and kamas of a step use the formulas the
/// client shows in its quest book (QuestStep.as). What starts a quest and validates an objective is decided by the
/// NPC dialogs of content/dofus2/dialogs and by content/dofus2/quests (Dofus2QuestContent). Progress is kept in the Dofus2Quests table.
/// </summary>
internal static partial class Dofus2Quests
{
    private const string Tag = "quests";
    private const double RewardReducedScale = 0.7;
    private const double RewardScaleCap = 1.5;

    private sealed record Quest(int Id, IReadOnlyList<int> Steps, bool Repeatable);

    private sealed record Step(int Id, int QuestId, IReadOnlyList<int> Objectives, IReadOnlyList<int> Rewards,
        int OptimalLevel, double Duration, double XpRatio, double KamasRatio, bool KamasScaleWithLevel);

    private sealed record Reward(int LevelMin, int LevelMax, IReadOnlyList<(int Item, int Quantity)> Items);

    /// <summary>A character's progress in one quest: the current step (0 once finished) and its validated objectives.</summary>
    private sealed class Progress
    {
        public int StepId { get; set; }
        public HashSet<int> Done { get; } = [];
        public int Finished { get; set; }
    }

    private static Dictionary<int, Quest> _quests = [];
    private static Dictionary<int, Step> _steps = [];
    private static Dictionary<int, Reward> _rewards = [];

    /// <summary>The monster to beat of the objectives that ask for one.</summary>
    private static Dictionary<int, int> _defeats = [];
    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<int, Progress>> ByCharacter = new();

    public static void Open(string clientFolder)
    {
        string common = Path.Combine(clientFolder, "data", "common");
        static List<int> Ints(object? list) => (list as IList)?.Cast<object>().Select(Convert.ToInt32).ToList() ?? [];
        _quests = D2oFile.Open(Path.Combine(common, "Quests.d2o")).ReadAll().ToDictionary(
            q => Convert.ToInt32(q["id"]),
            q => new Quest(Convert.ToInt32(q["id"]), Ints(q["stepIds"]), Convert.ToBoolean(q.GetValueOrDefault("isRepeatable") ?? false)));
        _steps = D2oFile.Open(Path.Combine(common, "QuestSteps.d2o")).ReadAll().ToDictionary(
            s => Convert.ToInt32(s["id"]),
            s => new Step(Convert.ToInt32(s["id"]), Convert.ToInt32(s["questId"]), Ints(s["objectiveIds"]), Ints(s["rewardsIds"]),
                Convert.ToInt32(s["optimalLevel"]), Convert.ToDouble(s["duration"]), Convert.ToDouble(s["xpRatio"]),
                Convert.ToDouble(s["kamasRatio"]), Convert.ToBoolean(s.GetValueOrDefault("kamasScaleWithPlayerLevel") ?? false)));
        _rewards = D2oFile.Open(Path.Combine(common, "QuestStepRewards.d2o")).ReadAll().ToDictionary(
            r => Convert.ToInt32(r["id"]),
            r => new Reward(Convert.ToInt32(r["levelMin"]), Convert.ToInt32(r["levelMax"]),
                ((r.GetValueOrDefault("itemsReward") as IList)?.Cast<IList>() ?? [])
                    .Where(i => i.Count >= 2).Select(i => (Convert.ToInt32(i[0]), Convert.ToInt32(i[1]))).ToList()));
        const int defeat = 6;
        _defeats = D2oFile.Open(Path.Combine(common, "QuestObjectives.d2o")).ReadAll()
            .Where(o => Convert.ToInt32(o["typeId"]) == defeat && Ints(o["parameters"]).Count > 0)
            .ToDictionary(o => Convert.ToInt32(o["id"]), o => Ints(o["parameters"])[0]);
        const int show = 2, bring = 3, souls = 12;
        Dictionary<int, (int, int)> Brought(int type) => D2oFile.Open(Path.Combine(common, "QuestObjectives.d2o")).ReadAll()
            .Where(o => Convert.ToInt32(o["typeId"]) == type && Ints(o["parameters"]).Count > 1)
            .ToDictionary(o => Convert.ToInt32(o["id"]), o => (Ints(o["parameters"])[1], Math.Max(1, Ints(o["parameters"]).ElementAtOrDefault(2))));
        _brings = Brought(bring);
        _shows = Brought(show);
        _souls = Brought(souls);
        _questOfObjective = _steps.Values.SelectMany(s => s.Objectives.Select(o => (o, s.QuestId))).DistinctBy(p => p.o).ToDictionary(p => p.o, p => p.QuestId);
        Load();
        Dofus2QuestContent.Open();
        Dofus2Log.Info(Tag, $"{_quests.Count} quests, {_steps.Count} steps");
    }

    // ----- what the dialogs ask -------------------------------------------------------------------------------

    public static bool IsActive(Dofus2Player player, int questId) => Of(player, questId) is { StepId: > 0 };

    /// <summary>The quests finished at least once.</summary>
    public static List<int> FinishedOf(Dofus2Player player) => ByCharacter.TryGetValue(player.Character.Id, out var quests)
        ? quests.Where(q => q.Value.Finished > 0).Select(q => q.Key).ToList() : [];

    public static bool IsFinished(Dofus2Player player, int questId) => Of(player, questId) is { Finished: > 0, StepId: 0 };

    public static bool IsObjectiveDone(Dofus2Player player, int questId, int objectiveId) =>
        Of(player, questId) is { StepId: > 0 } progress && progress.Done.Contains(objectiveId);

    public static bool CanStart(Dofus2Player player, int questId) =>
        _quests.TryGetValue(questId, out var quest) && quest.Steps.Count > 0 && Of(player, questId) switch
        {
            null => true,
            { StepId: > 0 } => false,
            _ => quest.Repeatable,
        } && Dofus2QuestContent.MayStart(player, questId);

    /// <summary>The character's quest an objective belongs to when it is done, or still to do in the current step; else 0.</summary>
    public static int QuestOf(Dofus2Player player, int objectiveId, bool done)
    {
        if (!ByCharacter.TryGetValue(player.Character.Id, out var quests)) return 0;
        bool In(int step) => _steps.TryGetValue(step, out var found) && found.Objectives.Contains(objectiveId);
        foreach (var (id, progress) in quests)
        {
            if (progress.StepId > 0 && In(progress.StepId) && progress.Done.Contains(objectiveId) == done) return id;
            if (!done || !_quests.TryGetValue(id, out var quest)) continue;
            // The steps before the current one, or all of a finished quest.
            if (quest.Steps.TakeWhile(s => progress.Finished > 0 || s != progress.StepId).Any(In)) return id;
        }
        return 0;
    }

    /// <summary>Whether the objective belongs to the quest's current step and is still to do.</summary>
    public static bool Awaits(Dofus2Player player, int questId, int objectiveId) =>
        Of(player, questId) is { StepId: > 0 } progress && !progress.Done.Contains(objectiveId)
        && _steps.TryGetValue(progress.StepId, out var step) && step.Objectives.Contains(objectiveId);

    /// <summary>The step a quest in progress is on, or 0.</summary>
    public static int StepOf(Dofus2Player player, int questId) => Of(player, questId)?.StepId ?? 0;

    /// <summary>The objectives still to do in the step a quest is on.</summary>
    public static List<int> ObjectivesOf(Dofus2Player player, int questId) =>
        Of(player, questId) is { StepId: > 0 } progress && _steps.TryGetValue(progress.StepId, out var step)
            ? step.Objectives.Where(o => !progress.Done.Contains(o)).ToList() : [];

    /// <summary>Those among them that ask to beat a monster.</summary>
    public static List<int> DefeatsOf(Dofus2Player player, int questId, int monster) =>
        ObjectivesOf(player, questId).Where(o => _defeats.GetValueOrDefault(o) == monster).ToList();

    // ----- changes --------------------------------------------------------------------------------------------

    /// <summary>Starts a quest; again lets a finished one be done anew even if its data does not call it repeatable.</summary>
    public static async Task StartAsync(Dofus2Player player, int questId, bool again = false)
    {
        if (!CanStart(player, questId) && !(again && IsFinished(player, questId))) return;
        var quest = _quests[questId];
        var progress = ByCharacter.GetOrAdd(player.Character.Id, _ => new()).GetOrAdd(questId, _ => new Progress());
        progress.StepId = quest.Steps[0];
        progress.Done.Clear();
        Dofus2QuestMemory.Forget(player, questId);
        Dofus2QuestMemory.Began(player, questId);
        Store(player.Character.Id, questId, progress);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} starts quest {questId}");
        await player.Connection.SendAsync(
            new QuestStartedMessage { QuestId = (uint)questId },
            new QuestStepStartedMessage { QuestId = (uint)questId, StepId = (uint)progress.StepId },
            Notice(54, questId));
        await ChangedAsync(player);
    }

    /// <summary>A quest under way is lost: it leaves the book, and can be taken up again.</summary>
    public static async Task DropAsync(Dofus2Player player, int questId)
    {
        if (Of(player, questId) is not { StepId: > 0 } progress) return;
        if (progress.Finished > 0)
        {
            progress.StepId = 0;
            progress.Done.Clear();
            Store(player.Character.Id, questId, progress);
        }
        else Undo(player.Character.Id, questId);
        Dofus2QuestMemory.Forget(player, questId);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} loses quest {questId}");
        await SendListAsync(player);
        await ChangedAsync(player);
    }

    /// <summary>The chat's line on a quest: 54 new, 55 updated, 56 done. The client writes none by itself.</summary>
    private static NetworkMessage Notice(int id, int questId) => Dofus2Jobs.Info(0, id, questId);

    /// <summary>
    /// Validates an objective of the quest's current step; once all of them are, the step gives its rewards and
    /// the next one starts, or the quest ends. What it leaves is stored before anything is given, so nothing that
    /// fails on the way lets it be collected again. The handover is what changes hands for the objective: it is
    /// done once that is stored, before the client is told, and not at all when the objective was not waiting.
    /// </summary>
    public static async Task ValidateObjectiveAsync(Dofus2Player player, int questId, int objectiveId, Func<Task>? handover = null)
    {
        if (Of(player, questId) is not { StepId: > 0 } progress || !_steps.TryGetValue(progress.StepId, out var step)) return;
        if (!step.Objectives.Contains(objectiveId) || !progress.Done.Add(objectiveId)) return;
        bool last = step.Objectives.All(progress.Done.Contains);
        var steps = _quests[questId].Steps;
        int next = steps.ToList().IndexOf(step.Id) + 1;
        bool goesOn = next > 0 && next < steps.Count;
        try
        {
            Store(player.Character.Id, questId, !last ? progress
                : new Progress { StepId = goesOn ? steps[next] : 0, Finished = progress.Finished + (goesOn ? 0 : 1) });
        }
        catch
        {
            progress.Done.Remove(objectiveId);
            throw;
        }

        try
        {
            if (handover is not null) await handover();
            await player.Connection.SendAsync(new QuestObjectiveValidatedMessage { QuestId = (uint)questId, ObjectiveId = (uint)objectiveId });
            if (!last)
            {
                await player.Connection.SendAsync(Notice(55, questId));
                await ChangedAsync(player);
                return;
            }
            await player.Connection.SendAsync(new QuestStepValidatedMessage { QuestId = (uint)questId, StepId = (uint)step.Id });
            await GiveRewardsAsync(player, step);
        }
        finally
        {
            // Only now, so that what the reward sets off does not move a step the client has not been told of.
            if (last)
            {
                progress.Done.Clear();
                progress.StepId = goesOn ? steps[next] : 0;
                if (!goesOn) progress.Finished++;
            }
        }
        if (goesOn)
        {
            await player.Connection.SendAsync(
                new QuestStepStartedMessage { QuestId = (uint)questId, StepId = (uint)progress.StepId }, Notice(55, questId));
            await ChangedAsync(player);
            return;
        }
        Dofus2Log.Info(Tag, $"character {player.Character.Id} finishes quest {questId}");
        await player.Connection.SendAsync(new QuestValidatedMessage { QuestId = (uint)questId }, Notice(56, questId));
        await Dofus2QuestWatch.FinishedAsync(player, questId);
        await ChangedAsync(player);
        await Dofus2Wearing.CheckAsync(player);
    }

    /// <summary>Validates everything still to do up to a step, that one included; nothing when the quest is past it.</summary>
    public static async Task CompleteThroughAsync(Dofus2Player player, int questId, int stepId)
    {
        if (!_quests.TryGetValue(questId, out var quest)) return;
        var steps = quest.Steps.ToList();
        int last = steps.IndexOf(stepId);
        for (int at = steps.IndexOf(StepOf(player, questId)); at >= 0 && at <= last; at = steps.IndexOf(StepOf(player, questId)))
        {
            foreach (int objective in _steps[steps[at]].Objectives.ToList()) await ValidateObjectiveAsync(player, questId, objective);
            if (StepOf(player, questId) == steps[at]) return;
        }
    }

    private static async Task GiveRewardsAsync(Dofus2Player player, Step step)
    {
        long experience = ServerSettings.WithBonus(ExperienceOf(step, player.Level), Dofus2Rules.Current.ExperienceBonusPercent);
        if (experience > 0)
        {
            await Dofus2World.GainExperienceAsync(player, experience);
            await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 8, Parameters = [experience.ToString()] });
        }
        long kamas = ServerSettings.WithBonus(KamasOf(step, player.Level), Dofus2Rules.Current.KamasBonusPercent);
        if (kamas > 0)
            await player.Connection.SendAsync(Dofus2Commerce.Pay(player, kamas), Dofus2Jobs.Info(0, 45, kamas));
        var reward = step.Rewards.Select(id => _rewards.GetValueOrDefault(id)).FirstOrDefault(r =>
            r is not null && (r.LevelMin == -1 || player.Level >= r.LevelMin) && (r.LevelMax == -1 || player.Level <= r.LevelMax));
        foreach (var (item, quantity) in reward?.Items ?? [])
            if (await Dofus2Inventory.GiveAsync(player, item, quantity))
                await player.Connection.SendAsync(Dofus2Jobs.Info(0, 21, quantity, item));
    }

    /// <summary>The client's QuestStep.getExperienceReward, without the character's experience bonus.</summary>
    private static long ExperienceOf(Step step, int level)
    {
        // Cut to a whole number before it is mixed, as the client does: the quest book says the same figure.
        double Fixed(int l) => Math.Truncate(l * Math.Pow(100 + 2 * l, 2) / 10 * step.Duration * step.XpRatio);
        if (level <= step.OptimalLevel) return (long)Fixed(level);
        int capped = (int)Math.Min(level, step.OptimalLevel * RewardScaleCap);
        return (long)((1 - RewardReducedScale) * Fixed(step.OptimalLevel) + RewardReducedScale * Fixed(capped));
    }

    /// <summary>The client's QuestStep.getKamasReward.</summary>
    private static long KamasOf(Step step, int level) =>
        (long)(Math.Pow(step.KamasScaleWithLevel ? level : step.OptimalLevel, 2) * 2 * step.Duration * step.KamasRatio);

    // ----- the quest book -------------------------------------------------------------------------------------

    public static Task SendListAsync(Dofus2Player player)
    {
        var all = ByCharacter.GetValueOrDefault(player.Character.Id);
        var finished = all?.Where(q => q.Value.Finished > 0).OrderBy(q => q.Key).ToList() ?? [];
        var active = all?.Where(q => q.Value.StepId > 0).OrderBy(q => q.Key).ToList() ?? [];
        return player.Connection.SendAsync(new QuestListMessage
        {
            FinishedQuestsIds = finished.Select(q => (uint)q.Key).ToList(),
            FinishedQuestsCounts = finished.Select(q => (uint)q.Value.Finished).ToList(),
            ActiveQuests = active.Select(q => (QuestActiveInformations)new QuestActiveInformations { QuestId = (uint)q.Key }).ToList(),
        });
    }

    public static Task SendStepAsync(Dofus2Player player, int questId)
    {
        if (Of(player, questId) is not { StepId: > 0 } progress || !_steps.TryGetValue(progress.StepId, out var step))
            return player.Connection.SendAsync(new QuestStepInfoMessage { Infos = new QuestActiveInformations { QuestId = (uint)questId } });
        return player.Connection.SendAsync(new QuestStepInfoMessage
        {
            Infos = new QuestActiveDetailedInformations
            {
                QuestId = (uint)questId,
                StepId = (uint)step.Id,
                // The status is whether the objective is still to do.
                Objectives = step.Objectives.Select(o => ObjectiveOf(player, progress, o)).ToList(),
            },
        });
    }

    /// <summary>An objective in the quest book; one that adds up over several fights says how far it is («3/10»).</summary>
    private static QuestObjectiveInformations ObjectiveOf(Dofus2Player player, Progress progress, int objective)
    {
        bool toDo = !progress.Done.Contains(objective);
        var counted = Dofus2QuestContent.Closers.FirstOrDefault(c => c.Objective == objective && c is { Count: > 1, Together: false });
        if (!toDo || counted is null) return new QuestObjectiveInformations { ObjectiveId = (uint)objective, ObjectiveStatus = toDo };
        return new QuestObjectiveInformationsWithCompletion
        {
            ObjectiveId = (uint)objective, ObjectiveStatus = toDo,
            CurCompletion = (uint)Dofus2QuestMemory.TallyOf(player, objective), MaxCompletion = (uint)counted.Count,
        };
    }

    // ----- storage --------------------------------------------------------------------------------------------

    private static Progress? Of(Dofus2Player player, int questId) =>
        ByCharacter.TryGetValue(player.Character.Id, out var quests) ? quests.GetValueOrDefault(questId) : null;

    private static SqliteConnection Connect() =>
        Dofus2Ledger.Open("CREATE TABLE IF NOT EXISTS Dofus2Quests (CharacterId INTEGER NOT NULL, QuestId INTEGER NOT NULL, " +
                          "StepId INTEGER NOT NULL, Done TEXT NOT NULL DEFAULT '', Finished INTEGER NOT NULL DEFAULT 0, " +
                          "PRIMARY KEY (CharacterId, QuestId));");

    private static void Load()
    {
        ByCharacter.Clear();
        try
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT CharacterId, QuestId, StepId, Done, Finished FROM Dofus2Quests;";
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var progress = new Progress { StepId = reader.GetInt32(2), Finished = reader.GetInt32(4) };
                foreach (var part in reader.GetString(3).Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(part, out int objective)) progress.Done.Add(objective);
                ByCharacter.GetOrAdd(reader.GetInt64(0), _ => new())[reader.GetInt32(1)] = progress;
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the quest progress could not be read: {ex.Message}");
        }
    }

    /// <summary>For the tests: forget what was read of a character.</summary>
    internal static void Forget(long characterId) => ByCharacter.TryRemove(characterId, out _);

    /// <summary>For the tests: a quest done, one the client does not have too.</summary>
    internal static void Finish(long characterId, int questId) =>
        Store(characterId, questId, ByCharacter.GetOrAdd(characterId, _ => new())[questId] = new Progress { Finished = 1 });

    /// <summary>As if the quest had never been started.</summary>
    internal static void Undo(long characterId, int questId)
    {
        if (!ByCharacter.TryGetValue(characterId, out var quests) || !quests.TryRemove(questId, out _)) return;
        using var connection = Connect();
        using var delete = connection.CreateCommand();
        delete.CommandText = "DELETE FROM Dofus2Quests WHERE CharacterId = $c AND QuestId = $q;";
        delete.Parameters.AddWithValue("$c", characterId);
        delete.Parameters.AddWithValue("$q", questId);
        delete.ExecuteNonQuery();
    }

    private static void Store(long characterId, int questId, Progress progress)
    {
        using var connection = Connect();
        using var upsert = connection.CreateCommand();
        upsert.CommandText = "INSERT INTO Dofus2Quests (CharacterId, QuestId, StepId, Done, Finished) VALUES ($c, $q, $s, $d, $f) " +
                             "ON CONFLICT(CharacterId, QuestId) DO UPDATE SET StepId = $s, Done = $d, Finished = $f;";
        upsert.Parameters.AddWithValue("$c", characterId);
        upsert.Parameters.AddWithValue("$q", questId);
        upsert.Parameters.AddWithValue("$s", progress.StepId);
        upsert.Parameters.AddWithValue("$d", string.Join(",", progress.Done.Order()));
        upsert.Parameters.AddWithValue("$f", progress.Finished);
        upsert.ExecuteNonQuery();
    }
}
