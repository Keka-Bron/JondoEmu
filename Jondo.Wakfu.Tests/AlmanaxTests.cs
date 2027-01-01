using System.Text.Json;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class AlmanaxTests
{
    private const int Token = 14168;

    /// <summary>The client asks the web whose day it is, and that is where the quest of the day has its name from.</summary>
    [Fact]
    public async Task The_day_is_told_at_the_port_of_the_game()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        using var web = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/json/Ankama/v5/") };

        using JsonDocument day = JsonDocument.Parse(await web.GetStringAsync("Almanax/GetEvent?lang=es&date=2026-12-30%2005%3A29%3A11%2C170"));
        Assert.Equal(12, day.RootElement.GetProperty("month").GetProperty("month").GetInt32());
        JsonElement said = day.RootElement.GetProperty("event");
        Assert.Equal("Almanax", said.GetProperty("boss_name").GetString());
        Assert.Contains("Almanax", said.GetProperty("boss_text").GetString());
        Assert.DoesNotContain("\\n", said.GetProperty("boss_text").GetString());

        foreach (string other in new[] { "Almanax/GetEvent?lang=es&date=today", "Money/OgrinsAmount", "../../../world.db" })
            Assert.Equal(System.Net.HttpStatusCode.NotFound, (await web.GetAsync(other)).StatusCode);

        // The game goes on at the same port.
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "meridian");
        client.Dispose();
    }

    /// <summary>
    /// The hall of the temple has a passage that leads each season to another part of the room of the seasons, and that has the door of its garden: there, at the end of the
    /// path over the pond, is the altar.
    /// </summary>
    [Theory]
    [InlineData("SPRING", 441)]
    [InlineData("SUMMER", 438)]
    [InlineData("FALL", 439)]
    [InlineData("WINTER", 440)]
    public void In_the_garden_of_every_season_the_altar_is_at_the_end_of_the_path(string season, long garden)
    {
        if (MapTests.Client is not { } folder)
            return;
        const long hall = 436, seasons = 437;
        var maps = new WorldMaps(folder);
        var elements = new WorldElements(folder);
        var ways = Teleporter.All(folder);
        IEnumerable<TeleporterExit> From(long world, int x, int y, int near) => elements.Of(world).Values
            .Where(each => each.Kind == ElementKind.Teleporter && Math.Abs(each.X - x) <= near && Math.Abs(each.Y - y) <= near).SelectMany(each => ways[int.Parse(each.Parameter)].Exits);
        TeleporterExit room = Assert.Single(From(hall, 2, -4, 0), exit => exit.Criterion == $"IsSeason(\"{season}\")");
        Assert.Equal(seasons, room.World);
        TeleporterExit door = Assert.Single(From(seasons, room.X, room.Y, 9), exit => exit.World != hall);
        Assert.Equal(garden, door.World);

        Npc[] altars = [.. NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Where(npc => npc.Kind == Residents.AlmanaxAltar)];
        Assert.Equal([438L, 439, 440, 441], altars.Select(npc => npc.World).Order());
        Npc altar = Assert.Single(altars, npc => npc.World == garden);
        bool IsFloor(int x, int y) => maps.At(garden, x, y).Any(floor => floor.Walkable && floor.Altitude == altar.Altitude);
        // It is on the flower in the middle of the pond: the path comes to it from one side, and there is water on the others.
        Assert.True(IsFloor(altar.X, altar.Y) && IsFloor(altar.X, altar.Y + 1));
        Assert.False(IsFloor(altar.X + 1, altar.Y) || IsFloor(altar.X - 1, altar.Y) || IsFloor(altar.X, altar.Y - 1));
        HashSet<(int, int)> seen = [(door.X, door.Y)];
        Queue<(int X, int Y)> left = new(seen);
        while (left.TryDequeue(out var at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (IsFloor(at.X + dx, at.Y + dy) && seen.Add((at.X + dx, at.Y + dy)))
                    left.Enqueue((at.X + dx, at.Y + dy));
        Assert.Contains((altar.X, altar.Y + 1), seen);
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(190, true)]
    public async Task Each_day_there_is_a_quest_that_is_done_at_the_altar(int level, bool offered)
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var clock = new HandClock();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        const string login = "meridian", name = "Norwen";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], new Place(441, 8, 9, 12)) { IsNew = false, Experience = Experience.Of(level) })!.Id;
        int Tokens() => store.Storage.Items.Of(id).Where(item => item.Kind == Token).Sum(item => item.Quantity);
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            WakfuConnection? Here() => server.Parts.Population.Everybody().SingleOrDefault(each => each.Character?.Id == id);
            for (int tries = 0; tries < 100 && Here() is null; tries++)
                await Task.Delay(50);
            WakfuConnection player = Here()!;
            for (int tries = 0; tries < 50 && offered && !player.Quests!.Started.ContainsKey(QuestHandler.Almanax); tries++)
                await Task.Delay(50);
            Assert.Equal(offered, player.Quests!.Started.ContainsKey(QuestHandler.Almanax));
            if (!offered)
                return;

            await server.Parts.Quests.UsedAsync(player, 26910);         // the boat to the temple is no altar
            Assert.Equal(0, Tokens());

            long altar = server.Parts.Residents.IdOf(Residents.AlmanaxAltar);
            for (int times = 0; times < 2; times++)                     // once a day
                await client.SayAsync("NpcActionRequest", 3, new WireWriter().Long(altar).Long(230).ToArray());
            for (int tries = 0; tries < 100 && Tokens() == 0; tries++)
                await Task.Delay(50);
            await Task.Delay(200);
            Assert.Equal(1, Tokens());
            Assert.True(player.Quests.Finished.ContainsKey(QuestHandler.Almanax));

            // The next day there is another, whether one has come in anew or not.
            clock.Ahead = TimeSpan.FromDays(1);
            await client.SayAsync("NpcActionRequest", 3, new WireWriter().Long(altar).Long(230).ToArray());
            for (int tries = 0; tries < 100 && Tokens() < 2; tries++)
                await Task.Delay(50);
            Assert.Equal(2, Tokens());
        }
    }
}
