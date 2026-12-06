using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Quest 1585, Henual's building at Amakna [2,1]: two tile rooms whose door opens to a lever
    /// pulled while the others stand on the slabs in the shape the room's barrels draw.
    /// </summary>
    [Collection("MapManager")]
    public class HenualTileRoomTests
    {
        private const long FirstRoom = 99091979, SecondRoom = 99093003;
        private const int FirstLever = 474861, FirstPassage = 474860, FirstDoor = 474910;
        private const int SecondLever = 474862, SecondPassage = 474857;

        // The barrels moved onto the slabs: the one answer of each room.
        private static readonly int[] FirstAnswer = { 315, 355, 359, 386, 399 };
        private static readonly int[] SecondAnswer = { 259, 316, 327, 331, 386, 441 };

        private static PlateGates.Gate FirstGate => new()
        {
            MapId = FirstRoom,
            Lever = FirstLever,
            Plates = new[] { 301, 315, 316, 328, 330, 342, 345, 355, 357, 359, 370, 373, 384, 386, 399, 400, 413 },
            Shape = new[] { 299, 340, 344, 371, 383 },
        };

        private static PlateGates.Gate SecondGate => new()
        {
            MapId = SecondRoom,
            Lever = SecondLever,
            Plates = new[] { 245, 259, 299, 300, 316, 327, 331, 340, 343, 353, 360, 370, 386, 401, 412, 441 },
            Shape = new[] { 287, 344, 355, 359, 414, 469 },
        };

        [Fact]
        public void The_barrels_shape_on_the_slabs_opens_each_room()
        {
            Assert.True(PlateGates.Reproduces(FirstGate, FirstAnswer));
            Assert.True(PlateGates.Reproduces(SecondGate, SecondAnswer));
            // Someone off the slabs does not spoil it.
            Assert.True(PlateGates.Reproduces(FirstGate, FirstAnswer.Append(244)));
        }

        [Fact]
        public void A_missing_character_or_an_extra_slab_does_not()
        {
            Assert.False(PlateGates.Reproduces(FirstGate, FirstAnswer.Skip(1)));
            Assert.False(PlateGates.Reproduces(SecondGate, SecondAnswer.Take(5)));
            Assert.False(PlateGates.Reproduces(FirstGate, FirstAnswer.Append(413)));
            Assert.False(PlateGates.Reproduces(SecondGate, SecondAnswer.Append(245)));
            Assert.False(PlateGates.Reproduces(FirstGate, Enumerable.Empty<int>()));
            Assert.False(PlateGates.Reproduces(SecondGate, Enumerable.Empty<int>()));
        }

        [Fact]
        public void Another_shape_on_the_slabs_does_not()
        {
            // The dark squares' plus on the first room's slabs, and every slab of the ring.
            Assert.False(PlateGates.Reproduces(FirstGate, new[] { 328, 330, 357, 384, 386 }));
            Assert.False(PlateGates.Reproduces(FirstGate, new[] { 301, 316, 345, 400, 413 }));
            // The barrels mirrored on the second room's slabs: no turn, no mirror.
            Assert.False(PlateGates.Reproduces(SecondGate, new[] { 300, 340, 360, 370, 386, 412 }));
        }

        [Fact]
        public void Both_rooms_are_lever_gates_in_the_content()
        {
            PlateGates.Forget();
            var first = PlateGates.On(FirstRoom);
            var second = PlateGates.On(SecondRoom);
            if (first == null || second == null) return;   // no content

            Assert.Equal(FirstLever, first.Lever);
            Assert.Equal(SecondLever, second.Lever);
            Assert.True(PlateGates.IsLever(FirstRoom, FirstLever));
            Assert.False(PlateGates.IsLever(FirstRoom, FirstPassage));
            Assert.True(PlateGates.Reproduces(first, FirstAnswer));
            Assert.True(PlateGates.Reproduces(second, SecondAnswer));
            Assert.False(PlateGates.Reproduces(first, first.Plates));
            Assert.Equal(-1585001, second.Marks);
            // Each room's answer stands on slabs a character can stand on.
            Assert.All(FirstAnswer, c => Assert.Contains(c, first.Plates));
            Assert.All(SecondAnswer, c => Assert.Contains(c, second.Plates));
        }

        [Fact]
        public async Task Standing_on_the_answer_without_the_lever_opens_nothing()
        {
            PlateGates.Forget();
            if (PlateGates.On(FirstRoom) == null) return;   // no content

            try
            {
                foreach (int cell in FirstAnswer) await PlateGates.SteppedAsync(FirstRoom, cell);
                Assert.False(PlateGates.IsOpen(FirstRoom));
            }
            finally
            {
                PlateGates.Forget();
            }
        }

        [Fact]
        public async Task The_passage_lets_through_only_while_the_door_is_open()
        {
            PlateGates.Forget();
            if (PlateGates.On(FirstRoom) == null || PlateGates.On(SecondRoom) == null) return;   // no content

            try
            {
                Assert.False(PlateGates.MayPass(FirstRoom, FirstPassage));
                Assert.False(PlateGates.MayPass(SecondRoom, SecondPassage));
                Assert.True(PlateGates.MayPass(FirstRoom, FirstLever));
                Assert.Equal(0, PlateGates.StateOf(FirstRoom, FirstDoor));

                Assert.True(await PlateGates.ForceOpenAsync(FirstRoom, "test"));
                Assert.True(PlateGates.MayPass(FirstRoom, FirstPassage));
                // The door is drawn open; the passage keeps its map drawing, so it stays clickable.
                Assert.Equal(PlateGates.Open, PlateGates.StateOf(FirstRoom, FirstDoor));
                Assert.Equal(0, PlateGates.StateOf(FirstRoom, FirstPassage));
                Assert.False(PlateGates.MayPass(SecondRoom, SecondPassage));
            }
            finally
            {
                PlateGates.Forget();
            }
        }

        [Fact]
        public void The_levers_no_longer_open_the_doors_on_their_own()
        {
            InteractiveMessages.Forget();
            var first = InteractiveMessages.Of(FirstRoom, FirstLever);
            var second = InteractiveMessages.Of(SecondRoom, SecondLever);
            if (first == null || second == null) return;   // no content

            Assert.Equal(0, first.Opens);
            Assert.Equal(0, second.Opens);
            Assert.Empty(first.Frees);
            Assert.Empty(second.Frees);
        }
    }
}
