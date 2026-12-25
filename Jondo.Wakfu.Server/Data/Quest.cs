namespace Jondo.Wakfu.Server.Data;

/// <summary>Something to do for a quest.</summary>
/// <param name="When">What has to hold before it can be done, such as having done another.</param>
/// <param name="Places">Where the client says it is, if it does.</param>
/// <param name="Counts">What has to hold of the variables of the character, for those that count things.</param>
public sealed record QuestGoal(int Id, string When, IReadOnlyList<(int X, int Y, int Altitude, long World)> Places, IReadOnlyList<string> Counts);

/// <summary>What a quest gives, by the client's numbers.</summary>
public sealed record QuestReward(int Id, int Kind, IReadOnlyList<int> Values)
{
    public const int Title = 2, Emote = 3, Landmark = 4, Item = 5, Experience = 6, Recipe = 10, Kamas = 11, GuildPoints = 12, Zaap = 15, Spell = 16,
        ExperienceByLevel = 17, Drago = 18;
}

/// <summary>A quest or an achievement, which for the client are the same.</summary>
/// <param name="StartsActive">Everybody has it from the start; the others somebody has to give.</param>
/// <param name="When">What the character needs to be given it.</param>
public sealed record Quest(int Id, int Category, bool Visible, bool StartsActive, string When, IReadOnlyList<QuestGoal> Goals, IReadOnlyList<QuestReward> Rewards)
{
    /// <summary>1 epic, 2 main, 3 secondary, 4 that can be done again, 5 of an event; 0 for achievements.</summary>
    public int Kind { get; init; }
    public const int Main = 2, Secondary = 3;

    /// <summary>The level it is for.</summary>
    public int Level { get; init; }

    public static IReadOnlyDictionary<int, Quest> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Achievement).Rows(Read, whole: true).ToDictionary(quest => quest.Id);

    /// <summary>The number of each variable by its name.</summary>
    public static IReadOnlyDictionary<string, int> Variables(string clientFolder)
    {
        Dictionary<string, int> all = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, name) in GameTable.Open(clientFolder, TableId.AchievementVariable).Rows(row => (row.Int(), row.Text())))
            all.TryAdd(name, id);
        return all;
    }

    private static Quest Read(RowReader row)
    {
        int id = row.Int(), category = row.Int();
        bool visible = row.Bool();
        row.Bool();
        bool active = row.Bool();
        row.Text();                                      // when the client shows it
        string when = row.Text();
        QuestGoal[] goals = row.Many(() =>
        {
            int goal = row.Int();
            row.Bool();
            string needs = row.Text();
            (int, int, int, long)[] places = row.Many(() => ((int)row.Short(), (int)row.Short(), (int)row.Short(), row.Long()));
            row.Text();
            string[] counts = row.Many(() =>
            {
                row.Int();
                string test = row.Text();
                row.Ints();
                return test;
            });
            return new QuestGoal(goal, needs, places, counts);
        });
        QuestReward[] rewards = row.Many(() =>
        {
            int reward = row.Int(), kind = row.Int();
            row.Bool();
            return new QuestReward(reward, kind, row.Ints());
        });
        row.Int();                                       // how long it may take, and until it can be done again
        row.Int();
        row.Bool();
        row.Bool();
        row.Bool();
        int level = row.Int();
        row.Int();
        row.Bool();
        row.Int();
        row.Long();
        row.Long();
        row.Bool();
        row.Int();
        row.Bool();
        row.Int();
        row.Byte();
        row.Int();
        row.Text();
        return new Quest(id, category, visible, active, when, goals, rewards) { Kind = row.Int(), Level = level };
    }
}
