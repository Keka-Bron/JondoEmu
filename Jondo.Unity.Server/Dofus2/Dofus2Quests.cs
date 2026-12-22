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
/// NPC dialogs of content/dofus2/dialogs. Progress is kept in the Dofus2Quests table.
/// </summary>
internal static class Dofus2Quests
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
        Load();
        Dofus2Log.Info(Tag, $"{_quests.Count} quests, {_steps.Count} steps");
    }

    // ----- what the dialogs ask -------------------------------------------------------------------------------

    public static bool IsActive(Dofus2Player player, int questId) => Of(player, questId) is { StepId: > 0 };

    public static bool IsFinished(Dofus2Player player, int questId) => Of(player, questId) is { Finished: > 0, StepId: 0 };

    public static bool IsObjectiveDone(Dofus2Player player, int questId, int objectiveId) =>
        Of(player, questId) is { StepId: > 0 } progress && progress.Done.Contains(objectiveId);

    public static bool CanStart(Dofus2Player player, int questId) =>
        _quests.TryGetValue(questId, out var quest) && quest.Steps.Count > 0 && Of(player, questId) switch
        {
            null => true,
            { StepId: > 0 } => false,
            _ => quest.Repeatable,
        };

    /// <summary>The step a quest in progress is on, or 0.</summary>
    public static int StepOf(Dofus2Player player, int questId) => Of(player, questId)?.StepId ?? 0;

    // ----- changes --------------------------------------------------------------------------------------------

    public static async Task StartAsync(Dofus2Player player, int questId)
    {
        if (!CanStart(player, questId)) return;
        var quest = _quests[questId];
        var progress = ByCharacter.GetOrAdd(player.Character.Id, _ => new()).GetOrAdd(questId, _ => new Progress());
        progress.StepId = quest.Steps[0];
        progress.Done.Clear();
        Store(player.Character.Id, questId, progress);
        Dofus2Log.Info(Tag, $"{player.Character.Name} starts quest {questId}");
        await player.Connection.SendAsync(
            new QuestStartedMessage { QuestId = (uint)questId },
            new QuestStepStartedMessage { QuestId = (uint)questId, StepId = (uint)progress.StepId });
    }

    /// <summary>
    /// Validates an objective of the quest's current step; once all of them are, the step gives its rewards and
    /// the next one starts, or the quest ends.
    /// </summary>
    public static async Task ValidateObjectiveAsync(Dofus2Player player, int questId, int objectiveId)
    {
        if (Of(player, questId) is not { StepId: > 0 } progress || !_steps.TryGetValue(progress.StepId, out var step)) return;
        if (!step.Objectives.Contains(objectiveId) || !progress.Done.Add(objectiveId)) return;
        await player.Connection.SendAsync(new QuestObjectiveValidatedMessage { QuestId = (uint)questId, ObjectiveId = (uint)objectiveId });
        if (step.Objectives.Any(o => !progress.Done.Contains(o)))
        {
            Store(player.Character.Id, questId, progress);
            return;
        }

        await player.Connection.SendAsync(new QuestStepValidatedMessage { QuestId = (uint)questId, StepId = (uint)step.Id });
        await GiveRewardsAsync(player, step);
        var steps = _quests[questId].Steps;
        int next = steps.ToList().IndexOf(step.Id) + 1;
        progress.Done.Clear();
        if (next > 0 && next < steps.Count)
        {
            progress.StepId = steps[next];
            Store(player.Character.Id, questId, progress);
            await player.Connection.SendAsync(new QuestStepStartedMessage { QuestId = (uint)questId, StepId = (uint)progress.StepId });
            return;
        }
        progress.StepId = 0;
        progress.Finished++;
        Store(player.Character.Id, questId, progress);
        Dofus2Log.Info(Tag, $"{player.Character.Name} finishes quest {questId}");
        await player.Connection.SendAsync(new QuestValidatedMessage { QuestId = (uint)questId });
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
        long experience = ExperienceOf(step, player.Level);
        if (experience > 0)
        {
            await Dofus2World.GainExperienceAsync(player, experience);
            await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 8, Parameters = [experience.ToString()] });
        }
        long kamas = KamasOf(step, player.Level);
        if (kamas > 0)
        {
            player.Progress.Kamas += kamas;
            player.Progress.Save();
            await player.Connection.SendAsync(new KamasUpdateMessage { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) });
        }
        var reward = step.Rewards.Select(id => _rewards.GetValueOrDefault(id)).FirstOrDefault(r =>
            r is not null && (r.LevelMin == -1 || player.Level >= r.LevelMin) && (r.LevelMax == -1 || player.Level <= r.LevelMax));
        foreach (var (item, quantity) in reward?.Items ?? [])
            await Dofus2Inventory.GiveAsync(player, item, quantity);
    }

    /// <summary>The client's QuestStep.getExperienceReward, without the character's experience bonus.</summary>
    private static long ExperienceOf(Step step, int level)
    {
        double Fixed(int l) => l * Math.Pow(100 + 2 * l, 2) / 10 * step.Duration * step.XpRatio;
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
                Objectives = step.Objectives.Select(o => new QuestObjectiveInformations
                {
                    ObjectiveId = (uint)o, ObjectiveStatus = !progress.Done.Contains(o),
                }).ToList(),
            },
        });
    }

    // ----- storage --------------------------------------------------------------------------------------------

    private static Progress? Of(Dofus2Player player, int questId) =>
        ByCharacter.TryGetValue(player.Character.Id, out var quests) ? quests.GetValueOrDefault(questId) : null;

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Quests (CharacterId INTEGER NOT NULL, QuestId INTEGER NOT NULL, " +
                             "StepId INTEGER NOT NULL, Done TEXT NOT NULL DEFAULT '', Finished INTEGER NOT NULL DEFAULT 0, " +
                             "PRIMARY KEY (CharacterId, QuestId));";
        create.ExecuteNonQuery();
        return connection;
    }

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
