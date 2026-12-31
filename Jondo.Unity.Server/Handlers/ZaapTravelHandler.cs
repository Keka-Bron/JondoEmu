using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Using a zaap.
    ///
    /// Read from three real captures -- opening the list, travelling from Animatopia to the Castle of
    /// Amakna, and Bonta's zaapi -- and it is two steps:
    ///
    ///   client   iwo { f1: skill uid, f2: element }                clicked the zaap
    ///   server   iwn { f1: 1, f2: uid, f4: skill, f5: who }        the element is in use
    ///   server   hjj { f2: map where it is, f3 (repeated): a destination }   the list
    ///
    ///   client   hjc { f3: destination map }                       has chosen
    ///   server   jru + the whole map + ivf with the kamas left
    ///
    /// Each destination of the hjj is:
    ///
    ///   f1: the zone's level        f2: what going costs
    ///   f5: the map                 f6: the subarea
    ///
    /// f6 was checked against MapPositions in the capture's twenty-five entries and fits all of them.
    /// The destination one is already at travels without f2, which is proto3 saying it costs zero.
    /// </summary>
    /// <remarks>
    /// It is called ZaapTravelHandler and not ZaapHandler because that name is already taken: the
    /// launcher's ZaapHandler lives in Network, and it has nothing to do with this -- it is the Thrift
    /// service that talks to the client before entering the game.
    /// </remarks>
    public static class ZaapTravelHandler
    {
        /// <summary>
        /// What travelling costs, in kamas.
        ///
        /// Measured on the official server (2026-11-21, a packet capture of the zaap destination list
        /// opened from [9,-20]: 32 destinations, each with its price): ten kamas per whole step of the
        /// straight line between the two maps' world coordinates, floor(√(dx² + dy²)) × 10 -- 29 of the
        /// 32 exactly (40 to Astrub [5,-18], 890 to Frigost [-78,-41]; no ceiling) -- and the other
        /// three are Incarnam's, the same plus 1000 (1160, 1200, 1190). The previous formula, the sum of
        /// |dx| and |dy| capped at 1000, matched 1 of the 32. See ZaapMeasuredCostTests.
        /// </summary>
        private const int MinimumCost = 10;

        /// <summary>Info message 0/24, «Acabas de memorizar un nuevo zaap.»</summary>
        internal const int ZaapMemorized = 24;
        private const int CostPerStep = 10;
        private const int IncarnamSurcharge = 1000;
        private const int IncarnamArea = 45;

        /// <summary>
        /// Frigost Island (area 48) is closed below level 50: Captain Ardier refuses the crossing
        /// (dialogues.json, «PL>49»), and on a server that offers every zaap without discovering it
        /// (ServerSettings.RequireZaapDiscovery off) its zaaps would let anyone in. They are neither
        /// offered nor travelled to below that level.
        /// </summary>
        internal const int FrigostArea = 48;
        internal const int FrigostLevel = 50;

        internal static bool ClosedToLevel(int subAreaId, int level)
            => level < FrigostLevel && Interactives.AreaOfSubArea(subAreaId) == FrigostArea;

        /// <summary>
        /// The source teleporter type of a choice made with no teleporter open. The 3.6 map menu sends source 5 too. The 3.8.2.5 client sends it from
        /// its autopilot's zaap shortcut (fdc ResolveZaapShortcut), from the world map's context menu and when a
        /// party follows its leader: TeleportRequest { destination Zaap, source 5, the zaap's map }, while its zaap
        /// window sends its own type as the source.
        /// </summary>
        internal const Game.TeleporterType NoTeleporter = Game.TeleporterType.Unknown5;

        /// <summary>What a trip charges: its offer's price, or nothing where the version makes travel free.</summary>
        internal static long FareOf(long cost, GameVersion version) => version.FreeTravel ? 0 : cost;

        /// <summary>
        /// hip: the zaap window's «Guardar», the position saved at the zaap whose window is open,
        /// «Posición guardada.» and the list again with it as the saved one (SavedPositions).
        /// </summary>
        public static async Task SaveAsync(GameSession session)
        {
            using var context = SessionContext.Push(session);
            var state = session.State;
            long here = state.MapId;
            if (state.TravelWindow is not { Teleporter: 0 } window || window.Find(0, here) == null) return;

            Managers.SavedPositions.Save(state.CharacterId, here);
            await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, SavedPositions.SavedMessage, []));
            await TravelWindow.ShowAsync(session, 0, here, Destinations(here));
            Console.WriteLine($"[Zaap] {state.CharacterName} saves his position at map {here}.");
        }

        /// <summary>
        /// The client has clicked the zaap. He is answered that the element is in use and sent the list of
        /// destinations.
        /// </summary>
        public static async Task OpenAsync(GameSession session, Interactives.Element zaap, int skillId)
        {
            using var scope = SessionContext.Push(session);
            long here = session.MapId;
            await session.SendAsync(InteractiveUseMessages.Started(session, zaap.Id, skillId));

            // From a VESTIGE one does not go to the world's zaaps: only to anomalies. Measured -- the
            // hjj answering the Cuna de Alma vestige carries two entries and both are anomalies,
            // while a normal zaap's carries forty-eight --. It makes sense: a vestige is not a zaap,
            // it is where an anomaly surfaces.
            bool vestige = Interactives.IsVestige(here, zaap);
            if (!vestige && ZaapDiscoveries.Discover(session.CharacterId, here))
            {
                await EntryEnvironmentMessages.Live.SendKnownAsync(session);
                // The player is told, as the real server does, that the zaap is now known.
                await session.SendAsync(EntryEnvironmentMessages.ZaapMemorized());
            }
            var destinations = vestige ? AnomalyDestinations(here) : Destinations(here);

            // f2 is the character's saved zaap, the same wherever the window is opened (eight captures).
            long saved = FightHandler.SavePointOf(session.CharacterId, here).Map;
            await TravelWindow.ShowAsync(session, 0, saved == 0 ? null : saved, destinations, zaap, skillId);

            Console.WriteLine($"[{(vestige ? "Vestige" : "Zaap")}] Opened on map {here}: " +
                              $"{destinations.Count} destinations.");
        }

        /// <summary>
        /// The close button. The client sends an empty kla and waits: the window does not close until the
        /// server answers.
        /// </summary>
        public static Task CloseAsync(GameSession session)
        {
            session.State.TravelWindow = null;
            return session.SendAsync(new Game.DialogLeaveEvent(Game.DialogType.DialogTeleporter));
        }

        /// <summary>
        /// The client has chosen a destination. He is charged and taken. The choice is one of the open window's
        /// offers, or, where the version lets a known zaap be reached from anywhere, a zaap asked with no
        /// teleporter open (<see cref="NoTeleporter"/>).
        /// </summary>
        public static async Task TravelAsync(GameSession session, Game.TeleportRequest request, Action onMapChange)
        {
            using var context = SessionContext.Push(session);
            int kind = (int)request.DestinationType;
            long chosen = request.MapId;
            if (chosen <= 0) return;
            bool fromAfar = GameVersion.Compiled.ZaapsFromAnywhere && request.SourceType == NoTeleporter;
            bool windowOpen = session.State.TravelWindow != null;
            TravelOption offer;
            long from;
            if (fromAfar)
            {
                if (FarZaapOffer(session, request) is not { } far)
                {
                    Console.WriteLine($"[Zaap] {chosen} is not a known zaap {session.State.CharacterName} can travel to from afar.");
                    return;
                }
                (offer, from) = (far, session.MapId);
            }
            else if (session.State.TravelWindow is { } window && window.Find(kind, chosen) is { } offered)
                (offer, from) = (offered, window.Map);
            else return;
            // Before any kamas are paid for the trip.
            if (Jail.HoldNotice(session) is { } hold)
            {
                await session.SendAsync(new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage, InfoMessages.FreeText, [hold]));
                return;
            }
            if (await ConquestHandler.HoldsInAsync(session, ConquestHandler.NoTeleportInAWar)) return;

            long target;
            long cost = FareOf(offer.Cost, GameVersion.Compiled);
            string what;
            int specialArrival = -1;

            if (kind == Anomalies.Kind)
            {
                if (!Anomalies.TryGet((int)chosen, out var anomaly))
                {
                    Console.WriteLine($"[Anomalies] The client asks for subarea {chosen} and it is not " +
                                      "in the list. No travelling.");
                    return;
                }

                // It is charged by where the vestige is, not by where one ends up: in the capture the
                // six anomaly costs are identical to those of the normal zaap to that same map. One
                // ends up at the entry of the place the anomaly opens on (AnomalyHandler).
                (target, specialArrival) = AnomalyHandler.Arrival(anomaly.SubAreaId);
                what = $"anomaly «{anomaly.Name}» (subarea {anomaly.SubAreaId})";
            }
            else if (kind == PrismProtocol.DestinationKind)
            {
                // Recheck ownership and crystal state even when the offer came from a zaap.
                if (!PrismHandler.IsDestination(SessionContext.State.CharacterId, chosen))
                {
                    Console.WriteLine($"[Prism] The client asks to travel to {chosen}, which holds no prism of his.");
                    return;
                }
                target = chosen;
                what = $"prism on map {target}";
            }
            else if (kind == Zaapis.Kind)
            {
                // A zaapi destination is NOT in the zaaps table -- they are workshops and marketplaces --
                // so a waypoint cannot be required here. Requiring it was the bug that made zaapi
                // travel go nowhere.
                target = chosen;
                what = $"zaapi to map {target}";
            }
            else
            {
                target = chosen;
                var waypoint = Interactives.WaypointOf(target);
                if (waypoint is not { Activated: true } ||
                    (target != from && !ZaapDiscoveries.KnownMaps(SessionContext.State.CharacterId).Contains(target)))
                {
                    Console.WriteLine($"[Zaap] Destination {target} is unavailable to {SessionContext.State.CharacterId}.");
                    return;
                }
                what = $"zaap {waypoint.Id}";
            }

            if (MapManager.GetMapInfo(target) == null)
            {
                Console.WriteLine($"[Zaap] Map {target} is not in the world data. No travelling.");
                return;
            }

            if (ClosedToLevel(DatabaseManager.SubAreaOfMap(target), SessionContext.State.CharacterLevel))
            {
                Console.WriteLine($"[Zaap] Map {target} is in Frigost and {SessionContext.State.CharacterName} " +
                                  $"is below level {FrigostLevel}. No travelling.");
                return;
            }

            if (Jondo.Unity.Server.Network.SessionContext.State.Kamas < cost)
            {
                Console.WriteLine($"[Zaap] Not enough kamas to go to {target}: it costs {cost} and there are " +
                                  $"{Jondo.Unity.Server.Network.SessionContext.State.Kamas}.");
                return;
            }

            onMapChange();
            if (kind == Anomalies.Kind) AnomalyHandler.RecordArrival(session.CharacterId, (int)chosen);
            var previousMap = session.Map;
            session.State.Kamas -= cost;
            // His own window is closed behind the new map, below; any other goes before.
            session.State.TravelWindow = null;
            await OpenWindows.CloseAllAsync(session);
            session.State.MapId = target;

            // One arrives beside the zaap -- or the zaapi -- one travels to, in front of it, as the
            // captures land: the nearest walkable cell by row and column put the traveller to its
            // side or behind it, hidden by its drawing, and beside cell 0 where the map has none.
            // A zaapi to a map that carries both must arrive at the zaapi, not at the zaap.
            var arrival = ArrivalOn(target, kind);
            if (GameVersion.Compiled == GameVersion.Stable && kind == PrismProtocol.DestinationKind
                && PrismStore.OnMap(target) is { } placed)
                specialArrival = FightHandler.CellBeside(target, placed.CellId);
            Jondo.Unity.Server.Network.SessionContext.State.CellId = specialArrival > 0
                ? specialArrival
                : arrival.Id != 0
                    ? FightHandler.CellBeside(target, arrival.Cell)
                    : MapManager.GetNearestWalkableCell(target, TeleportHandler.MapCentre);
            DatabaseManager.SaveCurrentCharacter();
            if (kind != Anomalies.Kind && kind != PrismProtocol.DestinationKind && kind != Zaapis.Kind)
                CharacterStatistics.Add(session.CharacterId, CharacterStatistics.ZaapsTaken);

            // A zaap ends the party following him, and his followers are told before the old map
            // is: the empty imk and then the kmu, frames 245-246 of "Grupos/con grupo seguir
            // desplazamiento del lider...". See PartyFollowHandler.
            await PartyFollowHandler.LeaderTravelledAsync(SessionContext.Current);

            // And let both maps find out: the zaap told neither.
            await SessionRegistry.AnunciarMudanzaAsync(SessionContext.Current, previousMap);

            // The same order as the capture: first the character is taken off the map he leaves,
            // then he is told to load the new one, and the kamas at the end.
            await session.SendAsync(new Game.MapChangeOrientationEvent(session.CharacterId, Game.Direction.East));
            await session.SendAsync(new Game.MapCurrentEvent(target));
            await session.SendAsync(ServerTimeMessages.Snapshot());
            await EntryEnvironmentMessages.SendDiscoveredAsync(session, target);
            await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));

            // And close his window, which does not close by itself. In the capture the kld goes out
            // here, between the kamas and the new map's jss. A trip asked from afar opened none.
            if (windowOpen) await CloseAsync(session);
            await CrocuzkoSacrifice.OnSuccessfulZaapTravelAsync(session, kind, from, target);
            Console.WriteLine($"[Zaap] Travel to {target} ({what}{(fromAfar ? ", from afar" : "")}), cell " +
                               $"{Jondo.Unity.Server.Network.SessionContext.State.CellId}, {cost} kamas. Waiting for the jrh.");
        }

        /// <summary>
        /// The offer for a zaap asked with no teleporter open: one of the zaaps the zaap window would list from
        /// here (active, known, open to the level), never the map one stands on, and never in a fight.
        /// </summary>
        private static TravelOption? FarZaapOffer(GameSession session, Game.TeleportRequest request)
        {
            if (request.DestinationType != Game.TeleporterType.Zaap || session.State.IsInFight) return null;
            long here = session.MapId;
            return Destinations(here, includePrisms: false).FirstOrDefault(d => d.Kind == 0 && d.MapId == request.MapId && d.MapId != here);
        }

        /// <summary>
        /// Active, discovered zaaps that have a usable departure element.
        /// The current zaap is included at zero cost.
        /// </summary>
        private static List<TravelOption> Destinations(long from, bool includePrisms = true)
        {
            var salida = new List<TravelOption>();
            var known = ZaapDiscoveries.KnownMaps(SessionContext.State.CharacterId).ToHashSet();
            int level = SessionContext.State.CharacterLevel;
            foreach (var waypoint in Interactives.Waypoints)
            {
                if (!waypoint.Activated) continue;
                if (MapManager.GetMapInfo(waypoint.MapId) == null) continue;
                if (waypoint.MapId != from && !known.Contains(waypoint.MapId)) continue;
                if (waypoint.MapId != from && ClosedToLevel(waypoint.SubAreaId, level)) continue;

                salida.Add(new TravelOption(
                    waypoint.MapId,
                    waypoint.SubAreaId,
                    Interactives.LevelOfSubArea(waypoint.SubAreaId),
                    waypoint.MapId == from ? 0 : CostBetween(from, waypoint.MapId)));
            }

            // And after them, the anomalies tab. They go in this same list: what separates them is
            // each entry's f3, not a separate message.
            salida.AddRange(AnomalyDestinations(from));
            if (includePrisms && GameVersion.Compiled == GameVersion.Stable)
                salida.AddRange(PrismHandler.Destinations(SessionContext.State.CharacterId, from));
            return salida;
        }

        /// <summary>
        /// Only the anomalies tab.
        ///
        /// The level is that of ITS subarea -- the zone the anomaly recreates, which is almost never the
        /// zone where it surfaces -- and that is why it does not go through the destination map's
        /// LevelOfSubArea. It was checked on all sixteen: it fits all sixteen.
        ///
        /// It is charged by where the vestige is, not by where one ends up: in the capture the six anomaly
        /// costs are identical to those of the normal zaap to that same map.
        /// </summary>
        private static List<TravelOption> AnomalyDestinations(long from)
        {
            var salida = new List<TravelOption>();
            if (MapManager.GetMapInfo(Anomalies.ArrivalMap) == null) return salida;

            foreach (var anomaly in Anomalies.All)
            {
                if (MapManager.GetMapInfo(anomaly.MapId) == null) continue;
                salida.Add(new TravelOption(
                    anomaly.MapId,
                    anomaly.SubAreaId,
                    anomaly.Level,
                    anomaly.MapId == from ? 0 : CostBetween(from, anomaly.MapId),
                    Anomalies.Kind,
                    Anomalies.MinutesLeft(anomaly.SubAreaId)));
            }
            return salida;
        }

        /// <summary>
        /// What a zaap trip to a map costs from here (hir { f2: the map }), answered him { f1: the
        /// map, f2: the kamas }, nothing in f2 for the map one stands on: the client asks it on
        /// arriving on a map and while its autopilot plans a route, as the "feria del troll" and
        /// "autopilotaje" captures show (165153537 at 50, then without a price once there).
        /// </summary>
