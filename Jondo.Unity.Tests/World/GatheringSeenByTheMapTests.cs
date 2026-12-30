using System.Linq;
using System.Threading.Tasks;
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

/// <summary>
/// A resource is one for everybody: a player who already stood on the map sees it taken while another gathers it and
/// after, not whole and out of reach.
/// </summary>
[Collection("MapManager")]
public class GatheringSeenByTheMapTests
{
    private const long Gatherer = 8_810_100_290, Watcher = Gatherer + 1, Map = 30670857;
    private const int Element = 495388;

    [Fact]
    public async Task Another_player_on_the_map_sees_the_resource_busy_then_taken()
    {
        if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        Assert.True(Resources.TryGet(Map, Element, out var resource));
        int instance = Interactives.SkillInstanceOf(Element);
        Forget();
        await using var gatherer = await ClientPipe.OpenAsync(Gatherer, Gatherer, Map, "Map-Miner");
        await using var watcher = await ClientPipe.OpenAsync(Watcher, Watcher, Map, "Map-Watcher");
        foreach (var pipe in new[] { gatherer, watcher })
        {
            pipe.Session.State.Jobs[resource.JobId] = new() { JobId = resource.JobId, Experience = Jobs.Floor(10) };
            pipe.Session.State.CellId = MapManager.GetNearestWalkableCell(Map, resource.Cell);
        }
        try
        {
            using (await gatherer.Session.EnterTurnAsync())
                await GatheringHandler.GatherAsync(gatherer.Session, Element, resource.SkillId, instance);

            await Seen(ResourceState.Busy);
            // When the gathering is over (three seconds), it is taken for the one who watched too.
            await Seen(ResourceState.Depleted);
            Assert.Equal(ResourceState.Depleted, Resources.StateOf(Map, Element));
            await watcher.Quiet();
        }
        finally
        {
            using (await gatherer.Session.EnterTurnAsync()) gatherer.Session.State.CancelHarvest();
            Resources.Initialize();
            Forget();
        }

        async Task Seen(ResourceState state)
        {
            Assert.Equal(new StatedElement(Element, resource.Cell, (int)state, false),
                (await watcher.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
            var declared = (await watcher.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
            Assert.Equal(Element, declared.ElementId);
            Assert.Empty(declared.EnabledSkills);
            Assert.Equal(resource.SkillId, Assert.Single(declared.DisabledSkills).SkillId);
        }
    }

    /// <summary>
    /// The reach of a gathering is its skill's range: ten cells for a fish, one for an ore. The client walks to the
    /// nearest free cell of a resource nobody can get to and asks all the same.
    /// </summary>
    [Fact]
    public async Task A_resource_out_of_reach_is_refused_and_stays_whole()
    {
        if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
        SkillManager.Initialize();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        const long fishingMap = 134915;
        var fish = Assert.Single(Resources.On(fishingMap), r => r.Cell == 523);
        Assert.True(SkillManager.TryGet(fish.SkillId, out var fishing));
        Assert.Equal(10, fishing.Range);
        Assert.False(GatheringHandler.InReach(178, fish));
        Assert.True(Resources.TryGet(Map, Element, out var ore));
        Assert.Equal(1, SkillManager.TryGet(ore.SkillId, out var mining) ? mining.Range : 0);
        Assert.True(GatheringHandler.InReach(MapManager.GetNearestWalkableCell(Map, ore.Cell), ore));

        await using var fisher = await ClientPipe.OpenAsync(Gatherer, Gatherer, fishingMap, "Map-Fisher");
        fisher.Session.State.Jobs[fish.JobId] = new() { JobId = fish.JobId, Experience = Jobs.Floor(200) };
        fisher.Session.State.CellId = 178;
        using (await fisher.Session.EnterTurnAsync())
            await GatheringHandler.GatherAsync(fisher.Session, fish.ElementId, fish.SkillId, Interactives.SkillInstanceOf(fish.ElementId));
        Assert.Equal(fish.ElementId, (await fisher.NextEvent<InteractiveUseErrorEvent>()).ElementId);
        Assert.Equal(ResourceState.Full, Resources.StateOf(fishingMap, fish.ElementId));
        Assert.Null(fisher.Session.State.Harvest);
    }

    /// <summary>
    /// Two players click the same ore, and the second arrives when the first is already at it: his client waits for
    /// an answer to the use it asked for, and would not walk or click again without one.
    /// </summary>
    [Fact]
    public async Task Whoever_comes_second_is_answered()
    {
        if (!MapManager.WalkableCells.ContainsKey(Jail.MapId)) MapManager.Initialize();
        SkillManager.Initialize();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        Assert.True(Resources.TryGet(Map, Element, out var ore));
        var held = Resources.TryHold(ore, Watcher);
        Assert.NotNull(held);
        try
        {
            await using var second = await ClientPipe.OpenAsync(Gatherer, Gatherer, Map, "Map-Second");
            second.Session.State.Jobs[ore.JobId] = new() { JobId = ore.JobId, Experience = Jobs.Floor(200) };
            second.Session.State.CellId = MapManager.GetNearestWalkableCell(Map, ore.Cell);
            using (await second.Session.EnterTurnAsync())
                await GatheringHandler.GatherAsync(second.Session, Element, ore.SkillId, Interactives.SkillInstanceOf(Element));
            Assert.Equal(Element, (await second.NextEvent<InteractiveUseErrorEvent>()).ElementId);
            Assert.Null(second.Session.State.Harvest);
        }
        finally { Resources.Release(held!); }
    }

    private static void Forget()
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CharacterItems WHERE CharacterId IN ($a, $b); " +
                              "DELETE FROM AccountJobs WHERE AccountId IN ($a, $b);";
        command.Parameters.AddWithValue("$a", Gatherer);
        command.Parameters.AddWithValue("$b", Watcher);
        command.ExecuteNonQuery();
    }
}
