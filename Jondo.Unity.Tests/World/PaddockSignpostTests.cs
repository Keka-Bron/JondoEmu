using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The signposts between the six paddocks of the Breeder Village (540843-540848), the only thing to press on
/// those maps besides the paddock's own gate: the client's world graph gives each paddock a skill of its own,
/// «Teletransportación 1» (459, the sixth paddock) to «6» (464, the first), and asks a breeder's level.
/// </summary>
[Collection("MapManager")]
public class PaddockSignpostTests
{
    private const long First = 73532673, Second = 73533185;
    private const int Signpost = 540843, SecondSignpost = 540844, Breeder = 79;

    private static void LoadWorld()
    {
        MapManager.Initialize();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Resources.Initialize();
        InteractiveWays.Forget();
        InteractiveRegistry.Initialize();
    }

    private static int[] Offered(long map, int element)
        => Assert.Single(MapInteractiveMessages.Snapshot(map, 0).Elements, e => e.ElementId == element)
                 .EnabledSkills.Select(s => s.SkillId).Order().ToArray();

    [Theory]
    [InlineData(1, new int[0])]
    [InlineData(40, new[] { 463 })]
    [InlineData(200, new[] { 459, 460, 461, 462, 463 })]
    public async Task The_signpost_offers_the_paddocks_of_the_breeders_level(int level, int[] open)
    {
        LoadWorld();
        const long id = 8_812_302_200;
        await using var player = await ClientPipe.OpenAsync(id + level, id + level, First, "Breeder");
        using var scope = SessionContext.Push(player.Session);
        player.Session.State.Jobs[Breeder] = new JobExperience.Progress { JobId = Breeder, Experience = JobExperience.Floor(level) };
        Assert.Equal(open, Offered(First, Signpost));
        // Back to the first paddock asks for nothing, whatever the level.
        Assert.Contains(464, Offered(Second, SecondSignpost));
    }

    [Fact]
    public async Task A_way_the_level_opens_leads_to_its_paddock_and_one_it_does_not_stays_shut()
    {
        LoadWorld();
        const long id = 8_812_302_300;
        await using var player = await ClientPipe.OpenAsync(id, id, First, "Breeder");
        using var scope = SessionContext.Push(player.Session);
        player.Session.State.Jobs[Breeder] = new JobExperience.Progress { JobId = Breeder, Experience = JobExperience.Floor(40) };
        var sign = InteractiveRegistry.OnMap(First).Single(i => i.Element.Id == Signpost);
        await InteractiveWaysHandler.UseAsync(player.Session, sign, sign.Actions.Single(a => a.SkillId == 459));
        Assert.Equal(First, player.Session.State.MapId);
        await InteractiveWaysHandler.UseAsync(player.Session, sign, sign.Actions.Single(a => a.SkillId == 463));
        Assert.Equal(Second, player.Session.State.MapId);
    }
}
