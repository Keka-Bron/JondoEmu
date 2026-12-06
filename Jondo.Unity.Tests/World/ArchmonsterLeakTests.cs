using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// An archmonster is reserved when its group is read. A group the written groups file erases
    /// (or writes over) while the world loads is gone before anybody meets it: its archmonster has
    /// to be free again, or it never stands anywhere for the rest of the run.
    /// </summary>
    [Collection("WrittenGroupsReload")]
    public class ArchmonsterLeakTests : IDisposable
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(),
                                                     "jondo-arch-leak-" + Guid.NewGuid().ToString("N") + ".json");

        public void Dispose()
        {
            try { File.Delete(_file); } catch (IOException) { }
            MobSpawnManager.InitializeAndSpawnAll();
        }

        [Fact]
        public void A_group_erased_while_loading_gives_its_archmonster_back()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            MobSpawnManager.InitializeAndSpawnAll();

            foreach (long map in MapManager.Maps.Keys.OrderBy(m => m))
            {
                if (MobSpawnManager.IsVetoed(map) || DungeonManager.IsRoom(map) || MobSpawnManager.LoadedGroups(map) == 0) continue;
                var group = MobSpawnManager.GetMobsForMap(map).FirstOrDefault(g =>
                    g.MobId <= ActorIds.PrimerMonstruo && g.Members.Any(m => Archimonsters.Is(m.Monster.Id)));
                if (group == null) continue;
                int rare = group.Members.First(m => Archimonsters.Is(m.Monster.Id)).Monster.Id;
                Assert.False(Archimonsters.IsUp(rare));          // standing on that map

                var entry = new JsonObject { ["map"] = map, ["group"] = group.MobId, ["remove"] = true };
                File.WriteAllText(_file, new JsonObject { ["groups"] = new JsonArray(entry) }.ToJsonString());
                var (_, erased) = MobSpawnManager.ApplyWrittenAtStart(_file);

                Assert.Equal(1, erased);
                Assert.True(Archimonsters.IsUp(rare), "its group is gone, so it stands nowhere and is free");
                return;
            }
        }
    }
}
