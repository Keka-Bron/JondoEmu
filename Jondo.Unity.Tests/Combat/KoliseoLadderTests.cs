using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Koliseo ladder: the client's leagues and their buffer, the rating moved by each fight,
    /// placement, the day and the season, the lty the window draws, and a matchmaking that goes
    /// by rating and keeps levels apart unless the ladder says two players are even.
    /// </summary>
    [Collection("MapManager")]
    public class KoliseoLadderTests : IDisposable
    {
        private static readonly DateTime CapturedSeason = new DateTime(2025, 3, 14, 20, 46, 31, 598, DateTimeKind.Utc);
        private readonly List<long> _characters = new();
        private readonly int _seasons;

        public KoliseoLadderTests()
        {
            KoliseoQueue.ForgetEverything();
            _seasons = KoliseoLadder.LastSeasonNumber();
        }

        public void Dispose()
        {
            foreach (long id in _characters) KoliseoLadder.Erase(id);
            KoliseoLadder.EraseSeasonsAfter(_seasons);
            KoliseoLadder.Clock = () => DateTime.UtcNow;
            KoliseoQueue.ForgetEverything();
        }

        private long Character(long id)
        {
            KoliseoLadder.Erase(id);
            _characters.Add(id);
            return id;
        }

        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

#if !JONDO_MODERN_PROTOCOL
        [Fact]
        public void Podium_keeps_three_placed_legends_per_ranked_mode_across_worlds()
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE Characters(Id INTEGER PRIMARY KEY, ServerId INTEGER);
                INSERT INTO Characters VALUES (1,1),(2,2),(3,1),(4,2),(5,1);
                CREATE TABLE KoliseoRatings(CharacterId, Mode, Season, Rating, League, PlacementLeft);
                CREATE TABLE KoliseoPodiums(Season, Mode, Place, CharacterId);
                INSERT INTO KoliseoRatings VALUES
                    (1,0,7,4100,47,0),(2,0,7,4200,47,0),(3,0,7,4200,47,0),(4,0,7,4099,47,0),
                    (5,0,7,4300,47,1),(6,0,7,4500,47,0),(5,1,7,4150,47,0),(1,1,7,3900,46,0),
                    (1,2,6,4400,47,0),(1,3,7,4400,47,0);";
            cmd.ExecuteNonQuery();
            using (var tx = db.BeginTransaction())
            {
                KoliseoLadder.SavePodium(db, tx, 7, 8);
                tx.Commit();
            }
            cmd.CommandText = "DELETE FROM KoliseoRatings";
            cmd.ExecuteNonQuery();
            cmd.CommandText = @"SELECT group_concat(Mode || ':' || Place || ':' || CharacterId)
                FROM (SELECT * FROM KoliseoPodiums WHERE Season=8 ORDER BY Mode, Place)";
            Assert.Equal("0:1:2,0:2:3,0:3:1,1:1:5", cmd.ExecuteScalar());
        }
