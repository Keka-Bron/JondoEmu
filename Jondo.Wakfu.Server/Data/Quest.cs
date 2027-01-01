namespace Jondo.Wakfu.Server.Data;

/// <summary>Something to do for a quest.</summary>
/// <param name="When">What has to hold before it can be done, such as having done another.</param>
/// <param name="Places">Where the client says it is, if it does.</param>
/// <param name="Counts">What has to hold of the variables of the character, for those that count things.</param>
public sealed record QuestGoal(int Id, string When, IReadOnlyList<(int X, int Y, int Altitude, long World)> Places, IReadOnlyList<string> Counts)
{
    private const string Asked = "GetAchievementVariable(\"";

    /// <summary>
    /// What really has to hold: a goal the client keeps hidden with a condition that never does, or with one that asks for the goal itself,
    /// is still done by what does it.
    /// </summary>
    public string Before => When.Trim() == "False" || When.Trim() == $"IsAchievementObjectiveComplete({Id})" ? "" : When;

    /// <summary>The names of what it counts.</summary>
    public IEnumerable<string> Names => Counts.SelectMany(NamesOf).Distinct();

    /// <summary>How many times it wants something, when that is all it asks for; 0 is that it is not so simple.</summary>
    public int Wanted => Counts is [var only] && NamesOf(only).Count() == 1 && only.Contains(">=", StringComparison.Ordinal)
        && int.TryParse(only.AsSpan(only.IndexOf(">=", StringComparison.Ordinal) + 2), out int wanted) ? wanted : 0;

    private static IEnumerable<string> NamesOf(string test)
    {
        for (int at = test.IndexOf(Asked, StringComparison.Ordinal); at >= 0; at = test.IndexOf(Asked, at + 1, StringComparison.Ordinal))
            if (test.IndexOf('"', at + Asked.Length) is > 0 and var end)
                yield return test[(at + Asked.Length)..end];
    }
}

/// <summary>What a quest gives, by the client's numbers.</summary>
public sealed record QuestReward(int Id, int Kind, IReadOnlyList<int> Values)
{
    public const int Title = 2, Emote = 3, Landmark = 4, Item = 5, Experience = 6, Recipe = 10, Kamas = 11, GuildPoints = 12, Zaap = 15, Spell = 16,
        ExperienceByLevel = 17, Drago = 18;

    /// <summary>Whether an account gets it only once, whichever of its characters does the quest.</summary>
    public bool OncePerAccount { get; init; }
}

/// <summary>A quest or an achievement, which for the client are the same.</summary>
/// <param name="StartsActive">Everybody has it from the start; the others somebody has to give.</param>
/// <param name="When">What the character needs to be given it.</param>
public sealed record Quest(int Id, int Category, bool Visible, bool StartsActive, string When, IReadOnlyList<QuestGoal> Goals, IReadOnlyList<QuestReward> Rewards)
{
    /// <summary>1 epic, 2 main, 3 secondary, 4 that can be done again, 5 of an event; 0 for achievements.</summary>
    public int Kind { get; init; }

    /// <summary>1 to 3 for what a board of contracts gives, only for show; 0 for the rest.</summary>
    public sbyte ContractRank { get; init; }
    public const int Main = 2, Secondary = 3;

    /// <summary>The level it is for.</summary>
    public int Level { get; init; }

    /// <summary>It can be done again once it is over, when its rest and its period let it.</summary>
    public bool Repeats { get; init; }

    /// <summary>How long one has to do it, and how long until it is given again; zero is no matter.</summary>
    public TimeSpan Lasts { get; init; }
    public TimeSpan Rests { get; init; }

    /// <summary>It is a new one each time this goes by, a day or a week, counted from a date.</summary>
    public TimeSpan Period { get; init; }
    public DateTimeOffset PeriodsFrom { get; init; }

    /// <summary>
    /// Whether it was given in the period that goes on now, as its client counts them. All these times are by the clock of the client, as the date
    /// that the periods begin at: a year has no whole number of weeks, and by the real one each would begin on another day.
    /// </summary>
    public bool IsOfNow(DateTimeOffset given, DateTimeOffset now) =>
        Period <= TimeSpan.Zero || given >= PeriodsFrom + Period * Math.Floor((now - PeriodsFrom) / Period);

    /// <summary>Whether one that is done can be given again.</summary>
    public bool IsReadyAgain(DateTimeOffset given, DateTimeOffset done, DateTimeOffset now) =>
        Repeats && now >= done + Rests && (Period <= TimeSpan.Zero || !IsOfNow(given, now));

    /// <summary>Whether there is no more time for one that is not done.</summary>
    public bool IsTooLate(DateTimeOffset given, DateTimeOffset now) => (Lasts > TimeSpan.Zero && now > given + Lasts) || !IsOfNow(given, now);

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
            bool once = row.Bool();
            return new QuestReward(reward, kind, row.Ints()) { OncePerAccount = once };
        });
        int lasts = row.Int(), rests = row.Int();
        row.Bool();                                      // whether a party can share it
        bool repeats = row.Bool();
        row.Bool();
        int level = row.Int();
        row.Int();
        row.Bool();
        row.Int();
        long from = row.Long(), period = row.Long();
        row.Bool();
        row.Int();
        row.Bool();
        row.Int();
        sbyte contractRank = row.Byte();
        row.Int();
        row.Text();
        return new Quest(id, category, visible, active, when, goals, rewards) 
        {
            Kind = row.Int(), ContractRank = contractRank, Level = level, Repeats = repeats, Lasts = TimeSpan.FromSeconds(lasts), Rests = TimeSpan.FromSeconds(rests),
            Period = TimeSpan.FromSeconds(period), PeriodsFrom = DateTimeOffset.FromUnixTimeMilliseconds(from),
        };
    }
}
