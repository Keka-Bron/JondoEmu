using System;
using System.IO;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// content/fights/arenas.json as MeasuredArenas reads it: entries (a capture or a place), seen
    /// fights, twins and the subareas' pools.
    /// </summary>
    [Collection("MapManager")]
    public class AuthoredArenasTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(),
                                                     "jondo-arenas-" + Guid.NewGuid().ToString("N") + ".json");

        public AuthoredArenasTests() => MeasuredArenas.FileOverride = _path;

        public void Dispose()
        {
            MeasuredArenas.FileOverride = null;
            MeasuredArenas.Forget();
            try { File.Delete(_path); } catch (IOException) { }
        }

        private void Write(string json)
        {
            File.WriteAllText(_path, json);
            MeasuredArenas.Forget();
        }

        private const string TwoEntries = @"{
          ""arenas"": [
            { ""name"": ""Capture"", ""maps"": [100], ""arenas"": [900], ""why"": ""t"" },
            { ""name"": ""Place"", ""maps"": [200, 201, 202], ""arenas"": [910, 911, 912], ""why"": ""t"" }
          ],
          ""seen"": [ { ""map"": 300, ""arena"": 920, ""seen"": ""t"" } ],
          ""twins"": [ { ""map"": 301, ""arena"": 921, ""why"": ""t"" }, { ""map"": 100, ""arena"": 999, ""why"": ""t"" } ],
          ""pools"": [ { ""subArea"": 55, ""arenas"": [930, 931], ""why"": ""t"" } ]
        }";

        [Fact]
        public void Of_is_the_board_of_an_entry_with_one_board_and_zero_for_a_place()
        {
            Write(TwoEntries);

            Assert.Equal(900, MeasuredArenas.Of(100));
            Assert.Equal(0, MeasuredArenas.Of(200));   // several boards: ArenasOf answers
            Assert.Equal(0, MeasuredArenas.Of(12345)); // not listed at all
        }

        [Fact]
        public void ArenasOf_lists_every_board_of_the_entry_a_map_is_in()
        {
            Write(TwoEntries);

            Assert.Equal(new long[] { 900 }, MeasuredArenas.ArenasOf(100));
            Assert.Equal(new long[] { 910, 911, 912 }, MeasuredArenas.ArenasOf(200));
            Assert.Equal(new long[] { 910, 911, 912 }, MeasuredArenas.ArenasOf(202));
            Assert.Empty(MeasuredArenas.ArenasOf(12345));
        }

        [Fact]
        public void Seen_fights_and_twins_are_boards_too_and_an_entry_goes_first()
        {
            Write(TwoEntries);

            Assert.Equal(920, MeasuredArenas.Of(300));   // seen
            Assert.Equal(921, MeasuredArenas.Of(301));   // twin
            Assert.Equal(900, MeasuredArenas.Of(100));   // a twin for the same map does not replace the entry
        }

        [Fact]
        public void Count_is_every_map_of_the_entries_and_Twins_the_seen_and_twins_added()
        {
            Write(TwoEntries);

            Assert.Equal(4, MeasuredArenas.Count);   // 100, 200, 201, 202
            Assert.Equal(2, MeasuredArenas.Twins);   // 300 and 301; the twin on 100 was not added
        }

        [Fact]
        public void The_boards_of_an_entry_are_reserved_and_those_of_pools_and_twins_are_not()
        {
            Write(TwoEntries);

            Assert.True(MeasuredArenas.IsReserved(900));
            Assert.True(MeasuredArenas.IsReserved(911));
            Assert.False(MeasuredArenas.IsReserved(920));
            Assert.False(MeasuredArenas.IsReserved(921));
            Assert.False(MeasuredArenas.IsReserved(930));
        }

        [Fact]
        public void A_subarea_s_pool_is_read_and_another_is_empty()
        {
            Write(TwoEntries);

            Assert.Equal(new long[] { 930, 931 }, MeasuredArenas.PoolOf(55));
            Assert.Empty(MeasuredArenas.PoolOf(56));
        }

        [Fact]
        public void MapOf_goes_back_to_the_lowest_map_of_a_board_in_any_entry()
        {
            Write(TwoEntries);

            Assert.Equal(100, MeasuredArenas.MapOf(900));
            Assert.Equal(200, MeasuredArenas.MapOf(911));   // a place's board leads back too
            Assert.Equal(300, MeasuredArenas.MapOf(920));
            Assert.Equal(0, MeasuredArenas.MapOf(100));     // a roleplay map is nobody's board
        }

        /// <summary>The shipped file has separator rows ({}, {"_": "..."}) between its groups.</summary>
        [Fact]
        public void Separator_rows_and_entries_without_boards_are_skipped()
        {
            Write(@"{ ""arenas"": [
                {""_"": ""Amakna Village subzones""},
                { ""name"": ""Real"", ""maps"": [100], ""arenas"": [900], ""why"": ""t"" },
                {},
                { ""name"": ""No boards"", ""maps"": [101], ""arenas"": [], ""why"": ""t"" },
                { ""name"": ""No maps"", ""arenas"": [901], ""why"": ""t"" }
            ] }");

            Assert.Equal(1, MeasuredArenas.Count);
            Assert.Equal(900, MeasuredArenas.Of(100));
            Assert.Equal(0, MeasuredArenas.Of(101));
            // A place with no maps still keeps its board out of the general pool (the PvP one).
            Assert.True(MeasuredArenas.IsReserved(901));
        }

        [Fact]
        public void A_missing_or_broken_file_is_nothing_and_does_not_throw()
        {
            MeasuredArenas.Forget();   // the file does not exist yet
            Assert.Equal(0, MeasuredArenas.Of(100));
            Assert.Empty(MeasuredArenas.PoolOf(55));
            Assert.False(MeasuredArenas.IsReserved(900));

            Write("{ not json");
            Assert.Equal(0, MeasuredArenas.Of(100));
            Assert.Equal(0, MeasuredArenas.Count);
        }
    }
}