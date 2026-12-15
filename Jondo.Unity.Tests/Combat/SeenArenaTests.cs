using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// An arena seen in a video of the official game («seen» in content/fights/arenas.json): no
    /// capture covers the map, and the rule's hash took another arena of the subarea.
    /// </summary>
    /// <remarks>In the MapManager collection because ResolveArenaMapId reads MapManager's tables.</remarks>
    [Collection("MapManager")]
    public class SeenArenaTests
    {
        private const long ApplesMeadow = 190580740, ApplesArena = 190710788, HashedArena = 190710784;

        /// <summary>
        /// «C'est pour ta pomme» (1971): the apple thieves are fought by their cart at [7,-10] on
        /// 190710788, the board the video shows (https://youtu.be/UTBvYmjoP0w?t=420), not on
        /// 190710784, which the hash took.
        /// </summary>
        [Fact]
        public void The_apple_thieves_are_fought_on_the_arena_the_video_shows()
        {
            MeasuredArenas.Forget();
            Assert.Equal(ApplesArena, MeasuredArenas.Of(ApplesMeadow));
            // Seen, not measured: the captures' count is unchanged.
            Assert.Equal(8, MeasuredArenas.Count);

            if (MapManager.GetMapInfo(ApplesArena) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(ApplesArena) == null) return;   // no world data

            Assert.Equal(ApplesArena, MapManager.ResolveArenaMapId(ApplesMeadow));
            Assert.NotEqual(HashedArena, MapManager.ResolveArenaMapId(ApplesMeadow));
        }
    }
}
