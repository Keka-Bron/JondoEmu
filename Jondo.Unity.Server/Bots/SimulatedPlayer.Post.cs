using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Bots
{
    /// <summary>
    /// What a called bot (SimulatedPlayers.Call) is told besides where to stand, so that what a game
    /// quest asks of several characters can be played with one person: the quest they all have in
    /// hand, the trade they all master, and whose fight they join.
    /// </summary>
    /// <param name="Quest">The quest it has in hand; 0 for none.</param>
    /// <param name="Trade">The level of its trades; 0 for its own level.</param>
    /// <param name="Leader">The character whose fight on its map it joins; 0 for nobody's.</param>
    internal sealed record PostOrders(int Quest = 0, int Trade = 0, long Leader = 0);

    internal sealed partial class SimulatedPlayer
    {
        /// <summary>The orders it was called with; the plain ones only stand.</summary>
        internal PostOrders Orders { get; init; } = new();

        /// <summary>The character it was called for: only that one's next call sends it away.</summary>
        internal long Caller { get; init; }

        /// <summary>
        /// The best cast there is this turn, whatever coming near costs. The plan weighs a blow
        /// against the danger of where it is struck from, and a blow of one life never pays for it:
        /// eight mutants who must take the last eight lives of a boss all kept away from him (608).
        /// </summary>
        internal static MonsterTactics.Action? StrikeAnyway(MonsterTactics.Board board, Fighter me,
            IReadOnlyList<MonsterTactics.Spell> spells, Func<MonsterTactics.Spell, bool> allowed)
            => MonsterTactics.Options(board, me, spells.Where(allowed).ToList()).OrderByDescending(o => o.Score).FirstOrDefault();
        private bool _questTaken;

        /// <summary>The quest of its orders taken, once, before it goes to its post: the map changes it by it.</summary>
        private async Task TakeOrderedQuestAsync(GameSession session)
        {
            if (_questTaken || Orders.Quest == 0) return;
            _questTaken = true;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
                await Managers.Quests.StartAsync(session, Orders.Quest, ignoreCriteria: true);
        }

        /// <summary>Into the fight of the one it was called for, by the client's own request, while it can be joined.</summary>
        private async Task<bool> JoinOrderedFightAsync(GameSession session)
        {
            if (Orders.Leader == 0) return false;
            var fight = FightHandler.FightOf(Orders.Leader);
            if (fight == null || fight.RoleplayMapId != session.State.MapId
                || FightHandler.WhyNotJoin(fight, Orders.Leader, session.State, out _) != null) return false;
            await SendAsync(new Game.FightJoinRequest(Orders.Leader, checked((int)fight.FightId)));
            return true;
        }

        // The waves of the ice cave (quest 609): each gives the ally it hits the state the next one
        // asks for, and only the last one hurts.
        internal const int FirstWave = 2471, LastWave = 2478;

        private bool CastsWaves(IEnumerable<MonsterTactics.Spell> spells)
            => Post != null && spells.Any(s => s.Id is >= FirstWave and <= LastWave);

        /// <summary>
        /// A link of the chain of waves: the furthest wave its states allow -- the first one only
        /// from whoever opens the round for his side -- cast at the ally who plays next, the last one
        /// at an enemy, from the nearest cell it can be cast from. Null when it has no wave to cast.
        /// </summary>
        internal static MonsterTactics.Action? PassTheWave(MonsterTactics.Board board, Fighter me,
            IReadOnlyList<Fighter> order, IEnumerable<MonsterTactics.Spell> spells, Func<MonsterTactics.Spell, bool> allowed)
        {
            var side = order.Where(f => f.IsAlive && f.TeamId == me.TeamId).ToList();
            int place = side.IndexOf(me);
            var wave = spells.Where(s => s.Id is >= FirstWave and <= LastWave && allowed(s)
                                         && (s.Id != FirstWave || place == 0))
                             .OrderByDescending(s => s.Id).FirstOrDefault();
            if (wave == null || place < 0) return null;

            var targets = wave.Id == LastWave
                ? board.Fighters.Where(f => f.IsAlive && f.TeamId != me.TeamId).ToList()
                : side.Skip(place + 1).Take(1).ToList();
            foreach (var path in MonsterTactics.Reachable(board, me).Values.OrderBy(p => p.Count))
            {
                int from = path[^1];
                foreach (var target in targets)
                {
                    int distance = MapGeometry.Distance(from, target.CellId);
                    if (distance < wave.MinRange || distance > wave.MaxRange
                        || !MonsterTactics.OnItsLines(wave, from, target.CellId)
                        || wave.NeedsLineOfSight && distance > 1 && !board.Sees(from, target.CellId)) continue;
                    return new MonsterTactics.Action(path, wave, target, target.CellId, 1);
                }
            }
            return null;
        }
    }
}
