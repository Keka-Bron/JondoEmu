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

    [Theory]
    [InlineData(9, false)]
    [InlineData(190, true)]
    public async Task Each_day_there_is_a_quest_that_is_done_at_the_altar(int level, bool offered)
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        const string login = "meridian", name = "Norwen";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], new Place(436, 3, 2, 0)) { IsNew = false, Experience = Experience.Of(level) })!.Id;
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
        }
    }
}
