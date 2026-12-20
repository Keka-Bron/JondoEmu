using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Combat;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>The simulated players' ways about the world, read off the same data the server moves players with.</summary>
    [Collection("MapManager")]
    public class SimulatedPlayerTests
    {
        private static void Maps()
        {
            if (MapManager.GetMapInfo(CharacterCreationHandler.StartingMap) == null) MapManager.Initialize();
            if (Interactives.AreaOfSubArea(MapManager.GetMapInfo(CharacterCreationHandler.StartingMap).SubAreaId) < 0)
                Interactives.Initialize();
        }

        [Fact]
        public void The_start_map_has_ways_out_into_the_bots_area()
        {
            // The walkable cells leave the borders out, so that no monster stands on one; a bot that
            // only walked those never reached a border and stayed on the zaap's map for good.
            Maps();
            var ways = SimulatedPlayer.WaysOut(CharacterCreationHandler.StartingMap);
            int home = SimulatedPlayer.HomeArea.Value;
            Assert.True(home >= 0);
            Assert.True(ways.Count(w => SimulatedPlayer.AreaOf(w.To) == home) >= 2,
                $"home area {home}; ways: " + string.Join(", ",
                    ways.Select(w => $"{w.To} (area {SimulatedPlayer.AreaOf(w.To)}, {w.Cells.Length} cells)")));
            Assert.All(ways, w => Assert.True(MapManager.IsNeighbour(CharacterCreationHandler.StartingMap, w.To)));
        }

        [Theory]
        [InlineData(188744196L, 224, 86)]
        [InlineData(191105024L, 321, 283)]
        public async Task Native_border_arrivals_have_a_route_inland_accepted_by_the_movement_handler(
            long map, int arrival, int inland)
        {
            Maps();
            // These two native landings stranded the live quest bots: their first neighbours
            // are standable in roleplay but absent from the combat floor used by the old driver.
            Assert.Equal(arrival, WorldMoveHandler.SafeBorderLanding(map, arrival));
            var floor = (HashSet<int>)typeof(SimulatedPlayer)
                .GetMethod("WalkableOf", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [map])!;
            var path = MapGeometry.FindShortestPath(arrival, inland, floor);
            Assert.True(path.Count > 1, $"No route from native arrival {map}:{arrival} to {inland}");
            Assert.All(path, cell => Assert.Contains(cell, MapManager.GetStandable(map)));
            var keys = SimulatedPlayer.Corners(path).Select(key => checked((int)key)).ToArray();
            Assert.Equal(path, DecodeNative(keys.Select(key => (long)key)));

            var frames = new List<GameFrame>();
            var session = new GameSession(new CombatRecordingCodec(frames.Add), _ => Task.CompletedTask);
            session.BindAccount(9_900_300_001, 1);
            session.State.CharacterId = 9_900_300_002;
            session.State.MapId = map;
            session.State.CellId = arrival;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            try
            {
                using var turn = await session.EnterTurnAsync();
                await WorldMoveHandler.ConfirmMovementAsync(session, new(map, keys, false));
                Assert.Equal(inland, session.State.CellId);
                Assert.Equal(inland, session.State.PendingMovementCellId);
                var moved = Assert.Single(frames.Select(frame => frame.Content).OfType<GameMapMovementEvent>());
                Assert.Equal(path, moved.Cells);
                Assert.DoesNotContain(frames, frame => frame.Content is MapMovementRefusedEvent);
            }
            finally { SessionRegistry.Unregister(session); }
        }

        [Fact]
        public async Task Disconnected_near_border_cells_do_not_hide_a_native_reachable_exit()
        {
            Maps();
            const long from = 191104002, target = 191105026;
            const int arrival = 224;
            var way = Assert.Single(SimulatedPlayer.WaysOut(from), exit => exit.To == target);
            var floor = MapManager.GetStandable(from)!;

            // Quest 1994 stopped here in the live client. The three closest right-edge cells
            // are all on an island; capping candidates before reachability discarded cell 405.
            var oldCandidates = way.Cells.OrderBy(cell => MapGeometry.Distance(arrival, cell)).Take(3);
            Assert.All(oldCandidates, cell => Assert.Empty(MapGeometry.FindShortestPath(arrival, cell, floor)));
            var doors = SimulatedPlayer.ReachableBorderCells(from, arrival, way.Cells);
            Assert.Equal(3, doors.Length);
            Assert.Equal(405, doors[0]);
            Assert.All(doors, cell => Assert.NotEmpty(MapGeometry.FindShortestPath(arrival, cell, floor)));

            var path = MapGeometry.FindShortestPath(arrival, doors[0], floor);
            var keys = SimulatedPlayer.Corners(path).Select(key => checked((int)key)).ToArray();
            Assert.Equal(path, DecodeNative(keys.Select(key => (long)key)));
            var frames = new List<GameFrame>();
            await using var pipe = await ClientPipe.OpenAsync(9_900_300_003, 9_900_300_004, from,
                codec: new CombatRecordingCodec(frames.Add));
            var session = pipe.Session;
            session.State.CellId = arrival;
            using var turn = await session.EnterTurnAsync();
            await WorldMoveHandler.ConfirmMovementAsync(session, new(from, keys, false));
            Assert.Equal(doors[0], session.State.CellId);
            Assert.Equal(path, Assert.Single(frames.Select(frame => frame.Content).OfType<GameMapMovementEvent>()).Cells);
            await WorldMoveHandler.AllowMapExitAsync(session, 1);
            await WorldMoveHandler.ChangeMapAsync(session, new(checked((int)target), false));
            Assert.Equal(target, session.State.MapId);
            Assert.Equal(target, Assert.Single(frames.Select(frame => frame.Content).OfType<MapCurrentEvent>()).MapId);
            Assert.DoesNotContain(frames, frame => frame.Content is MapMovementRefusedEvent);
        }

        /// <summary>
        /// Walking off a map with a marketplace open closes it on the client too: it used to be only
        /// forgotten on the server, the window stayed up, and every sale made in it was dropped unanswered.
        /// </summary>
        [Fact]
        public async Task Walking_off_a_map_closes_an_open_marketplace_on_the_client()
        {
            Maps();
            const long from = 191104002, target = 191105026;
            const int arrival = 224;
            var way = Assert.Single(SimulatedPlayer.WaysOut(from), exit => exit.To == target);
            var floor = MapManager.GetStandable(from)!;
            int door = SimulatedPlayer.ReachableBorderCells(from, arrival, way.Cells)[0];
            var path = MapGeometry.FindShortestPath(arrival, door, floor);
            var keys = SimulatedPlayer.Corners(path).Select(key => checked((int)key)).ToArray();
            var frames = new List<GameFrame>();
            await using var pipe = await ClientPipe.OpenAsync(9_900_300_005, 9_900_300_006, from,
                codec: new CombatRecordingCodec(frames.Add));
            var session = pipe.Session;
            session.State.CellId = arrival;
            using var turn = await session.EnterTurnAsync();
            await WorldMoveHandler.ConfirmMovementAsync(session, new(from, keys, false));
            session.State.Marketplace = new() { House = 1262, Selling = true };
            await WorldMoveHandler.AllowMapExitAsync(session, 1);
            await WorldMoveHandler.ChangeMapAsync(session, new(checked((int)target), false));

            Assert.Equal(target, session.State.MapId);
            Assert.Null(session.State.Marketplace);
            Assert.Contains(new ExchangeLeaveEvent(false, DialogType.DialogExchange), frames.Select(frame => frame.Content));
        }

        /// <summary>
        /// Every bot's name passes the character naming rule, and none is another's: JondoBot-001
        /// was refused at creation, and no bot entered the world (#203).
        /// </summary>
        [Fact]
        public void Every_bot_name_is_one_a_character_may_have_and_its_own()
        {
            var names = Enumerable.Range(1, SimulatedPlayers.Most).Select(SimulatedPlayers.NameOf).ToList();
            Assert.All(names, name => Assert.True(CharacterNames.IsValid(name), name));
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Equal("Jondobot-Aa", SimulatedPlayers.NameOf(1));
            Assert.Equal("Jondobot-Hr", SimulatedPlayers.NameOf(200));
            // What an earlier version made them under, still theirs.
            Assert.Equal("JondoBot-001", SimulatedPlayers.LegacyNameOf(1));
        }

        [Fact]
        public void Three_bots_of_five_swear_to_a_city_and_both_cities_get_some()
        {
            var sides = Enumerable.Range(0, 20).Select(SimulatedPlayer.SideOf).ToList();
            Assert.Equal(12, sides.Count(s => s != Alignments.Neutral));
            Assert.Equal(6, sides.Count(s => s == Alignments.Bonta));
            Assert.Equal(6, sides.Count(s => s == Alignments.Brakmar));
        }

        [Fact]
        public void The_war_ground_is_the_next_area_where_aggressions_are_allowed()
        {
            // Astrub allows none: the bots at war go next door, where most maps do.
            Maps();
            int home = SimulatedPlayer.HomeArea.Value;
            int war = SimulatedPlayer.WarGround.Value;
            Assert.NotEqual(home, war);
            var maps = MapManager.Maps.Values.Where(m => Interactives.AreaOfSubArea(m.SubAreaId) == war).ToList();
            Assert.True(maps.Count(m => Alignments.MapAllowsAggression(m.MapId)) * 2 > maps.Count);
            Assert.False(Alignments.MapAllowsAggression(CharacterCreationHandler.StartingMap));
        }

        [Fact]
        public void A_path_travels_as_its_corners_each_facing_its_way()
        {
            // Five steps one way and three another: the start, the turn and the end, as the client
            // sends a walk, with the facing above the cell's twelve bits.
            int start = 300;
            var path = new List<int> { start };
            int Step(int from, int dx, int dy)
            {
                var (x, y) = MapGeometry.CellToPoint(from);
                return MapGeometry.PointToCell(x + dx, y + dy);
            }
            for (int i = 0; i < 5; i++) path.Add(Step(path[^1], 1, 0));
            int bend = path[^1];
            for (int i = 0; i < 3; i++) path.Add(Step(path[^1], 0, 1));
            Assert.All(path, c => Assert.True(c >= 0));
            for (int i = 1; i < path.Count; i++) Assert.Contains(path[i], MapGeometry.GetNeighbors(path[i - 1]));

            var corners = SimulatedPlayer.Corners(path);
            Assert.Equal(new[] { start, bend, path[^1] }, corners.Select(c => (int)(c & 0xFFF)));
            Assert.All(corners, c => Assert.True((c >> 12) % 2 == 1, "a step is a diagonal of the screen: an odd facing"));
            Assert.NotEqual(corners[0] >> 12, corners[1] >> 12);
            Assert.Equal(corners[1] >> 12, corners[2] >> 12);
            Assert.Equal(path, DecodeNative(corners));
        }

        // Invoke the actual production decoder, not a second implementation of its rules.
        // Keeping its visibility private avoids adding a gameplay API only for a regression test.
        private static List<int> DecodeNative(IEnumerable<long> keys)
            => (List<int>)typeof(WorldMoveHandler)
                .GetMethod("ExpandRoleplayPath", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { keys.Select(checkedKey => checked((int)checkedKey)).ToArray() })!;

        private static readonly (int X, int Y)[] ScreenDirections =
            [(1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1)];

        private static List<int> PathInDirections(params int[] directions)
        {
            var path = new List<int> { 300 };
            foreach (int direction in directions)
            {
                var (x, y) = MapGeometry.CellToPoint(path[^1]);
                var (dx, dy) = ScreenDirections[direction];
                int next = MapGeometry.PointToCell(x + dx, y + dy);
                Assert.True(MapGeometry.IsValid(next));
                path.Add(next);
            }
            return path;
        }

        [Fact]
        public void Every_straight_direction_round_trips_through_the_native_world_path_decoder()
        {
            for (int direction = 0; direction < 8; direction++)
            {
                var path = PathInDirections(direction, direction, direction);
                var keys = SimulatedPlayer.Corners(path);
                Assert.Equal(2, keys.Count);
                Assert.All(keys, key => Assert.Equal(direction, key >> 12));
                Assert.Equal(path, DecodeNative(keys));
            }
        }

        [Fact]
        public void Every_direction_change_round_trips_through_the_native_world_path_decoder()
        {
            for (int before = 0; before < 8; before++)
            for (int after = 0; after < 8; after++)
            {
                if (before == after) continue;
                var path = PathInDirections(before, before, after, after);
                var keys = SimulatedPlayer.Corners(path);
                Assert.Equal(3, keys.Count);
                Assert.Equal(before, keys[0] >> 12);
                Assert.Equal(after, keys[1] >> 12);
                Assert.Equal(after, keys[2] >> 12);
                Assert.Equal(path, DecodeNative(keys));
            }
        }

        [Fact]
        public void Several_turns_preserve_every_crossing_and_the_final_arrival_facing()
        {
            var path = PathInDirections(1, 1, 7, 7, 5, 5, 3, 3, 0, 0, 2, 2, 4, 4, 6, 6);
            var keys = SimulatedPlayer.Corners(path);
            Assert.Equal(9, keys.Count);
            Assert.Equal(6, keys[^1] >> 12);
            Assert.Equal(path, DecodeNative(keys));
        }

        [Fact]
        public void An_empty_or_stationary_path_has_no_invented_run()
        {
            Assert.Empty(SimulatedPlayer.Corners(System.Array.Empty<int>()));
            Assert.Equal(new[] { 300 }, DecodeNative(SimulatedPlayer.Corners(new[] { 300 })));
        }
    }
}
