using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The Great Ougaa's Temple (22): in its Third Room the party splits in two, and in the Fourth each half opens the
    /// other's gate from its own two slabs. One player alone used to walk through it (issue 557).
    /// </summary>
    [Collection("MapManager")]
    public sealed class OugaaTempleTests : IDisposable
    {
        private const long Third = 182325249, Fourth = 182324225, Fifth = 182323201, FifthToo = 182323203,
            Sixth = 182322177, SixthToo = 182322179, Seventh = 182190081;
        private const int UpperDoor = 510948, LowerDoor = 510949, UpperBack = 510151, LowerBack = 510152;
        private static readonly int[] UpperSlabs = [241, 268], LowerSlabs = [413, 440];
        private static long _next = 8_900_557_000;
        private readonly TimeSpan _pace = RoomGates.Pace;

        public OugaaTempleTests()
        {
            MapManager.Initialize();
            Interactives.Initialize();
            RoomGates.Forget();
            InteractiveTriggers.Forget();
            TeleportManager.Initialize();
            if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
            RoomGates.Pace = TimeSpan.FromMilliseconds(5);
        }

        public void Dispose() => RoomGates.Pace = _pace;

        private static bool Open(long map, int element)
            => TeleportManager.TryGet(map, element, out var door) && !InteractiveTriggers.IsBlocked(map, door.SourceCellId);

        private static async Task<bool> SoonAsync(Func<bool> so)
        {
            for (int i = 0; i < 400 && !so(); i++) await Task.Delay(20);
            return so();
        }

        private static Task<ClientPipe> StandAsync(long map, int cell)
        {
            long id = System.Threading.Interlocked.Increment(ref _next);
            return PutAsync(ClientPipe.OpenAsync(id, id, map), cell);
        }

        private static async Task<ClientPipe> PutAsync(Task<ClientPipe> opening, int cell)
        {
            var pipe = await opening;
            pipe.Session.State.CellId = cell;
            await PlateGates.SteppedAsync(pipe.Session.MapId, cell);
            return pipe;
        }

        [Fact]
        public async Task Each_bank_s_slabs_open_the_other_s_gate_while_both_are_held()
        {
            var people = new List<ClientPipe>();
            try
            {
                Assert.False(Open(Fourth, UpperDoor) || Open(Fourth, LowerDoor));
                people.Add(await StandAsync(Fourth, UpperSlabs[0]));
                Assert.False(Open(Fourth, UpperDoor) || Open(Fourth, LowerDoor));
                people.Add(await StandAsync(Fourth, UpperSlabs[1]));
                Assert.True(Open(Fourth, LowerDoor));
                Assert.False(Open(Fourth, UpperDoor));
                people.Add(await StandAsync(Fourth, LowerSlabs[0]));
                Assert.False(Open(Fourth, UpperDoor));
                people.Add(await StandAsync(Fourth, LowerSlabs[1]));
                Assert.True(Open(Fourth, UpperDoor) && Open(Fourth, LowerDoor));

                // Held, it stays open for as long as it takes; left, it shuts in the end, and the other does not.
                await Task.Delay(900);
                Assert.True(Open(Fourth, UpperDoor) && Open(Fourth, LowerDoor));
                people[0].Session.State.CellId = 200;
                Assert.True(Open(Fourth, LowerDoor));
                Assert.True(await SoonAsync(() => !Open(Fourth, LowerDoor)));
                Assert.True(Open(Fourth, UpperDoor));
                // And back on it, it opens again: at once, or as soon as it has finished shutting.
                people[0].Session.State.CellId = UpperSlabs[0];
                await PlateGates.SteppedAsync(Fourth, UpperSlabs[0]);
                Assert.True(await SoonAsync(() => Open(Fourth, LowerDoor)));
            }
            finally
            {
                foreach (var pipe in people) await pipe.DisposeAsync();
            }
            Assert.True(await SoonAsync(() => !Open(Fourth, UpperDoor) && !Open(Fourth, LowerDoor)));
        }

        [Fact]
        public async Task Those_who_hold_the_slabs_have_the_time_to_go_through_as_well()
        {
            // Twenty seconds for each pair: to walk to a door, and for who plays heroes, to switch from one to the other.
            // A second here is long enough for a loaded machine not to eat the forty that are left.
            var second = RoomGates.Pace = TimeSpan.FromMilliseconds(120);
            var people = new List<ClientPipe>();
            try
            {
                foreach (int slab in UpperSlabs.Concat(LowerSlabs)) people.Add(await StandAsync(Fourth, slab));
                foreach (var above in people.Take(2)) above.Session.State.CellId = 200;
                await Task.Delay(20 * second);
                Assert.True(Open(Fourth, UpperDoor));
                foreach (var above in people.Take(2)) above.Session.State.MapId = Fifth;
                foreach (var below in people.Skip(2)) below.Session.State.CellId = 400;
                await Task.Delay(20 * second);
                Assert.True(Open(Fourth, LowerDoor));
            }
            finally
            {
                RoomGates.Pace = TimeSpan.FromMilliseconds(5);
                foreach (var pipe in people) await pipe.DisposeAsync();
            }
            Assert.True(await SoonAsync(() => !Open(Fourth, UpperDoor) && !Open(Fourth, LowerDoor)));
        }

        [Fact]
        public async Task The_third_room_s_doors_open_to_who_wins_it_and_shut_behind_the_last_of_them()
        {
            await using var winner = await StandAsync(Third, 282);
            await using var passerBy = await StandAsync(Third, 218);
            Assert.False(Open(Third, 510950) || Open(Third, 510951));
            RoomGates.Won(Third, winner.Session.CharacterId);
            Assert.True(await SoonAsync(() => Open(Third, 510950) && Open(Third, 510951)));
            await Task.Delay(300);
            Assert.True(Open(Third, 510950));
            winner.Session.State.MapId = Fourth;
            Assert.True(await SoonAsync(() => !Open(Third, 510950) && !Open(Third, 510951)));
        }

        [Fact]
        public void The_two_halves_fight_two_rooms_each_and_meet_in_the_seventh()
        {
            var temple = DungeonManager.Get(22)!;
            Assert.Equal(Third, DungeonManager.NextRoom(temple, Third));
            Assert.Equal((Sixth, Seventh), (DungeonManager.NextRoom(temple, Fifth), DungeonManager.NextRoom(temple, Sixth)));
            Assert.Equal((SixthToo, Seventh), (DungeonManager.NextRoom(temple, FifthToo), DungeonManager.NextRoom(temple, SixthToo)));
            Assert.Contains(Fourth, temple.EmptyRooms);
            Assert.All(new[] { Third, Fourth, Fifth, FifthToo, Sixth, SixthToo }, room => Assert.True(DungeonManager.IsApart(room)));
            Assert.False(DungeonManager.IsApart(Seventh) || DungeonManager.IsApart(temple.FirstRoom));
            long To(long map, int element) => TeleportManager.TryGet(map, element, out var way) ? way.DestinationMapId : 0;
            Assert.Equal((Fifth, FifthToo), (To(Fourth, UpperDoor), To(Fourth, LowerDoor)));
        }

        [Fact]
        public void Nobody_is_shut_in_between_the_gates()
        {
            // Nobody walks into a doorway: the doors are used, so the gates stand between nobody and his floor.
            Assert.All(RoomGates.Targets(), gate => Assert.Empty(gate.Obstacles));
            var floor = MapManager.WalkableCells[Fourth].Except(RoomGates.All.Where(g => g.Map == Fourth).Select(g => g.Door)).ToHashSet();
            var upper = MazeDoors.Reach(floor, [UpperSlabs[0]]);
            var lower = MazeDoors.Reach(floor, [LowerSlabs[0]]);
            Assert.Empty(upper.Intersect(lower));
            foreach (var (bank, slabs, back, way) in new[] { (upper, UpperSlabs, UpperBack, UpperDoor), (lower, LowerSlabs, LowerBack, LowerDoor) })
            {
                Assert.All(slabs, slab => Assert.Contains(slab, bank));
                Assert.All(bank, cell => Assert.Superset(slabs.ToHashSet(), MazeDoors.Reach(floor, [cell])));
                // From each bank one goes on while its gate is open, and back while it is shut: one or the other always.
                Assert.True(TeleportManager.TryGet(Fourth, back, out var goingBack));
                Assert.True(TeleportManager.TryGet(Fourth, way, out var goingOn));
                var gate = RoomGates.All.Single(g => g.Map == Fourth && g.Door == goingOn.SourceCellId);
                Assert.Equal($"MI={gate.Element},0", goingBack.Criterion);
                Assert.Equal(Third, goingBack.DestinationMapId);
                Assert.Equal(slabs == UpperSlabs ? LowerSlabs : UpperSlabs, gate.Slabs);
            }
            // Whoever comes in by a door, or back by one, stands on the bank it is on.
            var landings = TeleportManager.All.Where(way => way.DestinationMapId == Fourth).ToList();
            Assert.Equal(4, landings.Count);
            Assert.All(landings, way => Assert.Contains(way.DestinationCellId, way.ElementId is 510950 or 511614 ? upper : lower));
            // In the Third Room one fights again, or goes on.
            Assert.DoesNotContain(Third, DungeonManager.Get(22)!.EmptyRooms);
        }

        [Fact]
        public async Task A_simulated_companion_takes_the_slab_nobody_holds()
        {
            await using var leader = await StandAsync(Fourth, UpperSlabs[0]);
            await using var first = await StandAsync(Fourth, 200);
            await using var second = await StandAsync(Fourth, 201);
            Assert.Equal(-1, RoomGates.SlabFor(Third, first.Session.CharacterId));
            int one = RoomGates.SlabFor(Fourth, first.Session.CharacterId);
            Assert.Contains(one, UpperSlabs.Concat(LowerSlabs).Except([UpperSlabs[0]]));
            // Both on the same: the first keeps it, the other takes another.
            first.Session.State.CellId = second.Session.State.CellId = one;
            Assert.Equal(one, RoomGates.SlabFor(Fourth, first.Session.CharacterId));
            Assert.NotEqual(one, RoomGates.SlabFor(Fourth, second.Session.CharacterId));
        }

        [Theory]
        [InlineData("""{"gates": [{"map": 1, "element": 2, "door": 3, "slabs": [3], "shutsAfter": 1}]}""")]
        [InlineData("""{"gates": [{"map": 1, "element": 2, "door": 600, "shutsAfter": 1}]}""")]
        [InlineData("""{"gates": [{"map": 1, "element": 2, "door": 3, "shutsAfter": 1}, {"map": 1, "element": 2, "door": 4, "shutsAfter": 1}]}""")]
        public void A_badly_written_gate_is_refused(string json)
            => Assert.Throws<System.IO.InvalidDataException>(() => RoomGateContent.Parse(json));
    }
}
