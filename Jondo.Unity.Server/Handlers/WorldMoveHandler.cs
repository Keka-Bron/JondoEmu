using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Walking, and walking off the edge of a map, in the 3.6.10.10 protocol.
    ///
    /// The four Movimiento captures spell the whole exchange out. Nothing here is guessed:
    ///
    ///   C  jrw { f1: map, f2: the path }      the client asks to walk
    ///   S  jsj { f1: cells, f5: who, f6: cautious } through the typed Game API
    ///   C  jqi {}                             it reached the edge and wants out
    ///   S  jsq {}                             go ahead      <- on root field 3, not 1
    ///   C  jqk { f2: the map it wants }
    ///   S  jsd { f2: who, f3: por donde }    take it off the old map
    ///   S  jru { f2: the map }                load this one
    ///   S  lqu, lqn, hjk
    ///   C  kmv, jrh                           the map is loaded, who is on it
    ///   S  jss, lva
    ///
    /// The old handlers spoke joi/jos/jpp, which are the names of an earlier version and never
    /// matched anything the 3.6.10.10 client says. That is why the client walked around a map
    /// happily and then stopped dead at the edge.
    /// </summary>
    public static class WorldMoveHandler
    {
        /// <summary>
        /// Where a character lands on the next map, and which way it ends up facing.
        ///
        /// A map is fourteen cells across, laid out as a diamond, so leaving through the side
        /// moves the cell by thirteen and through the top or the bottom by five hundred and
        /// thirty-two. All four are read straight off the captures:
        ///
        ///   right   405 -> 392    -13,  facing 0
        ///   left    322 -> 335    +13,  facing 4
        ///   up       23 -> 555   +532,  facing 6
        ///   down    542 ->  10   -532,  facing 2
        /// </summary>
        private const int SideStep = 13;
        private const int VerticalStep = 532;

        private enum Way { None, Right, Left, Up, Down }

        // ─── jrw: walking inside a map ──────────────────────────────────────────

        /// <summary>
        /// The client says where it is walking to, and gets its movement back.
        ///
        ///   jrw { f1: map id, f2: the path, packed, each entry facing &lt;&lt; 12 | cell }
        /// The mapped movement event carries cells, actor ID and cautious movement.
        /// Facing remains server state; the old wire-only field 2 is not a semantic binding.
        ///
        /// This went unanswered for a while, on the grounds that the jsj is how every OTHER client
        /// learns about the movement and there is nobody else here. That was wrong in a way that
        /// showed: walking off the left edge of a map, the character turned to face RIGHT in the
        /// instant before the screen faded. Facing right is orientation zero, which is what an
        /// actor falls back to when nothing has told the client otherwise — and nothing had,
        /// because we never confirmed the walk.
        ///
        /// The request contains only turns; the event contains every cell walked. Clients time
        /// one crossing per pair of cells and choose their gait from the expanded path length.
        /// </summary>
        public static async Task ConfirmMovementAsync(GameSession session, MapMovementRequest request)
        {
            if (session.State.IsInFight) return;
            using var context = SessionContext.Push(session);
            var map = session.Map;
            var cells = Remember(session, request, out bool blocked);
            if (blocked)
            {
                var (x, y) = MapGeometry.CellToPoint(session.State.CellId);
                await session.SendAsync(new MapMovementRefusedEvent(x, y));
                return;
            }
            if (cells.Count == 0) return;
            FollowerWalks.Live.PlayerSetsOff(session.CharacterId, session.MapId, cells,
                FollowerWalks.GaitOf(session, cells.Count, request.Cautious));

            await map.SendAsync(new GameMapMovementEvent(cells, session.CharacterId, request.Cautious));

            // His own client walks or runs on its own, before any answer: its restrictions say so.
            await OverloadRestriction.SyncAsync(session, walking: true);

            // His companions walk after him (CompanionPresence).
            await CompanionPresence.MasterWalkedAsync(session, cells);

            // If he leads a party, the ones following him learn where the walk ends, right behind
            // the jsj: that ikv is what makes their clients walk after him (PartyFollowHandler).
            await PartyFollowHandler.LeaderMovedAsync(session);

            // And in a conquest's zone, a sentinel on guard may fall on him.
            await ConquestHandler.OnWalkedAsync(session);
        }

        /// <summary>
        /// Writes down where the walk ends. The map change works the way out from that cell, and
        /// until this was recorded the character was still officially standing wherever it logged
        /// in.
        /// </summary>
        private static List<int> Remember(GameSession session, MapMovementRequest request, out bool blocked)
        {
            blocked = false;
            var state = session.State;
            var steps = request.KeyCells;
            if (steps.Count == 0) return new();

            if (request.MapId > 0 && request.MapId != state.MapId)
            {
                // The client believes it is on another map. Trusting it here would let a stray
                // message move the character anywhere, so it is only logged.
                Console.WriteLine($"[Move] MapMovementRequest says map {request.MapId} but socket-session {session.Id} " +
                                  $"is {state.CharacterName} ({session.CharacterId}) on {state.MapId}. Ignored.");
                return new();
            }

            var cells = ExpandRoleplayPath(steps);
            if (cells.Count == 0) return cells;

            if (CrossesClosedGate(cells, state.CellId, cell => InteractiveTriggers.IsBlocked(state.MapId, cell)))
            {
                blocked = true;
                Console.WriteLine($"[Move] {state.CharacterName} attempted to cross a closed interactive obstacle on {state.MapId}.");
                return new();
            }

            long last = steps[steps.Count - 1];
            int cell = (int)(last & 0xFFF);
            int facing = (int)(last >> 12);

            // Where he stood does not count: whoever has just beaten a guard walks away from his side.
            state.CrossedCells.AddRange(cells[0] == state.CellId ? cells.Skip(1) : cells);

            state.PendingMovementMapId = state.MapId;
            state.PendingMovementCellId = cell;
            // Publish the in-flight marker before the destination. A cooperative control
            // on another session must never count a destination before the actual jqi.
            state.CellId = cell;
            if (facing >= 0 && facing <= 7) state.Orientation = facing;
            DatabaseManager.SaveCurrentCharacter();

            return cells;
        }

        internal static bool CrossesClosedGate(IReadOnlyList<int> cells, int current, Func<int, bool> blocked)
            => cells.Skip(cells.Count > 0 && cells[0] == current ? 1 : 0).Any(blocked);

        // Clockwise from visual east, in MapGeometry's (x, y) coordinates. Roleplay
        // permits all eight directions, unlike the four-neighbour combat pathfinder.
        private static readonly (int X, int Y)[] RunSteps =
            [(1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1)];

        private static List<int> ExpandRoleplayPath(IReadOnlyList<int> keys)
        {
            int cell = keys[0] & 0xFFF;
            if (!MapGeometry.IsValid(cell)) return [];
            var cells = new List<int> { cell };
            for (int i = 1; i < keys.Count; i++)
            {
                // The previous key labels the outgoing run. The final key's direction
                // is only the arrival facing; it never adds another step.
                int direction = keys[i - 1] >> 12, end = keys[i] & 0xFFF;
                if ((uint)direction >= RunSteps.Length || !MapGeometry.IsValid(end)) return [];
                var (dx, dy) = RunSteps[direction];
                var (x, y) = MapGeometry.CellToPoint(cell);
                while (cell != end)
                {
                    cell = MapGeometry.PointToCell(x += dx, y += dy);
                    if (!MapGeometry.IsValid(cell) || cells.Count >= MapGeometry.MaxCells) return [];
                    cells.Add(cell);
                }
            }
            return cells;
        }

        // ─── jqe: stopped on the way ────────────────────────────────────────────

        /// <summary>
        /// The client cut its walk short (jqe { f1: the cell it stopped on }): clicked somewhere else
        /// on the way, its next jrw right behind. The real server answers nothing -- three captures,
        /// walking in the tutorial, against the hipermago and with the tymador -- but the character
        /// stands there and not where the cut walk was going: until this it was left at the old
        /// end, and a passage on that cell would still have fired at the next jqi.
        /// </summary>
        public static void StopMovement(GameSession session, MapMovementCancelRequest request)
        {
            if (session.State.IsInFight) return;
            using var context = SessionContext.Push(session);
            int cell = request.CellId;
            var state = session.State;
            FollowerWalks.Live.PlayerIsAt(session.CharacterId, state.MapId, cell);
            if (cell < 0 || InteractiveTriggers.IsBlocked(state.MapId, cell) ||
                (!InteractiveTriggers.IsOpened(state.MapId, cell) &&
                 (!MapManager.WalkableCells.TryGetValue(state.MapId, out var walkable) || !walkable.Contains(cell))))
                return;
            state.CellId = cell;
            state.PendingMovementMapId = 0;
            state.PendingMovementCellId = -1;
            // Only what he walked before stopping; it still counts when his next walk ends.
            int stopped = state.CrossedCells.LastIndexOf(cell);
            if (stopped >= 0) state.CrossedCells.RemoveRange(stopped + 1, state.CrossedCells.Count - stopped - 1);
            else state.CrossedCells.Clear();
            DatabaseManager.SaveCurrentCharacter();
        }

        /// <summary>
        /// The character turns where it stands (jqs), and everybody on the map sees it (jsd). The sign
        /// Bonoboru is looked for from («Présence d'esprits») asks which way he faces.
        /// </summary>
        internal static async Task TurnAsync(GameSession session, MapChangeOrientationRequest request)
        {
            var state = session.State;
            if (state.IsInFight || state.PendingMovementCellId >= 0 || (uint)request.Direction > 7) return;
            state.Orientation = (int)request.Direction;
            DatabaseManager.SaveCurrentCharacter();
            await SessionRegistry.SendToAsync(session.Map.Recipients(fightId: 0),
                new MapChangeOrientationEvent(state.CharacterId, request.Direction));
        }

        // ─── jqi: may I leave? ──────────────────────────────────────────────────

        /// <summary>
        /// The client has finished walking. At an edge this also asks permission to leave; on a
        /// floor passage it is the only notification that the destination cell was reached. The
        /// answer carries nothing but the id of the request, on root field 3.
        ///
        /// Without it the client never sends the jqk that names the map it wants, and the
        /// character stands on the border for good.
        /// </summary>
        public static async Task AllowMapExitAsync(GameSession session, int uid)
        {
            if (session.State.IsInFight) return;
            using var context = SessionContext.Push(session);
            await session.SendAsync(new MapMovementConfirmedResponse(), uid);
            long previousMap = session.State.MapId;
            await CompleteMovementAsync(session, session.Stream);
            // The Unity client drops the pet subentity after a map movement
            // confirmation. Re-announce a character who actually wears a pet
            // only after the walk completed, so the pet reappears at the new
            // location rather than remaining at the cell the player left.
            // Avoid an extra snapshot on a map transition (Travel handles it).
            if (session.State.MapId == previousMap && !session.State.IsInFight &&
                Managers.Equipment.WornOf(session, session.CharacterId).Any(item =>
                    item.Slot == 8 && Managers.Cosmetics.PetOf(item.Template) is { Bones: > 0 }) &&
                DatabaseManager.GetCharacterById(session.CharacterId) is { } character)
                await MapPresenceService.Live.RefreshAsync(session, character);
        }

        private static async Task CompleteMovementAsync(GameSession session, NetworkStream? stream)
        {
            // Always answer before changing map. The old branch returned as soon as it found a route
            // on the cell and so deprived edge exits of their jsq. Here a cell without a passage
            // goes on exactly to the usual jqk.
            bool completed = TryTakeCompletedMovement(session.State, out long mapId, out int cellId);
            if (completed) FollowerWalks.Live.PlayerIsAt(session.CharacterId, mapId, cellId);
            int[] crossed = session.State.CrossedCells.ToArray();
            session.State.CrossedCells.Clear();
            if (stream == null)
                return;
            // Cancelled walks retain only the cells really crossed. A safe endpoint
            // must not erase a fire crossing earlier in this walk (or before a cancel).
            if (await SourceMemoryFlames.WalkedAsync(session, completed ? mapId : session.MapId, crossed)) return;
            if (!completed) return;
#if !JONDO_MODERN_PROTOCOL
            await GroundItemHandler.PickUpAsync(session, cellId);
#endif
            if (InteractiveTriggers.IsBlocked(mapId, cellId))
            {
                Console.WriteLine($"[Move] Passage on {mapId}:{cellId} is blocked by a closed interactive.");
                return;
            }
            // A quest that only asked to take a few steps here (the tutorial's first objective).
            await Managers.Quests.OnWalkedAsync(session, mapId, cellId);
            // An NPC on watch the walk came too close to.
            if (await ScriptedFightHandler.OnWalkedAsync(session, mapId, crossed))
                return;
            // A plate of a gate that wants characters on all its plates at once.
            await Managers.PlateGates.SteppedAsync(mapId, cellId);
            // A puzzle's cell: the lockpick under the vent, a riddle's numbered tiles.
            if (await PuzzleHandler.SteppedAsync(session, mapId, cellId))
                return;
            if (await AlmanaxTempleHandler.WalkAsync(session, mapId, cellId))
                return;
            // The way out of the room a dungeon leaves its winners in.
            if (await DungeonHandler.WalkedOutAsync(session, mapId, cellId))
                return;
            if (!Managers.TeleportManager.TryGetCellTrigger(mapId, cellId, out var found))
                return;
            // A passage with a criterion -- a quest's step, an item -- opens only for whoever meets
            // it. A cell can hold several, one per criterion, and the first that holds leads.
            Managers.InteractiveTeleport? route = found;
            while (route != null && route.Criterion.Length > 0 && !Managers.ItemCriteria.Holds(route.Criterion))
                route = route.Otherwise;
            if (route == null)
                return;
            // Nobody pays a crossing for walking by: a passage with a fare is taken by using it, not by its cell.
            if (route.Fare > 0)
                return;
            // A client retaining an old open drawing cannot walk through a closed
            // linked-circuit face. The existing local-gate behaviour is unchanged.
            if (!Managers.LinkedPlateCircuits.MayPass(mapId, route.ElementId)
                || !Managers.VictoryRespawnGates.MayPass(mapId, route.ElementId)) return;
            // Nor through an abyssal base door that is shut.
            if (!Managers.AbyssalBase.MayPass(mapId, route.ElementId))
                return;
            if (InteractiveTriggers.IsBlocked(mapId, route.SourceCellId))
            {
                Console.WriteLine($"[Teleport] Element {route.ElementId} on {mapId}: its interactive gate is shut.");
                return;
            }

            var (toMap, toCell) = TeleportHandler.ResolveDestination(route, Managers.ItemCriteria.Holds);
            int landed = await TeleportHandler.ToMapAsync(session, toMap, toCell);
            if (landed >= 0)
            {
                Console.WriteLine($"[Teleport] Cell {cellId}, element {route.ElementId}: " +
                                  $"{mapId} -> {toMap}, cell {landed}.");
            }
        }

        /// <summary>
        /// Takes a movement end only once and only if the session is still exactly at the destination
        /// announced by the last <c>jrw</c>.
        /// </summary>
        internal static bool TryTakeCompletedMovement(SessionState state, out long mapId,
                                                      out int cellId)
        {
            mapId = state.PendingMovementMapId;
            cellId = state.PendingMovementCellId;
            state.PendingMovementMapId = 0;
            state.PendingMovementCellId = -1;

            return mapId > 0 && cellId >= 0 &&
                   state.MapId == mapId && state.CellId == cellId;
        }

        // ─── jqk: take me to this map ───────────────────────────────────────────

        public static async Task ChangeMapAsync(GameSession session, MapChangeRequest request)
        {
            if (session.State.IsInFight) return;
            using var context = SessionContext.Push(session);
            long asked = request.MapId;
            if (asked <= 0) return;
            // The map he is already on: the client sometimes asks twice for the map it is going
            // to. The autopilot did, a second after the first request, and so does a follower when
            // the leader walks on while it is still loading the map (the ikv of that walk reaches a
            // client that has not arrived yet). The cell it landed on is a border, so the request
            // read as the way back out, and the client, loading the map it had asked for, was left
            // on another one than the server's and dropped.
            if (asked == session.State.MapId)
            {
                Console.WriteLine($"[Move] The client asked again for map {asked}, where it already is; it stays.");
                return;
            }
            if (InteractiveTriggers.IsBlocked(session.State.MapId, session.State.CellId))
            {
                Console.WriteLine($"[Move] Map exit on {session.State.MapId}:{session.State.CellId} is blocked by a closed interactive.");
                return;
            }
            if (session.Stream == null) throw new InvalidOperationException("Map travel requires a connected game session.");
            if (Managers.Jail.HoldNotice(session) is { } jailNotice)
            {
                await SendRefusalAsync(jailNotice);
                return;
            }

            Way way = WayOut(Jondo.Unity.Server.Network.SessionContext.State.MapId, Jondo.Unity.Server.Network.SessionContext.State.CellId, asked);
            long here = SessionContext.State.MapId;
            // A border a quest keeps shut (ClosedBorders: the Pandala bridge before the serum).
            if (Managers.ClosedBorders.Shut(here, WayName(way), criterion => Managers.PlayerCriteria.Met(criterion, here)))
            {
                Console.WriteLine($"[Move] The {WayName(way)} border of {here} is shut for this character; it stays.");
                return;
            }
            int graphLanding = -1;
            // A border with a graph or authored destination goes before the usual neighbours.
            long target = Managers.BorderPassages.TryFind(here, WayName(way), SessionContext.State.CellId,
                                                          criterion => Managers.PlayerCriteria.Met(criterion, here),
                                                          out long passage, out graphLanding)
                ? passage
                : Neighbour(here, way, asked);
            if (target > 0 && Managers.GuildRaidManager.ClosedFloorNotice(session.CharacterId, target, session.State.Language) is { } raidNotice)
            {
                await SendRefusalAsync(raidNotice);
                return;
            }

            if (target <= 0 || target == Jondo.Unity.Server.Network.SessionContext.State.MapId)
            {
                Console.WriteLine($"[Move] There is no map {way} of {Jondo.Unity.Server.Network.SessionContext.State.MapId}. " +
                                  $"The client asked for {asked} and stays where it is.");
                return;
            }

            // And never move onto a map the world data does not describe. The client cannot load
            // one either, so it would sit on the border while the database says it is somewhere
            // that does not exist — which is exactly what happened with 191105029.
            if (MapManager.GetMapInfo(target) == null)
            {
                Console.WriteLine($"[Move] Map {target} is not in the world data. Not moving.");
                return;
            }

            // A legacy MapScrolls or border-graph link can name the same destination as
            // a linked door. Check the resolved target, not the client's arithmetic guess,
            // so that a closed face cannot be bypassed with an ordinary map-change packet.
            // Unrelated borders and every pre-existing local plate gate keep their behaviour.
            if (Managers.TeleportManager.On(here).Any(route =>
                    (route.DestinationMapId == target || route.InsteadMapId == target) &&
                    (!Managers.LinkedPlateCircuits.MayPass(here, route.ElementId)
                        || !Managers.VictoryRespawnGates.MayPass(here, route.ElementId))))
            {
                Console.WriteLine($"[Move] Linked gate from {here} to {target} is shut; it stays.");
                return;
            }

            int arrival = graphLanding >= 0
                ? graphLanding
                : InThePartEntered(target, here, Landing(target, Jondo.Unity.Server.Network.SessionContext.State.CellId, way));
            int measuredFacing = -1;
            if (Managers.MeasuredArrivals.TryGet(target, SessionContext.State.MapId, out int measuredCell, out int facing))
            {
                arrival = measuredCell;
                measuredFacing = facing;
            }
            var previousMap = session.Map;

            // The map changes: whatever was open on the previous one stops being open.
            NpcHandler.Forget();
            WorkshopHandler.Forget();
            // A marketplace left open is closed on the client too: forgetting it here alone left its
            // window up, and every sale or purchase made in it after the walk was dropped in silence.
            if (session.State.Marketplace != null) await MarketplaceHandler.CloseAsync(session);

            Jondo.Unity.Server.Network.SessionContext.State.MapId = target;
            Jondo.Unity.Server.Network.SessionContext.State.CellId = arrival;
            Jondo.Unity.Server.Network.SessionContext.State.Orientation = measuredFacing >= 0
                ? measuredFacing
                : FacingFor(way, Jondo.Unity.Server.Network.SessionContext.State.Orientation);
            DatabaseManager.SaveCurrentCharacter();

            // The mover gets its departure facing before loading the next map. Keep the peer
            // notifications between departure and load, as in the existing transition sequence.
            int orientation = session.State.Orientation;
            await session.SendAsync(new MapChangeOrientationEvent(session.CharacterId, MapActorMessages.Facing(orientation)));
            await SessionRegistry.AnunciarMudanzaAsync(session, previousMap, orientation);
            await session.SendAsync(new MapCurrentEvent(target));
            await session.SendAsync(ServerTimeMessages.Snapshot());
            await EntryEnvironmentMessages.SendDiscoveredAsync(session, target);

            Console.WriteLine($"[Move] Map change {way}: {target}, arriving on cell {arrival} " +
                              $"facing {Jondo.Unity.Server.Network.SessionContext.State.Orientation}. Waiting for jrh.");

            Task SendRefusalAsync(string notice)
                => session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage, Managers.InfoMessages.FreeText, [notice]));
        }

        /// <summary>
        /// Teleports the current character to an arbitrary known roleplay map. The destination
        /// cell is <paramref name="landing"/>, or the walkable one nearest to it; with none it is selected
        /// from the map's walkable-cell data, as close to its centre as possible.
        /// Returns that cell, or null when the map cannot safely receive the character.
        /// </summary>
        public static async Task<int?> TeleportAsync(GameSession session, long targetMapId, int landing = 0)
        {
            if (targetMapId <= 0 || MapManager.GetMapInfo(targetMapId) == null) return null;
            using var context = SessionContext.Push(session);
            var refusal = Managers.Jail.HoldNotice(session)
                ?? Managers.GuildRaidManager.ClosedFloorNotice(session.CharacterId, targetMapId, session.State.Language);
            if (refusal != null)
            {
                await session.SendAsync(Managers.InfoMessages.Notice(refusal));
                return null;
            }

            IReadOnlyCollection<int> walkable;
            if (MapManager.WalkableCells.TryGetValue(targetMapId, out var roleplayCells) &&
                roleplayCells.Count > 0)
            {
                walkable = roleplayCells;
            }
            else
            {
                var fightCells = MapManager.GetFightWalkable(targetMapId);
                if (fightCells == null || fightCells.Count == 0) return null;
                walkable = fightCells;
            }

            const int centreCell = 280;
            int centreRow = centreCell / 14;
            int centreColumn = centreCell % 14;
            int arrival = -1;
            int bestDistance = int.MaxValue;
            foreach (int cell in walkable)
            {
                int row = cell / 14;
                int column = cell % 14;
                int distance = ((row - centreRow) * (row - centreRow)) +
                               ((column - centreColumn) * (column - centreColumn));
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                arrival = cell;
            }
            if (arrival < 0) return null;
            if (landing > 0)
                arrival = MapManager.GetStandable(targetMapId)?.Contains(landing) == true
                    ? landing : MapManager.GetNearestWalkableCell(targetMapId, landing);

            // Where a capture has measured the landing (content/maps/arrivals.json): Ganymed's
            // «Seguir a Ganymed» puts the player on the Dofusarium's cell 127; leaving the Celestial
            // Temple, the foot of its steps in Incarnam.
            if (Managers.MeasuredArrivals.TryGet(targetMapId, session.MapId, out int measuredCell, out int measuredFacing))
            {
                arrival = measuredCell;
                if (measuredFacing >= 0) session.State.Orientation = measuredFacing;
            }

            long oldMapId = session.MapId;
            var previousMap = session.Map;
            session.State.MapId = targetMapId;
            session.State.CellId = arrival;
            DatabaseManager.SaveCurrentCharacter();

            // Same map-change sequence as a normal border crossing. After jru the client answers
            // with jrh, and GameNodeProxy sends the actors and interactive elements of the map.
            await session.SendAsync(new MapChangeOrientationEvent(session.CharacterId, Direction.East));
            await SessionRegistry.AnunciarMudanzaAsync(session, previousMap);
            await session.SendAsync(new MapCurrentEvent(targetMapId));
            await session.SendAsync(ServerTimeMessages.Snapshot());
            await EntryEnvironmentMessages.SendDiscoveredAsync(session, targetMapId);

            Console.WriteLine($"[Move] Teleport: map {oldMapId} -> {targetMapId}, " +
                              $"arrival cell {arrival}. Waiting for jrh.");
            return arrival;
        }

        /// <summary>
        /// Which way the character is leaving.
        ///
        /// The map id in jqk is a GUESS, not an instruction. The client works it out by arithmetic
        /// on the id it is standing on, and that only holds where the map next door happens to be
        /// the next id along. Two of the captures show the real server loading a different map
        /// from the one it was asked for, and the session of 14/08 shows the same thing from the
        /// other side: standing on 191105028 at [5,-17] and walking off the bottom, the client
        /// asked for 191105029, which does not exist. The map below is 188745734. We echoed the
        /// guess back in jru, the client had nothing to load, and the character stayed pinned to
        /// the border on cell 556 — every jrw after that starts from there.
        ///
        /// So the guess is only used when it happens to name one of the four neighbours, which is
        /// what makes it useful: it settles the corners, where the cell alone cannot say whether
        /// the character is leaving sideways or downwards. Otherwise the cell decides.
        /// </summary>
        /// <summary>
        /// The map past the border <paramref name="cell"/> stands on, as a map change from there
        /// would take a player, or 0 when there is none to walk into. A simulated player picks its
        /// way out with it (Bots.SimulatedPlayer) and then asks for that map with the jqk.
        /// </summary>
        internal static long NeighbourPast(long from, int cell)
        {
            int row = cell / 14, column = cell % 14;
            if (column != 0 && column != 13 && row > 1 && row < 38) return 0;
            Way way = FromEdge(cell);
            long past = Managers.BorderPassages.AnyPast(from, WayName(way), cell);
            long target = past > 0 ? past : Neighbour(from, way, 0, quiet: true);
            return target > 0 && target != from && MapManager.GetMapInfo(target) != null ? target : 0;
        }

        private static Way WayOut(long from, int cell, long asked)
        {
            var scroll = MapManager.GetScrollAction(from);
            if (scroll != null)
            {
                if (asked != 0 && scroll.RightMapId == asked) return Way.Right;
                if (asked != 0 && scroll.LeftMapId == asked) return Way.Left;
                if (asked != 0 && scroll.TopMapId == asked) return Way.Up;
                if (asked != 0 && scroll.BottomMapId == asked) return Way.Down;
            }

            // A corner belongs to a side and to the top or bottom, and the client's guess tells them apart even when
            // it is not the map next door: no map of the client has the id after or before its own at a side, only at
            // the bottom and at the top. The seer's tent at the Trool fair is left by its bottom left corner.
            if (cell / 14 >= 38 && asked == from + 1) return Way.Down;
            if (cell / 14 <= 1 && asked == from - 1) return Way.Up;
            return FromEdge(cell);
        }

        /// <summary>
        /// Which border the character is standing on. A map is fourteen cells across and forty
        /// rows down; the sides are the first and last column and the top and bottom are the first
        /// and last two rows, which is what the captured departures say: 405 and 322 leave
        /// sideways from columns 13 and 0, and 23 and 542 leave up and down from rows 1 and 38.
        ///
        /// A corner belongs to two of them at once. Sideways wins there, because the cell of
        /// arrival for a side is thirteen away and the one for a top or bottom is five hundred
        /// and thirty-two: getting a side wrong lands the character one row off, getting a
        /// vertical wrong lands it on the far side of the map.
        /// </summary>
        private static Way FromEdge(int cell)
        {
            int row = cell / 14;
            int column = cell % 14;

            if (column == 13) return Way.Right;
            if (column == 0) return Way.Left;
            if (row <= 1) return Way.Up;
            if (row >= 38) return Way.Down;

            Console.WriteLine($"[Move] Cell {cell} is not on any border, so there is no telling " +
                              "which way out was meant.");
            return Way.None;
        }

        /// <summary>
        /// The map that way, in three goes.
        ///
        /// The guess first, because most of the time it is right and it is the only one of the
        /// three that knows which of several maps sharing a square the player means. It is only
        /// taken when it names a map that exists AND sits on the square next door in the direction
        /// being walked, which is a real check: 191105029 passed neither.
        ///
        /// Then MapScrolls, which is the game's own list of neighbours. It is right where it is
        /// filled in, and it is filled in for 2.223 maps out of 15.360 — the map at [5,-16], where
        /// this went wrong twice, only has its top neighbour written down.
        ///
        /// And failing both, the coordinates, which every one of the 15.360 maps has. Where more
        /// than one map sits on a square the outdoor one wins, and within that the one in the same
        /// subarea: at [5,-17] there are four, one out in the open and three interiors.
        /// </summary>
        private static long Neighbour(long from, Way way, long asked, bool quiet = false)
        {
            if (way == Way.None) return 0;

            var here = MapManager.GetMapInfo(from);
            var guess = asked == 0 ? null : MapManager.GetMapInfo(asked);
            if (here != null && guess != null && IsNextDoor(here, guess, way)) return asked;

            var scroll = MapManager.GetScrollAction(from);
            long written = scroll == null ? 0 : way switch
            {
                Way.Right => scroll.RightMapId,
                Way.Left => scroll.LeftMapId,
                Way.Up => scroll.TopMapId,
                Way.Down => scroll.BottomMapId,
                _ => 0,
            };
            // MapScrolls naming a map the world does not have is no answer: it left the character
            // on the border for good (147851275 [-10,-4] names 147851787 on its right, where
            // Sramvil's [-9,-4] is 135940). The coordinates still know the map next door.
            if (written != 0 && MapManager.GetMapInfo(written) == null)
            {
                if (!quiet) Console.WriteLine($"[Move] The world data says {way} of {from} is {written}, " +
                                  "which is not a map of the world; trying its coordinates.");
                written = 0;
            }
            if (written != 0)
            {
                if (!quiet) Console.WriteLine($"[Move] The client asked for {asked}; the world data says " +
                                  $"{way} of {from} is {written}.");
                return written;
            }

            if (here == null) return 0;
            long found = ByCoordinates(here, way);
            if (found != 0)
            {
                if (!quiet) Console.WriteLine($"[Move] The client asked for {asked}; the map {way} of {from} " +
                                  $"is {found} by its coordinates.");
            }
            return found;
        }

        private static bool IsNextDoor(MapInfo here, MapInfo there, Way way) => way switch
        {
            Way.Right => there.PosX == here.PosX + 1 && there.PosY == here.PosY,
            Way.Left => there.PosX == here.PosX - 1 && there.PosY == here.PosY,
            Way.Up => there.PosY == here.PosY - 1 && there.PosX == here.PosX,
            Way.Down => there.PosY == here.PosY + 1 && there.PosX == here.PosX,
            _ => false,
        };

        private static long ByCoordinates(MapInfo here, Way way)
        {
            int x = here.PosX + (way == Way.Right ? 1 : way == Way.Left ? -1 : 0);
            int y = here.PosY + (way == Way.Down ? 1 : way == Way.Up ? -1 : 0);

            MapInfo? best = null;
            foreach (var candidate in MapManager.Maps.Values)
            {
                if (candidate.PosX != x || candidate.PosY != y) continue;
                if (best == null || Better(candidate, best, here, way)) best = candidate;
            }
            return best?.MapId ?? 0;
        }

        /// <summary>
        /// 2 when <paramref name="there"/>'s border the other way names <paramref name="here"/>,
        /// 1 when it names nothing or a map the world does not have, 0 when it names another map.
        /// </summary>
        private static int WayBack(MapInfo there, MapInfo here, Way way)
        {
            var scroll = MapManager.GetScrollAction(there.MapId);
            long back = scroll == null ? 0 : way switch
            {
                Way.Right => scroll.LeftMapId,
                Way.Left => scroll.RightMapId,
                Way.Up => scroll.BottomMapId,
                Way.Down => scroll.TopMapId,
                _ => 0,
            };
            if (back == here.MapId) return 2;
            return back == 0 || MapManager.GetMapInfo(back) == null ? 1 : 0;
        }

        /// <summary>
        /// Out in the open beats an interior, the subarea we are already in beats another one,
        /// and after that the id nearest the one we are leaving — map ids are handed out in
        /// blocks, so a neighbour is usually numerically close.
        ///
        /// Measured against the 3.463 neighbours the world data does have written down: nearest
        /// id gets 71,0% of them right and lowest id 69,8%. Neither can do much better, because
        /// 27,2% of the real neighbours are not on the square next door at all — a good quarter of
        /// the borders in this game lead somewhere that is not simply one step over.
        /// </summary>
        private static bool Better(MapInfo candidate, MapInfo best, MapInfo here, Way way)
        {
            // The way back says the most: a map whose border leads back here is the one, and a map
            // whose border leads back to another map of the world belongs to that one. At [-9,-4]
            // Amakna's 135940 leads back to 136452, a map the world no longer has, while the
            // dimension's 129762306 leads back to its own 129761282.
            int candidateBack = WayBack(candidate, here, way);
            int bestBack = WayBack(best, here, way);
            if (candidateBack != bestBack) return candidateBack > bestBack;

            if (candidate.Outdoor != best.Outdoor) return candidate.Outdoor;

            bool candidateSame = candidate.SubAreaId == here.SubAreaId;
            bool bestSame = best.SubAreaId == here.SubAreaId;
            if (candidateSame != bestSame) return candidateSame;

            return Math.Abs(candidate.MapId - here.MapId) < Math.Abs(best.MapId - here.MapId);
        }

        /// <summary>
        /// The cell an arrival keeps. The standable set decides: every cell the client lets a
        /// character stand on outside fights, borders included (the roleplay set alone trims every
        /// border on purpose, 3 to 6 cells deep, and the border is precisely where somebody arriving
        /// from the next map lands). An arrival is kept while a walk over standable cells leads from
        /// it into the roleplay set. One that is a wall, or cut off from the interior -- the southern
        /// edge of 90706177 --, goes to the standable cell nearest to it on screen that does lead
        /// there: the next cell along the border, not a column or five rows inland, which the open
        /// world showed as a long slide on arrival. Without roleplay data the arrival is kept when
        /// standable; with nothing that leads inland, the nearest roleplay cell.
        /// </summary>
        internal static int ChooseLandingCell(
            int arrival, IReadOnlyCollection<int>? standable,
            IReadOnlyCollection<int>? roleplayWalkable, Func<int, int> nearestRoleplay,
            Func<int, IEnumerable<int>>? neighbours = null)
        {
            if (standable == null) return arrival;
            if (roleplayWalkable == null || roleplayWalkable.Count == 0)
                return standable.Contains(arrival) ? arrival : nearestRoleplay(arrival);

            var reach = LeadingInland(standable, roleplayWalkable,
                                      neighbours ?? Jondo.Unity.World.Maps.MapGeometry.GetNeighbors);
            if (reach.Contains(arrival)) return arrival;

            int best = -1;
            int bestDistance = int.MaxValue;
            foreach (int cell in reach)
            {
                int distance = ScreenDistance(arrival, cell);
                if (distance < bestDistance || (distance == bestDistance && cell < best))
                {
                    best = cell;
                    bestDistance = distance;
                }
            }
            return best >= 0 ? best : nearestRoleplay(arrival);
        }

        /// <summary>The roleplay cells and every standable cell a walk over standable cells joins to them.</summary>
        private static HashSet<int> LeadingInland(IReadOnlyCollection<int> standable,
                                                  IReadOnlyCollection<int> roleplayWalkable,
                                                  Func<int, IEnumerable<int>> neighbours)
        {
            var reach = new HashSet<int>(roleplayWalkable);
            var queue = new Queue<int>(roleplayWalkable);
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                foreach (int next in neighbours(cell))
                    if (standable.Contains(next) && reach.Add(next)) queue.Enqueue(next);
            }
            return reach;
        }

        /// <summary>
        /// Squared distance between two cells as drawn, in quarter-cell units: a row is half a cell
        /// high and odd rows sit half a cell to the right.
        /// </summary>
        private static int ScreenDistance(int a, int b)
        {
            int ra = a / 14, rb = b / 14;
            int dx = (2 * (a % 14) + (ra & 1)) - (2 * (b % 14) + (rb & 1));
            int dy = ra - rb;
            return 4 * dx * dx + dy * dy;
        }

        /// <summary>
        /// The cell on the other side, checked against the map.
        ///
        /// See <see cref="ChooseLandingCell"/> for a mirrored cell that is a wall or cut off.
        /// </summary>
        private static int Landing(long map, int cell, Way way)
        {
            int arrival = way switch
            {
                Way.Right => cell - SideStep,
                Way.Left => cell + SideStep,
                Way.Up => cell + VerticalStep,
                Way.Down => cell - VerticalStep,
                _ => cell,
            };

            return SafeBorderLanding(map, arrival is >= 0 and < 560 ? arrival : cell);
        }

        /// <summary>
        /// The landing, or the nearest cell to it of the part of the map its border leads into, where
        /// the map is cut in two and the cell across the border is in the other part
        /// (<see cref="Managers.MeasuredArrivals.PartEnteredFrom"/>).
        /// </summary>
        internal static int InThePartEntered(long map, long from, int landing)
        {
            int inside = Managers.MeasuredArrivals.PartEnteredFrom(map, from);
            var standable = inside < 0 ? null : (IReadOnlyCollection<int>?)MapManager.GetStandable(map) ?? MapManager.GetFightWalkable(map);
            if (standable == null || !standable.Contains(inside)) return landing;
            var part = LeadingInland(standable, new[] { inside }, Jondo.Unity.World.Maps.MapGeometry.GetNeighbors);
            return part.Contains(landing) ? landing
                : part.OrderBy(cell => ScreenDistance(landing, cell)).ThenBy(cell => cell).First();
        }

        internal static int SafeBorderLanding(long map, int arrival)
        {
            // Maps whose borders were never extracted fall back to the fight cells, which keep them.
            var standable = (IReadOnlyCollection<int>?)MapManager.GetStandable(map) ?? MapManager.GetFightWalkable(map);
            if (standable == null) return arrival;

            MapManager.WalkableCells.TryGetValue(map, out var roleplayWalkable);
            int landing = ChooseLandingCell(arrival, standable, roleplayWalkable,
                                            cell => MapManager.GetNearestWalkableCell(map, cell));
            if (landing != arrival)
                Console.WriteLine($"[Move] Cell {arrival} of map {map} cannot be stood on; {landing} instead.");
            return landing;
        }

        /// <summary>The way as BorderPassages writes it.</summary>
        private static string WayName(Way way) => way switch
        {
            Way.Right => "right",
            Way.Left => "left",
            Way.Up => "up",
            Way.Down => "down",
            _ => "",
        };

        private static int FacingFor(Way way, int current) => way switch
        {
            Way.Right => 0,
            Way.Down => 2,
            Way.Left => 4,
            Way.Up => 6,
            _ => current,
        };
    }
}
