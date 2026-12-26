using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

public enum Season : byte
{
    Winter = 0,
    Spring = 1,
    Summer = 2,
    Fall = 3,
}

public enum Rain
{
    None = 0,
    Light = 1,
    Heavy = 2,
    Storm = 3,
}

/// <summary>The weather of one day of a territory.</summary>
/// <param name="Wind">From 0 to 1, as strong as it can be.</param>
/// <param name="Warmer">What those who govern there have changed of its temperature, and of its wind.</param>
public sealed record DayWeather(Season Season, int Lowest, int Highest, float Wind, Rain Rain, int Warmer = 0, float Windier = 0);

/// <summary>The weather of a territory from now on, and between which temperatures each of those seasons is.</summary>
public sealed record WeatherForecast(IReadOnlyList<DayWeather> Days, IReadOnlyDictionary<Season, (int Lowest, int Highest)> Seasons)
{
    public byte[] Pack()
    {
        WireWriter writer = new WireWriter().Byte(Days.Count);
        foreach (DayWeather day in Days)
            writer.Byte((byte)day.Season).Byte(day.Lowest).Byte(day.Highest).Short((int)(day.Wind * ushort.MaxValue)).Int((int)day.Rain).Byte(day.Warmer).Short((int)(day.Windier * short.MaxValue));
        writer.Byte(Seasons.Count);
        foreach (var (season, (lowest, highest)) in Seasons)
            writer.Byte((byte)season).Byte(lowest).Byte(highest);
        const int most = 2, each = 3;
        return writer.Raw(new byte[(most - Seasons.Count) * each]).ToArray();
    }
}

/// <summary>What the panel of the weather shows.</summary>
public sealed record WeatherHistory(WeatherForecast Forecast) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] days = Forecast.Pack();
        writer.Short(days.Length).Raw(days);
    }
}

/// <summary>The weather there is where a player is.</summary>
/// <param name="Temperature">Without what has been changed of it, which the client adds.</param>
/// <param name="Gust">The wind at this moment.</param>
public sealed record WeatherInformation(DateTimeOffset At, int Temperature, float Gust, DayWeather Day) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(At.ToUnixTimeMilliseconds()).Byte(Temperature).Float(Gust)
        .Float(Day.Lowest).Float(Day.Highest).Float(Day.Warmer).Float(Day.Wind).Float(Day.Windier).Int((int)Day.Rain);
}
