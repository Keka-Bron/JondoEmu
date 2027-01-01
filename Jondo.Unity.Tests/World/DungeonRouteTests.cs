using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Every dungeon can be walked from its door to its door (issue 557, where a tester did forty-two by hand):
    /// somebody or something lets one in, each room leads to the next up to the boss's, behind it somebody who is
    /// there for every winner offers the way out (or the client's own door is), and out is where one came in.
    /// What is not so is listed below with its reason; a dungeon that gets mended must leave the list.
    /// </summary>
    [Collection("MapManager")]
    public sealed class DungeonRouteTests
    {
        private sealed record World(Dictionary<long, int[]> Npcs, Dictionary<long, NpcDialogue[]> Trees);

        private static World Load()
        {
            MapManager.Initialize();
            Interactives.Initialize();
            TeleportManager.Initialize();
            DungeonManager.Initialize();
            DungeonExitRooms.Forget();
            var npcs = NpcSpawnContent.Load(Paths.WorldNpcsJson, Paths.ContentFile(NpcSpawnContent.AuthoredFile), null,
                                            Paths.WorldNpcsDerivedJson, Paths.ContentFile(NpcSpawnContent.OfficialFile)).Values;
            return new World(
                npcs.Where(n => string.IsNullOrWhiteSpace(n.Criterion)).GroupBy(n => n.MapId)
                    .ToDictionary(g => g.Key, g => g.Select(n => n.NpcId).Distinct().ToArray()),
                npcs.Select(n => (n.MapId, n.NpcId)).Distinct().Select(n => (n.MapId, Tree: NpcDialogues.For(n.NpcId, n.MapId)))
                    .Where(n => n.Tree != null).GroupBy(n => n.MapId).ToDictionary(g => g.Key, g => g.Select(n => n.Tree!).ToArray()));
        }

        private static IEnumerable<DungeonManager.Dungeon> Ordinary()
            => DungeonManager.All.Values.Where(d => d.Rooms.Count > 0 && Expeditions.CatalogueKey(d.Name) == null).OrderBy(d => d.Id);

        /// <summary>The maps one can walk to from that one: its elements, its cells and its NPCs' replies.</summary>
        private static HashSet<long> From(World world, long map)
        {
            var next = TeleportManager.On(map).Select(r => r.DestinationMapId).ToHashSet();
            for (int cell = 0; cell < 560; cell++)
                for (var route = TeleportManager.TryGetCellTrigger(map, cell, out var found) ? found : null; route != null; route = route.Otherwise)
                    next.Add(route.DestinationMapId);
            if (world.Trees.TryGetValue(map, out var trees))
                next.UnionWith(trees.SelectMany(t => t.Lines).SelectMany(l => l.Choices).Select(c => c.TeleportsTo).Where(m => m != 0));
            return next;
        }

        [Fact]
        public void Every_dungeon_has_a_way_in()
        {
            var world = Load();
            var shut = new List<string>();
            foreach (var d in Ordinary())
            {
                long door = d.DoorMapId != 0 ? d.DoorMapId : d.EntranceMapId;
                bool keeper = d.EntranceMapId != 0 && DungeonManager.AtEntrance(d.EntranceMapId) != null && world.Npcs.ContainsKey(door);
                bool led = world.Trees.Values.SelectMany(t => t).SelectMany(t => t.Lines).SelectMany(l => l.Choices)
                                .Any(c => c.TeleportsTo == d.FirstRoom || (c.Dungeon == d.Id && c.Door.Length > 0));
                bool passage = TeleportManager.All.Any(r => r.DestinationMapId == d.FirstRoom && !d.Rooms.Contains(r.SourceMapId));
                bool key = d.Required.Count > 0 && DungeonManager.KeyedInto(d.Required[0].Item, d.FirstRoom) != null && world.Npcs.ContainsKey(d.EntranceMapId) is false;
                if (!keeper && !led && !passage && !key) shut.Add($"{d.Id} {d.Name}: nobody at {door} and nothing leads to {d.FirstRoom}");
            }
            Assert.True(shut.Count == 0, string.Join("\n", shut));
        }

        [Fact]
        public void Every_dungeon_leads_from_its_first_room_to_its_boss()
        {
            var world = Load();
            var broken = new List<string>();
            foreach (var d in Ordinary())
            {
                var seen = new HashSet<long> { d.FirstRoom };
                var open = new Queue<long>(seen);
                while (open.Count > 0)
                {
                    long room = open.Dequeue();
                    var next = From(world, room);
                    // A fight won leads on by itself; a room only crossed needs its door.
                    if (!d.EmptyRooms.Contains(room) && DungeonManager.NextRoom(d, room) is > 0 and var after) next.Add(after);
                    if (d.Hub is { } hub && hub.AfterAWin(room, d.Rooms.Where(r => r != room).ToList()) is { } back) next.Add(back.Map);
                    foreach (long map in next) if (d.Rooms.Contains(map) && seen.Add(map)) open.Enqueue(map);
                }
                if (!seen.Contains(d.LastRoom)) broken.Add($"{d.Id} {d.Name}: from {d.FirstRoom} one reaches {string.Join(", ", seen)} and not {d.LastRoom}");
            }
            Assert.True(broken.Count == 0, string.Join("\n", broken));
        }

        [Fact]
        public void After_every_boss_somebody_offers_the_way_out()
        {
            var world = Load();
            var alone = new List<string>();
            foreach (var d in Ordinary().Where(d => !NobodyAfterTheBoss.ContainsKey(d.Id)))
            {
                var room = DungeonExitRooms.AfterBoss(d.LastRoom);
                if (room == null || room.Dungeon != d.Id) { alone.Add($"{d.Id} {d.Name}: no room after {d.LastRoom}"); continue; }
                if (room.Npc == 0)
                {
                    if (!From(world, room.MapId).Any(m => !DungeonManager.IsRoom(m))) alone.Add($"{d.Id} {d.Name}: nobody and no door of the client's in {room.MapId}");
                    continue;
                }
                if (!NotAlwaysThere.Contains(d.Id) && world.Npcs.GetValueOrDefault(room.MapId)?.Contains(room.Npc) != true)
                    alone.Add($"{d.Id} {d.Name}: {room.Npc} is not in {room.MapId} for everybody");
                // His conversation there is not the one of the door: Krunchie gave the winners his talk of the way in.
                var tree = NpcDialogues.For(room.Npc, room.MapId);
                bool leaves = room.Replies.Count > 0 || tree?.Lines.Any(l => l.Choices.Any(c => c.TeleportsTo != 0)) == true;
                if (!leaves) alone.Add($"{d.Id} {d.Name}: {room.Npc} offers no way out of {room.MapId}");
                if (tree != null && tree.Lines.SelectMany(l => l.Choices).Any(c => c.Reply != 0 && !room.Replies.Contains(c.Reply)
                        && DungeonDoor.For(room.Npc) is var door && (c.Reply == door.Key || c.Reply == door.Keyring)
                        && DungeonManager.AtEntrance(room.MapId, room.Npc) == null))
                    alone.Add($"{d.Id} {d.Name}: {room.Npc} talks of the way in, in {room.MapId}");
            }
            Assert.True(alone.Count == 0, string.Join("\n", alone));
        }

        [Fact]
        public void Every_way_out_leads_to_the_way_in()
        {
            Load();
            var astray = new List<string>();
            foreach (var d in Ordinary().Where(d => !LetsOutElsewhere.ContainsKey(d.Id)))
            {
                long exit = DungeonManager.WayOut(d);
                var there = MapManager.GetMapInfo(exit); var here = MapManager.GetMapInfo(d.EntranceMapId);
                if (exit == d.EntranceMapId) continue;
                // The street before the building is the way in too; a room behind the boss's is not out.
                if (there == null || here == null || !there.Outdoor || System.Math.Abs(there.PosX - here.PosX) + System.Math.Abs(there.PosY - here.PosY) > 3)
                    astray.Add($"{d.Id} {d.Name}: in by {d.EntranceMapId} [{here?.PosX},{here?.PosY}], out to {exit} [{there?.PosX},{there?.PosY}] {there?.Name}");
            }
            Assert.True(astray.Count == 0, string.Join("\n", astray));
        }

        /// <summary>No room or nobody behind the boss: the win leads to the way out by itself, or the room has its own.</summary>
        private static readonly Dictionary<int, string> NobodyAfterTheBoss = new()
        {
            [31] = "the Kralove's lair: the client has no room after his, and no source names anybody",
            [49] = "the Royal Rainbow Blop: his room is the last of the enclave, whose entrance the win leads to",
            [53] = "the Minotot: the client has an exit room (34472452) and nobody's words for it",
            [76] = "King Nidas stays in his own room, a map of the dungeon, which the map panel leaves",
            [108] = "Bethel's tower: a livid heart to click and a door (DungeonExitRooms.DoorsOf)",
            [109] = "Solar's tower: a livid heart to click and a door (DungeonExitRooms.DoorsOf)",
            [118] = "the Shackles of Tyranny: the client has an exit room (203165698) and no template has words for leaving it",
            [163] = "the Bzupervisor's Checkpoint: the client has no room after his, and Big Bzzulky keeps the door outside",
            [9009] = "the Jellith Dimension's exit room has its magic door, drawn as a zaap (472856), and cells that lead out",
            [9010] = "the same", [9011] = "the same", [9012] = "the same", [9013] = "the same",
            [9014] = "a quest's fight, which ends at the door",
            [9015] = "Cire Momore is alone in his cave, which ends at the door",
            [9020] = "Vulkania: the second fight opens the den of Grozilla and Grasmera",
            [9021] = "Vulkania: the second fight opens the den of Grozilla and Grasmera",
            [9022] = "Vulkania: the second fight opens the den of Grozilla and Grasmera",
            [9023] = "Vulkania: the second fight opens the den of Grozilla and Grasmera",
        };

        /// <summary>Behind these bosses stands somebody whose presence depends on a quest or a level on purpose
        /// (PostBossExitRoomTests.ExitNpcNotAlwaysThere says why).</summary>
        private static readonly HashSet<int> NotAlwaysThere = [91, 131, 139, 213, 214, 219, 220];

        /// <summary>Out is another place than in, and it is so in the game.</summary>
        private static readonly Dictionary<int, string> LetsOutElsewhere = new()
        {
            [4] = "the Minotoror's labyrinth: out at its Entrance, not at its middle room",
            [53] = "the Minotot, in the same labyrinth",
            [49] = "the Blop enclave: out at its entrance", [9003] = "the same", [9004] = "the same", [9005] = "the same", [9006] = "the same",
            [56] = "Frigost: the guard lets one out on either side of the mountain", [58] = "the same", [9007] = "the same", [9008] = "the same",
            [88] = "Kickroach's lair: one goes in from Kerub's attic",
            [9016] = "Vulkania: out of the crater", [9017] = "the same", [9018] = "the same", [9019] = "the same",
            [9020] = "Vulkania: on into the den", [9021] = "the same", [9022] = "the same", [9023] = "the same",
        };
    }
}
