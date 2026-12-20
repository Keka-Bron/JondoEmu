#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Quests;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class DecemberProtocolDungeonPlacementTests
{
    [Fact]
    public void Composed_Kardorim_group_is_in_the_tomb_and_absent_from_room_four()
    {
        // Runs against the isolated world fixture, using the same spawn initialization as startup.
        DungeonManager.Initialize();
        MobSpawnManager.InitializeAndSpawnAll();
        Assert.Equal(152834048, DungeonManager.Get(90)!.LastRoom);
        Assert.DoesNotContain(MobSpawnManager.GetMobsForMap(152833024).SelectMany(group => group.Members),
            member => member.Monster.Id == 4051);
        Assert.Single(MobSpawnManager.GetMobsForMap(152834048).SelectMany(group => group.Members),
            member => member.Monster.Id == 4051);
    }
}
#endif
