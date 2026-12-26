using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>How the client counts the time of the weather: days of two hours of ours and seasons of a week.</summary>
public static class WeatherCalendar
{
    public static readonly TimeSpan Day = TimeSpan.FromHours(2), SeasonLasts = TimeSpan.FromDays(7);
    public static readonly int DaysOfSeason = (int)(SeasonLasts / Day);

    /// <summary>The first day of the first winter.</summary>
    private static readonly DateTimeOffset First = new(1970, 1, 6, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The day it is, counted from the first one, and how much of it has gone by.</summary>
    public static (long Day, float Gone) At(DateTimeOffset now)
    {
        double days = (now - First) / Day;
        return ((long)Math.Floor(days), (float)(days - Math.Floor(days)));
    }

    public static DateTimeOffset BeginningOf(long day) => First + Day * day;

    public static Season SeasonOf(long day) => (Season)(Math.DivRem(day, DaysOfSeason).Quotient % 4);

    public static Season SeasonAt(DateTimeOffset now) => SeasonOf(At(now).Day);
}

/// <summary>
/// The weather of a territory, the same for all and always: it is drawn from the territory and the season. The client has
/// how a season is drawn, but not the numbers of each territory: ours, they are those that suit what grows there.
/// </summary>
/// <param name="Mean">The temperature of its springs.</param>
/// <param name="Chances">How often each kind of rain comes, one against the others.</param>
public sealed class Climate(int territory, float mean, IReadOnlyList<double> chances)
{
    /// <summary>Ours: the temperature where nothing cares for it, how much a season goes above and below its own, and how much warmer or colder summers and winters are.</summary>
    private const float Mild = 10, Around = 15, Apart = 8;

    /// <summary>Ours: how often it rains where nothing cares for it, and how much more there is of what what grows there likes best.</summary>
    private static readonly double[] _usual = [60, 25, 10, 5];
    private const double Liked = 40;

    /// <summary>Ours: it takes some warmth to make a storm.</summary>
    private const int WarmForStorms = 15;

    /// <summary>The client's: how many degrees there are at least and at most between the lowest and the highest of a day, and how strong the wind is.</summary>
    private const int FewestDegrees = 3, MostDegrees = 10, Gusts = 6;
    private const float StrongestWind = 0.5f;

    /// <summary>Ours: in a storm it is as strong as it can be.</summary>
    private const float StormWind = 1;

    /// <summary>The client's: when a day is at its coldest and at its warmest.</summary>
    private const float Coldest = 0.25f, Warmest = 0.583f;

    /// <summary>A day as it is drawn, before anybody changes anything.</summary>
    private sealed record Draw(float Lowest, float Highest, double Wind, double Luck, double[] Gusts);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Draw[]> _seasons = [];

    public float Mean => mean;

    public static Climate Of(Territory land, IReadOnlyDictionary<int, Resource> resources)
    {
        Resource[] growing = [.. land.Resources.Select(resources.GetValueOrDefault).OfType<Resource>()], choosy = [.. growing.Where(each => !each.LikesAnyTemperature)];
        double[] chances = [.. _usual];
        Resource[] thirsty = [.. choosy.Where(each => each.BestRain != 0)];
        foreach (Resource each in thirsty)
            chances[Math.Min(each.BestRain, 3) - 1] += Liked / thirsty.Length;
        return new Climate(land.Id, choosy.Length == 0 ? Mild : (float)choosy.Average(each => (each.Coldest + each.Warmest) / 2.0), chances);
    }

    /// <summary>Between which temperatures a season is.</summary>
    public (int Lowest, int Highest) Within(Season season)
    {
        float middle = mean + season switch { Season.Winter => -Apart, Season.Summer => Apart, _ => 0 };
        return ((int)MathF.Round(middle - Around), (int)MathF.Round(middle + Around));
    }

    private Draw DrawOf(long day)
    {
        var (season, index) = Math.DivRem(day, WeatherCalendar.DaysOfSeason);
        return _seasons.GetOrAdd(season, DrawSeason)[index];
    }

    /// <summary>A whole season, in which each day goes on from the one before, as the client has it.</summary>
    private Draw[] DrawSeason(long season)
    {
        var luck = new Random(unchecked((territory * 397) ^ (int)season));
        var (lowest, highest) = Within((Season)(season % 4));
        int Step() => (int)(FewestDegrees + luck.NextSingle() * (MostDegrees - FewestDegrees));
        var days = new Draw[WeatherCalendar.DaysOfSeason];
        for (int at = 0; at < days.Length; at++)
        {
            float low = at == 0 ? lowest + luck.NextSingle() * (highest - lowest) : Math.Max(lowest, days[at - 1].Highest - Step());
            days[at] = new Draw(low, Math.Min(highest, low + Step()), luck.NextDouble(), luck.NextDouble(), [.. Enumerable.Range(0, Gusts).Select(_ => luck.NextDouble())]);
        }

        return days;
    }

    /// <param name="bonus">What is changed of it that day; null for nothing.</param>
    public DayWeather DayOf(long day, ClimateBonus? bonus)
    {
        Draw draw = DrawOf(day);
        Season season = WeatherCalendar.SeasonOf(day);
        var (lowest, highest) = Within(season);
        int low = (int)draw.Lowest, high = (int)draw.Highest;
        int warmer = bonus is null ? 0 : (int)Math.Clamp(bonus.Warmer, lowest - low, highest - high);        // the client never lets it out of its season
        Rain rain = RainOf(draw.Luck, bonus?.Wetter ?? 1);
        if (rain == Rain.Storm && high + warmer < WarmForStorms)
            rain = Rain.Heavy;
        return new DayWeather(season, low, high, (float)draw.Wind * StrongestOf(rain), rain, warmer, bonus?.Windier ?? 0);
    }

    private static float StrongestOf(Rain rain) => rain == Rain.Storm ? StormWind : StrongestWind;

    /// <param name="wetter">How many times more it rains.</param>
    private Rain RainOf(double luck, double wetter)
    {
        double wet = chances.Skip(1).Sum(), dry = double.IsInfinity(wetter) ? 0 : chances[0] / (chances[0] + wet * wetter);
        if (luck < dry || dry >= 1)
            return Rain.None;
        double left = (luck - dry) / (1 - dry) * wet;
        for (var kind = Rain.Light; kind < Rain.Storm; kind++)
            if ((left -= chances[(int)kind]) < 0)
                return kind;
        return Rain.Storm;
    }

    /// <summary>The temperature of a moment, with nothing changed: it is coldest before dawn and warmest after noon.</summary>
    public float TemperatureAt(long day, float gone)
    {
        Draw now = DrawOf(day);
        return gone <= Coldest ? Between((DrawOf(day - 1).Highest + now.Lowest) / 2, now.Lowest, gone / Coldest)
            : gone <= Warmest ? Between(now.Lowest, now.Highest, (gone - Coldest) / (Warmest - Coldest))
            : Between(now.Highest, (DrawOf(day + 1).Lowest + now.Highest) / 2, (gone - Warmest) / (1 - Warmest));
    }

    private static float Between(float from, float to, float share) => from + (to - from) * share;

    /// <summary>How the wind blows at a moment, with what is changed of it.</summary>
    public float GustAt(DayWeather weather, long day, float gone)
    {
        float strongest = StrongestOf(weather.Rain);
        return Math.Clamp((float)DrawOf(day).Gusts[(int)(gone * (Gusts - 1))] * strongest + weather.Windier, 0, strongest);
    }
}
