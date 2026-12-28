using System.Net;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The quests the client asks for by itself when its player reaches a level.</summary>
public class ClientQuestTests
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int ColdCalling = 1229, GrimUpNorth = 1109, NoLongerGiven = 855, GivenByPeople = 1713;

    [Fact]
    public void They_are_read_from_the_events_of_the_client()
    {
        if (MapTests.Client is not { } folder)
            return;
        ILookup<int, string> asked = ClientEvent.Quests(folder);
        Assert.Equal([NoLongerGiven, GrimUpNorth, ColdCalling, 1396, 1676, 2380], asked.Select(each => each.Key).Order());
        Assert.Contains("GetInstanceId() == 504", asked[GrimUpNorth].Single());
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(99, false)]
    public async Task One_begins_at_its_level_and_no_other_can_be_asked_for(int level, bool begins)
    {
        if (MapTests.Client is not { } folder)
            return;
        using CharacterStore store = new();
        await using WakfuServer server = new(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
        server.UseClient(folder);
        server.Start();
        long id = store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 86, 7, 10)) { IsNew = false, Experience = Experience.Of(level) })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            WakfuConnection side = server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            foreach (int quest in new[] { GivenByPeople, NoLongerGiven, GrimUpNorth, ColdCalling })
                await client.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(quest).ToArray());
            await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await client.WaitForAsync("PlayedTime");
            Assert.Equal(begins, side.Quests!.Started.ContainsKey(ColdCalling));
            foreach (int quest in new[] { GivenByPeople, NoLongerGiven, GrimUpNorth })                // the last one is only for who is there
                Assert.DoesNotContain(quest, side.Quests.Started.Keys);
        }
    }
}