#endif

        [Fact]
        public void League_ornament_requires_placement_and_expires_with_the_season()
        {
            long a = Character(89821017), b = Character(89821018);
            var start = KoliseoLadder.Current();
            Assert.Equal(0, KoliseoLadder.SeasonOrnament(a));
            Assert.False(new Jondo.Unity.Server.ServerSettings().EarnKoliseoOrnaments);
            Assert.Equal(6, KoliseoLeagues.All.Select(l => l.OrnamentId).Distinct().Count());
            Assert.False(KoliseoLadder.IsLeagueOrnament(0));
            Assert.Equal(0, KoliseoLadder.TitleFor(0));
            Assert.False(KoliseoLadder.IsLeagueTitle(382));
            Assert.False(KoliseoLadder.IsLeagueTitle(389));
            Assert.Equal(Enumerable.Range(383, 6), KoliseoLeagues.All
                .Select(l => KoliseoLadder.TitleFor(l.OrnamentId)).Distinct());
            for (int i = 0; i < KoliseoLadder.PlacementFights; i++)
            {
                Assert.Equal(0, KoliseoLadder.SeasonOrnament(a));
                KoliseoLadder.Record(0, new[] { (a, 200) }, new[] { (b, 200) });
            }
            int tier = KoliseoLadder.SeasonOrnament(a);
            Assert.True(KoliseoLadder.IsLeagueOrnament(tier));
            for (int i = 0; i < 12; i++)
                KoliseoLadder.Record(0, new[] { (b, 200) }, new[] { (a, 200) });
            Assert.Equal(tier, KoliseoLadder.SeasonOrnament(a));
            KoliseoLadder.Clock = () => start.StartUtc + KoliseoLadder.SeasonLength.Add(TimeSpan.FromMinutes(1));
            Assert.Equal(0, KoliseoLadder.SeasonOrnament(a));
        }

        // ─── The leagues ────────────────────────────────────────────────────────────────────

        [Fact]
        public void Legend_position_counts_other_worlds_and_breaks_ties_without_ghosts()
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = @"CREATE TABLE Characters(Id INTEGER, ServerId INTEGER);
                INSERT INTO Characters VALUES (1,290),(2,291),(3,290),(4,291),(5,291),(6,291),(7,291);
                CREATE TABLE KoliseoRatings(CharacterId INTEGER, Season INTEGER, Mode INTEGER,
                    PlacementLeft INTEGER, League INTEGER, Rating INTEGER);
                INSERT INTO KoliseoRatings VALUES (1,1,0,0,47,4000),(2,1,0,0,47,4100),(3,1,0,0,47,4000),
                    (4,1,0,0,47,4000),(5,2,0,0,47,4100),(6,1,1,0,47,4100),(7,1,0,1,47,4100),(8,1,0,0,47,4300);";
            sql.ExecuteNonQuery();
            var row = new KoliseoLadder.Standing { CharacterId = 3, Season = 1, Mode = 0, League = 47,
                Rating = 4000, PlacementLeft = 0 };
            row.LadderPosition = KoliseoLadder.LegendPosition(db, row);
            Assert.Equal(3, row.LadderPosition);
            var view = ArenaPlayerInformationMessages.Snapshot(new[] { row }, null, DateTime.UtcNow);
            Assert.Equal(3, Assert.Single(view.ArenaRanks).LeagueRanking!.LadderPosition);
        }

        [Fact]
        public void The_leagues_are_the_clients_twenty_six()
        {
            var all = KoliseoLeagues.All;
            Assert.Equal(26, all.Count);
            Assert.Equal(new[] { "Bronze", "Silver", "Gold", "Platinum", "Diamond" },
                         all.Where(l => !l.Last).Select(l => l.Tier).Distinct());
            Assert.All(all.Where(l => !l.Last).GroupBy(l => l.Tier), tier => Assert.Equal(5, tier.Count()));
            Assert.Equal((6, 0, 419), (all[0].Id, all[0].Low, all[0].High));
            Assert.Equal((47, "Legend", true), (all[^1].Id, all[^1].Tier, all[^1].Last));
            // Each division overlaps the next by 50: the buffer.
            for (int i = 0; i + 2 < all.Count; i++) Assert.Equal(50, all[i].High - all[i + 1].Low + 1);
        }

        [Fact]
        public void Placement_takes_the_first_division_whose_top_the_rating_does_not_pass()
        {
            Assert.Equal(6, KoliseoLeagues.Place(0));
            Assert.Equal(6, KoliseoLeagues.Place(419));
            Assert.Equal(7, KoliseoLeagues.Place(420));
            Assert.Equal(46, KoliseoLeagues.Place(3999));
            if (Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal))
            {
                Assert.Equal(47, KoliseoLeagues.Place(4000));
                Assert.Equal(47, KoliseoLeagues.Move(46, 4000));
                Assert.Equal(47, KoliseoLeagues.Move(45, 4000));
                Assert.Equal(46, KoliseoLeagues.Move(46, 3999));
                Assert.Equal(47, KoliseoLeagues.Move(47, 3999));
                Assert.Equal(46, KoliseoLeagues.Move(47, 3998));
            }
            else Assert.Equal(46, KoliseoLeagues.Place(4000));
            Assert.Equal(47, KoliseoLeagues.Place(4001));
            Assert.Equal(47, KoliseoLeagues.Place(9000));
        }

        [Fact]
        public void A_division_is_kept_inside_its_bounds_and_left_outside_them()
        {
            Assert.Equal(7, KoliseoLeagues.Move(7, 400));     // Bronze 2 down to 400: still Bronze 2
            Assert.Equal(6, KoliseoLeagues.Move(6, 400));     // Bronze 1 up to 400: still Bronze 1
            Assert.Equal(7, KoliseoLeagues.Move(6, 420));     // over 419: Bronze 2
            Assert.Equal(6, KoliseoLeagues.Move(7, 369));     // under 370: Bronze 1
            Assert.Equal(8, KoliseoLeagues.Move(6, 700));     // a long way up: where 700 is
            Assert.Equal(47, KoliseoLeagues.Move(46, 4500));
            Assert.Equal(7, KoliseoLeagues.Move(KoliseoLeagues.None, 500));
        }

        // ─── The rating ─────────────────────────────────────────────────────────────────────

        [Fact]
        public void Placement_is_five_fights_then_a_league_and_an_even_fight_is_worth_45()
        {
            KoliseoLadder.Clock = () => new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            long a = Character(9_100_000_001), b = Character(9_100_000_002);
            Assert.Equal(1000, KoliseoLadder.Of(a, 0, 200).Rating);
            Assert.Equal(500, KoliseoLadder.StartingRating(100));

            // Five placement fights, won by a against b: 90 for the first even one, and no
            // league until the fifth.
            var after = KoliseoLadder.Record(0, new[] { (a, 200) }, new[] { (b, 200) });
            Assert.Equal(1090, after.Single(s => s.CharacterId == a).Rating);
            Assert.Equal(910, after.Single(s => s.CharacterId == b).Rating);
            for (int i = 0; i < 3; i++) KoliseoLadder.Record(0, new[] { (a, 200) }, new[] { (b, 200) });
            var winner = KoliseoLadder.Of(a, 0, 200);
            Assert.Equal((1, KoliseoLeagues.None), (winner.PlacementLeft, winner.League));
            after = KoliseoLadder.Record(0, new[] { (a, 200) }, new[] { (b, 200) });
            winner = after.Single(s => s.CharacterId == a);
            var loser = after.Single(s => s.CharacterId == b);
            Assert.True(winner.Placed);
            Assert.Equal(KoliseoLeagues.Place(winner.Rating), winner.League);
            Assert.Equal(KoliseoLeagues.Place(loser.Rating), loser.League);
            Assert.Equal((5, 5, 5, 5), (winner.SeasonWins, winner.SeasonFights, winner.DayWins, winner.DayFights));
            Assert.Equal((0, 5), (loser.SeasonWins, loser.SeasonFights));

            // Placed: K = 90 on the Elo curve, 45 for an even fight.
            Assert.Equal(0.5, KoliseoLadder.Expected(1234, 1234));
            Assert.Equal(45, KoliseoLadder.K / 2);
            int rw = winner.Rating, rl = loser.Rating;
            after = KoliseoLadder.Record(0, new[] { (b, 200) }, new[] { (a, 200) });
            int gain = (int)Math.Round(rl + KoliseoLadder.K * (1 - KoliseoLadder.Expected(rl, rw)), MidpointRounding.AwayFromZero);
            int loss = (int)Math.Round(rw - KoliseoLadder.K * KoliseoLadder.Expected(rw, rl), MidpointRounding.AwayFromZero);
            Assert.Equal(gain, after.Single(s => s.CharacterId == b).Rating);
            Assert.Equal(loss, after.Single(s => s.CharacterId == a).Rating);
        }

        [Fact]
        public void The_day_counters_start_again_each_day_and_a_new_season_starts_everything_again()
        {
            var today = new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            KoliseoLadder.Clock = () => today;
            long a = Character(9_100_000_011), b = Character(9_100_000_012);
            KoliseoLadder.Record(1, new[] { (a, 150) }, new[] { (b, 150) });
            Assert.Equal((1, 1), (KoliseoLadder.Of(a, 1, 150).DayWins, KoliseoLadder.Of(a, 1, 150).DayFights));
            // Another mode is another standing.
            Assert.Equal(0, KoliseoLadder.Of(a, 2, 150).SeasonFights);

            KoliseoLadder.Clock = () => today.AddDays(1);
            var tomorrow = KoliseoLadder.Of(a, 1, 150);
            Assert.Equal((0, 0, 1, 1), (tomorrow.DayWins, tomorrow.DayFights, tomorrow.SeasonWins, tomorrow.SeasonFights));

            int season = KoliseoLadder.Current().Number;
            var over = KoliseoLadder.Current().StartUtc + KoliseoLadder.SeasonLength + TimeSpan.FromMinutes(1);
            KoliseoLadder.Clock = () => over;
            Assert.True(KoliseoLadder.Current().Number > season);
            var fresh = KoliseoLadder.Of(a, 1, 150);
            Assert.Equal((750, KoliseoLadder.PlacementFights, 0), (fresh.Rating, fresh.PlacementLeft, fresh.SeasonFights));
        }

        // ─── Arena player information ───────────────────────────────────────────────────────

        /// <summary>Unplaced everywhere: actual initial ratings and five placement fights per mode.</summary>
        [Fact]
        public void An_unplaced_character_gets_its_own_initial_arena_standings()
        {
            KoliseoLadder.StartSeason(CapturedSeason);
            KoliseoLadder.Clock = () => CapturedSeason.AddDays(10);
            long a = Character(9_100_000_021);
            var actual = ArenaPlayerInformationService.Live.Snapshot(a, 200);
            Assert.Equal("1970-01-01T00:00:00.000Z", actual.BanEndDate);
            ArenaRank[] expected = [
                new(ArenaType.OneVsOne, 0, -1, 5, 0, 0, 0, new(-1, 1000, 0), 0),
                new(ArenaType.TwoVsTwo, 0, -1, 5, 0, 0, 0, new(-1, 1000, 0), 0),
                new(ArenaType.ThreeVsThree, 0, -1, 5, 0, 0, 0, new(-1, 1000, 0), 0),
                new(ArenaType.Event, 0, -1, 5, 0, 0, 0, new(-1, 1000, 0), 0)];
            Assert.Equal(expected, actual.ArenaRanks);
        }

        /// <summary>
        /// After a lost 2v2, as in "koliseo completo": that mode with 4 placement fights left, one
        /// fight in the season and in the day, no win.
        /// </summary>
        [Fact]
        public void A_lost_fight_updates_only_its_modes_placement_rating_and_counters()
        {
            KoliseoLadder.StartSeason(CapturedSeason);
            KoliseoLadder.Clock = () => CapturedSeason.AddDays(10);
            long me = Character(9_100_000_031), mate = Character(9_100_000_032);
            long them1 = Character(9_100_000_033), them2 = Character(9_100_000_034);
            KoliseoLadder.Record(1, new[] { (them1, 200), (them2, 200) }, new[] { (me, 200), (mate, 200) });

            var actual = ArenaPlayerInformationService.Live.Snapshot(me, 200);
            Assert.Equal(new ArenaRank(ArenaType.TwoVsTwo, 0, -1, 4, 0, 1, 0, new(-1, 910, 0), 1),
                Assert.Single(actual.ArenaRanks, rank => rank.ArenaType == ArenaType.TwoVsTwo));
            Assert.All(actual.ArenaRanks.Where(rank => rank.ArenaType != ArenaType.TwoVsTwo), rank =>
            {
                Assert.Equal(5, rank.FightNeededForLadder);
                Assert.Equal(0, rank.SeasonFightCount);
                Assert.Equal(new ArenaLeagueRanking(-1, 1000, 0), rank.LeagueRanking);
            });
        }

        // ─── The matchmaking ────────────────────────────────────────────────────────────────

        private static void Profiles(Dictionary<long, KoliseoQueue.Profile> profiles)
            => KoliseoQueue.Describe = (id, _) => profiles[id];

        [Fact]
        public void Three_pairs_do_not_block_the_oldest_pair_when_two_solos_wait()
        {
            KoliseoQueue.Describe = (_, _) => new KoliseoQueue.Profile(150, 1000, false);
            foreach (int i in new[] {1, 3, 5})
                Assert.Equal(2, KoliseoQueue.EnrolUnit(new long[] { i, i+1 }, 2));
            Assert.Null(KoliseoQueue.TryMatch(2, 3));
            Assert.True(KoliseoQueue.Enrol(7, 2));
            Assert.True(KoliseoQueue.Enrol(8, 2));
            var match = KoliseoQueue.TryMatch(2, 3);
            Assert.NotNull(match);
            Assert.Contains(1L, match.Value.Blue);
            Assert.Contains(2L, match.Value.Blue);
            Assert.Contains(3L, match.Value.Red);
            Assert.Contains(4L, match.Value.Red);
            Assert.True(KoliseoQueue.Waits(5) && KoliseoQueue.Waits(6));
            Assert.Equal(2, KoliseoQueue.CountIn(2));
        }

        [Fact]
        public void Levels_far_apart_do_not_meet_unless_the_ladder_says_they_are_even()
        {
            var low = new KoliseoQueue.Profile(50, 1000, false);
            var high = new KoliseoQueue.Profile(200, 1000, false);
            Assert.False(KoliseoQueue.CanMeet(low, high, KoliseoQueue.RatingWindowMax));
            Assert.True(KoliseoQueue.CanMeet(low, low with { Level = 70 }, 150));
            // Both placed and within 100 points: the ladder says they are even.
            Assert.True(KoliseoQueue.CanMeet(low with { Placed = true }, high with { Placed = true, Rating = 1080 }, 150));
            Assert.False(KoliseoQueue.CanMeet(low with { Placed = true }, high with { Placed = true, Rating = 1150 }, KoliseoQueue.RatingWindowMax));
            // Nor does waiting widen the level gap: only the rating window grows.
            Assert.Equal(150, KoliseoQueue.RatingWindow(TimeSpan.Zero));
            Assert.Equal(450, KoliseoQueue.RatingWindow(TimeSpan.FromSeconds(30)));
            Assert.Equal(KoliseoQueue.RatingWindowMax, KoliseoQueue.RatingWindow(TimeSpan.FromHours(1)));
        }

        [Fact]
        public void The_rating_window_widens_with_the_wait()
        {
            var now = new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            KoliseoQueue.Clock = () => now;
            Profiles(new Dictionary<long, KoliseoQueue.Profile>
            {
                [1] = new(200, 1000, true),
                [2] = new(200, 1400, true),
            });
            KoliseoQueue.Enrol(1, 0);
            KoliseoQueue.Enrol(2, 0);
            Assert.Null(KoliseoQueue.TryMatch(0, 1));             // 400 apart, a window of 150

            now = now.AddSeconds(30);                             // 450 now
            var match = KoliseoQueue.TryMatch(0, 1);
            Assert.NotNull(match);
            Assert.Equal(new long[] { 1 }, match!.Value.Blue);
            Assert.Equal(new long[] { 2 }, match.Value.Red);
            Assert.Equal(0, KoliseoQueue.Count);
        }

        [Fact]
        public void A_cancelled_offer_preserves_a_partys_wait_and_membership()
        {
            var now = new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            KoliseoQueue.Clock = () => now;
            Profiles(Enumerable.Range(1, 6).ToDictionary(id => (long)id,
                id => new KoliseoQueue.Profile(200, id <= 4 ? 1_000 : 1_300, true)));
            KoliseoQueue.EnrolUnit(new long[] { 1, 2 }, 1);
            KoliseoQueue.EnrolUnit(new long[] { 3, 4 }, 1);
            Assert.NotNull(KoliseoQueue.TryMatch(1, 2, out var waiting));

            now = now.AddSeconds(25);
            var eligible = new HashSet<long> { 1, 2 };
            Assert.True(KoliseoQueue.Restore(1, waiting, eligible).SetEquals(eligible));
            Assert.Empty(KoliseoQueue.Restore(1, waiting, eligible));
            Assert.False(KoliseoQueue.Waits(3));
            Assert.False(KoliseoQueue.Waits(4));
            KoliseoQueue.EnrolUnit(new long[] { 5, 6 }, 1);

            var match = KoliseoQueue.TryMatch(1, 2);
            Assert.NotNull(match);
            Assert.Equal(new long[] { 1, 2 }, match!.Value.Blue);
            Assert.Equal(new long[] { 5, 6 }, match.Value.Red);
        }

        [Fact]
        public void The_closest_ratings_are_matched_and_the_sides_evened()
        {
            KoliseoQueue.Clock = () => new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            Profiles(new Dictionary<long, KoliseoQueue.Profile>
            {
                [1] = new(200, 1000, true),
                [2] = new(200, 3000, true),    // far from everybody
                [3] = new(200, 1100, true),
                [4] = new(200, 1050, true),
                [5] = new(200, 950, true),
            });
            foreach (long id in new long[] { 1, 2, 3, 4, 5 }) KoliseoQueue.Enrol(id, 1);

            var match = KoliseoQueue.TryMatch(1, 2);
            Assert.NotNull(match);
            var everyone = match!.Value.Blue.Concat(match.Value.Red).OrderBy(i => i).ToArray();
            Assert.Equal(new long[] { 1, 3, 4, 5 }, everyone);
            Assert.True(KoliseoQueue.Waits(2));
            // 1000+1050 against 1100+950: 2050 each.
            Assert.Equal(new long[] { 1, 4 }, match.Value.Blue.OrderBy(i => i).ToArray());
        }

        [Fact]
        public void A_party_is_never_split_and_level_gaps_keep_players_apart()
        {
            KoliseoQueue.Clock = () => new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            Profiles(new Dictionary<long, KoliseoQueue.Profile>
            {
                [1] = new(200, 1000, false),
                [2] = new(60, 300, false),     // a party of a 200 and a 60: they chose each other
                [3] = new(200, 1000, false),
                [4] = new(190, 1000, false),
                [5] = new(80, 400, false),
            });
            Assert.Equal(2, KoliseoQueue.EnrolUnit(new long[] { 1, 2 }, 1));
            KoliseoQueue.Enrol(3, 1);
            KoliseoQueue.Enrol(4, 1);
            // The 60 cannot meet the 200s on the other side: no match.
            Assert.Null(KoliseoQueue.TryMatch(1, 2));

            // Nor can two solos of 200 and 80 make a side.
            KoliseoQueue.Leave(1);
            KoliseoQueue.Leave(2);
            KoliseoQueue.Enrol(5, 1);
            Assert.Null(KoliseoQueue.TryMatch(1, 2));
            Assert.Equal(3, KoliseoQueue.Count);
        }

        // ─── Leaving the queue ──────────────────────────────────────────────────────────────

        [Fact]
        public void A_party_that_enrolled_together_leaves_together()
        {
            KoliseoQueue.Clock = () => new DateTime(2026, 9, 27, 10, 0, 0, DateTimeKind.Utc);
            Profiles(new Dictionary<long, KoliseoQueue.Profile>
            {
                [1] = new(200, 1000, false),
                [2] = new(200, 1000, false),
                [3] = new(200, 1000, false),
            });
            KoliseoQueue.EnrolUnit(new long[] { 1, 2 }, 1);
            KoliseoQueue.Enrol(3, 1);

            var (mode, members) = KoliseoQueue.LeaveWithUnit(2);
            Assert.Equal(1, mode);
            Assert.Equal(new long[] { 1, 2 }, members.OrderBy(i => i).ToArray());
            Assert.False(KoliseoQueue.Waits(1));
            Assert.True(KoliseoQueue.Waits(3));

            Assert.Equal(-1, KoliseoQueue.LeaveWithUnit(99).Mode);
        }

        /// <summary>
        /// The window's leave button (lsi) takes the party out and tells each of them with the lsx
        /// of leaving: f1 absent -- not searching -- and reason 3, which the client's window reads
        /// as "search a fight" again. The captured mode is deliberately omitted.
        /// </summary>
        [Fact]
        public async Task The_leave_button_puts_every_window_of_the_party_back_to_search()
        {
            const long leader = 8_950_000_201, partner = 8_950_000_202;
            Profiles(new Dictionary<long, KoliseoQueue.Profile>
            {
                [leader] = new(200, 1000, false),
                [partner] = new(200, 1000, false),
            });
            await using var mine = await PortalTests.Wire.Open(leader);
            await using var theirs = await PortalTests.Wire.Open(partner);
            KoliseoQueue.EnrolUnit(new[] { leader, partner }, 1);

            await KoliseoHandler.LeaveQueueAsync(mine.Session);

            foreach (var wire in new[] { mine, theirs })
            {
                var (op, payload) = Assert.Single(await wire.Drain());
                Assert.Equal(Op.Lsx, op);
                Assert.Equal(Hex("1803"), payload);
            }
            Assert.False(KoliseoQueue.Waits(leader));
            Assert.False(KoliseoQueue.Waits(partner));
        }
    }
}
