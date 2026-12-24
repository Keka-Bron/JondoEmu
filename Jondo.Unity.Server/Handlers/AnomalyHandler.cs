using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The temporal anomalies on the map: their places (<see cref="AnomalyPlaces"/>) -- the travel
    /// to the entry, the guardian's group in the room, the exit back to the anomaly's zaap, the
    /// clocks -- and the zones they are open in.
    /// </summary>
    /// <remarks>
    /// Measured in «Movimiento/entrar a mapa con vestigio de zaap-entrar en la anomalia...»:
    /// <list type="bullet">
    ///   <item>on every map of an anomaly's subarea, lzi { f1 the subarea, f2 true, f3 when it
    ///     ends, in milliseconds };</item>
    ///   <item>on its zaap's map, the hpm of the vestige at its end (6662);</item>
    ///   <item>entering its subarea from another, «Se ha abierto una anomalía en este territorio.
    ///     Su guardián se encuentra en el {zaap, subarea}.» (info 1066);</item>
    ///   <item>the exit: iwn, and the jru to the anomaly's zaap map;</item>
    ///   <item>a clock: iwn, and its lqn 120 or 127.</item>
    /// </list>
    /// </remarks>
    public static class AnomalyHandler
    {
        /// <summary>«Se ha abierto una anomalía en este territorio...», the subarea its parameter.</summary>
        public const int AnomalyOpenHere = 1066;

        /// <summary>«El reloj indica {0}:{1}.»</summary>
        public const int ClockSays = 120;

        /// <summary>«Este reloj no marca la hora correcta, indica {0}:{1}.»</summary>
        public const int WrongClockSays = 127;

        /// <summary>The anomaly each character travelled to, by subarea: where his exit leads.</summary>
        private static readonly ConcurrentDictionary<long, int> _travelledTo = new();

        /// <summary>The subarea of the last map each character loaded.</summary>
        private static readonly ConcurrentDictionary<long, int> _lastSubArea = new();

        /// <summary>
        /// Where a travel to an anomaly leaves the character in session, and noted as his: its place's
        /// entry and arrival cell (-1 when not measured), or the measured landing when there is no place.
        /// </summary>
        internal static void RecordArrival(long characterId, int subAreaId) => _travelledTo[characterId] = subAreaId;

        internal static (long Map, int Cell) Arrival(int subAreaId)
        {
            var place = AnomalyPlaces.Of(subAreaId);
            if (place == null || MapManager.GetMapInfo(place.Entry) == null) return (Anomalies.ArrivalMap, -1);
            return (place.Entry, place.Arrival > 0 ? place.Arrival : -1);
        }

        /// <summary>
        /// A map about to be drawn: a place's room gets its guardian's group when it has none -- a
        /// fight with him is never the last (the 2.64 rework: «combats illimités»).
        /// </summary>
        public static void BeforeMapLoaded(long mapId)
        {
            var place = AnomalyPlaces.ByRoom(mapId);
            if (place == null) return;
            if (MobSpawnManager.GetMobsForMap(mapId).Any(g => g.Members.Any(m => m.Monster?.Id == place.Guardian))) return;

            // The same group for the anomaly's whole cycle, fight after fight.
            var members = AnomalyPlaces.GroupOf(place, new Random(AnomalyPlaces.GroupSeed(place, DateTimeOffset.UtcNow)));
            int cell = place.Group?.Cell > 0 ? place.Group.Cell : -1;
            var group = MobSpawnManager.SpawnComposed(mapId, members.Select(m => (m, 0)), cell);
            if (group == null) return;
            if (place.Group?.Orientation > 0) group.Orientation = place.Group.Orientation;
            Console.WriteLine($"[Anomalies] {place.Name}: the guardian {place.Guardian} waits on cell {group.CellId} " +
                              $"with {string.Join(", ", members.Skip(1))}.");
        }

        /// <summary>
        /// The zone bonus an open anomaly's zone carries: «Quand l'anomalie ouvre, le bonus du
        /// territoire passe à 120% pendant toute la durée de l'anomalie» (Dofus pour les noobs).
        /// Outside an anomaly the zone's own applies (<see cref="AnomalyZones.BonusAt"/>).
        /// </summary>
        public const int AnomalyZoneBonus = 120;

        /// <summary>
        /// The bonus to experience and loot a fight on this map gets: <see cref="AnomalyZoneBonus"/>
        /// in an open anomaly's zone, elsewhere the zone's own, which rises by the hour.
        /// A dungeon belongs to the zone its entrance stands in: its rooms are a subarea of their
        /// own, and the zone's bonus stopped at its door.
        /// </summary>
        public static int ZoneBonusAt(long mapId)
        {
            if (mapId <= 0) return 0;
            int zone = DatabaseManager.SubAreaOfMap(mapId);
            if (Anomalies.TryGet(zone, out _)) return AnomalyZoneBonus;

            long entrance = DungeonManager.OfRoom(mapId)?.EntranceMapId ?? 0;
            if (entrance > 0)
            {
                zone = DatabaseManager.SubAreaOfMap(entrance);
                if (Anomalies.TryGet(zone, out _)) return AnomalyZoneBonus;
            }
            if (LeadsHere(mapId)) return AnomalyZoneBonus;
            return OwnBonus(zone, DateTimeOffset.UtcNow);
        }

        /// <summary>
        /// Whether an open anomaly leads to the place this map is of. The places are in a subarea of
        /// their own (916), which is no anomaly's zone, and the bonus stopped at the anomaly's door.
        /// INFERRED: the place has its zone's bonus; no capture of a fight inside shows the rate.
        /// </summary>
        private static bool LeadsHere(long mapId)
            => AnomalyPlaces.All.FirstOrDefault(p => p.Entry == mapId || p.Room == mapId || p.Arena == mapId) is { } place
               && Anomalies.All.Any(a => AnomalyPlaces.Of(a.SubAreaId) == place);

        private static int OwnBonus(int zone, DateTimeOffset now)
            => AnomalyZones.Running ? AnomalyZones.BonusAt(zone, now) : 0;

        /// <summary>
        /// A drop's chance with the zone's bonus: one more multiplier, as the challenges' -- «Il
        /// existe de nombreux bonus que l'on appelle multiplicatifs [...] Il faut donc multiplier
        /// notre Chance d'obtention [...] par tous ces multiplicateurs» (Dofus pour les noobs,
        /// «Butin et prospection») --, capped at 100 %.
        /// </summary>
        public static double WithZoneBonus(double chance, int bonus)
            => bonus > 0 ? Math.Min(100.0, chance * (100.0 + bonus) / 100.0) : chance;

        /// <summary>Some experience with the zone's bonus.</summary>
        public static long WithZoneBonus(long xp, int bonus)
            => bonus > 0 && xp > 0 ? xp + xp * bonus / 100 : xp;

        /// <summary>
        /// The map's zone bonus, for the map's widget (lvb, f1 the rate): the client's MapInfoUI shows
        /// it beside the level -- «un bonus d'expérience et de butin de {0}% est actif sur ce
        /// territoire» -- from the rate of the last lvb (ehl.xwy, OnMapRewardRate). Nothing sent it,
        /// and an anomaly's zone said 0 %. Its f2, a list of int64, is not known and not sent.
        /// </summary>
        private static Task ZoneBonusAsync(GameSession session, long mapId)
            => session.SendAsync(new Game.SubareaRewardRateEvent(ZoneBonusAt(mapId)));

        /// <summary>
        /// The world map's «Anomalies, bonus d'expérience et de butin» panel's list (lzh,
        /// AnomalySubareaInformationRequest, empty, on entering the world): the lzl,
        /// AnomalySubareaInformationEvent, f1 a repeated lzj { f1 the zone's bonus, f2 the subarea,
        /// f3 whether an anomaly is open there, f4 when it closes, in milliseconds }. Nothing
        /// answered it, and the panel stayed empty.
        /// </summary>
        /// <remarks>
        /// MEASURED on an official 3.7 server (content/anomalies/bonus_zones.json): the empty request
        /// answered with all 297 zones, { has anomaly, bonus 1-120 -- absent for 0 --, subarea,
        /// closing in ms }, the closings within the two hours after. The 3.6 client numbers the same
        /// four otherwise: its eui.bcnk looks the subarea up with f2, after testing the bool, f3 (gv.mxh,
        /// Cpp2IL of 3.6.10.11); the bonus is the other int, f1, the closing the long, f4. Every zone
        /// goes, as the official server sends it: with only the anomalies' zones the world map's window
        /// threw on opening. An open anomaly's zone says 120, the others their own.
        /// </remarks>
        internal static Game.AnomalySubareaInformationEvent BuildSubareaInformation(DateTimeOffset now)
        {
            long nowMs = now.ToUnixTimeMilliseconds();
            var zones = AnomalyZones.SubAreas.Concat(Anomalies.All.Select(a => a.SubAreaId)).Distinct();
            return new(zones.Select(zone => Anomalies.TryGet(zone, out _)
                ? new Game.AnomalySubareaInformation(AnomalyZoneBonus, zone, true, nowMs + Anomalies.MinutesLeft(zone) * 60_000L)
                : new Game.AnomalySubareaInformation(OwnBonus(zone, now), zone, false, 0)).ToArray());
        }

        /// <summary>A map drawn: the anomaly of its zone, the vestige of its zaap, the notice on coming in.</summary>
        public static async Task OnMapLoadedAsync(GameSession session)
        {
            long me = session.CharacterId, mapId = session.MapId;
            int subArea = DatabaseManager.SubAreaOfMap(mapId);
            _lastSubArea.TryGetValue(me, out int before);
            _lastSubArea[me] = subArea;

            // The zone's bonus, on every map: 0 again after an anomaly's zone is left.
            await ZoneBonusAsync(session, mapId);

            if (Anomalies.TryGet(subArea, out _))
            {
                if (before != subArea)
                    await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                        AnomalyOpenHere, [subArea.ToString()]));
                long ends = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Anomalies.MinutesLeft(subArea) * 60_000L;
                await session.SendAsync(new Game.AnomalyStateEvent(subArea, true, ends));
            }

            if (AnomalyPlaces.VestigeStaging > 0 && Anomalies.All.Any(a => a.MapId == mapId))
                await session.SendAsync(GuildRaidStagings.StandingEvent(AnomalyPlaces.VestigeStaging));
        }

        /// <summary>
        /// A place's exit: back to the zaap of the anomaly he came through, or of one that opens on
        /// this place now, or of the first.
        /// </summary>
        public static async Task ExitAsync(GameSession session, Interactives.Element element, int skillId)
        {
            long me = session.CharacterId;
            var place = AnomalyPlaces.ByEntry(session.MapId);
            Anomalies.Anomaly target = default;
            bool found = _travelledTo.TryGetValue(me, out int travelled) && Anomalies.TryGet(travelled, out target)
                         && AnomalyPlaces.Of(travelled) == place;
            if (!found)
            {
                var now = Anomalies.All.Where(a => AnomalyPlaces.Of(a.SubAreaId) == place).ToList();
                if (now.Count == 0 && Anomalies.All.Count == 0) return;
                target = now.Count > 0 ? now[0] : Anomalies.All[0];
            }

            await session.SendAsync(InteractiveUseMessages.Started(session, element.Id, skillId));
            var zaap = Interactives.ZaapElements(target.MapId);
            int cell = zaap.Count > 0 ? FightHandler.CellBeside(target.MapId, zaap[0].Cell) : TeleportHandler.MapCentre;
            int landed = await TeleportHandler.ToMapAsync(session, target.MapId, cell);
            if (landed >= 0)
                Console.WriteLine($"[Anomalies] {session.State.CharacterName} leaves {place?.Name} for the " +
                                  $"anomaly «{target.Name}»'s zaap, map {target.MapId}.");
        }

        /// <summary>A clock of Noximilian's Workshop: the hour of Paris, or four hours on for the wrong one.</summary>
        public static async Task ClockAsync(GameSession session, Interactives.Element element, int skillId)
        {
            await session.SendAsync(InteractiveUseMessages.Started(session, element.Id, skillId));
            var (message, hour, minute) = ClockReading(element.Gfx == AnomalyPlaces.WrongClock, DateTimeOffset.UtcNow);
            await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, message, [hour, minute]));
        }

        /// <summary>
        /// What a clock says: «00», «26» at 00:26 in Paris for the right one, «4», «26» for the
        /// wrong one -- as the capture read them at 22:26 UTC in August.
        /// </summary>
        public static (int Message, string Hour, string Minute) ClockReading(bool wrong, DateTimeOffset now)
        {
            var paris = OsavoraSeasons.InParis(now);
            string minute = paris.Minute.ToString("00");
            return wrong
                ? (WrongClockSays, ((paris.Hour + AnomalyPlaces.WrongBy) % 24).ToString(), minute)
                : (ClockSays, paris.Hour.ToString("00"), minute);
        }

    }
}
