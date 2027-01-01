using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Tells each player the weather of the territory it is in, as it changes, and what it will be like.</summary>
public sealed class WeatherHandler(TimeProvider clock)
{
    /// <summary>As many days as the client has room for.</summary>
    private const int DaysAhead = 5;

    private readonly ConditionalWeakTable<WakfuConnection, string> _known = [];
    private Dictionary<int, Climate> _climates = [];
    private Territories? _territories;

    /// <summary>What those who govern a territory have changed of its weather, by who looks after it, and from when until when.</summary>
    public Func<int, (ClimateBonus Bonus, DateTimeOffset Since, DateTimeOffset Until)?> ChangeOf { get; set; } = _ => null;

    /// <summary>What the operator of the server has changed, as it stands now: the weather is of the date the world is held at.</summary>
    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    private DateTimeOffset Today => new(YearOfEvents.At(clock.GetUtcNow().UtcDateTime, Rules().Calendar), TimeSpan.Zero);

    public void UseClient(string folder, Territories territories)
    {
        IReadOnlyDictionary<int, Resource> resources = Resource.All(folder);
        _territories = territories;
        // Ours: nothing grows in a capital that says how warm it likes it, so its weather goes by what grows around it.
        var around = territories.Kept.ToLookup(each => each.Land.World, each => each.Land.Resources);
        _climates = territories.Kept.ToDictionary(each => each.Protector.Id,
            each => Climate.Of(each.Land.Resources.Any(kind => resources.GetValueOrDefault(kind) is { LikesAnyTemperature: false }) ? each.Land : each.Land with { Resources = [.. around[each.Land.World].SelectMany(kinds => kinds).Distinct()] }, resources));
    }

    /// <summary>The capitals have their weather too, though nothing lives there that anybody looks after: their client keeps a place for it.</summary>
    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["WeatherRequest"] = (client, _) =>
        client.Character is { Place: var place } && _territories?.KeeperAt(place) is { } here && ForecastOf(here.Id) is { } forecast ? client.SendAsync(new WeatherHistory(forecast)) : Task.CompletedTask;

    private ClimateBonus? BonusOn(int protector, long day)
    {
        TimeSpan held = clock.GetUtcNow() - Today;               // whoever governs has bought it by the clock
        return ChangeOf(protector) is var (bonus, since, until) && until > WeatherCalendar.BeginningOf(day) + held && since < WeatherCalendar.BeginningOf(day + 1) + held ? bonus : null;
    }

    /// <summary>The weather of a territory from now on; null when there is nobody to look after it.</summary>
    public WeatherForecast? ForecastOf(int protector)
    {
        if (!_climates.TryGetValue(protector, out Climate? climate))
            return null;
        long today = WeatherCalendar.At(Today).Day;
        DayWeather[] days = [.. Enumerable.Range(0, DaysAhead).Select(ahead => climate.DayOf(today + ahead, BonusOn(protector, today + ahead)))];
        return new WeatherForecast(days, days.Select(day => day.Season).Distinct().ToDictionary(season => season, climate.Within));
    }

    private WeatherInformation? Now(int protector)
    {
        if (!_climates.TryGetValue(protector, out Climate? climate))
            return null;
        DateTimeOffset now = Today;
        var (day, gone) = WeatherCalendar.At(now);
        DayWeather today = climate.DayOf(day, BonusOn(protector, day));
        return new WeatherInformation(clock.GetUtcNow(), (int)MathF.Round(climate.TemperatureAt(day, gone)), climate.GustAt(today, day, gone), today);
    }

    /// <summary>How warm it is somewhere; null where there is no weather.</summary>
    public Rain? RainAt(Place place) => _territories?.KeeperAt(place) is { } here ? Now(here.Id)?.Day.Rain : null;

    public float? TemperatureAt(Place place) => _territories?.KeeperAt(place) is { } here && Now(here.Id) is { } now ? now.Temperature + now.Day.Warmer : null;

    /// <summary>Tells a player the weather when it is not what it was. It is said again every minute, for a client that was not ready for it.</summary>
    public async Task LookAsync(WakfuConnection client)
    {
        if (client.Character is not { Place: var place } || _territories?.KeeperAt(place) is not { } here || Now(here.Id) is not { } now)
        {
            _known.Remove(client);
            return;
        }

        string all = $"{here.Id}|{now.At.ToUnixTimeSeconds() / 60}|{now.Temperature}|{now.Gust}|{now.Day}";
        if (_known.TryGetValue(client, out string? known) && known == all)
            return;
        _known.AddOrUpdate(client, all);
        await client.SendAsync(now);
    }
}
