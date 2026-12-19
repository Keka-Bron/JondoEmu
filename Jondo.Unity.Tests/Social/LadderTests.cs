using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Social
{
    /// <summary>
    /// The ladder window's tabs: the lines as the real server wrote them in «koliseo completo con
    /// invitacion-koli 2vs2-hasta final de combate», the rankings, the Koliseo's filters and the
    /// dreams' order by the client's own rule.
    /// </summary>
    [Collection("MapManager")]
    public class LadderTests : IDisposable
    {
        private static readonly Ladders.Person Recorder = new(4618496, 290, 11, 0, "Hero-Example", 354);
        private static readonly LadderCharacter Hero = new(290, 11, "Hero-Example", Gender.Male, 354, 4618496);
        private readonly List<long> _koliseo = new();
        private readonly List<long> _dreams = new();
        private readonly int _seasons = KoliseoLadder.LastSeasonNumber();

        public void Dispose()
        {
            Ladders.PeopleOverride = null;
            foreach (long id in _koliseo) KoliseoLadder.Erase(id);
            KoliseoLadder.EraseSeasonsAfter(_seasons);
            foreach (long id in _dreams) Ladders.EraseDream(id);
        }

        private sealed class RecordingCodec : IGameCodec
        {
            public List<GameFrame> Frames { get; } = [];

            public byte[] Encode(GameFrame frame)
            {
                Frames.Add(frame);
                return [];
            }

            public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new NotSupportedException();
        }

        private static GameSession Player(long character, RecordingCodec codec)
        {
            var session = new GameSession(codec, _ => Task.CompletedTask);
            session.BindAccount(1, 290);
            session.State.CharacterId = character;
            session.EnterWorld();
            return session;
        }

        private static async Task Dispatch(GameSession session, GameRequest request, int uid)
        {
            var result = await GameNodeProxy.DispatchTypedAsync(session, new GameFrame(request, uid),
                new(session, new GameEntryBackend()));
            Assert.Equal(GameEntryResult.Handled, result);
        }

        private static async Task<T> Ask<T>(long character, GameRequest request, int uid = -9) where T : GamePayload
        {
            var codec = new RecordingCodec();
            await Dispatch(Player(character, codec), request, uid);
            var frame = Assert.Single(codec.Frames);
            var reply = Assert.IsType<T>(frame.Content);
            Assert.Equal(reply is GameEvent ? (int?)null : uid, frame.Uid);
            return reply;
        }

        private static void People(params (Ladders.Person Who, long Experience)[] people)
            => Ladders.PeopleOverride = () => people;

        [Fact]
        public void The_player_s_own_experience_line_is_the_capture_s()
        {
            var line = new Ladders.ExperienceLine(13353, Recorder, 23793536711);
            Assert.Equal(new LadderExperienceEntry(13353, Hero, 23793536711), LadderHandler.Entry(line));
        }

        [Fact]
        public void The_player_s_own_achievements_line_is_the_capture_s()
        {
            var line = new Ladders.AchievementLine(20973, Recorder, 8093);
            Assert.Equal(new LadderAchievementEntry(20973, Hero, 8093), LadderHandler.Entry(line));
        }

        [Fact]
        public void A_koliseo_line_and_a_woman_s_experience_line_are_the_capture_s()
        {
            var ladderOne = new Ladders.Person(60000007, 294, 9, 0, "Ladder-1", 345);
            var koliseo = LadderHandler.Entry(new Ladders.KoliseoLine(1, ladderOne, 78, 46, 3903));
            Assert.Equal(new LadderKoliseoEntry(1, new(294, 9, "Ladder-1", Gender.Male, 345, 60000007),
                78, 46, 3903), koliseo);

            var ladderTwo = new Ladders.Person(6000008, 290, 16, 1, "Rank-2", 968);
            var experience = LadderHandler.Entry(new Ladders.ExperienceLine(1, ladderTwo, 10452596305257));
            Assert.Equal(new LadderExperienceEntry(1, new(290, 16, "Rank-2", Gender.Female, 968, 6000008),
                10452596305257), experience);
        }

        [Fact]
        public async Task An_empty_search_does_not_replace_the_players_personal_rank()
        {
            People((Recorder, 0));
            var codec = new RecordingCodec();
            var player = Player(Recorder.Id, codec);
            await Dispatch(player, new LadderAchievementSearchRequest(290, "No match"), -1);
            await Dispatch(player, new LadderAchievementOwnRankRequest(290), 0);

            Assert.Collection(codec.Frames,
                search =>
                {
                    Assert.Equal(-1, search.Uid);
                    Assert.Empty(Assert.IsType<LadderAchievementSearchResponse>(search.Content).Entries);
                },
                own =>
                {
                    Assert.Equal(0, own.Uid);
                    Assert.Equal(Hero, Assert.IsType<LadderAchievementOwnRankResponse>(own.Content).Entry?.Character);
                });
        }

        [Fact]
        public void A_dream_line_carries_intensity_waves_turn_and_day()
        {
            var done = new DateTime(2026, 7, 5, 23, 25, 49, DateTimeKind.Utc).AddTicks(3426245);
            var line = new Ladders.DreamLine(11223, Recorder, false, 4, 6, 20, done);
            var entry = LadderHandler.Entry(line);
            Assert.Equal(new LadderInfiniteDreamsEntry(11223, Hero, 4, 20, "2026-07-05T23:25:49.3426245Z", 6), entry);
            Assert.Equal(entry, LadderHandler.Entry(line with { Dreamer = true }));
        }

        [Fact]
        public async Task Only_an_in_world_owner_can_query_the_ladder()
        {
            People((Recorder, 1));
            var codec = new RecordingCodec();
            var guest = new GameSession(codec, _ => Task.CompletedTask);
            await Dispatch(guest, new LadderExperienceListRequest(0), 0);
            guest.BindAccount(1, 290);
            guest.State.CharacterId = Recorder.Id;
            await Dispatch(guest, new LadderWorldEventRewardsRequest(), 0);
            Assert.Empty(codec.Frames);
        }

        [Fact]
        public async Task Only_the_world_event_instance_list_is_correlated()
        {
            Assert.Empty((await Ask<LadderWorldEventRewardsEvent>(Recorder.Id, new LadderWorldEventRewardsRequest())).Events);
            Assert.Empty((await Ask<LadderWorldEventInstancesResponse>(Recorder.Id, new LadderWorldEventInstancesRequest(), 0)).Instances);
        }

        [Fact]
        public async Task Personal_rank_and_search_can_reach_beyond_the_top_hundred_using_the_full_id()
        {
            var me = Recorder with { Id = (1L << 32) + Recorder.Id, Sex = 1 };
            People(Enumerable.Range(0, 100).Select(i => (Recorder with { Id = Recorder.Id + i, Name = $"Other{i}" }, 10L))
                .Append((me, 1L)).ToArray());
            var top = await Ask<LadderExperienceListResponse>(me.Id, new LadderExperienceListRequest(0), 0);
            Assert.Equal(100, top.Entries.Count);
            Assert.Equal("Other0", top.Entries[0].Character.Name);
            var own = await Ask<LadderExperienceOwnRankResponse>(me.Id, new LadderExperienceOwnRankRequest(290), int.MinValue);
            Assert.Equal(new LadderExperienceEntry(101, new(290, 11, me.Name, Gender.Female, 354, 4618496), 1), own.Entry);
            var search = await Ask<LadderExperienceSearchResponse>(me.Id, new LadderExperienceSearchRequest(290, " HERO "));
            Assert.Equal(own.Entry, Assert.Single(search.Entries));
            Assert.Null((await Ask<LadderExperienceOwnRankResponse>(me.Id, new LadderExperienceOwnRankRequest(291))).Entry);
        }

        [Fact]
        public async Task Achievement_list_own_and_search_share_the_server_filter()
        {
            People((Recorder, 0), (Recorder with { Id = Recorder.Id + 1, Server = 291 }, 0));
            var list = await Ask<LadderAchievementListResponse>(Recorder.Id, new LadderAchievementListRequest(290));
            var entry = Assert.Single(list.Entries);
            Assert.Equal(290, entry.Character.ServerId);
            Assert.Equal(entry, (await Ask<LadderAchievementOwnRankResponse>(Recorder.Id, new LadderAchievementOwnRankRequest(290), 0)).Entry);
            var search = await Ask<LadderAchievementSearchResponse>(Recorder.Id, new LadderAchievementSearchRequest(290, "example"));
            Assert.Equal(entry, Assert.Single(search.Entries));
            Assert.Null((await Ask<LadderAchievementOwnRankResponse>(Recorder.Id, new LadderAchievementOwnRankRequest(291))).Entry);
        }

        // ─── The rankings ───────────────────────────────────────────────────────────────────

        [Fact]
        public void Experience_ranks_one_server_and_names_are_searched()
        {
            People((new Ladders.Person(9_300_001, 290, 1, 0, "Uno", 100), 5_000),
                   (new Ladders.Person(9_300_002, 290, 2, 1, "Dos", 150), 90_000),
                   (new Ladders.Person(9_300_003, 291, 3, 0, "Tres", 200), 900_000));

            var here = Ladders.Experience(290);
            Assert.Equal(new long[] { 9_300_002, 9_300_001 }, here.Select(l => l.Who.Id));
            Assert.Equal(new[] { 1, 2 }, here.Select(l => l.Rank));
            Assert.Equal(3, Ladders.Experience(0).Count);
            Assert.Equal(9_300_003, Ladders.Experience(0)[0].Who.Id);

            var found = Ladders.Named(Ladders.Experience(0), l => l.Who, "uno");
            Assert.Equal((9_300_001L, 3), (found.Single().Who.Id, found.Single().Rank));
            Assert.Empty(Ladders.Named(Ladders.Experience(0), l => l.Who, "  "));
        }

        [Fact]
        public async Task The_koliseo_ranks_the_placed_by_rating_with_the_tab_s_filters()
        {
            long a = 9_300_011, b = 9_300_012;
            foreach (long id in new[] { a, b }) { KoliseoLadder.Erase(id); _koliseo.Add(id); }
            People((new Ladders.Person(a, 290, 8, 0, "Ganador", 200), 0),
                   (new Ladders.Person(b, 290, 9, 0, "Perdedor", 35), 0));

            Assert.DoesNotContain(Ladders.Koliseo(1), l => l.Who.Id == a);    // not placed yet
            for (int i = 0; i < KoliseoLadder.PlacementFights; i++)
                KoliseoLadder.Record(1, new[] { (a, 200) }, new[] { (b, 35) });

            var lines = Ladders.Koliseo(1).Where(l => l.Who.Id == a || l.Who.Id == b).ToList();
            Assert.Equal(new[] { a, b }, lines.Select(l => l.Who.Id));
            Assert.Equal((100, 0), (lines[0].WinRate, lines[1].WinRate));
            Assert.NotEqual(KoliseoLeagues.None, lines[0].League);

            Assert.DoesNotContain(Ladders.Koliseo(1, breed: 8), l => l.Who.Id == b);
            Assert.Contains(Ladders.Koliseo(1, breed: 8), l => l.Who.Id == a);
            Assert.Contains(Ladders.Koliseo(1, firstLevel: 30), l => l.Who.Id == b);
            Assert.DoesNotContain(Ladders.Koliseo(1, firstLevel: 30), l => l.Who.Id == a);
            Assert.Contains(Ladders.Koliseo(1, firstLevel: 200), l => l.Who.Id == a);
            Assert.DoesNotContain(Ladders.Koliseo(2), l => l.Who.Id == a);    // another mode

            var list = await Ask<LadderKoliseoListResponse>(b, new LadderKoliseoListRequest(ArenaType.TwoVsTwo, null, null));
            Assert.Equal(new[] { "Ganador", "Perdedor" }, list.Entries.Select(l => l.Character.Name));
            var own = await Ask<LadderKoliseoOwnRankResponse>(b, new LadderKoliseoOwnRankRequest(ArenaType.TwoVsTwo, 30, 9));
            Assert.Equal(list.Entries[1] with { Rank = 1 }, own.Entry);
            var search = await Ask<LadderKoliseoSearchResponse>(b, new LadderKoliseoSearchRequest(ArenaType.TwoVsTwo, 30, null, "dor"));
            Assert.Equal(own.Entry, Assert.Single(search.Entries));
            Assert.Null((await Ask<LadderKoliseoOwnRankResponse>(b, new LadderKoliseoOwnRankRequest(ArenaType.TwoVsTwo, null, 8))).Entry);
        }

        [Fact]
        public void The_bands_and_the_win_rate()
        {
            Assert.True(Ladders.InBand(29, 20));
            Assert.False(Ladders.InBand(30, 20));
            Assert.True(Ladders.InBand(250, 200));
            Assert.Equal(67, Ladders.WinRate(2, 3));
            Assert.Equal(0, Ladders.WinRate(0, 0));
        }

        /// <summary>
        /// «ui.ladder.infiniteDreamRules»: intensity, then waves, then the earlier turn, then the day;
        /// each keeps his best, and the capture's groups show the dreamer first.
        /// </summary>
        [Fact]
        public async Task Dreams_rank_by_the_client_s_rule_and_each_keeps_his_best()
        {
            long dreamer = 9_300_021, friend = 9_300_022, other = 9_300_023;
            foreach (long id in new[] { dreamer, friend, other }) { Ladders.EraseDream(id); _dreams.Add(id); }
            People((new Ladders.Person(dreamer, 290, 1, 0, "Soñador", 200), 0),
                   (new Ladders.Person(friend, 290, 2, 0, "Amigo", 200), 0),
                   (new Ladders.Person(other, 290, 3, 0, "Otro", 200), 0));
            var day = new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc);

            Ladders.RecordDream(new[] { new Ladders.DreamRecord(friend, false, 4, 10, 30, day.AddMinutes(5)),
                                        new Ladders.DreamRecord(dreamer, true, 4, 10, 30, day.AddMinutes(5)) });
            Ladders.RecordDream(new[] { new Ladders.DreamRecord(other, true, 4, 10, 25, day.AddDays(1)) });
            Assert.Equal(new[] { other, dreamer, friend }, Ladders.Dreams(290).Select(l => l.Who.Id));

            // A worse dream changes nothing; a higher intensity goes first.
            Assert.Empty(Ladders.RecordDream(new[] { new Ladders.DreamRecord(other, true, 3, 50, 1, day) }));
            Assert.Single(Ladders.RecordDream(new[] { new Ladders.DreamRecord(friend, true, 5, 1, 90, day.AddDays(2)) }));
            var lines = Ladders.Dreams(290);
            Assert.Equal(new[] { friend, other, dreamer }, lines.Select(l => l.Who.Id));
            Assert.Equal((5, 1, 90, true), (lines[0].Intensity, lines[0].Waves, lines[0].Turn, lines[0].Dreamer));

            var list = await Ask<LadderInfiniteDreamsListResponse>(dreamer, new LadderInfiniteDreamsListRequest(290));
            Assert.Equal(new[] { "Amigo", "Otro", "Soñador" }, list.Entries.Select(l => l.Character.Name));
            var own = await Ask<LadderInfiniteDreamsOwnRankResponse>(dreamer, new LadderInfiniteDreamsOwnRankRequest(290), 0);
            Assert.Equal(list.Entries[2], own.Entry);
            Assert.Equal("2026-10-22T10:05:00.0000000Z", own.Entry!.CompletionDate);
            var search = await Ask<LadderInfiniteDreamsSearchResponse>(dreamer, new LadderInfiniteDreamsSearchRequest(290, "soñ"));
            Assert.Equal(own.Entry, Assert.Single(search.Entries));
            Assert.Null((await Ask<LadderInfiniteDreamsOwnRankResponse>(dreamer, new LadderInfiniteDreamsOwnRankRequest(291))).Entry);
        }
    }
}
