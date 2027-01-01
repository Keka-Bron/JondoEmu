using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The weather of the territories.</summary>
public sealed class WeatherTests
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>A moment of a spring, at which every territory has always the same weather.</summary>
    private sealed class Stopped(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset _noon = new(2026, 12, 24, 12, 30, 0, TimeSpan.Zero);

    private static Climate Mild(int territory) => new(territory, 10, [60, 25, 10, 5]);

    [Fact]
    public void Time_goes_as_the_client_counts_it()
    {
        Assert.Equal(84, WeatherCalendar.DaysOfSeason);
        var first = new DateTimeOffset(1970, 1, 6, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal((0L, 0f), WeatherCalendar.At(first));
        Assert.Equal((13L, 0.75f), WeatherCalendar.At(first.AddHours(27.5)));
        Assert.Equal([Season.Winter, Season.Spring, Season.Summer, Season.Fall, Season.Winter], Enumerable.Range(0, 5).Select(week => WeatherCalendar.SeasonAt(first.AddDays(7 * week + 6.99))));
    }

    [Fact]
    public void A_day_is_always_the_same_and_each_territory_has_its_own()
    {
        long today = WeatherCalendar.At(_noon).Day;
        long[] days = [.. Enumerable.Range(0, 1000).Select(ahead => today + ahead)];
        DayWeather[] once = [.. days.Select(day => Mild(56601).DayOf(day, null))];
        Climate again = Mild(56601);
        Assert.Equal(once, days.Reverse().Select(day => again.DayOf(day, null)).Reverse());
        Assert.NotEqual(once, days.Select(day => Mild(56401).DayOf(day, null)));
        Assert.All(once, day =>
        {
            var (lowest, highest) = again.Within(day.Season);
            Assert.True(day.Lowest >= lowest && day.Highest <= highest && day.Lowest <= day.Highest && day.Wind is >= 0 and <= 1, $"{day}");
            Assert.True(day.Rain != Rain.Storm || day.Highest >= 15);
        });
        Assert.Equal(4, once.Select(day => day.Rain).Distinct().Count());
        Assert.InRange(once.Count(day => day.Rain == Rain.None), 500, 700);
        Assert.True(once.Where(day => day.Season == Season.Summer).Average(day => day.Highest) > once.Where(day => day.Season == Season.Winter).Average(day => day.Highest) + 8);

        // Coldest before dawn, warmest after noon, and it goes on from one day to the next.
        float[] hours = [.. Enumerable.Range(0, 1001).Select(at => again.TemperatureAt(today, Math.Min(at / 1000f, 0.9999f)))];
        Assert.Equal((250, 583), (Array.IndexOf(hours, hours.Min()), Array.IndexOf(hours, hours.Max())));
        Assert.InRange(Math.Abs(again.TemperatureAt(today + 1, 0) - hours[^1]), 0, 0.1f + Math.Abs(once[1].Highest - once[0].Highest + once[1].Lowest - once[0].Lowest) + 1);
    }

    [Fact]
    public void The_rain_that_is_bought_comes()
    {
        Climate climate = Mild(56601);
        long[] days = [.. Enumerable.Range(0, 500).Select(day => WeatherCalendar.At(_noon).Day + day)];
        int Dry(int bonus) => days.Count(day => climate.DayOf(day, new ClimateBonus(bonus, 1, 0, 0, 0)).Rain == Rain.None);
        Assert.Equal((0, days.Length), (Dry(21), Dry(22)));
        Assert.True(Dry(8) < Dry(15) && Dry(15) < Dry(18) && Dry(18) < Dry(16) && Dry(16) < Dry(10));
    }

    [Fact]
    public void The_client_is_told_in_its_own_bytes()
    {
        var day = new DayWeather(Season.Fall, -5, 12, 0.5f, Rain.Heavy, -3, 0.2f);
        var writer = new WireWriter();
        new WeatherInformation(DateTimeOffset.FromUnixTimeMilliseconds(5), -2, 0.25f, day).Write(writer);
        var now = new WireReader(writer.ToArray());
        Assert.Equal((5L, -2, 0.25f), (now.Long(), (int)(sbyte)now.Byte(), now.Float()));
        Assert.Equal((-5f, 12f, -3f, 0.5f, 0.2f, 2, 0), (now.Float(), now.Float(), now.Float(), now.Float(), now.Float(), now.Int(), now.Left));

        // The client keeps 68 bytes for it, however many seasons there are.
        byte[] history = new WeatherForecast([day, day, day, day, day], new Dictionary<Season, (int, int)> { [Season.Fall] = (-10, 20) }).Pack();
        Assert.Equal("05" + string.Concat(Enumerable.Repeat("03FB0C7FFF00000002FD1999", 5)) + "0103F614" + "000000", Convert.ToHexString(history));
    }

    [Fact]
    public async Task Whoever_governs_changes_the_weather_of_its_territory_and_of_no_other()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, new Stopped(_noon));
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var maps = new WorldMaps(folder);
        var territories = new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds));
        var lists = ClimateBonus.Lists(folder);
        Protector protector = territories.All.Select(each => each.Protector).First(each => each.Nation != 0 && lists[each.Climates].Count > 1);
        Protector other = territories.All.Select(each => each.Protector).First(each => each.Nation != 0 && each.Id != protector.Id);
        Place Ground(Protector whose) => territories.Of(territories.LandOf(whose).World).First(each => each.Protector.Id == whose.Id).Ground[0];

        async Task<(FakeClient Client, long Id)> EnterAsync(string login, string name, Protector where)
        {
            long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], Ground(where)) { IsNew = false, Nation = where.Nation })!.Id;
            (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("WeatherInformation");
            return (client, id);
        }

        static async Task<byte[]> AskAsync(FakeClient client)
        {
            await client.SayAsync("WeatherRequest", WorldChannel, []);
            WireReader answer = await client.WaitForAsync("WeatherHistory");
            Assert.Equal(68, answer.Short());
            return answer.Rest();
        }

        static int[] WarmerOf(byte[] days) => [.. Enumerable.Range(0, 5).Select(day => (int)(sbyte)days[1 + day * 12 + 9])];

        store.Storage.Lands.Save(new Land(protector.Id) { Kamas = 40_000 });             // before it begins: it reads each one once
        server.UseClient(folder);
        server.Start();
        (FakeClient governor, long governorId) = await EnterAsync(FakeAccounts.Staff, "Belnador", protector);
        (FakeClient neighbour, _) = await EnterAsync("other", "Selmaris", other);
        using (governor)
        using (neighbour)
        {
            byte[] before = await AskAsync(governor), away = await AskAsync(neighbour);
            Assert.Equal(new int[5], WarmerOf(before));
            WireWriter Of() => new WireWriter().Int(protector.Id);
            TerritoryTests.Window window = await TerritoryTests.AskAsync(governor, protector.Id, "ProtectorManagementRequest", Of());
            Assert.Equal(before, window.Weather);
            Assert.Equal(lists[protector.Climates], window.Climates.Select(each => each.Bonus));
            var (bonus, _, uid, price) = window.Climates.First(each => ClimateBonus.All(folder)[each.Bonus].Warmer < 0);

            Assert.All((await TerritoryTests.AskAsync(governor, protector.Id, "ProtectorPurchaseRequest", Of().Long(0).Long(uid))).Climates, each => Assert.Equal(-1, each.Since));     // it does not govern yet
            store.Storage.Nations.Govern(protector.Nation, new InOffice(governorId, _noon, "", 0));
            await TerritoryTests.AskAsync(governor, protector.Id, "ProtectorBudgetRequest", Of().Int(price).Byte((byte)LandFund.Climate));
            window = await TerritoryTests.AskAsync(governor, protector.Id, "ProtectorPurchaseRequest", Of().Long(0).Long(uid));
            Assert.Equal((0, _noon.ToUnixTimeMilliseconds()), (window.Funds[LandFund.Climate], window.Climates.Single(each => each.Bonus == bonus).Since));

            byte[] after = await AskAsync(governor);
            Assert.Equal(after, window.Weather);
            Assert.All(WarmerOf(after), degrees => Assert.True(degrees <= 0));
            Assert.Contains(WarmerOf(after), degrees => degrees < 0);
            Assert.Equal(away, await AskAsync(neighbour));
        }

        Assert.Equal(_noon, store.Storage.Lands.Find(protector.Id)?.Climate?.Since);
    }

    /// <summary>Its client has a place for it by the portrait of who looks after the city, and a window.</summary>
    [Fact]
    public async Task There_is_weather_in_the_capitals_too()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, new Stopped(_noon));
        server.UseClient(folder);
        server.Start();
        var bonta = new Place(1136, 1, 26, -50);
        long id = store.Add(new WakfuCharacter(0, 5, "Belnador", 8, [1, 2], bonta) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "other");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("WeatherInformation");
            // Its window looks for the territory by the last number it has been told, and breaks without it.
            WireReader living = await client.WaitForAsync("Ecosystem");
            int land = living.Int();
            const int bontarians = 31;
            Assert.Equal(bontarians, Protector.All(folder).Where(each => each.Zone == land).MaxBy(each => each.Id)?.Nation);
            Assert.Equal((4, 0, 4, 0), (living.Int(), living.Int(), living.Int(), living.Int()));
            await client.SayAsync("WeatherRequest", WorldChannel, []);
            Assert.Equal(68, (await client.WaitForAsync("WeatherHistory")).Short());
        }
    }

    [Fact]
    public void Territories_kept_before_there_was_weather_are_still_read()
    {
        string connection = $"Data Source=lands-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(connection);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE WakfuLands (Protector INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL, ForChallenges INTEGER NOT NULL, ForClimate INTEGER NOT NULL, ForSpecies INTEGER NOT NULL,
                Tax REAL NOT NULL, Granted INTEGER, Challenges TEXT NOT NULL, Monsters TEXT NOT NULL, Resources TEXT NOT NULL);
            INSERT INTO WakfuLands VALUES (180, 50, 1, 2, 3, 0.2, NULL, '', '772', '')
            """;
        command.ExecuteNonQuery();
        var lands = new SqliteLands(connection);
        Land old = lands.Find(180)!;
        Assert.Equal((50L, 2L, null, 772), (old.Kamas, old.Funds[LandFund.Climate], old.Climate, old.Monsters.Single()));
        lands.Save(old with { Climate = new BoughtClimate(20, _noon) });
        Assert.Equal(new BoughtClimate(20, _noon), new SqliteLands(connection).Find(180)!.Climate);
    }

    [Fact]
    public async Task A_plant_grows_slower_in_the_cold_and_as_fast_as_the_server_wants()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var maps = new WorldMaps(folder);
        float? temperature = null;
        var rules = new WakfuRules();
        await using var fields = new ResourceFields(folder, maps, new WorldElements(folder), new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds)), new Population(), new Stopped(_noon)) { Rules = () => rules, TemperatureAt = _ => temperature };
        const int world = 527;
        Resource kind = fields.In(world).Select(each => each.Kind).First(each => !each.LikesAnyTemperature);
        async Task<double> SecondsAsync(float? now)
        {
            GrowingResource there = fields.In(world).First(each => each.Kind == kind);
            temperature = now;
            await fields.ClearAsync([there]);
            return ((await fields.PlantAsync(kind.Id, there.Place))!.GrowsAt - _noon).TotalSeconds;
        }

        int more = (kind.Warmest - kind.Coldest) / 2;
        foreach (var (now, seconds) in new (float?, double)[] { (null, 90), (kind.Coldest, 90), (kind.Coldest - 1, 180), (kind.Coldest - more - 1, 360), (kind.Warmest + more + 1, 360) })
            Assert.Equal(seconds, await SecondsAsync(now));
        rules = new WakfuRules { GrowthBonusPercent = 200 };
        Assert.Equal(30, await SecondsAsync(null));
        Assert.Equal(1, Resource.All(folder).Values.First(each => each.Kind == ResourceKind.Ore).SlownessAt(-40));
    }

    [Fact]
    public async Task A_disconnection_during_a_territory_update_does_not_stop_other_updates()
    {
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync((IPEndPoint)door.LocalEndpoint);
        await second.ConnectAsync((IPEndPoint)door.LocalEndpoint);
        var players = new Population();
        WakfuConnection Player(TcpClient socket, short world) => new(socket, ProtocolProfile.For("1.94.3"))
        {
            Character = new WakfuCharacter(world, world, "Visitor", 8, [], new Place(world, 0, 0, 0)),
        };
        var leaving = Player(first, 1);
        await players.EnterAsync(leaving);
        await players.EnterAsync(Player(second, 2));
        await using var updates = new EcosystemHandler(players, new HandClock());
        int sent = 0;
        updates.Looked = (client, _, _) =>
        {
            if (client == leaving)
                throw new IOException("Connection closed during weather update");
            sent++;
            return Task.CompletedTask;
        };
        await updates.RefreshAsync();
        await updates.RefreshAsync();
        Assert.Equal(2, sent);
        await Assert.ThrowsAsync<IOException>(() => updates.LookAsync(leaving));
    }

    [Fact]
    public async Task A_condition_can_ask_for_the_season()
    {
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)door.LocalEndpoint).Port);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3")) { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(527, 0, 0, 0)) };
        foreach (Season season in Enum.GetValues<Season>())
        {
            var asked = new PlayerQuestions(client, null!, null!, () => 0, DateTime.UtcNow, new DateTime(1970, 1, 7, 0, 0, 0, DateTimeKind.Utc).AddDays(7 * (int)season));
            foreach (Season each in Enum.GetValues<Season>())
                Assert.Equal(each == season, asked.Holds($"IsSeason(\"{each.ToString().ToUpperInvariant()}\")"));
        }
    }
}
