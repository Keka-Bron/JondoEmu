using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using Jobs = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public class HavenBagHarvestTests
{
    private const long Character = 8_810_100_190, Host = Character + 1, Map = 30670857;
    private const int Element = 495388, Iron = 312;

    private static Resources.Resource LoadWorld()
    {
        if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        Merkasako.Initialize();
        HavenBagStore.Initialize();
        Assert.NotEqual(0, Merkasako.MapOfTheme(Merkasako.DefaultTheme));
        Assert.NotNull(MapManager.GetMapInfo(Merkasako.MapOfTheme(Merkasako.DefaultTheme)));
        Assert.True(Resources.TryGet(Map, Element, out var resource));
        Assert.Equal(Iron, resource.ItemId);
        return resource;
    }

    private static void Prepare(ClientPipe pipe, Resources.Resource resource)
    {
        pipe.Session.State.CharacterLevel = MerkasakoHandler.MinimumLevel;
        pipe.Session.State.Jobs[resource.JobId] = new() { JobId = resource.JobId, Experience = Jobs.Floor(10) };
        pipe.Session.State.CellId = MapManager.GetNearestWalkableCell(Map, resource.Cell);
        HavenBagStore.SetCurrentRoom(pipe.Session.CharacterId, 0);
        HavenBagStore.SetRoomTheme(pipe.Session.CharacterId, 0, Merkasako.DefaultTheme);
    }

    private static async Task StartHarvest(ClientPipe pipe, Resources.Resource resource)
    {
        await GatheringHandler.GatherAsync(pipe.Session, Element, resource.SkillId, Interactives.SkillInstanceOf(Element));
        Assert.Equal(ResourceState.Busy, Resources.StateOf(Map, Element));
        Assert.Equal(Element, (await pipe.NextEvent<StatedElementUpdatedEvent>()).StatedElement.ElementId);
        Assert.Equal(Element, (await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!.ElementId);
        Assert.Equal(new InteractiveUsedEvent(false, Element, Resources.GatherTenths, resource.SkillId, pipe.Session.CharacterId),
            await pipe.NextEvent<InteractiveUsedEvent>());
        Assert.NotNull(pipe.Session.State.Harvest);
    }

    private static async Task EnterBag(ClientPipe pipe)
    {
        using var context = SessionContext.Push(pipe.Session);
        await MerkasakoHandler.EnterFromOutsideAsync(pipe.ToClient, ConnectionProtocol.Push(Op.Jbn));
    }

    private static async Task ReadEntry(ClientPipe pipe, long expectedMap)
    {
        // In particular, the interactive completion must have preceded both of these frames.
        await pipe.Next(Op.Jsd);
        var loaded = ProtoMessage.Parse(await pipe.Next(Op.Jru));
        Assert.Equal(expectedMap, loaded.Fields.Single(f => f.FieldNumber == 2).VarIntValue);
        await pipe.Next(Op.Lqu);
        await pipe.NextEvent<ZaapKnownListEvent>();
        await pipe.Next(Op.Jbf);
    }

    private static async Task ReadExit(ClientPipe pipe)
    {
        await pipe.Next(Op.Jsd);
        await pipe.Next(Op.Kml);
        await pipe.Next(Op.Kmp);
        var loaded = ProtoMessage.Parse(await pipe.Next(Op.Jru));
        Assert.Equal(Map, loaded.Fields.Single(f => f.FieldNumber == 2).VarIntValue);
        await pipe.Next(Op.Lqu);
        await pipe.NextEvent<ZaapKnownListEvent>();
    }

    private static async Task ReadHarvestReward(ClientPipe pipe, Resources.Resource resource)
    {
        Assert.Equal(InteractiveUseMessages.Ended(Element), await pipe.NextEvent<InteractiveUseEndedEvent>());
        var item = (await pipe.NextEvent<ObjectAddedEvent>()).Object.Item;
        Assert.Equal(Iron, item.Gid);
        Assert.True(item.Quantity > 0);
        await pipe.NextEvent<InventoryWeightEvent>();
        Assert.Equal(new ObtainedItemEvent(Iron, item.Quantity), await pipe.NextEvent<ObtainedItemEvent>());
        var xp = Assert.Single((await pipe.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
        Assert.Equal(resource.JobId, xp.JobId);
        Assert.Equal(new StatedElement(Element, resource.Cell, (int)ResourceState.Depleted, false),
            (await pipe.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
        await pipe.NextEvent<InteractiveElementUpdatedEvent>();
        Assert.Equal(item.Quantity, Assert.Single(DatabaseManager.LoadInventory(Character)).Quantity);
        Assert.Equal(xp.JobXp, DatabaseManager.LoadJobExperience(Character)[resource.JobId]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Entering_a_bag_ends_the_harvest_before_unloading_the_map_and_allows_gathering_again(bool invited)
    {
        var resource = LoadWorld();
        Forget();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "Harvest-Bag");
        await using var host = await ClientPipe.OpenAsync(Host, Host, 191105026, "Bag-Host");
        Prepare(pipe, resource);
        host.Session.State.CharacterLevel = MerkasakoHandler.MinimumLevel;
        HavenBagStore.SetCurrentRoom(Host, 0);
        HavenBagStore.SetRoomTheme(Host, 0, Merkasako.DefaultTheme);
        try
        {
            // The packet loop serializes these operations. Hold its turn so the delayed harvest
            // cannot complete while the test arranges the same H-key transition.
            using (await pipe.Session.EnterTurnAsync())
            {
                await StartHarvest(pipe, resource);
                if (invited)
                {
                    using (SessionContext.Push(host.Session))
                        await MerkasakoHandler.InviteAsync(host.ToClient,
                            ConnectionProtocol.Push(Op.Jbb, Pb.New().Var(1, Character).Build()));
                    await pipe.Next(Op.Jbh);
                    using (SessionContext.Push(pipe.Session))
                        await MerkasakoHandler.AnswerInvitationAsync(pipe.ToClient,
                            ConnectionProtocol.Push(Op.Jas, Pb.New().Var(2, 1).Build()));
                    await host.Next(Op.Jat);
                }
                else await EnterBag(pipe);

                Assert.True(Merkasako.IsHavenBag(pipe.Session.MapId));
                Assert.Equal(invited ? Host : 0, pipe.Session.State.HavenBagOwnerId);
                Assert.Equal(InteractiveUseMessages.Ended(Element), await pipe.NextEvent<InteractiveUseEndedEvent>());
                await ReadEntry(pipe, pipe.Session.MapId);
                Assert.Null(pipe.Session.State.Harvest);
                Assert.Equal(ResourceState.Full, Resources.StateOf(Map, Element));
                Assert.Equal(Jobs.Floor(10), pipe.Session.State.Jobs[resource.JobId].Experience);
                Assert.Empty(DatabaseManager.LoadInventory(Character));
                Assert.Empty(DatabaseManager.LoadJobExperience(Character));

                await EnterBag(pipe); // H again returns to the mine.
                Assert.Equal(Map, pipe.Session.MapId);
                await ReadExit(pipe);
                // The old timer still exists. It must not end, spend or cancel this new harvest.
                await StartHarvest(pipe, resource);
            }
            await ReadHarvestReward(pipe, resource);
            using (await pipe.Session.EnterTurnAsync())
                Assert.Null(pipe.Session.State.Harvest);
            await pipe.Quiet();
        }
        finally
        {
            using var turn = await pipe.Session.EnterTurnAsync();
            pipe.Session.State.CancelHarvest();
            Forget();
        }
    }

    [Fact]
    public async Task Refused_bag_entry_leaves_the_current_harvest_running()
    {
        var resource = LoadWorld();
        Forget();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "Young-Miner");
        Prepare(pipe, resource);
        pipe.Session.State.CharacterLevel = MerkasakoHandler.MinimumLevel - 1;
        try
        {
            using (await pipe.Session.EnterTurnAsync())
            {
                await StartHarvest(pipe, resource);
                var harvest = pipe.Session.State.Harvest;
                await EnterBag(pipe);
                // This unchanged denial still uses the legacy information writer in both profiles.
                Assert.Equal(ConnectionProtocol.BuildInfoMessage(1, 468), await pipe.Next(Op.Lqn));
                Assert.Equal(Map, pipe.Session.MapId);
                Assert.Same(harvest, pipe.Session.State.Harvest);
                Assert.Equal(ResourceState.Busy, Resources.StateOf(Map, Element));
                Assert.Equal(0, pipe.Session.State.HavenBagEntryMapId);
            }
            await ReadHarvestReward(pipe, resource);
        }
        finally
        {
            using var turn = await pipe.Session.EnterTurnAsync();
            pipe.Session.State.CancelHarvest();
            Forget();
        }
    }

    [Fact]
    public async Task Entering_without_a_harvest_does_not_emit_an_unmatched_completion()
    {
        var resource = LoadWorld();
        Forget();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "Idle-Miner");
        Prepare(pipe, resource);
        try
        {
            using (await pipe.Session.EnterTurnAsync()) await EnterBag(pipe);
            Assert.True(Merkasako.IsHavenBag(pipe.Session.MapId));
            await ReadEntry(pipe, pipe.Session.MapId);
            await pipe.Quiet();
        }
        finally { Forget(); }
    }

    private static void Forget()
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $id; " +
                              "DELETE FROM CharacterJobs WHERE CharacterId = $id; " +
                              "DELETE FROM HavenBagRooms WHERE CharacterId IN ($id, $host); " +
                              "DELETE FROM HavenBag WHERE CharacterId IN ($id, $host);";
        command.Parameters.AddWithValue("$id", Character);
        command.Parameters.AddWithValue("$host", Host);
        command.ExecuteNonQuery();
    }
}