#if !JONDO_MODERN_PROTOCOL
        public static Task TellCostAsync(GameSession session, long map) => map <= 0 ? Task.CompletedTask :
            session.SendAsync(new Game.ZaapPriceEvent(map, checked((int)CostBetween(session.MapId, map))));
#endif

        /// <summary>
        /// The element one lands beside: the zaapi one travelled to when it is a zaapi, even on a map
        /// that also carries a zaap; otherwise the zaap, with the zaapi as the fallback.
        /// </summary>
        internal static Interactives.Element ArrivalOn(long target, int kind)
        {
            var zaap = Interactives.ZaapElements(target);
            var zaapi = Zaapis.ElementsOn(target);
            if (kind == Zaapis.Kind)
                return zaapi.Count > 0 ? zaapi[0] : zaap.FirstOrDefault();
            return zaap.Count > 0 ? zaap[0] : zaapi.FirstOrDefault();
        }

        internal static long CostBetween(long from, long to)
        {
            var a = MapManager.GetMapInfo(from);
            var b = MapManager.GetMapInfo(to);
            if (a == null || b == null || from == to) return 0;

            long dx = a.PosX - b.PosX, dy = a.PosY - b.PosY;
            long steps = (long)Math.Floor(Math.Sqrt(dx * dx + dy * dy));
            long cost = Math.Max(steps * CostPerStep, MinimumCost);
            bool toIncarnam = Interactives.AreaOfSubArea(b.SubAreaId) == IncarnamArea;
            // Measured only from outside Incarnam; inside it the plain distance is kept (not measured).
            bool fromIncarnam = Interactives.AreaOfSubArea(a.SubAreaId) == IncarnamArea;
            return toIncarnam && !fromIncarnam ? cost + IncarnamSurcharge : cost;
        }
    }
}
