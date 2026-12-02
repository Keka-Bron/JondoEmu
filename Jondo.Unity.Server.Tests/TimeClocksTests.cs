using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Server.Tests
{
    public class TimeClocksTests
    {
        private static MapInfo Map(long id, int x, int y, int subArea, bool outdoor = true)
            => new() { MapId = id, PosX = x, PosY = y, SubAreaId = subArea, Outdoor = outdoor, Name = "" };

        // The world map's squares of each era sit in their own block of 2^18 ids; rooms elsewhere.
        private static readonly MapInfo PastSquare = Map(553L << 18, 3, 6, 836);
        private static readonly MapInfo PastRoom = Map((554L << 18) + 11, 3, 6, 836);
        private static readonly MapInfo PresentSquare = Map(552L << 18, 3, 1, 837);
        private static readonly MapInfo PresentRoom = Map((556L << 18) + 5, 3, 1, 837);
        private static readonly MapInfo FutureSquare = Map(551L << 18, 3, -4, 838);
        private static readonly MapInfo PastLoner = Map((553L << 18) + 1, -6, 2, 836);
        private static readonly MapInfo Elsewhere = Map(1000, 3, 6, 1);

        private static readonly MapInfo[] World =
            { PastSquare, PastRoom, PresentSquare, PresentRoom, FutureSquare, PastLoner, Elsewhere };

        [Fact]
        public void The_forward_watch_goes_five_rows_up_into_the_next_era()
        {
            Assert.Equal(PresentSquare.MapId, TimeClocks.Destination(PastSquare, 1, World));
            Assert.Equal(FutureSquare.MapId, TimeClocks.Destination(PresentSquare, 1, World));
        }

        [Fact]
        public void The_back_watch_goes_five_rows_down_into_the_era_before()
        {
            Assert.Equal(PresentSquare.MapId, TimeClocks.Destination(FutureSquare, -1, World));
            Assert.Equal(PastSquare.MapId, TimeClocks.Destination(PresentSquare, -1, World));
        }

        [Fact]
        public void From_a_room_the_watch_lands_on_the_open_air_square_of_the_other_era()
        {
            Assert.Equal(PresentSquare.MapId, TimeClocks.Destination(PastRoom, 1, World));
            Assert.Equal(FutureSquare.MapId, TimeClocks.Destination(PresentRoom, 1, World));
        }

        [Fact]
        public void The_watch_does_nothing_past_the_last_era_on_a_square_without_twin_or_outside_the_eras()
        {
            Assert.Equal(0, TimeClocks.Destination(FutureSquare, 1, World));
            Assert.Equal(0, TimeClocks.Destination(PastSquare, -1, World));
            Assert.Equal(0, TimeClocks.Destination(PastLoner, 1, World));
            Assert.Equal(0, TimeClocks.Destination(Elsewhere, 1, World));
        }

        [Fact]
        public void Only_the_two_watch_effects_travel()
        {
            Assert.Equal(1, TimeClocks.StepOf(1177));
            Assert.Equal(-1, TimeClocks.StepOf(1178));
            Assert.Equal(0, TimeClocks.StepOf(600));
        }
    }
}
