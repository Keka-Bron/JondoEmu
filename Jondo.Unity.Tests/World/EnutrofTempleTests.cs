using System.Collections.Generic;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Enutrof temple of Astrub: back from the Dopeul in the vault, a character went round
    /// 17048582 and 17048578, every door of the latter leading on and none back to the entrance.
    /// </summary>
    [Collection("MapManager")]
    public sealed class EnutrofTempleTests
    {
        private const long Outside = 185862661;
        private const long Entrance = 17048576;
        private const long Hall = 17048578;
        private const long Vault = 183239170;

        private static bool Loaded()
        {
            if (MapManager.GetMapInfo(Vault) == null) MapManager.Initialize();
            return MapManager.GetMapInfo(Vault) != null;
        }

        [Theory]
        [InlineData(504845)]
        [InlineData(504846)]
        public void The_halls_bottom_arrows_lead_back_to_the_entrance(int element)
        {
            if (!Loaded()) return;
            Interactives.Initialize();
            TeleportManager.Initialize();
            Assert.True(TeleportManager.TryGet(Hall, element, out var t));
            Assert.Equal((Entrance, 311), (t!.DestinationMapId, t.DestinationCellId));
        }

        [Fact]
        public void From_the_vault_the_doors_lead_out()
        {
            if (!Loaded()) return;
            Interactives.Initialize();
            TeleportManager.Initialize();

            var seen = new HashSet<long> { Vault };
            var next = new Queue<long>(seen);
            while (next.Count > 0)
            {
                long map = next.Dequeue();
                foreach (var element in Interactives.ElementsOf(map))
                    if (TeleportManager.TryGet(map, element.Id, out var t) && seen.Add(t!.DestinationMapId))
                        next.Enqueue(t.DestinationMapId);
            }

            Assert.Contains(Entrance, seen);
            Assert.Contains(Outside, seen);
        }
    }
}
