using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A few subarea rosters name the boss of the dungeon that opens in them: the Crackler Mountain
    /// foothills list the Maxiloubo (232), the boss of its lair, and the generated groups were led by
    /// him in the open. A dungeon's boss is taken out of the wild groups; its own rooms keep him.
    /// </summary>
    [Collection("MapManager")]
    public sealed class StrayDungeonBossTests
    {
        private const int Maxiloubo = 232;
        private const long Foothills = 88213264;   // Crackler Mountain foothills (subarea 480)
        private const long LairRoom = 155719680;   // the first room of the Maxiloubo's lair

        [Fact]
        public void The_Maxiloubo_does_not_lead_a_wild_group()
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            DungeonManager.Initialize();
            Assert.True(DungeonManager.IsBoss(Maxiloubo));
            Assert.True(MobSpawnManager.BossOutsideItsDungeon(Foothills, Maxiloubo));
        }

        [Fact]
        public void The_lair_keeps_its_boss()
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            DungeonManager.Initialize();
            if (!DungeonManager.IsRoom(LairRoom)) return;
            Assert.False(MobSpawnManager.BossOutsideItsDungeon(LairRoom, Maxiloubo));
        }

        [Fact]
        public void The_foothills_own_monsters_stay()
        {
            DungeonManager.Initialize();
            Assert.False(MobSpawnManager.BossOutsideItsDungeon(Foothills, 52));   // Arakna
        }
    }
}
