using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Answers what the conditions of quests and conversations ask about a player and its world.</summary>
/// <param name="day">The date that what is of a season goes by; that of now unless it is held somewhere else.</param>
public sealed class PlayerQuestions(WakfuConnection client, QuestBook book, QuestLog log, Func<long> kamas, DateTime now, DateTime day)
{
    /// <summary>The hero that is asked about, with what it carries and wears, when it is not the character that its player leads.</summary>
    public (Characters.WakfuCharacter Character, Items.Belongings? Bags, Builds.CharacterBuilds? Builds)? Hero { get; init; }

    /// <summary>What a hero has eaten or drunk and still lasts, with its levels.</summary>
    public Func<long, IReadOnlyList<(int State, int Level)>> LastingOf { get; init; } = _ => [];

    /// <summary>The level of a state it is in; null when it is not.</summary>
    private int? StateOf(int id) => Hero is { } hero ? LastingOf(hero.Character.Id).Where(each => each.State == id).Select(each => (int?)each.Level).FirstOrDefault()
        : client.States.TryGetValue(id, out var state) ? state.Level : null;

    /// <summary>The same of whom it talks to, when that is who is asked about.</summary>
    private int? StateIn(int id, string? whose) => whose != Target ? StateOf(id) : client.TargetStates.TryGetValue(id, out int level) ? level : null;

    /// <summary>Whether it is of a guild, which a hero may be without whoever leads it.</summary>
    internal bool InGuild { get; init; } = client.Guild.Id != 0;
    internal Func<bool> OgrestDown { get; init; } = () => false;

    /// <summary>Whether it takes part in the environmental quest of where it is.</summary>
    internal Func<bool> TakesPart { get; init; } = () => false;
    public Func<int, int> CraftLevel { get; init; } = _ => 0;

    /// <summary>Whether somebody has begun a craft: its client only knows of those.</summary>
    public Func<int, bool> HasCraft { get; init; } = _ => false;
    public Func<int, bool> KnowsRecipe { get; init; } = _ => false;
    public Func<int, bool> HasEmote { get; init; } = _ => false;
    public Func<IReadOnlyCollection<int>, int> MonstersHere { get; init; } = _ => 0;
    public Func<bool> IsFighting { get; init; } = () => false;
    public Func<bool> IsInRanch { get; init; } = () => false;
    public Func<int, bool> CanBridge { get; init; } = _ => false;

    /// <summary>What the machines ask about: bonuses of the guild, ranks of the troupe and of the fights between players, and cosmetics that one has.</summary>
    public Func<int, bool> HasGuildBonus { get; init; } = _ => false;
    public Func<int> CompanyRank { get; init; } = () => 0;
    public Func<int> MeritRank { get; init; } = () => 0;

    /// <summary>How full of wakfu it is, in hundredths; less than none is stasis (eQb and ePB).</summary>
    public Func<int> Gauge { get; init; } = () => 0;
    public Func<int, bool> HasCosmetic { get; init; } = _ => false;

    /// <summary>The territory it is in, if it is in one, and how whoever looks after it finds it.</summary>
    public Func<Protector?> Territory { get; init; } = () => null;
    public Func<Protector, Protocol.Messages.Satisfaction> Mood { get; init; } = _ => Protocol.Messages.Satisfaction.WantsNothing;
    public Func<int, bool> HasCompanion { get; init; } = _ => false;
    public Func<long, bool> IsHavenWorld { get; init; } = _ => false;
    public Func<long, bool> IsBattleground { get; init; } = _ => false;

    /// <summary>Told the name of what is asked and not known, which counts as zero.</summary>
    public Action<string>? Unknown { get; init; }

    private double NotKnown(string name)
    {
        Unknown?.Invoke(name);
        return 0;
    }

    /// <summary>What it has done for each nation, or against it.</summary>
    public Func<int, int> NationScore { get; init; } = _ => 0;

    /// <summary>The client knows these worlds by their numbers, and the highest level there is.</summary>
    private const int HavenBag = 9, AdminJail = 725, HighestLevel = 245;

    private const int Nothing = -1;

    private const string CompanionsOn = "companions.enabled";

    /// <summary>How the conditions of conversations call who is talked to.</summary>
    private const string Target = "target";

