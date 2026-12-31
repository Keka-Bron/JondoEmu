using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// What a simulated player does in the world, a thing at a time with pauses between, as a
    /// player does: walk about its map, go to the next one, attack a group of monsters it can beat,
    /// gather a resource of its professions, enrol in the Koliseo, challenge another of the bots --
    /// and, at war, aggress an enemy or hunt its prey (SimulatedPlayer.War).
    /// </summary>
    internal sealed partial class SimulatedPlayer
    {
        /// <summary>
        /// The area the bots live in: the one of the map new characters start on (Astrub), where
        /// new players arrive and where there is something for every activity.
        /// </summary>
        internal static readonly Lazy<int> HomeArea = new(() => AreaOf(CharacterCreationHandler.StartingMap));

        /// <summary>The ways out of each map, worked out once: the map past each border, and its cells.</summary>
        private static readonly ConcurrentDictionary<long, List<(long To, int[] Cells)>> Exits = new();

        private static readonly Outfitter.Element[] Elements = Enum.GetValues<Outfitter.Element>();

        /// <summary>Since when it waits in a Koliseo queue; null when it is in none.</summary>
        private DateTime? _queuedSince;

        private async Task LiveAsync(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested && !_closed)
            {
                var session = Session;
                if (session == null || !session.IsInWorld) return;
                if (DateTime.UtcNow >= _leaveAt && Post == null && (!IsPlayerbotManaged || !HasPartyCommitment)) _leaving = true;

                // A fight plays itself from what the server sends (SimulatedPlayer.Fight).
                if (session.State.IsInFight)
                {
                    await QuitForThePartyAsync(session);
                    await Task.Delay(1000, stop);
                    continue;
                }
                if (Post is { } post)
                {
                    await TakeOrderedQuestAsync(session);
                    if (!await JoinOrderedFightAsync(session)) await StandAsync(session, post, stop);
                    await Task.Delay(1500, stop);
                    continue;
                }
                if (_leaving && (!IsPlayerbotManaged || !HasPartyCommitment))
                {
                    if (_queuedSince != null) await SendAsync(new Game.ArenaUnregisterRequest());
                    Console.WriteLine($"[Bots] {_name} leaves the world.");
                    return;
                }

                if (IsPlayerbotManaged)
                {
                    int delay = await ManagedActAsync(session, stop);
                    await WaitManagedThinkAsync(HasPartyCommitment ? 1000 : delay, stop);
                }
                else
                {
                    await SpendCapitalAsync();
                    await ActAsync(session, stop);
                    await Task.Delay(_dice.Next(2000, 10000), stop);
                }
            }
        }

        /// <summary>
        /// One thing to do, drawn: a fight, a resource, the Koliseo, a duel, another map or a walk,
        /// each falling through to the next when there is nothing for it here.
        /// </summary>
        private async Task ActAsync(GameSession session, CancellationToken stop)
        {
            // A queue waited in long enough is left, as a player gives up on it.
            if (_queuedSince is DateTime since && DateTime.UtcNow - since > TimeSpan.FromMinutes(6))
            {
                await SendAsync(new Game.ArenaUnregisterRequest());
                _queuedSince = null;
            }

            int roll = _dice.Next(100);
            bool free = _queuedSince == null;
            // Its outfit, now and then and after every level (SimulatedPlayer.Gear).
            if (free && await GearUpAsync(session, stop)) return;
            if (_atWar && free)
            {
                if (await FollowEncounterAsync(session, stop)) return;
                if (await BackToTheFrontAsync(session, stop)) return;
                if (_dice.Next(100) < 4) await FindEncounterAsync(session);
                if (_dice.Next(100) < 70 && await AggressAsync(session, stop)) return;
                if (_dice.Next(100) < 50 && await SeekAsync(session, stop)) return;
            }
            if (roll < 22 && free && await FightMonstersAsync(session, stop)) return;
            if (roll < 40 && await GatherAsync(session, stop)) return;
            if (roll < 45 && free && await EnrolAsync()) return;
            if (roll < 48 && free && await ChallengeAsync(session)) return;
            if (roll < 68 && await ChangeMapAsync(session, stop)) return;
            if (roll < 92) await WanderAsync(session, stop);
        }

        /// <summary>
        /// To its post and no further: put on the map as an administrator's teleport puts a
        /// character, then on the cell, walked to when the landing missed it.
        /// </summary>
        private async Task StandAsync(GameSession session, (long Map, int Cell) post, CancellationToken stop)
        {
            if (session.State.MapId != post.Map)
            {
                _stood = true;
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session))
                    await TeleportHandler.ToMapAsync(session, post.Map, post.Cell);
                // Landing on a plate counts as stopping on it: a plate gate with no lever opens on it.
                await PlateGates.SteppedAsync(post.Map, session.State.CellId);
                return;
            }
            if (session.State.CellId != post.Cell) await WalkToAsync(session, post.Cell, stop);
            else if (!_stood)
            {
                // Come into the world already on its cell, where it was left the time before: it
                // takes no step, and the plate under it has to hear of it all the same.
                _stood = true;
                await PlateGates.SteppedAsync(post.Map, session.State.CellId);
            }
        }

        /// <summary>Whether the plate of its post has heard of it: by its landing, or by standing there already.</summary>
        private bool _stood;

        // ─── Walking ─────────────────────────────────────────────────────────────────────────

        internal static int AreaOf(long map)
        {
            var info = MapManager.GetMapInfo(map);
            return info == null ? -1 : Interactives.AreaOfSubArea(info.SubAreaId);
        }

        /// <summary>
        /// The same roleplay floor that native border arrivals use, including standable edge cells.
        /// Fight cells can exclude a valid arrival and all its neighbours, stranding the bot after
        /// a successful map change. Maps without extracted edges retain the historical fallback.
        /// </summary>
        private static HashSet<int> WalkableOf(long map)
        {
            var standable = MapManager.GetStandable(map);
            if (standable != null) return standable;
            var floor = MapManager.WalkableCells.TryGetValue(map, out var cells) ? new HashSet<int>(cells) : new HashSet<int>();
            var fight = MapManager.GetFightWalkable(map);
            if (fight != null) floor.UnionWith(fight);
            return floor;
        }

        /// <summary>A few steps to a cell of the map, as a click would.</summary>
        private async Task<bool> WanderAsync(GameSession session, CancellationToken stop)
        {
            var cells = MobSpawnManager.GetInnerWalkableCells(session.State.MapId);
            if (cells.Count == 0) return false;
            return await WalkToAsync(session, cells[_dice.Next(cells.Count)], stop);
        }

        /// <summary>
        /// Send the path's corners, wait for the walk, then confirm arrival.
        /// </summary>
        private async Task<bool> WalkToAsync(GameSession session, int target, CancellationToken stop)
        {
            long map = session.State.MapId;
            int from = session.State.CellId;
            if (from == target) return true;
            var path = MapGeometry.FindShortestPath(from, target, WalkableOf(map));
            if (path.Count < 2 || path[0] != from || path[^1] != target) return false;

            await MoveAsync(map, path);
            await Task.Delay(path.Count * 280, stop);
            await SendAsync(new Game.MapMovementConfirmRequest());
            await Task.Delay(300, stop);
            return session.State.MapId == map && session.State.CellId == target;
        }

        /// <summary>
        /// A path as the client sends it: its start, the cells it turns on and its end, each with
        /// the way it faces there in the bits above the cell's twelve.
        /// </summary>
        internal static List<int> Corners(IReadOnlyList<int> path)
        {
            var corners = new List<int>();
            if (path.Count == 1)
            {
                corners.Add(path[0]);
                return corners;
            }
            for (int i = 0; i < path.Count; i++)
            {
                int incoming = i == 0 ? Facing(path[0], path[1]) : Facing(path[i - 1], path[i]);
                int outgoing = i == path.Count - 1 ? incoming : Facing(path[i], path[i + 1]);
                bool turns = i == 0 || i == path.Count - 1 || outgoing != incoming;
                // A key labels the run LEAVING its cell. The native world handler expands
                // each run using the preceding key; an incoming facing at a bend would
                // continue straight past it and reject an otherwise reachable destination.
                // Only the final key describes the arrival facing, with no outgoing run.
                if (turns) corners.Add(path[i] | (outgoing << 12));
            }
            return corners;
        }

        private Task MoveAsync(long map, IReadOnlyList<int> path)
            => SendAsync(new Game.MapMovementRequest(map, Corners(path), false));

        /// <summary>
        /// The way one cell looks at the next, in the client's eight: 0 right, then clockwise -- 1
        /// down-right, 2 down, 3 down-left, 4 left, 5 up-left, 6 up, 7 up-right. Odd rows sit half a
        /// cell to the right.
        /// </summary>
        internal static int Facing(int from, int to)
        {
            int Sx(int c) => (c % 14) * 2 + ((c / 14) & 1);
            int dx = Math.Sign(Sx(to) - Sx(from)), dy = Math.Sign(to / 14 - from / 14);
            return (dx, dy) switch
            {
                (1, 0) => 0, (1, 1) => 1, (0, 1) => 2, (-1, 1) => 3,
                (-1, 0) => 4, (-1, -1) => 5, (0, -1) => 6, _ => 7,
            };
        }

        /// <summary>
        /// Walk to a border in the bot's area and request the adjoining map. Out of its area
        /// -- after a hunt -- any way out, until it is back.
        /// </summary>
        private async Task<bool> ChangeMapAsync(GameSession session, CancellationToken stop)
        {
            var exits = Exits.GetOrAdd(session.State.MapId, WaysOut);
            var ways = exits.Where(w => AreaOf(w.To) == _range).ToList();
            if (ways.Count == 0 && AreaOf(session.State.MapId) != _range) ways = exits;
            if (ways.Count == 0) return false;
            return await TakeTheWayAsync(session, ways[_dice.Next(ways.Count)], stop);
        }

        private async Task<bool> TakeTheWayAsync(GameSession session, (long To, int[] Cells) way, CancellationToken stop)
        {
            // Choose reachable cells before limiting actual walks. A nearby border island may
            // contain every one of the three closest cells while another part is accessible.
            bool there = false;
            foreach (int door in ReachableBorderCells(session.State.MapId, session.State.CellId, way.Cells))
            {
                if (await WalkToAsync(session, door, stop)) { there = true; break; }
            }
            if (!there) return false;

            _arrived = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            await SendAsync(new Game.MapChangeRequest(checked((int)way.To), false));
            return await WithinAsync(_arrived.Task) == way.To;
        }

        /// <summary>
        /// The closest three border cells in the current walk's connected floor. One local flood
        /// visits at most the map's 560 cells; actual walking and border access remain native.
        /// Its neighbours match FindShortestPath, including a valid arrival just outside the floor.
        /// </summary>
        internal static int[] ReachableBorderCells(long map, int from, IEnumerable<int> borderCells)
        {
            if (!MapGeometry.IsValid(from)) return [];
            var floor = WalkableOf(map);
            var reached = new HashSet<int> { from };
            var pending = new Queue<int>();
            pending.Enqueue(from);
            while (pending.TryDequeue(out int at))
                foreach (int next in MapGeometry.GetNeighbors(at))
                    if (floor.Contains(next) && reached.Add(next)) pending.Enqueue(next);

            return borderCells.Where(reached.Contains)
                .OrderBy(cell => MapGeometry.Distance(from, cell)).Take(3).ToArray();
        }

        /// <summary>The maps past a map's four borders, each with the border's walkable cells.</summary>
        internal static List<(long To, int[] Cells)> WaysOut(long map)
        {
            var floor = WalkableOf(map);
            var sides = new[]
            {
                floor.Where(c => c % 14 == 13).ToArray(),
                floor.Where(c => c % 14 == 0).ToArray(),
                floor.Where(c => c / 14 <= 1 && c % 14 is not 0 and not 13).ToArray(),
                floor.Where(c => c / 14 >= 38 && c % 14 is not 0 and not 13).ToArray(),
            };
            var ways = new List<(long, int[])>();
            foreach (var cells in sides)
            {
                if (cells.Length == 0) continue;
                long to = WorldMoveHandler.NeighbourPast(map, cells[0]);
                if (to > 0 && MapManager.WalkableCells.TryGetValue(to, out var there) && there.Count > 0)
                    ways.Add((to, cells));
            }
            return ways;
        }

        // ─── Monsters ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A group of the map it can beat -- their levels together no more than half again its own
        /// -- walked up to and attacked, as a click on it does.
        /// </summary>
        private async Task<bool> FightMonstersAsync(GameSession session, CancellationToken stop)
        {
            long map = session.State.MapId;
            int level = session.State.CharacterLevel;
            var groups = MobSpawnManager.GetMobsForMap(map)
                .Where(g => g.Members.Count > 0 && !FightHandler.IsGroupFighting(g.MobId)
                            && g.Members.Sum(m => m.Level) <= Math.Max(12, level * 3 / 2))
                .ToList();
            if (groups.Count == 0) return false;
            var group = groups[_dice.Next(groups.Count)];

            await WalkNextToAsync(session, group.CellId, stop);
            if (session.State.MapId != map) return false;
            await SendAsync(new Game.AttackMonsterRequest(group.MobId));
            for (int waited = 0; waited < 50 && !session.State.IsInFight; waited++) await Task.Delay(100, stop);
            return session.State.IsInFight;
        }

        /// <summary>Walks to the floor cell nearest to <paramref name="cell"/> it can reach.</summary>
        private async Task WalkNextToAsync(GameSession session, int cell, CancellationToken stop)
        {
            var floor = WalkableOf(session.State.MapId);
            var beside = MapGeometry.GetNeighbors(cell).Where(floor.Contains).ToList();
            if (floor.Contains(cell)) beside.Add(cell);
            int here = session.State.CellId;
            foreach (int target in beside.OrderBy(c => MapGeometry.Distance(here, c)))
            {
                if (target == here || await WalkToAsync(session, target, stop)) return;
            }
        }

        // ─── Gathering ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A full resource of the map its profession reaches, walked up to and used; the
        /// server does the rest, the three seconds of the gesture and the harvest, as for anybody.
        /// </summary>
        private async Task<bool> GatherAsync(GameSession session, CancellationToken stop)
        {
            long map = session.State.MapId;
            var ripe = Resources.On(map)
                // A neighbour's plant drawn over the border: its cell is of its own map, not of this one.
                .Where(r => !r.IsCopy
                            && Resources.StateOf(map, r.ElementId) == ResourceState.Full
                            && session.State.JobLevel(r.JobId) >= r.LevelMin)
                .ToList();
            if (ripe.Count == 0) return false;
            var resource = ripe[_dice.Next(ripe.Count)];

            await WalkNextToAsync(session, resource.Cell, stop);
            if (session.State.MapId != map) return false;
            await UseInteractiveAsync(Interactives.SkillInstanceOf(resource.ElementId), resource.ElementId);
            await Task.Delay(TimeSpan.FromSeconds(Resources.GatherTenths / 10.0 + 1), stop);
            return true;
        }

        // ─── The Koliseo and duels ───────────────────────────────────────────────────────────

        /// <summary>
        /// Enter the Koliseo queue, usually solo and sometimes in teams of two or three.
        /// </summary>
        private async Task<bool> EnrolAsync()
        {
            if (IsPlayerbotManaged && (IsReservedForParty || !MayStartAutonomousFight())) return false;
            if (KoliseoOffers.MinutesLeft(_characterId) > 0 || KoliseoQueue.Waits(_characterId)) return false;
            int mode = _dice.Next(10) < 7 ? 0 : _dice.Next(1, 3);
            await SendAsync(new Game.ArenaRegisterRequest(ArenaMessages.TypeFor(mode)));
            _queuedSince = DateTime.UtcNow;
            return true;
        }

        /// <summary>Until when it owes its place in the queue to a person who was waiting: nothing of its own comes first.</summary>
        private DateTime _calledToKoliseoUntil;

        internal bool CanFightKoliseo => !_closed && !_leaving && Post == null && !IsLobbyBot && !IsReservedForParty && _queuedSince == null
            && (!IsPlayerbotManaged || PlayerbotOptions?.EnableKoliseum == true)
            && Session is { IsInWorld: true } session && !session.State.IsInFight && session.State.CharacterLevel >= ArenaMessages.MinimumLevel
            && KoliseoOffers.Of(_characterId) == null && KoliseoOffers.MinutesLeft(_characterId) == 0 && !KoliseoQueue.Waits(_characterId);

        /// <summary>Signs up for a mode somebody is waiting in.</summary>
        internal async Task EnrolForAsync(int mode)
        {
            _queuedSince = DateTime.UtcNow;
            _calledToKoliseoUntil = DateTime.UtcNow.AddMinutes(2);
            try { await SendAsync(new Game.ArenaRegisterRequest(ArenaMessages.TypeFor(mode))); }
            catch (Exception ex) { _queuedSince = null; SimulatedPlayers.Journal($"{_name}: Koliseo call: {ex.Message}"); }
        }

        private async Task AcceptKoliseoAsync()
        {
            await Task.Delay(_dice.Next(1000, 4000));
            if (_closed) return;
            if (IsPlayerbotManaged && DateTime.UtcNow >= _calledToKoliseoUntil && !FightsKoliseoWithItsParty && (PlayerbotOptions?.EnableKoliseum != true || IsReservedForParty || !MayStartAutonomousFight()))
            {
                await SendAsync(new Game.ArenaFightAnswerRequest(false));
                _queuedSince = null;
                return;
            }
            await SendAsync(new Game.ArenaFightAnswerRequest(true));
            if (IsPlayerbotManaged) _playerbotFightPendingUntil = DateTime.UtcNow.AddSeconds(15);
            _queuedSince = null;
        }

        /// <summary>
        /// A friendly duel offered to another bot on its map. Only to the bots: a player is
        /// never pestered with one, but whoever offers one to a bot always gets a yes.
        /// </summary>
        private async Task<bool> ChallengeAsync(GameSession session)
        {
            if (IsPlayerbotManaged && (IsReservedForParty || !MayStartAutonomousFight())) return false;
            var others = SessionRegistry.All()
                .Where(s => s.IsInWorld && s.MapId == session.State.MapId && s.CharacterId != _characterId
                            && SimulatedPlayers.IsSimulated(s.AccountId) && !s.State.IsInFight
                            && SimulatedPlayers.ManagedBot(s.CharacterId)?.IsReservedForParty != true)
                .ToList();
            if (others.Count == 0) return false;
            var other = others[_dice.Next(others.Count)];
            await SendAsync(new Game.PlayerFightRequest(other.CharacterId, Friendly: true, TargetCellId: 0));
            if (IsPlayerbotManaged) _playerbotFightPendingUntil = DateTime.UtcNow.AddSeconds(15);
            return true;
        }

        private async Task AcceptDuelAsync(int duel)
        {
            await Task.Delay(_dice.Next(1000, 3000));
            if (_closed) return;
            if (IsPlayerbotManaged && (PlayerbotOptions?.EnableDuels != true || IsReservedForParty || !MayStartAutonomousFight()))
            {
                await SendAsync(new Game.PlayerFightFriendlyAnswerRequest(duel, false));
                return;
            }
            // Out of the Koliseo's queue first: a match found in the middle would be lost.
            if (_queuedSince != null)
            {
                await SendAsync(new Game.ArenaUnregisterRequest());
                _queuedSince = null;
            }
            await SendAsync(new Game.PlayerFightFriendlyAnswerRequest(duel, true));
            if (IsPlayerbotManaged) _playerbotFightPendingUntil = DateTime.UtcNow.AddSeconds(15);
        }

        // ─── Its sheet ───────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Its capital, all of it, into its element (the request is the desired sheet, not an
        /// increment): the element is its number's, so each bot keeps one.
        /// </summary>
        private async Task SpendCapitalAsync()
        {
            var session = Session;
            if (session == null || session.State.CharacterRemainingPoints <= 0) return;
            int capital = CharacteristicRules.TotalCapitalForLevel(session.State.CharacterLevel);
            // Once per total: the server takes a moment to put the points down.
            if (capital <= _capitalSent) return;
            _capitalSent = capital;
            var element = MyElement;
            await SendAsync(new Game.CharacterCharacteristicUpgradeRequest(
                Intelligence: element == Outfitter.Element.Intelligence ? capital : 0,
                Chance: element == Outfitter.Element.Chance ? capital : 0, Vitality: 0, Wisdom: 0,
                Agility: element == Outfitter.Element.Agility ? capital : 0,
                Strength: element == Outfitter.Element.Strength ? capital : 0));
        }

        /// <summary>The capital it last asked to have spent.</summary>
        private int _capitalSent;
    }
}
