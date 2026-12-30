using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The class temples, walked by their passages alone (doors and floor cells, not the statues'
    /// ways, which only take the temple's own class or the gods' quest): every Dopeul's room is
    /// reached from outside, and every room one walks into leads back out. Several rooms had no
    /// way back at all, so a character who came for the Dopeul could not leave.
    /// </summary>
    /// <remarks>
    /// The Eliotrope and Huppermage temples are left out: they are entered through portals this
    /// walk does not follow.
    /// </remarks>
    [Collection("MapManager")]
    public sealed class ClassTempleWaysTests
    {
        private static readonly string[] Temples =
        {
            "Cra", "Ecaflip", "Eniripsa", "Enutrof", "Feca", "Foggernaut", "Forgelance", "Iop", "Masqueraider",
            "Osamodas", "Ouginak", "Pandawa", "Rogue", "Sacrier", "Sadida", "Sram", "Xelor",
        };

        private static bool Loaded()
        {
            if (MapManager.GetMapInfo(183764994) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(183764994) == null) return false;
            Interactives.Initialize();
            TeleportManager.Initialize();
            return true;
        }

        private static IEnumerable<long> Next(long map)
        {
            var seen = new HashSet<long>();
            foreach (var route in TeleportManager.On(map))
                if (seen.Add(route.DestinationMapId)) yield return route.DestinationMapId;
            for (int cell = 0; cell < 560; cell++)
                if (TeleportManager.TryGetCellTrigger(map, cell, out var floor) && seen.Add(floor.DestinationMapId))
                    yield return floor.DestinationMapId;
            // The Feca hall has no door of its own: it is left by its edges.
            foreach (string way in new[] { "left", "right", "up", "down" })
                foreach (var edge in BorderPassages.All().GetValueOrDefault((map, way)) ?? [])
                    if (seen.Add(edge.ToMap)) yield return edge.ToMap;
        }

        private static bool IsTemple(long map) => MapManager.GetMapInfo(map)?.Name?.EndsWith(" Temple") == true;
        private static bool IsClassTemple(long map) => Temples.Any(t => MapManager.GetMapInfo(map)?.Name == t + " Temple");
        private static bool IsOutside(long map) => MapManager.GetMapInfo(map) is { Outdoor: true } && !IsTemple(map);

        /// <summary>The class temples' rooms a character can walk into from outside.</summary>
        private static HashSet<long> Entered()
        {
            var entered = new HashSet<long>();
            var next = new Queue<long>();
            foreach (long map in MapManager.Maps.Keys.Where(IsOutside).ToArray())
                foreach (long to in Next(map))
                    if (IsClassTemple(to) && entered.Add(to)) next.Enqueue(to);
            while (next.Count > 0)
                foreach (long to in Next(next.Dequeue()))
                    if (IsClassTemple(to) && entered.Add(to)) next.Enqueue(to);
            return entered;
        }

        private static bool LeadsOut(long room)
        {
            var seen = new HashSet<long> { room };
            var next = new Queue<long>(seen);
            while (next.Count > 0)
                foreach (long to in Next(next.Dequeue()))
                {
                    if (IsOutside(to)) return true;
                    if (IsTemple(to) && seen.Add(to)) next.Enqueue(to);
                }
            return false;
        }

        [Fact]
        public void Every_room_walked_into_leads_back_out()
        {
            if (!Loaded()) return;
            Assert.Empty(Entered().Where(room => !LeadsOut(room)).OrderBy(room => room));
        }

        [Theory]
        [InlineData(17048578)]   // Edmondo Peule (Enutrof)
        [InlineData(183239170)]  // the Enutrof vault, where its Dopeul is fought
        [InlineData(67109888)]   // Commando Peule (Rogue)
        [InlineData(69207040)]   // Armando Peule (Masqueraider)
        [InlineData(96471552)]   // Tirando Peule (Foggernaut)
        [InlineData(177210626)]  // Phido Peule (Ouginak)
        [InlineData(183762944)]  // Brigitebardo Peule (Osamodas)
        [InlineData(183762956)]  // Orlando Peule (Iop)
        [InlineData(183763974)]  // Haïkido Peule (Eniripsa)
        [InlineData(183763980)]  // Marlonebrando Peule (Xelor)
        [InlineData(183764994)]  // Juhdo Peule (Feca)
        [InlineData(183765002)]  // Bernardo Peule (Cra)
        [InlineData(183766020)]  // Ricardo Peule (Ecaflip)
        [InlineData(183767050)]  // Makdo Peule (Sacrier)
        [InlineData(183768066)]  // Ninetainedo Peule (Sram)
        [InlineData(183768076)]  // Dodo Peule (Sadida)
        [InlineData(183769090)]  // Bushido Peule (Pandawa)
        [InlineData(226493185)]  // Mikado Peule (Forgelance)
        public void The_Dopeuls_room_is_reached_from_outside_and_left(long room)
        {
            if (!Loaded()) return;
            Assert.Contains(room, Entered());
            Assert.True(LeadsOut(room));
        }

        [Fact]
        public void The_Feca_entrance_door_opens_on_the_hall_and_the_statue_room_on_both()
        {
            if (!Loaded()) return;
            Assert.True(TeleportManager.TryGet(183764992, 511715, out var door));
            Assert.Equal((183764996L, 86), (door!.DestinationMapId, door.DestinationCellId));
            // The statue room's two arrows are two ways: back to the Dopeul, and out to the hall.
            Assert.True(TeleportManager.TryGet(183764998, 511617, out var back));
            Assert.Equal(183764994L, back!.DestinationMapId);
            Assert.True(TeleportManager.TryGet(183764998, 511618, out var hall));
            Assert.Equal((183764996L, 86), (hall!.DestinationMapId, hall.DestinationCellId));
        }
    }
}