    /// <summary>Ours: the hours of the day.</summary>
    private const int Dawn = 6, Dusk = 21;

    private const int SecondsOfADay = 24 * 60 * 60;

    /// <summary>Ours: a player is new until the level its first quest as one asks for.</summary>
    private const int LastOfNew = 52;

    public bool Holds(string criterion) => Criterion.Holds(criterion, Answer);

    /// <summary>Enforce story-only branches of a teleporter. Leave unrelated transport rules to Travels.</summary>
    internal bool AllowsStoryExit(string condition)
    {
        if (!condition.Contains("IsAchievement", StringComparison.OrdinalIgnoreCase))
            return true;
        bool storyOnly = true;
        bool allowed = Criterion.Holds(condition, (name, args) =>
        {
            if (name is "isachievementrunning" or "isachievementactive" or "isachievementcomplete" or "isachievementobjectivecomplete")
                return Answer(name, args);
            storyOnly = false;
            return 0;
        }, inspectAll: true);
        return !storyOnly || allowed;
    }

    /// <summary>Whether somebody has a quest, finished or not.</summary>
    public bool Has(int quest) => log.Started.ContainsKey(quest) || log.Finished.ContainsKey(quest) || book.Quests.GetValueOrDefault(quest)?.StartsActive == true;

    /// <summary>Whether a condition speaks of a quest that somebody has been given and has not finished.</summary>
    public bool IsAbout(string criterion)
    {
        const string asked = "IsAchievement";
        for (int at = criterion.IndexOf(asked, StringComparison.Ordinal); at >= 0; at = criterion.IndexOf(asked, at + 1, StringComparison.Ordinal))
            if (criterion.IndexOf('(', at) is > 0 and var open && criterion.IndexOf(')', open) is > 0 and var close && int.TryParse(criterion.AsSpan(open + 1, close - open - 1), out int number)
                && (criterion.AsSpan(at).StartsWith("IsAchievementObjectiveComplete") ? book.OfGoal.GetValueOrDefault(number)?.Id ?? 0 : number) is var quest && log.Started.ContainsKey(quest) && !log.Finished.ContainsKey(quest))
                return true;
        return false;
    }

    public bool IsRunning(int quest) => Has(quest) && !log.Finished.ContainsKey(quest);

