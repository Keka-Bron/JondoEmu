using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The temporal anomalies' places: where a travel lands, the guardian's group, the exit and the
    /// clocks (measured in the two anomaly captures; content/anomalies/places.json).
    /// </summary>
    [Collection("MapManager")]
    public class AnomalyPlaceTests
    {
        private const int AnomaliesSubArea = 916;

        [Fact]
        public void Every_place_is_in_the_anomalies_subarea_and_its_entry_has_the_exit()
        {
            if (AnomalyPlaces.All.Count == 0) return;   // no content
            Interactives.Initialize();
            Assert.Equal(11, AnomalyPlaces.All.Count);
            foreach (var place in AnomalyPlaces.All)
            {
                if (DatabaseManager.SubAreaOfMap(place.Entry) == 0) return;   // no world data in this base
                Assert.Equal(AnomaliesSubArea, DatabaseManager.SubAreaOfMap(place.Entry));
                Assert.Equal(AnomaliesSubArea, DatabaseManager.SubAreaOfMap(place.Room));
                var exit = Interactives.ElementsOf(place.Entry).FirstOrDefault(e => e.Id == place.Exit);
                Assert.True(exit.Id != 0, $"{place.Name}: no element {place.Exit} on {place.Entry}");
                Assert.InRange(exit.Gfx, 64415, 64424);
            }
        }

        [Fact]
        public void Noximilian_waits_in_his_workshop_with_his_three_and_fights_on_its_arena()
        {
            var workshop = AnomalyPlaces.ByRoom(196086786);
            if (workshop == null) return;
            Assert.Equal(5781, workshop.Guardian);
            Assert.Equal(new[] { 5781, 5714, 5720, 5710 }, AnomalyPlaces.GroupOf(workshop, new Random(1)));
            Assert.Equal(196089346, AnomalyPlaces.ArenaOf(196086786));
            Assert.Same(workshop, AnomalyPlaces.ByEntry(196085762));
        }

        [Fact]
        public void A_guardian_with_no_measured_group_takes_one_of_each_family()
        {
            var tower = AnomalyPlaces.All.FirstOrDefault(p => p.Guardian == 5684);   // Agonie, Mineral Tower
            if (tower == null) return;
            var group = AnomalyPlaces.GroupOf(tower, new Random(7));
            Assert.Equal(4, group.Count);
            Assert.Equal(5684, group[0]);
            Assert.InRange(group[1], 5714, 5718);   // a brutoforme
            Assert.InRange(group[2], 5719, 5723);   // a cublaforme
            Assert.InRange(group[3], 5709, 5713);   // a kaxaforme
        }

        /// <summary>Julith brings a fourth chronomorph: two of one family.</summary>
        [Fact]
        public void Julith_comes_with_four_chronomorphs()
        {
            var brakmar = AnomalyPlaces.All.FirstOrDefault(p => p.Guardian == AnomalyPlaces.Julith);
            if (brakmar == null) return;
            var group = AnomalyPlaces.GroupOf(brakmar, new Random(7));
            Assert.Equal(5, group.Count);
            Assert.Equal(AnomalyPlaces.Julith, group[0]);
            Assert.All(group.Skip(1), m => Assert.True(AnomalyPlaces.IsChronomorph(m)));
        }

        /// <summary>A place's group is the same through the anomaly's cycle: the same dice, the same three.</summary>
        [Fact]
        public void A_guardians_group_stays_the_same_through_the_cycle()
        {
            var tower = AnomalyPlaces.All.FirstOrDefault(p => p.Guardian == 5684);
            if (tower == null || Anomalies.Duration <= 0) return;
            var now = DateTimeOffset.FromUnixTimeSeconds(1_786_573_500);
            var first = AnomalyPlaces.GroupOf(tower, new Random(AnomalyPlaces.GroupSeed(tower, now)));
            Assert.Equal(first, AnomalyPlaces.GroupOf(tower, new Random(AnomalyPlaces.GroupSeed(tower, now.AddSeconds(30)))));
        }

        /// <summary>
        /// The anomaly fragment's rates (Dofus pour les noobs): 40 % off a chronomorph in the
        /// guardian's room, nothing off the guardian; 1, 5, 10 and 20 % in an anomaly's zone by the
        /// side's elixir; nothing elsewhere. The elixir rows are named by state or alteration.
        /// </summary>
        [Fact]
        public void The_fragments_drop_at_the_guides_rates()
        {
            if (AnomalyPlaces.All.Count == 0) return;
            Assert.Equal(40, AnomalyLoot.FragmentChance(5714, inRoom: true, inZone: false, elixir: 0));
            Assert.Equal(0, AnomalyLoot.FragmentChance(5663, inRoom: true, inZone: false, elixir: 3));
            Assert.Equal(new double[] { 1, 5, 10, 20 },
                Enumerable.Range(0, 4).Select(e => AnomalyLoot.FragmentChance(102, false, true, e)));
            Assert.Equal(0, AnomalyLoot.FragmentChance(102, false, false, 3));

            Assert.Equal(1, AnomalyLoot.ElixirNamed("HS", 3383));
            Assert.Equal(3, AnomalyLoot.ElixirNamed("HA", 52));
            Assert.Null(AnomalyLoot.ElixirNamed("HS", 3382));
            Assert.Null(AnomalyLoot.ElixirNamed("PL", 50));
        }

        [Fact]
        public void An_anomaly_keeps_its_place_through_its_cycle()
        {
            if (AnomalyPlaces.All.Count == 0 || Anomalies.Duration <= 0) return;
            var start = DateTimeOffset.FromUnixTimeSeconds(1_786_573_500);
            long cycle = AnomalyPlaces.Cycle(609, start);
            var place = AnomalyPlaces.Of(609, start);
            Assert.NotNull(place);
            for (int minute = 0; minute < Anomalies.Duration; minute++)
            {
                var then = start.AddMinutes(minute);
                if (AnomalyPlaces.Cycle(609, then) != cycle) break;
                Assert.Same(place, AnomalyPlaces.Of(609, then));
            }
        }

        /// <summary>
        /// The world map's anomalies panel: every zone the official server lists (297), each an lzj
        /// { f2 the subarea } -- and an open anomaly's { f1 its zone's 120 %, f2, f3 open, f4 its
        /// closing in milliseconds within the anomaly's two hours }.
        /// </summary>
        [Fact]
        public void The_anomalies_panel_lists_every_zone_and_each_open_anomaly()
        {
            if (Anomalies.All.Count == 0 || AnomalyZones.SubAreas.Count == 0) return;
            Assert.Equal(297, AnomalyZones.SubAreas.Count);
            var now = DateTimeOffset.FromUnixTimeSeconds(1_786_573_500);
            var entries = AnomalyHandler.BuildSubareaInformation(now).Subareas;
            Assert.Equal(AnomalyZones.SubAreas.Union(Anomalies.All.Select(a => a.SubAreaId)).Count(), entries.Count);

            var open = entries.Where(e => e.HasAnomaly).ToList();
            Assert.Equal(Anomalies.All.Count, open.Count);
            foreach (var e in open)
            {
                Assert.Equal(AnomalyHandler.AnomalyZoneBonus, e.RewardRate);
                Assert.True(Anomalies.TryGet(e.SubareaId, out _));
                Assert.InRange(e.AnomalyClosingTime - now.ToUnixTimeMilliseconds(), 60_000, Anomalies.Duration * 60_000L);
            }
            Assert.All(entries.Where(e => !e.HasAnomaly), e => { Assert.Equal(0, e.RewardRate); Assert.Equal(0, e.AnomalyClosingTime); });
        }

        /// <summary>
        /// A listed zone's own bonus rises every hour from 0 to 120 %, holds the 120 one hour and falls
        /// back to 0; the zones do not go together, and one that is not listed never has any.
        /// </summary>
        [Fact]
        public void A_zones_own_bonus_rises_by_the_hour_and_starts_again()
        {
            if (AnomalyZones.SubAreas.Count == 0) return;
            var start = DateTimeOffset.FromUnixTimeSeconds(1_786_572_000);
            int zone = AnomalyZones.SubAreas[0];
            var round = Enumerable.Range(0, 60).Select(h => AnomalyZones.BonusAt(zone, start.AddHours(h))).ToList();
            Assert.Contains(0, round);
            Assert.Contains(AnomalyZones.HighestBonus, round);
            for (int h = 1; h < round.Count; h++)
                Assert.Equal(round[h - 1] == AnomalyZones.HighestBonus ? 0 : round[h - 1] + AnomalyZones.HourlyRise, round[h]);

            Assert.True(AnomalyZones.SubAreas.Select(z => AnomalyZones.BonusAt(z, start)).Distinct().Count() > 10);
            Assert.Equal(0, AnomalyZones.BonusAt(-1, start));
        }

        /// <summary>
        /// An open anomaly's zone gives 120 % more experience and loot chance -- the chance capped at
        /// 100 % --; elsewhere nothing, and the map's widget is told the zone's rate (lvb).
        /// </summary>
        [Fact]
        public void An_anomalys_zone_gives_its_bonus_and_nowhere_else()
        {
            Assert.Equal(2.2, AnomalyHandler.WithZoneBonus(1.0, 120), 6);
            Assert.Equal(100.0, AnomalyHandler.WithZoneBonus(60.0, 120));
            Assert.Equal(1.0, AnomalyHandler.WithZoneBonus(1.0, 0));
            Assert.Equal(220L, AnomalyHandler.WithZoneBonus(100L, 120));
            Assert.Equal(100L, AnomalyHandler.WithZoneBonus(100L, 0));

            if (Anomalies.All.Count == 0) return;
            long zoneMap = DatabaseManager.MapsOfSubArea(Anomalies.All[0].SubAreaId).DefaultIfEmpty(0).Min();
            if (zoneMap == 0) return;
            Assert.Equal(AnomalyHandler.AnomalyZoneBonus, AnomalyHandler.ZoneBonusAt(zoneMap));
            Assert.Equal(0, AnomalyHandler.ZoneBonusAt(191105026));   // Astrub
        }

        /// <summary>
        /// A dungeon's rooms get the bonus of the zone its entrance is in, and only of that one.
        /// </summary>
        [Fact]
        public void An_anomalys_bonus_reaches_the_dungeons_of_its_zone()
        {
            if (Anomalies.All.Count == 0) return;
            DungeonManager.Initialize();
            int inside = 0;
            foreach (var dungeon in DungeonManager.All.Values.Where(d => d.EntranceMapId > 0))
                foreach (long room in dungeon.Rooms)
                {
                    if (DungeonManager.OfRoom(room)?.Id != dungeon.Id) continue;
                    bool open = Anomalies.TryGet(DatabaseManager.SubAreaOfMap(room), out _)
                                || Anomalies.TryGet(DatabaseManager.SubAreaOfMap(dungeon.EntranceMapId), out _);
                    if (open) inside++;
                    Assert.Equal(open ? AnomalyHandler.AnomalyZoneBonus : 0, AnomalyHandler.ZoneBonusAt(room));
                }
            Assert.True(inside > 0, "no dungeon stands in an anomaly's zone: the rule was not tried");
        }

        /// <summary>
        /// The maps an open anomaly leads to have its zone's bonus; a place no anomaly opens on now has none.
        /// </summary>
        [Fact]
        public void An_anomalys_bonus_reaches_the_place_it_leads_to()
        {
            if (Anomalies.All.Count == 0 || AnomalyPlaces.All.Count == 0) return;
            foreach (var place in AnomalyPlaces.All)
            {
                bool open = Anomalies.All.Any(a => AnomalyPlaces.Of(a.SubAreaId) == place);
                foreach (long map in new[] { place.Entry, place.Room, place.Arena })
                    if (map > 0) Assert.Equal(open ? AnomalyHandler.AnomalyZoneBonus : 0, AnomalyHandler.ZoneBonusAt(map));
            }
            Assert.Contains(AnomalyPlaces.All, p => Anomalies.All.Any(a => AnomalyPlaces.Of(a.SubAreaId) == p));
        }

        [Fact]
        public async Task Map_load_sends_the_bonus_before_the_warning_and_resets_it_on_every_outside_reply()
        {
            var anomaly = Anomalies.All.First(a => DatabaseManager.MapsOfSubArea(a.SubAreaId).Any());
            var zoneMap = DatabaseManager.MapsOfSubArea(anomaly.SubAreaId).First();
            const long outside = 191105026;
            await using var owner = await ClientPipe.OpenAsync(8_685_100_001, 8_685_000_001, zoneMap);
            await using var other = await ClientPipe.OpenAsync(8_685_100_002, 8_685_000_002, zoneMap);
            using var ambient = SessionContext.Push(other.Session);
            await AnomalyHandler.OnMapLoadedAsync(owner.Session);
            Assert.Equal(new SubareaRewardRateEvent(120), (await Next(owner)).Content);
            Assert.Equal(AnomalyHandler.AnomalyOpenHere, Assert.IsType<TextInformationEvent>((await Next(owner)).Content).MessageId);
            var state = Assert.IsType<AnomalyStateEvent>((await Next(owner)).Content);
            Assert.Equal(anomaly.SubAreaId, state.SubAreaId);
            if (AnomalyPlaces.VestigeStaging > 0 && Anomalies.All.Any(a => a.MapId == zoneMap))
                Assert.IsType<StagingEvent>((await Next(owner)).Content);
            owner.Session.State.MapId = outside;
            for (int i = 0; i < 2; i++)
            {
                await AnomalyHandler.OnMapLoadedAsync(owner.Session);
                var reset = await Next(owner);
                Assert.Equal(new SubareaRewardRateEvent(0), reset.Content);
                Assert.Null(reset.Uid);
            }
            await NoAnomalyFrame(owner);
            await NoAnomalyFrame(other);
        }

        /// <summary>
        /// The next anomaly frame: tests of other collections run alongside and may broadcast to every
        /// session or to this map, so a stray frame of any other kind is skipped.
        /// </summary>
        private static async Task<GameFrame> Next(ClientPipe pipe)
        {
            while (true)
            {
                var frame = new GameCodec().Decode(
                    await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(5)));
                if (frame.Content is SubareaRewardRateEvent or AnomalyStateEvent or StagingEvent
                    || frame.Content is TextInformationEvent { MessageId: AnomalyHandler.AnomalyOpenHere })
                    return frame;
            }
        }

        /// <summary>
        /// No anomaly frame in the next 300 ms. The outside map is shared with tests of other collections,
        /// whose broadcasts may arrive meanwhile; only a frame of this kind is a failure.
        /// </summary>
        private static async Task NoAnomalyFrame(ClientPipe pipe)
        {
            var until = DateTime.UtcNow.AddMilliseconds(300);
            while (true)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return;
                var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer);
                if (await Task.WhenAny(read, Task.Delay(left)) != read) return;
                var frame = new GameCodec().Decode(await read);
                Assert.False(frame.Content is SubareaRewardRateEvent or AnomalyStateEvent or StagingEvent
                             || frame.Content is TextInformationEvent { MessageId: AnomalyHandler.AnomalyOpenHere },
                             $"an anomaly frame arrived where nothing was expected: {frame.Content}");
            }
        }

        /// <summary>The capture read the clocks at 22:26 UTC on 12 August: «00», «26» and «4», «26».</summary>
        [Fact]
        public void The_clocks_say_what_the_capture_read()
        {
            if (AnomalyPlaces.WrongBy == 0) return;
            var then = new DateTimeOffset(2026, 8, 12, 22, 26, 13, TimeSpan.Zero);
            Assert.Equal((120, "00", "26"), AnomalyHandler.ClockReading(false, then));
            Assert.Equal((127, "4", "26"), AnomalyHandler.ClockReading(true, then));
        }
    }
}
