using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class DungeonBossRoomTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Kardorim_stays_in_his_tomb_even_without_usable_corridor_destinations(bool walked)
    {
        var dungeon = new DungeonManager.Dungeon { Id = 90 };
        dungeon.Rooms.AddRange([152829952, 152830976, 152832000, 152833024, 152834048]);
        var names = new Dictionary<long, string>
        {
            [152829952] = "Kardorim's Crypt - First Room",
            [152830976] = "Kardorim's Crypt - Second Room",
            [152832000] = "Kardorim's Crypt - Third Room",
            [152833024] = "Kardorim's Crypt - Fourth Room",
            [152834048] = "Kardorim's Crypt - Kardorim's Tomb",
        };
        Assert.Equal(152834048, DungeonManager.ResolveBossRoom(dungeon, names, 0, walked, 152833024));
        DungeonManager.OrderRoom(dungeon, names, [], []);
        Assert.Equal(152834048, dungeon.LastRoom);
        Assert.Equal(152835072, DungeonExitRooms.AfterBoss(152834048)!.MapId);
        Assert.Null(DungeonExitRooms.AfterBoss(152833024));
    }

    [Fact]
    public void Another_dungeon_does_not_inherit_Kardorims_explicit_boss_room()
    {
        var dungeon = new DungeonManager.Dungeon { Id = 123456 };
        dungeon.Rooms.AddRange([152833024, 152834048]);
        Assert.Equal(152833024, DungeonManager.ResolveBossRoom(dungeon, [], 152833024, false, 0));
    }
}