    /// <summary>What a condition asks about the player, by the name of the question in small letters.</summary>
    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        int first = given.Count > 0 ? (int)given[0].Number : 0;
        string? text = given.Select(each => each.Text).FirstOrDefault(each => each is not null);
        var character = Hero?.Character ?? client.Character!;
        int level = Experience.LevelAt(character.Experience);
        return name switch
        {
            "isachievementrunning" => Yes(IsRunning(first)),
            "isachievementactive" => Yes(Has(first)),
            "isachievementcomplete" => Yes(log.Finished.ContainsKey(first)),
            "isachievementobjectivecomplete" => Yes(log.Goals.Contains(first)),
            "getglobalvariable" when first == 2 && text == "ogrest_is_down" => Yes(OgrestDown()),
            "ischallengeuser" => Yes(TakesPart()),
            "getachievementvariable" => text is null ? 0 : log.Variables.GetValueOrDefault(text),
            "getachievementcategoryrunningcount" => Of(first).Count(quest => log.Started.ContainsKey(quest.Id) && !log.Finished.ContainsKey(quest.Id)),
            "getachievementcategoryactivecount" => Of(first).Count(quest => log.Started.ContainsKey(quest.Id)),
            "getachievementcategorycompletecount" => Of(first).Count(quest => log.Finished.ContainsKey(quest.Id)),
            "getachievementcategorycount" => Of(first).Count(),
            "getachievementcategorycanberesetcount" => Of(first).Count(quest => Answer("canresetachievement", [new CriterionValue(quest.Id, null)]) != 0),
            "hasstate" => Yes(StateIn(first, text) is { } state && (given.Count(each => each.Text is null) < 2 || state == (int)given[1].Number)),
            "hasstatefromlevel" => Yes(StateIn(first, text) is { } state && (given.Count(each => each.Text is null) < 2 || state >= (int)given[1].Number)),
            "getstatelevel" => StateOf(first) ?? Nothing,
            "ishero" => Yes(Hero is not null),
            "isinhavenbag" => Yes(character.Place.World == HavenBag),
            "isinadminjail" => Yes(character.Place.World == AdminJail),
            "isinnationjail" => Yes(Prison.IsOne(character.Place.World)),
            "getjailinstanceid" => Prison.WorldOf(first),
            "isdungeon" => Yes(client.Run is not null),
            "getguildlevel" => client.Guild.Level,
            "hasguildbonus" => Yes(HasGuildBonus(first)),
            "getcompanyrank" => CompanyRank(),
            "getwakfugauge" => Gauge(),
            "getstasisgauge" => -Gauge(),
            "haspvprank" => Yes(MeritRank() >= first),   // or a better one (eQM)
            "hascosmeticid" => Yes(HasCosmetic(first)),
            "getcrimescore" => NationScore(given.Count > 0 ? first : character.Nation),
            "getplayermaxlevel" => HighestLevel,
            "hasworldproperty" => Yes(client.States.Values.Any(state => state.Properties.Contains(first))),
            "getcharacinpct" => 100,                     // out of a fight everybody is whole
            "getbattlegroundterritoryid" => -1,
            "getpvpstate" => (int)client.Pact,
            "getreallevel" or "getlevel" => level,
            "geteffectivelevel" => (Hero is { } member ? member.Builds : client.Builds)?.Current.LevelAt(level) ?? level,
            "getinstanceid" => character.Place.World,
            "getx" => text == Target ? client.TalksTo.X : character.Place.X,
            "gety" => text == Target ? client.TalksTo.Y : character.Place.Y,
            "getnationid" => character.Nation,
            "isbreed" => Yes(given.Any(each => each.Text is { } breed && Breeds.GetValueOrDefault(breed) == character.Breed)),
            "isbreedid" => Yes(given.Any(each => each.Text is null && (int)each.Number == character.Breed)),
            "getitemquantity" => given.Where(each => each.Text is null).Sum(each => (Hero is { } hero ? hero.Bags : client.Belongings)?.Count((int)each.Number) ?? 0),
            "hasequipmentid" => Yes((Hero is { } hero ? hero.Builds : client.Builds)?.Worn.Any(each => given.Any(one => one.Text is null && (int)one.Number == each.Item.Kind)) == true),
            "getequipment" => (Hero is { } hero ? hero.Builds : client.Builds)?.Worn.Where(each => each.Position == first).Select(each => (double)each.Item.Kind).DefaultIfEmpty(Nothing).First() ?? Nothing,
            "getkamascount" => kamas(),
            "getcraftlevel" => CraftLevel(first),
            "isknownrecipe" => Yes(given.Count > 1 && KnowsRecipe((int)given[1].Number)),
            "hasemote" => Yes(HasEmote(first)),
            "isinguild" => Yes(InGuild),
            "isinfight" => Yes(IsFighting()),
            "isinranch" => Yes(IsInRanch()),
            "canbuildbridge" => Yes(CanBridge(first)),
            "isadmin" => Yes(client.Account?.Staff == true),
            "isday" => Yes(now.Hour is >= Dawn and < Dusk),
            "isseason" => Yes(Enum.TryParse(text, ignoreCase: true, out Protocol.Messages.Season season) && season == World.WeatherCalendar.SeasonAt(new DateTimeOffset(day, TimeSpan.Zero))),
            "getdungeondifficulty" => client.Run?.Level ?? 0,
            "getdate" => given.Count >= 3 ? Date(given) : Seconds(day),
            "isafter" => Yes(Seconds(day) >= Date(given)),
            "isbefore" => Yes(Seconds(day) <= Date(given)),
            "getmonth" => day.Month,
            "getdayintervalsince" => Math.Truncate((Seconds(day) - Date(given)) / SecondsOfADay),
            "getinstancelevelmax" => client.Run?.Sheet.MaxLevel ?? 0,
            "getmonstercountinzone" => MonstersHere([.. given.Select(each => (int)each.Number)]),
            "getbellaphonelineagelevel" => LineageLevel(log, first),
            "canresetachievement" => Yes(!Has(first) || log.Finished.TryGetValue(first, out long done) && book.Quests.GetValueOrDefault(first)?.IsReadyAgain(
                DateTimeOffset.FromUnixTimeMilliseconds(log.Started.GetValueOrDefault(first)) + (day - now), DateTimeOffset.FromUnixTimeMilliseconds(done) + (day - now), new DateTimeOffset(day, TimeSpan.Zero)) == true),
            "issex" => Yes(text == (character.Sex == 1 ? "female" : "male")),
            "hascraft" => Yes(HasCraft(first)),
            "isnewplayer" => Yes(level <= LastOfNew),
            "getlastinstanceid" => client.CameFrom ?? character.Place.World,
            "ishavenworld" => Yes(IsHavenWorld(character.Place.World)),
            "isbattleground" => Yes(IsBattleground(character.Place.World)),
            "hasunlockedcompanion" => Yes(HasCompanion(first)),
            "getterritoryid" => Territory()?.Zone ?? Nothing,
            "getsatisfactionlevel" => Territory() is { } land ? (int)Mood(land) : Nothing,
            "hasmonstersatisfaction" => Yes(Territory()?.Monsters.Any(each => each.Family == first) == true),   // what is wanted there (eQI, eQO)
            "hasresourcesatisfaction" => Yes(Territory()?.Resources.Any(each => each.Family == first) == true),
            "getbooleansystemconfiguration" => Yes(text == CompanionsOn),     // the client's own defaults: these are, and it is no server for trials
            "isneoserver" => 0,
            _ => NotKnown(name),
        };
    }

    /// <summary>The quests of the six lineages of the Bellaphones, three of each one after another: each one done is a level.</summary>
    private const int FirstLineage = 5815, LineageSteps = 3, Lineages = 6;

    public static int LineageLevel(QuestLog log, int lineage) =>
        Enumerable.Range(FirstLineage + (lineage - 1) * LineageSteps, LineageSteps).Count(log.Finished.ContainsKey);

    internal static Func<int, int> LineagesOf(QuestLog log) => lineage => LineageLevel(log, lineage);

    /// <summary>The dragon that a quest is of; zero for the others.</summary>
    internal static int LineageOf(int quest) => quest is >= FirstLineage and < FirstLineage + Lineages * LineageSteps ? (quest - FirstLineage) / LineageSteps + 1 : 0;

    private IEnumerable<Quest> Of(int category) => book.Quests.Values.Where(quest => quest.Category == category);

    /// <summary>Day, month and year, and perhaps hours, minutes and seconds.</summary>
    private static double Date(IReadOnlyList<CriterionValue> given)
    {
        int At(int which) => which < given.Count ? (int)given[which].Number : 0;
        return DateTime.DaysInMonth(Math.Clamp(At(2), 1, 9999), Math.Clamp(At(1), 1, 12)) is var last
            ? Seconds(new DateTime(Math.Clamp(At(2), 1, 9999), Math.Clamp(At(1), 1, 12), Math.Clamp(At(0), 1, last)).AddHours(At(3)).AddMinutes(At(4)).AddSeconds(At(5))) : 0;
    }

    /// <summary>Whether some days are on, when that is all that a condition asks.</summary>
    internal static bool IsTime(string criterion, DateTime day) => Criterion.Holds(criterion, (name, given) => name switch
    {
        "isafter" => Yes(Seconds(day) >= Date(given)),
        "isbefore" => Yes(Seconds(day) <= Date(given)),
        _ => 0,
    });

    private static double Seconds(DateTime time) => (time - DateTime.UnixEpoch).TotalSeconds;

    private static double Yes(bool value) => value ? 1 : 0;

    /// <summary>The names the conditions give to the breeds.</summary>
    private static readonly Dictionary<string, int> Breeds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FECA"] = 1, ["OSAMODAS"] = 2, ["ENUTROF"] = 3, ["SRAM"] = 4, ["XELOR"] = 5, ["ECAFLIP"] = 6, ["ENIRIPSA"] = 7, ["IOP"] = 8, ["CRA"] = 9,
        ["SADIDA"] = 10, ["SACRIER"] = 11, ["PANDAWA"] = 12, ["ROUBLARD"] = 13, ["ZOBAL"] = 14, ["OUGINAK"] = 15, ["STEAMER"] = 16, ["SOUL"] = 17, ["ELIOTROPE"] = 18,
        ["HUPPERMAGE"] = 19, ["BELLAPHONE"] = 20,
    };
}
