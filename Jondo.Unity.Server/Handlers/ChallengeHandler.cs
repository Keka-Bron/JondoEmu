using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Fight challenges, placement phase: offering them and letting the player choose.
    ///
    /// ─── The script, measured over 305 captures ─────────────────────────────────────────────
    ///
    /// With the timeline of BOTH directions put together, which is what it took: the captures are
    /// read per connection, and without merging the two sides again by time it cannot be seen who
    /// answers whom and everything seems to arrive loose.
    ///
    ///   kxa   S→C  how many have to be chosen. It arrives TWICE, with the same number: once on
    ///              entering placement and again after the cells
    ///   kwo   C→S  panel setting               →  kwn  S→C  with the same value
    ///   kwr   C→S  open the selector (empty)   →  kwx  S→C  THE LIST, always two candidates
    ///   kwv   C→S  mark one
    ///   kwi   C→S  hover. No answer here; in the fight, ChallengeWatcher.ShowTargetAsync
    ///   kwj   C→S  validate                    →  kww  S→C  the challenge is LOCKED IN
    ///   kaq   C→S  ready                       →  kah, and there go the missing kww
    ///   kai   S→C  placement is over
    ///   kwu   S→C  the final list, next to the jyy
    ///
    /// ─── Two traps that took understanding the trace ────────────────────────────────────────
    ///
    /// The first: the FIRST <c>kwv</c> is not a click. It arrives on its own, between two and
    /// thirty milliseconds after the list, and always with the first candidate's id: it is the
    /// client marking one by itself. Nine times out of nine. If it were taken for the player's
    /// choice, the challenge would be locked in without anybody having touched it.
    ///
    /// The second: the two candidates are ALTERNATIVES, not a compatible pair. In the captures two
    /// challenges that the client's own table marks as incompatible were offered together.
    /// Incompatibility rules among the ones already LOCKED IN, not among those on the table.
    ///
    /// ─── What is not here ───────────────────────────────────────────────────────────────────
    ///
    /// Checking during the fight whether the challenge is met, and applying the percentage on
    /// winning. This is only placement: challenges are chosen, locked in and travel, but they do
    /// not watch anything yet. The result message is <c>kwl</c> and it is measured -- { f1: which,
    /// f2: met }, and without f2 it is failed --, but nobody sends it yet.
    /// </summary>
    public static class ChallengeHandler
    {
        /// <summary>How many are chosen in a normal fight. In a dungeon it is two.</summary>
        private const int NormalCount = 1;

        /// <summary>The shared die: several fights and sessions draw from it at once, and a plain
        /// Random used from two threads breaks for good and draws zeros.</summary>
        private static readonly Random _dado = Random.Shared;

        /// <summary>Set by the test API: the challenge every next offer leads with; zero for the draw.</summary>
        internal static volatile int TestNextChallenge;

        /// <summary>
        /// The group's level, which is what decides whether a challenge can be offered: the sum of the
        /// monsters' levels. That explains why none comes up against a poutch, which is what happens in
        /// the four poutch captures: not one kxa, not one kwx.
        /// </summary>
        internal static int GroupLevel(FightInstance fight)
        {
            int total = 0;
            foreach (var bicho in fight.Rojo) total += bicho.Level;
            return total;
        }

        /// <summary>Each side's fighters, summons left out: what the activation's «GN» counts.</summary>
        private static (int Players, int Monsters) Sides(FightInstance fight)
            => (fight.Azul.Count(f => !f.EsInvocado), fight.Rojo.Count(f => !f.EsInvocado));

        internal static bool GuardianInRoom(long map, IEnumerable<int> monsters)
            => AnomalyPlaces.ByRoom(map) is { Guardian: > 0 } room && monsters.Contains(room.Guardian);

        /// <summary>Are there challenges to offer in this fight?</summary>
        public static bool Any(FightInstance fight)
            => Challenges.Candidates(GroupLevel(fight), Sides(fight), NoneFixed, StartingMonsters(fight), AreaSkills(fight), AreaDistance(fight)).Count > 0;

        private static IReadOnlyCollection<int>? AreaSkills(FightInstance fight)
        {
            if (!fight.Rojo.Any(f => !f.EsInvocado && (ChallengeWatcher.IsKwapa(f.MonsterId)
                || f.MonsterId is >= 6383 and <= 6394 or 2483 or 2470 or 2564 or 2477 or 2374 or 2471 or 2469 or 2370))) return null;
            var known = new HashSet<int>();
            foreach (var ally in fight.Azul.Where(a => !a.EsInvocado && !a.IsMonster))
            {
                known.UnionWith(ally.SpellIds);
                known.UnionWith(ally.GrantedSpells.Select(item => item.Spell));
                if (ally.Id > 0) known.UnionWith(LearnedSpells.Of(ally.Id));
            }
            return known;
        }

        private static int? AreaDistance(FightInstance fight)
        {
            if (!fight.Rojo.Any(x => x.MonsterId is >= 6251 and <= 6255 or 2526 or 2303 or 2278 or 2597))
                return null;
            return (from ally in fight.Azul where !ally.EsInvocado
                    from foe in fight.Rojo where !foe.EsInvocado
                    select (int?)Jondo.Unity.World.Maps.MapGeometry.Distance(ally.CellId, foe.CellId)).Min();
        }

        private static int[] StartingMonsters(FightInstance fight)
            => fight.Rojo.Where(f => f.IsMonster && !f.EsInvocado && f.MonsterId > 0)
                         .Select(f => f.MonsterId).ToArray();

        private static readonly int[] NoneFixed = Array.Empty<int>();

        /// <summary>
        /// How many have to be chosen (kxa). The real server sends it TWICE with the same number,
        /// so this is called twice from placement.
        /// </summary>
        internal static async Task SendCountAsync(GameSession session, FightInstance fight,
                                                bool primeraVez = false)
        {
            if (!Any(fight)) return;

            // And one more where today's Almanax says «Se propondrá un reto extra» (type 5): against
            // these monsters, or in this subarea.
            int extra = Managers.Almanax.BonusPercent(Managers.Almanax.BonusType.ExtraChallenge,
                Managers.Almanax.ForFight(fight.RoleplayMapId, fight.Rojo.Where(m => m.IsMonster).Select(m => m.MonsterId),
                                          Array.Empty<int>(), DungeonManager.IsRoom(fight.RoleplayMapId)));
            fight.ChallengesToPick = NormalCount + Math.Min(1, extra);
            await session.SendAsync(new Game.ChallengeNumberEvent(fight.ChallengesToPick));
            if (primeraVez) await session.SendAsync(new Game.ChallengeModSelectedEvent(Game.ChallengeMod.Choice));
        }

        /// <summary>
        /// Sending the pair of candidates (kwx).
        ///
        /// The pair is DRAWN ONCE and kept. It used to be drawn again on every call, so if the player
        /// opened the selector with two challenges already on screen, they were swapped for two others
        /// in front of his eyes. The real server keeps the one that was not chosen.
        /// </summary>
        internal static async Task OpenAsync(GameSession session, FightInstance fight)
        {
            if (!fight.ChallengesPending) return;

            // If there is already a pair on the table, the same one is sent again.
            if (fight.ChallengesOffered.Count > 0)
            {
                await SendSlotsAsync(update => session.SendAsync(update), fight);
                await SendOfferAsync(session, fight);
                return;
            }

            var pair = Challenges.Pair(GroupLevel(fight), Sides(fight), FixedIds(fight), _dado, StartingMonsters(fight), AreaSkills(fight), AreaDistance(fight));
            // A test may ask for one challenge so a check does not wait on the draw (test API «challenge»).
            if (TestNextChallenge != 0 && Challenges.Get(TestNextChallenge) is { } wanted
                && Array.IndexOf(FixedIds(fight), wanted.Id) < 0)
                pair = new[] { wanted }.Concat(pair.Where(c => c.Id != wanted.Id)).Take(Math.Max(1, pair.Count)).ToList();
            if (pair.Count == 0) return;
            fight.ChallengeMarked = 0;
            fight.ChallengesOffered.AddRange(pair.Select(c => c.Id));
            fight.ChallengeOfferDeadlineMs = Environment.TickCount64 + FightProtocol.ChallengeTimer * 1000L;
            await SendSlotsAsync(update => FightHandler.SendChallengeUpdateAsync(fight, update), fight);
            await FightHandler.SendChallengeUpdateAsync(fight, Proposal(fight));
            Console.WriteLine($"[Challenges] {Names(pair)} offered in fight #{fight.FightId}.");
        }

        /// <summary>
        /// The challenge slots (kxa), sent again right before the first proposal. The client's fight hub
        /// empties its slot group («no_boss_bound») when the fight map finishes rendering, and a local
        /// server's placement burst can beat that render: the proposal then found no slots and the picker
        /// threw in UIChallengeChoiceDisplay.OnChallengeProposal, never showing. The count rebuilds the
        /// empty slots. Once a challenge is locked the render is long over, and repeating its kww would
        /// show it twice to whoever joined, so later proposals go as they are.
        /// </summary>
        private static Task SendSlotsAsync(Func<Game.GameEvent, Task> send, FightInstance fight)
            => fight.ChallengesFixed.Count == 0
                ? send(new Game.ChallengeNumberEvent(fight.ChallengesToPick))
                : Task.CompletedTask;

        private static Game.ChallengeProposalEvent Proposal(FightInstance fight)
            => new(Math.Max(0, fight.ChallengeOfferDeadlineMs - Environment.TickCount64 + 999) / 1000,
                fight.ChallengesOffered.Select(id => Information(id, Challenges.Get(id)!.Percent)).ToArray());

        private static async Task SendOfferAsync(GameSession session, FightInstance fight)
        {
            await session.SendAsync(Proposal(fight));
            if (Challenges.Get(fight.ChallengeMarked) is { } marked)
                await session.SendAsync(new Game.ChallengeSelectedEvent(Information(marked.Id, marked.Percent)));
        }

        /// <summary>
        /// Relay the opener's highlight without locking it in. The observer UI selects the
        /// matching icon; the final add is a separate event on validation.
        /// </summary>
        internal static Task MarkAsync(FightInstance fight, int id)
        {
            if (id == 0 || !fight.ChallengesOffered.Contains(id) || fight.ChallengeMarked == id) return Task.CompletedTask;
            fight.ChallengeMarked = id;
            return FightHandler.SendChallengeUpdateAsync(fight, new Game.ChallengeSelectedEvent(Information(id, Challenges.Get(id)!.Percent)));
        }

        /// <summary>
        /// The player validates (kwj): the challenge is locked in and he is answered with the kww. If
        /// there are still challenges to choose, another list follows with the next pair, which is
        /// exactly what the real server does in a dungeon.
        /// </summary>
        internal static async Task ValidateAsync(GameSession session, FightInstance fight, int id)
        {
            if (id == 0) id = fight.ChallengeMarked;
            if (id == 0 || !fight.ChallengesOffered.Contains(id)) return;

            await FixAsync(fight, id);

            if (fight.ChallengesPending) await OpenAsync(session, fight);
        }

        /// <summary>
        /// The panel setting (kwo) belongs to this participant only. Acknowledge it with kwn.
        ///
        /// The list of candidates does NOT follow it. The client asks for the list itself (kwr) when
        /// the player presses READY in placement with challenges still to choose
        /// (EndTurnWidgetUI.OnReadyOrSkipClicked), and the real server answers that kwr within
        /// milliseconds. Sending the list right after the kwo opened the selector on arrival, and while
        /// a proposal is open the client greys out the lock, the spectator eye and the party lock: the
        /// leader could never close the fight in placement.
        /// </summary>
        internal static Task SettingsAsync(GameSession session, Game.ChallengeBonusChoiceRequest request)
        {
            if (request.ChallengeBonus is Game.ChallengeBonus.Experience or Game.ChallengeBonus.Drop)
                session.State.ChallengeReward = request.ChallengeBonus;
            return session.SendAsync(new Game.ChallengeBonusChoiceSelectedEvent(session.State.ChallengeReward));
        }

        internal static (int Experience, int Drop) BonusFor(SessionState state, int percent)
            => state.ChallengeReward == Game.ChallengeBonus.Drop ? (0, percent) : (percent, 0);

        /// <summary>
        /// The player has pressed ready and there are challenges left unchosen: the server fills them
        /// in by itself. It is measured in the anomaly, where the player chose one of the two and the
        /// server sent the missing one without ever having offered it.
        ///
        /// It goes BEFORE the kai, which is the cut between placement and the fight.
        /// </summary>
        internal static async Task FillMissingAsync(FightInstance fight)
        {
            // Whatever was marked without being validated counts: the player chose it, he just did not
            // get to press the button before declaring himself ready.
            if (fight.ChallengeMarked != 0 && fight.ChallengesPending)
            {
                await FixAsync(fight, fight.ChallengeMarked);
            }

            while (fight.ChallengesPending)
            {
                var pareja = Challenges.Pair(GroupLevel(fight), Sides(fight), FixedIds(fight), _dado, StartingMonsters(fight), AreaSkills(fight), AreaDistance(fight));
                if (pareja.Count == 0) break;
                await FixAsync(fight, pareja[0].Id);
            }
        }

        /// <summary>
        /// And after them, the ones the CONTENT imposes, which are something else.
        ///
        /// In a dungeon or an anomaly it is not only the two normal challenges: one to three
        /// challenges of that place come on top, the ones with an achievement behind them. They are
        /// neither proposed nor chosen -- the player does not see them in the selector -- and they arrive
        /// with the bonus at ZERO.
        ///
        /// It is measured in the anomaly: after the two normal ones three more kww arrived, 772, 773
        /// and 774, which had never been offered, all three without a percentage, and all three
        /// requiring monster 5781, which was that anomaly's.
        ///
        /// Since they carry an achievement, they are done once: a character who has already completed
        /// them does not get them again. And only the ones the watcher can judge and that fit the party
        /// there is -- no "Dúo" for three -- are imposed: <see cref="Challenges.Imposed"/> decides.
        ///
        /// The 3.8 dungeons' challenges name the room instead of a monster ("Gm=id,&lt;map&gt;&amp;Gm=d"):
        /// those come on the map named -- the normal mode's boss room; the adventure mode's is
        /// another map and gets none --, read against the fight's roleplay map like the rest.
        /// </summary>
        internal static async Task ImposeAsync(GameSession session, FightInstance fight)
        {
            // Only in the boss room. These are the challenges with an achievement behind them, the reward
            // for having done the whole dungeon, and they came out in every room because the only thing
            // looked at was whether the fight had monsters with a challenge. Coming out in the fourth of
            // five also misleads: the player reads them as «this is the last one» and stops advancing.
            //
            // An anomaly guardian's own room also qualifies for monster challenges.
            // Keep Dungeon false so a guardian cannot unlock dungeon-only objectives.
            //
            // The fight's ROLEPLAY map is asked about, not the session's: on entering a fight the
            // session moves to the arena's map, which is no dungeon's room, and with that one the
            // answer was always no. Not one imposed challenge came out since.
            long map = fight.RoleplayMapId;
            bool boss = DungeonHandler.IsBossRoom(map) ||
                GuardianInRoom(map, fight.Rojo.Where(f => f.IsMonster && !f.EsInvocado).Select(f => f.MonsterId));
            var place = new Challenges.Place(map, DungeonManager.IsRoom(map), boss);
            if (!place.BossRoom && !Challenges.NamesTheMap(map)) return;

            var bichos = new List<int>();
            foreach (var uno in fight.Rojo)
            {
                if (uno.IsMonster && uno.MonsterId != 0) bichos.Add(uno.MonsterId);
            }
            if (bichos.Count == 0) return;

            var (players, monsterCount) = Sides(fight);

            var cumplidos = DatabaseManager.LoadChallengesDone(session.CharacterId);
            var puestos = Challenges.Imposed(bichos, place, cumplidos, players, monsterCount);
            if (puestos.Count == 0) return;

            var alreadyFixed = FixedIds(fight);
            foreach (var reto in puestos)
            {
                // One fight, one list: the party's second player is sent the same challenge, but
                // it is not written down twice.
                if (Array.IndexOf(alreadyFixed, reto.Id) < 0) fight.ChallengesFixed.Add((reto.Id, 0));
                await session.SendAsync(new Game.ChallengeAddEvent(Information(reto.Id, 0)));
            }

            Console.WriteLine($"[Challenges] The place imposes {puestos.Count} more challenge(s) in " +
                              $"fight #{fight.FightId}.");
        }

        /// <summary>The final list (kwu). It goes between the kai and the jyy.</summary>
        internal static async Task SendFinalListAsync(GameSession session, FightInstance fight)
        {
            if (fight.ChallengesFixed.Count == 0) return;

            await session.SendAsync(new Game.ChallengeListEvent(fight.ChallengesFixed.Select(c => Information(c.Id, c.Percent)).ToArray()));

            Console.WriteLine($"[Challenges] Fight #{fight.FightId} is fought with " +
                              $"{Fixed(fight)}.");
        }

        // ─── Pieces ─────────────────────────────────────────────────────────────

        private static Game.ChallengeInformation Information(int id, int percent)
            => new(percent, id, [], percent, Game.ChallengeState.InProgress);

        internal static async Task SendPlacementChoicesAsync(GameSession session, FightInstance fight)
        {
            foreach (var (id, percent) in fight.ChallengesFixed)
                await session.SendAsync(new Game.ChallengeAddEvent(Information(id, percent)));
            if (fight.ChallengesOffered.Count > 0) await SendOfferAsync(session, fight);
        }

        private static async Task FixAsync(FightInstance fight, int id)
        {
            var reto = Challenges.Get(id);
            if (reto == null) return;

            fight.ChallengesFixed.Add((id, reto.Percent));
            fight.ChallengesOffered.Clear();
            fight.ChallengeMarked = 0;

            await FightHandler.SendChallengeUpdateAsync(fight, new Game.ChallengeAddEvent(Information(id, reto.Percent)));
        }

        private static int[] FixedIds(FightInstance fight)
        {
            var ids = new int[fight.ChallengesFixed.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = fight.ChallengesFixed[i].Id;
            return ids;
        }

        // Each challenge is logged with its id: a name says too little. Client 3.8's dungeon rows
        // reuse the generic names -- the Arena's 2145 is «Estatua» like the generic 2, its 2144
        // «Primero» like the generic 3 --, and a generic one offered in another dungeon was taken
        // for the Arena's, which only its own room imposes.
        internal static string Named(int id, int percent)
            => $"«{Challenges.Get(id)?.Name ?? "?"}» ({id}) at {percent} %";

        private static string Names(IReadOnlyList<Challenges.Challenge> retos)
            => string.Join(" or ", retos.Select(reto => Named(reto.Id, reto.Percent)));

        private static string Fixed(FightInstance fight)
            => string.Join(" and ", fight.ChallengesFixed.Select(c => Named(c.Id, c.Percent)));

    }
}
