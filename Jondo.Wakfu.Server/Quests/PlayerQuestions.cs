using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>Answers what the conditions of quests and conversations ask about a player and its world.</summary>
public sealed class PlayerQuestions(WakfuConnection client, QuestBook book, QuestLog log, Func<long> kamas, DateTime now)
{
    public Func<int, int> CraftLevel { get; init; } = _ => 0;
    public Func<int, bool> KnowsRecipe { get; init; } = _ => false;
    public Func<int, bool> HasEmote { get; init; } = _ => false;
    public Func<IReadOnlyCollection<int>, int> MonstersHere { get; init; } = _ => 0;
    public Func<bool> IsFighting { get; init; } = () => false;
    public Func<bool> IsInRanch { get; init; } = () => false;
    public Func<int, bool> CanBridge { get; init; } = _ => false;

    /// <summary>Ours: the hours of the day.</summary>
    private const int Dawn = 6, Dusk = 21;

    public bool Holds(string criterion) => Criterion.Holds(criterion, Answer);

    /// <summary>Whether somebody has a quest, finished or not.</summary>
    public bool Has(int quest) => log.Started.ContainsKey(quest) || log.Finished.ContainsKey(quest) || book.Quests.GetValueOrDefault(quest)?.StartsActive == true;

    public bool IsRunning(int quest) => Has(quest) && !log.Finished.ContainsKey(quest);

    /// <summary>What a condition asks about the player, by the name of the question in small letters.</summary>
    public double Answer(string name, IReadOnlyList<CriterionValue> given)
    {
        int first = given.Count > 0 ? (int)given[0].Number : 0;
        string? text = given.Select(each => each.Text).FirstOrDefault(each => each is not null);
        var character = client.Character!;
        int level = Experience.LevelAt(character.Experience);
        return name switch
        {
            "isachievementrunning" => Yes(IsRunning(first)),
            "isachievementactive" => Yes(Has(first)),
            "isachievementcomplete" => Yes(log.Finished.ContainsKey(first)),
            "isachievementobjectivecomplete" => Yes(log.Goals.Contains(first)),
            "getachievementvariable" => text is null ? 0 : log.Variables.GetValueOrDefault(text),
            "getachievementcategoryrunningcount" => Of(first).Count(quest => log.Started.ContainsKey(quest.Id) && !log.Finished.ContainsKey(quest.Id)),
            "getachievementcategoryactivecount" => Of(first).Count(quest => log.Started.ContainsKey(quest.Id)),
            "getachievementcategorycompletecount" => Of(first).Count(quest => log.Finished.ContainsKey(quest.Id)),
            "getachievementcategorycount" => Of(first).Count(),
            "hasstate" => Yes(client.States.ContainsKey(first)),
            "hasworldproperty" => Yes(client.States.Values.Any(state => state.Properties.Contains(first))),
            "getcharacinpct" => 100,                     // out of a fight everybody is whole
            "getbattlegroundterritoryid" => -1,
            "getpvpstate" => (int)client.Pact,
            "getreallevel" or "getlevel" => level,
            "getinstanceid" => character.Place.World,
            "getx" => character.Place.X,
            "gety" => character.Place.Y,
            "getnationid" => character.Nation,
            "isbreed" => Yes(given.Any(each => each.Text is { } breed && Breeds.GetValueOrDefault(breed) == character.Breed)),
            "isbreedid" => Yes(given.Any(each => each.Text is null && (int)each.Number == character.Breed)),
            "getitemquantity" => client.Belongings?.Count(first) ?? 0,
            "hasequipmentid" => Yes(client.Builds?.Worn.Any(each => each.Item.Kind == first) == true),
            "getkamascount" => kamas(),
            "getcraftlevel" => CraftLevel(first),
            "isknownrecipe" => Yes(given.Count > 1 && KnowsRecipe((int)given[1].Number)),
            "hasemote" => Yes(HasEmote(first)),
            "isinguild" => Yes(client.Guild.Id != 0),
            "isinfight" => Yes(IsFighting()),
            "isinranch" => Yes(IsInRanch()),
            "canbuildbridge" => Yes(CanBridge(first)),
            "isadmin" => Yes(client.Account?.Staff == true),
            "isday" => Yes(now.Hour is >= Dawn and < Dusk),
            "isseason" => Yes(Enum.TryParse(text, ignoreCase: true, out Protocol.Messages.Season season) && season == World.WeatherCalendar.SeasonAt(new DateTimeOffset(now, TimeSpan.Zero))),
            "getdungeondifficulty" => client.Run?.Level ?? 0,
            "getdate" => given.Count >= 3 ? Date(given) : Seconds(now),
            "isafter" => Yes(Seconds(now) >= Date(given)),
            "isbefore" => Yes(Seconds(now) <= Date(given)),
            "getmonth" => now.Month,
            "getinstancelevelmax" => client.Run?.Sheet.MaxLevel ?? 0,
            "getmonstercountinzone" => MonstersHere([.. given.Select(each => (int)each.Number)]),
            "isnewplayer" => 0,
            _ => 0,
        };
    }

    private IEnumerable<Quest> Of(int category) => book.Quests.Values.Where(quest => quest.Category == category);

    /// <summary>Day, month and year, and perhaps hours, minutes and seconds.</summary>
    private static double Date(IReadOnlyList<CriterionValue> given)
    {
        int At(int which) => which < given.Count ? (int)given[which].Number : 0;
        return DateTime.DaysInMonth(Math.Clamp(At(2), 1, 9999), Math.Clamp(At(1), 1, 12)) is var last
            ? Seconds(new DateTime(Math.Clamp(At(2), 1, 9999), Math.Clamp(At(1), 1, 12), Math.Clamp(At(0), 1, last)).AddHours(At(3)).AddMinutes(At(4)).AddSeconds(At(5))) : 0;
    }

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
