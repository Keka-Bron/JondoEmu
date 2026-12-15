using System;
using System.Collections.Generic;
using Jondo.Unity.Server.Handlers;
using Xunit;

namespace Jondo.Unity.Tests.Movement
{
    public sealed class LandingCellTests
    {
        private static readonly HashSet<int> Fight = new() { 319, 555 };
        private static readonly HashSet<int> Roleplay = new() { 319 };

        private static int Nearest(int cell) => 319;

        [Fact]
        public void A_border_cell_that_is_only_fight_walkable_falls_back_to_the_roleplay_cell()
        {
            Assert.Equal(319, WorldMoveHandler.ChooseLandingCell(555, Fight, Roleplay, Nearest));
        }

        [Fact]
        public void A_trimmed_border_cell_with_a_fight_walkable_way_inland_is_kept()
        {
            // 555 -> 541 -> 527 walk over fight cells into the roleplay set: an ordinary border.
            var fight = new HashSet<int> { 555, 541, 527 };
            var roleplay = new HashSet<int> { 527 };
            Assert.Equal(555, WorldMoveHandler.ChooseLandingCell(555, fight, roleplay, _ => 527));
        }

        [Fact]
        public void A_cell_in_both_sets_is_kept()
        {
            Assert.Equal(319, WorldMoveHandler.ChooseLandingCell(319, Fight, Roleplay, _ => 0));
        }

        [Fact]
        public void A_wall_on_the_border_lands_on_the_standable_cell_next_to_it_not_inland()
        {
            // 17 is a wall on the second row; 18..88 are standable border cells joined to the
            // roleplay cell 88 (each one a step below the last). 32 is the nearest on screen.
            var standable = new HashSet<int> { 18, 32, 46, 60, 74, 88 };
            var roleplay = new HashSet<int> { 88 };
            Assert.Equal(32, WorldMoveHandler.ChooseLandingCell(17, standable, roleplay, _ => 88));
        }

        [Fact]
        public void A_nearer_standable_cell_cut_off_from_the_interior_is_skipped()
        {
            var standable = new HashSet<int> { 101, 102, 200 };
            var roleplay = new HashSet<int> { 200 };
            Func<int, IEnumerable<int>> neighbours = cell => cell switch
            {
                200 => new[] { 102 },
                102 => new[] { 200 },
                _ => Array.Empty<int>(),
            };
            Assert.Equal(102, WorldMoveHandler.ChooseLandingCell(100, standable, roleplay, _ => 200, neighbours));
        }

        [Fact]
        public void Fight_data_alone_keeps_the_old_behaviour()
        {
            Assert.Equal(555, WorldMoveHandler.ChooseLandingCell(555, Fight, null, Nearest));
        }

        [Fact]
        public void Missing_fight_data_keeps_the_arrival_unchanged()
        {
            Assert.Equal(555, WorldMoveHandler.ChooseLandingCell(555, null, Roleplay, Nearest));
        }
    }
}
