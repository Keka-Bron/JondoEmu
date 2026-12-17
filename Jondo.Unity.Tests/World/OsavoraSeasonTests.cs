using System;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>Osavora's seasons: «une saison par semaine», «tous les lundis à 8 heure», Naissance, Chasse, Repos.</summary>
    public class OsavoraSeasonTests
    {
        private static readonly TimeSpan Paris = TimeSpan.FromHours(2);

        [Fact]
        public void All_nine_hunts_choose_a_single_catalyst_and_matching_delivery()
        {
            for (int seed = 0; seed < 9; seed++)
            {
                for (int variant = 0; variant < 3; variant++)
                {
                    Assert.Equal(variant == seed / 3, OsavoraSeasons.HuntApplies(19379 + variant, seed));
                    Assert.Equal(variant == seed % 3, OsavoraSeasons.HuntApplies(19382 + variant, seed));
                    Assert.Equal(variant == seed % 3, OsavoraSeasons.HuntApplies(19416 + variant, seed));
                }
                Assert.True(OsavoraSeasons.HuntApplies(19419, seed));
            }
        }

        [Theory]
        [InlineData(0, 19428, 19449)]
        [InlineData(7, 19434, 19450)]
        [InlineData(14, 19440, 19451)]
        public void The_gourmet_asks_for_six_ingredients_and_one_dish(int offset, int first, int dish)
        {
            var accepted = new DateTimeOffset(OsavoraSeasons.Anchor, Paris).AddDays(offset);
            for (int id = 19428; id <= 19445; id++)
                Assert.Equal(id >= first && id < first + 6, OsavoraSeasons.RecipeApplies(id, accepted));
            for (int id = 19449; id <= 19451; id++)
                Assert.Equal(id == dish, OsavoraSeasons.RecipeApplies(id, accepted));
            Assert.True(OsavoraSeasons.RecipeApplies(19452, accepted));
            Assert.True(OsavoraSeasons.RecipeApplies(19453, accepted));
            Assert.False(OsavoraSeasons.RecipeApplies(dish, accepted.AddDays(7)));
            int savedPick = dish - 19449 + 1;
            Assert.True(OsavoraSeasons.RecipeApplies(dish, accepted.AddDays(7), savedPick));
            Assert.True(OsavoraSeasons.RecipeApplies(first, accepted.AddDays(14), savedPick));
        }

        [Fact]
        public void The_seasons_turn_on_mondays_at_eight()
        {
            var first = new DateTimeOffset(OsavoraSeasons.Anchor, Paris);
            Assert.Equal(DayOfWeek.Monday, first.DayOfWeek);
            Assert.Equal(OsavoraSeasons.Season.Naissance, OsavoraSeasons.At(first));
            Assert.Equal(OsavoraSeasons.Season.Naissance, OsavoraSeasons.At(first.AddDays(7).AddMinutes(-1)));
            Assert.Equal(OsavoraSeasons.Season.Chasse, OsavoraSeasons.At(first.AddDays(7)));
            Assert.Equal(OsavoraSeasons.Season.Repos, OsavoraSeasons.At(first.AddDays(14)));
            Assert.Equal(OsavoraSeasons.Season.Naissance, OsavoraSeasons.At(first.AddDays(21)));
            Assert.Equal(OsavoraSeasons.Season.Repos, OsavoraSeasons.At(first.AddDays(-1)));

            // Across the clocks going back (25 October 2026): still Monday 8:00 in Paris, now +01:00.
            var thursday = new DateTimeOffset(2026, 10, 22, 15, 0, 0, Paris);
            var next = OsavoraSeasons.NextChange(thursday);
            Assert.Equal(new DateTimeOffset(2026, 10, 26, 8, 0, 0, TimeSpan.FromHours(1)), next);
            Assert.NotEqual(OsavoraSeasons.At(thursday), OsavoraSeasons.At(next));
            Assert.Equal(OsavoraSeasons.At(thursday), OsavoraSeasons.At(next.AddMinutes(-1)));
        }

        /// <summary>The entry map's sequences as the client's map has them: 1 Naissance, 2 Chasse, 3 Repos.</summary>
        [Fact]
        public void The_maps_play_their_season()
        {
            if (!OsavoraSeasons.IsSeasonal(234751496)) return;   // no client data
            Assert.Equal(1, OsavoraSeasons.StagingOn(234751496, OsavoraSeasons.Season.Naissance));
            Assert.Equal(2, OsavoraSeasons.StagingOn(234751496, OsavoraSeasons.Season.Chasse));
            Assert.Equal(3, OsavoraSeasons.StagingOn(234751496, OsavoraSeasons.Season.Repos));
            Assert.Equal(0, OsavoraSeasons.StagingOn(TravelersTower.PortalRoom, OsavoraSeasons.Season.Repos));
            Assert.False(OsavoraSeasons.IsSeasonal(TravelersTower.PortalRoom));
        }
    }
}
