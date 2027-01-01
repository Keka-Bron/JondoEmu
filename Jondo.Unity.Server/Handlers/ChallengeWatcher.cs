using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// Watching the challenges during the fight and saying whether they are met or broken.
    ///
    /// ─── How it is announced ────────────────────────────────────────────────────────────────
    ///
    /// With a single message, the <c>kwl { f1: which, f2: met }</c>, and with a timing rule that is
    /// measured: a FAILURE is sent the instant it happens, in the middle of the fight, and a
    /// SUCCESS at the end, less than eleven frames from the <c>jyg</c>. In a defeat all the
    /// failures arrive one after the other just before the end.
    ///
    /// There is no «still alive» heartbeat: the client considers the challenge alive from the end
    /// of placement until its kwl arrives. That is why it always has to be sent, even to say no:
    /// otherwise the challenge keeps spinning on the player's screen forever.
    ///
    /// ─── Where each rule comes from ─────────────────────────────────────────────────────────
    ///
    /// From the challenge's DESCRIPTION, which the client carries translated and says in plain
    /// words what has to be done. The other field, <c>completionCriterion</c>, is a short language
    /// with no glossary -- «TD&lt;2,hc0,e1» -- that can only be guessed at, so the description is
    /// used and the criterion is kept alongside as a check.
    ///
    /// ─── What is NOT watched here ───────────────────────────────────────────────────────────
    ///
    /// Of the 43 general challenges, the four whose activation is <c>BV=0</c> -- «Dúo», «Trío»,
    /// «Cuarteto» and «Crono» of the general list, a breach's -- which a classic server never
    /// offers. «Asesino a sueldo» (35) is watched: its target goes through the <c>kwm</c> and a new
    /// one is pointed out as each falls.
    /// </summary>
    public static partial class ChallengeWatcher
    {
        // The ones this watcher knows how to follow. The rest are not offered.
        public const int Primero = 3;
        public const int Ultimo = 4;
        public const int LosPequenosAntes = 30;
        public const int Imprevisible = 34;
        public const int AsesinoASueldo = 35;
        public const int Duelo = 45;
        public const int SinCorazon = 962;
        public const int AsesinoAOjo = 967;
        public const int Conquistador = 973;
        public const int Dum = 974;
        public const int Zombi = 1;
        public const int Estatua = 2;
        public const int Ahorrador = 5;
        public const int Versatil = 6;
        public const int Nomada = 8;
        public const int Barbaro = 9;
        public const int Cruel = 10;
        public const int Intocable = 17;
        public const int Contamination = 47;

        // SW<3,0 counts each wounded ally's own turns, never the global round.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FightInstance, Dictionary<long, int>> Contaminated = new();
        public const int Elemental = 20;
        public const int Ordenado = 25;
        public const int Focalizacion = 31;
        public const int Elitista = 32;
        public const int Superviviente = 33;
        public const int Audaz = 36;
        public const int Pegajoso = 37;
        public const int Blitzkrieg = 38;
        public const int Anacoreta = 39;
        public const int Prudente = 40;
        public const int Reparto = 44;
        public const int MismoLinaje = 964;
        public const int Diagonal = 965;
        public const int SiNoSeVe = 968;
        public const int LineaDeMira = 969;
        public const int MerecidoPin = 970;
        public const int EntreLasSombras = 971;
        public const int ManosLimpias = 19;
        public const int DosPorUno = 42;
        public const int CadaUnoConSuMonstruo = 46;
        public const int Espejo = 966;

        private const int Kardorim = 4051;
        private const int Chadarib = 4052;
        private const int RoyalCarrot = 3458;
        private const int AshiMagari = 2976;
        private const int Scythetic = 5979;
        private const int Boncherub = 6793;
        private const int Brakdevil = 6794;

        /// <summary>
        /// The ones that can be watched, and the percentage they are given IF theirs has never come
        /// over the wire.
        ///
        /// That number is not measured and cannot be: the client's table carries no bonus, the server
        /// sets it. But it has not been picked at random either. Half of these challenges are the TWIN
        /// of one that is measured -- «decreasing order» against «increasing order», «never next to an
        /// ally» against «always next to one» -- and those are given what their twin is worth, which is
        /// the closest thing to a measurement there is. The rest get the floor of what was observed,
        /// which is 50: never asking for too much, so a challenge that turns out easier than it looks
        /// gives nothing away.
        ///
        /// Zero means «this one comes measured, do not set anything».
        /// </summary>
        public static readonly Dictionary<int, int> Watched = new Dictionary<int, int>
        {
            // Measured: the percentage comes from the wire.
            [Zombi] = 0, [Estatua] = 0, [Versatil] = 0, [Barbaro] = 0, [Cruel] = 0,
            [Intocable] = 0, [Focalizacion] = 0, [Elitista] = 0, [Audaz] = 0, [Pegajoso] = 0,
            [Prudente] = 0, [MismoLinaje] = 0, [LineaDeMira] = 0, [MerecidoPin] = 0,
            [EntreLasSombras] = 0,

            // Twins of a measured one: what their twin is worth.
            [Ordenado] = 60,        // the reverse of Cruel (10), which is at 60
            [Anacoreta] = 75,       // the reverse of Sticky (37), which is at 75
            [SiNoSeVe] = 85,        // the reverse of In Line of Sight (969), which is at 85
            [Diagonal] = 65,        // Same Lineage (964) but diagonal, which is at 65
            [Ahorrador] = 90,       // Versatile (6) stretched to the whole fight, which is at 90
            [Nomada] = 80,          // Zombie (1) reversed, spending them all; Zombie is at 80

            // No twin: the floor of what was measured.
            [Contamination] = 50, [Superviviente] = 50, [Reparto] = 50, [Elemental] = 50, [Blitzkrieg] = 50,

            // The ones that need the server to POINT OUT an enemy. Hitman carries its measured
            // percentage; the others go to the floor.
            [AsesinoASueldo] = 0,
            [Primero] = 50, [Ultimo] = 50, [Imprevisible] = 50, [AsesinoAOjo] = 50,
            [LosPequenosAntes] = 50, [Duelo] = 50, [Conquistador] = 50, [Dum] = 50,
            [SinCorazon] = 50,

            // Who strikes, who finishes off and from where: the floor too.
            [ManosLimpias] = 50, [DosPorUno] = 50, [CadaUnoConSuMonstruo] = 50, [Espejo] = 50,
        };

        /// <summary>
        /// The ones that need an enemy pointed out, and when it is pointed out again.
        ///
        ///   at the start      First, Last, Elitist and Hitman: one for the whole fight, and Hitman
        ///                     also points out another every time its own falls
        ///   every round       Unpredictable: a new one at the start of each global turn, and
        ///                     another as soon as its own falls
        ///   every turn        Assassin's Eye: the nearest to whoever is about to play, and again
        ///                     when its own falls
        ///   every kill        Cruel and Maniac: every enemy that may fall next, the lowest (Cruel)
        ///                     or the highest (Maniac) level still standing
        /// </summary>
        private static readonly int[] SenalanAlEmpezar = { Primero, Ultimo, Elitista, AsesinoASueldo };

        // ─── The notices the fight sends it ─────────────────────────────────────

        /// <summary>
        /// The fight starts: the targets that are needed are pointed out.
        ///
        /// It goes after the jyy, which is where the three kwm of the captures come out. The enemy is
        /// picked at random among those present, which is the only reasonable thing: which one the real
        /// server chooses cannot be known from three samples.
        /// </summary>
        public static async Task FightStartedAsync(GameSession session, FightInstance fight)
        {
            if (fight.ChallengesFixed.Count == 0) return;

            // Where each ally starts from, for "Salida de ring". Once a fight, not once a player.
            var notes = Notes(fight);
            lock (notes)
            {
                if (notes.StartCells.Count == 0)
                {
                    foreach (var ally in fight.Azul) notes.StartCells[ally.Id] = ally.CellId;
                }
                if (RuleInPlay(fight, Challenges.BossRule.EachAllyEntersChocomatosis))
                    notes.AlliesWithoutChocomatosis ??= fight.Azul
                        .Where(ally => !ally.EsInvocado && !ally.IsMonster)
                        .Select(ally => ally.Id)
                        .ToHashSet();
            }

            if (LateSpecialInPlay(fight, 1027))
            {
                if (!fight.ChallengeTargets.ContainsKey(1027))
                    await MarkNextDollAsync(fight);
                else
                    await session.SendAsync(TargetEvent(1027, 0, TargetsOf(fight, 1027)));
            }

            foreach (int reto in SenalanAlEmpezar.Append(Imprevisible))
            {
                if (!Vivo(fight, reto)) continue;
                // Each client gets its own burst, but all play against the same target.
                var target = fight.ChallengeTargets.TryGetValue(reto, out long id) ? fight.Buscar(id) : UnEnemigoVivo(fight);
                if (target == null) continue;
                fight.ChallengeTargets[reto] = target.Id;
                int percent = fight.ChallengesFixed.First(challenge => challenge.Id == reto).Percent;
                await session.SendAsync(TargetEvent(reto, percent, [target]));
            }

            // Cruel and Maniac: the ones that may fall first.
            foreach (var (reto, percent) in LevelOrderInPlay(fight))
            {
                var targets = LevelOrderTargets(fight, Challenges.KindOf(reto) == Cruel);
                if (targets.Count > 0) await session.SendAsync(TargetEvent(reto, percent, targets));
            }
        }

        /// <summary>
        /// The icon hovered in the fight (kwi): the kwm goes again, which is what puts the orange arrow
        /// back over the target, where it stands now. Not for a settled challenge: the kwm says «in progress».
        /// Focus points at the first one hit, kept apart in ChallengeFocus; Cruel and Maniac at every
        /// enemy that may fall next, worked out as they stand now.
        /// </summary>
        public static Task ShowTargetAsync(GameSession session, FightInstance fight, int reto)
        {
            if (fight.State != FightState.Ongoing || fight.ChallengesBroken.Contains(reto)) return Task.CompletedTask;
            var targets = TargetsOf(fight, reto);
            return targets.Count > 0
                ? session.SendAsync(TargetEvent(reto, fight.ChallengesFixed.FirstOrDefault(c => c.Id == reto).Percent, targets))
                : Task.CompletedTask;
        }

        /// <summary>Whom that challenge points at right now: nobody, one enemy, or several.</summary>
        private static IReadOnlyList<Fighter> TargetsOf(FightInstance fight, int reto)
        {
            int kind = Challenges.KindOf(reto);
            if (kind is Cruel or Ordenado) return LevelOrderTargets(fight, kind == Cruel);
            long id = reto == Focalizacion ? fight.ChallengeFocus : fight.ChallengeTargets.GetValueOrDefault(reto);
            return fight.Buscar(id) is { IsAlive: true } target ? [target] : [];
        }

        /// <summary>The kwm that puts the mark on each of <paramref name="targets"/>, on the cell he stands on.</summary>
        private static Game.ChallengeTargetsEvent TargetEvent(int reto, int percent, IEnumerable<Fighter> targets)
            => new(new(percent, reto, targets.Select(target => new Game.ChallengeTarget(target.CellId, target.Id, [])).ToArray(),
                       percent, Game.ChallengeState.InProgress));

        /// <summary>
        /// Cruel (10, «Enemies must be finished off in increasing order by level») and Maniac (25,
        /// «... in decreasing order by level»): the enemies that may fall next, every one standing at
        /// the lowest level (Cruel) or the highest (Maniac). Equal levels go in either order, so all of
        /// them are pointed out. Summons count on neither side, as in a boss's kill order.
        /// </summary>
        internal static IReadOnlyList<Fighter> LevelOrderTargets(FightInstance fight, bool increasing)
        {
            var standing = fight.Rojo.Where(enemy => enemy.IsAlive && !enemy.EsInvocado).ToList();
            if (standing.Count == 0) return standing;
            int level = increasing ? standing.Min(enemy => enemy.Level) : standing.Max(enemy => enemy.Level);
            return standing.Where(enemy => enemy.Level == level).ToList();
        }

        /// <summary>The Cruel and Maniac of this fight still standing, a boss's twin of them included.</summary>
        private static List<(int Id, int Percent)> LevelOrderInPlay(FightInstance fight)
            => fight.ChallengesFixed
                .Where(c => Challenges.KindOf(c.Id) is Cruel or Ordenado && !fight.ChallengesBroken.Contains(c.Id))
                .ToList();

        /// <summary>Cruel and Maniac point out again whom may fall next: after a death, or a new wave.</summary>
        private static async Task SendLevelOrderTargetsAsync(FightInstance fight)
        {
            foreach (var (reto, percent) in LevelOrderInPlay(fight))
            {
                var targets = LevelOrderTargets(fight, Challenges.KindOf(reto) == Cruel);
                if (targets.Count > 0) await FightHandler.SendChallengeUpdateAsync(fight, TargetEvent(reto, percent, targets));
            }
        }

        /// <summary>Somebody's turn starts: where he starts from is noted, and his walk counted from here.</summary>
        public static void TurnStarted(FightInstance fight, Fighter quien)
        {
            fight.TurnStartCell = quien.CellId;
            fight.TurnUsedMp = 0;
            fight.TurnTackles = 0;
            fight.KillCells.Clear();
            Notes(fight).TurnKills = 0;
            Notes(fight).MaxiluboHits?.Clear();

            // "Hay gente por aquí" lets one choose: begin OR end the turn in line with an enemy.
            if (quien.TeamId == 0 && fight.ChallengesFixed.Count > 0)
            {
                Notes(fight).BeganInLineWithEnemy = InLine(fight.Rojo, quien, diagonal: false);
            }
        }

        /// <summary>
        /// A new round starts: Unpredictable points out another. It is literally what its description
        /// says, «the enemy indicated at the start of each global turn».
        /// </summary>
        public static async Task RoundStartedAsync(FightInstance fight)
        {
            await EarlySpecialRoundStartedAsync(fight, fight.RoundNumber - 1);

            // Possession summons its own reinforcements, outside the dimension wave queue.
            // First on round 4 (up to four players) or 3 (five or more), then every three.
            const Challenges.BossRule externam = Challenges.BossRule.DefeatIlyzaelleBeforeThirdReinforcement;
            if (RuleInPlay(fight, externam) &&
                fight.RoundNumber >= (fight.CombatSlotsIn(FightInstance.Azules) <= 4 ? 10 : 9) &&
                fight.Todos.Any(f => f.MonsterId == 4967 && f.IsAlive && !f.EsInvocado))
                await BreakRuleAsync(fight, externam, "Ilyzaelle survived to her third reinforcement");

            // A boss's "Dúo", "Trío" and "Crono": win in FEWER than N turns. Once round N begins
            // it can no longer be done, and it is said then, which is when it happens.
            foreach (var (id, _) in fight.ChallengesFixed.ToArray())
            {
                if (fight.ChallengesBroken.Contains(id)) continue;
                int limit = Challenges.Get(id)?.TurnLimit ?? 0;
                if (limit > 0 && fight.RoundNumber >= limit)
                {
                    await BreakOneAsync(fight, id,
                                        $"round {fight.RoundNumber} starts and the win had to come before round {limit}");
                }
            }

            if (Vivo(fight, Imprevisible))
                await SenalarAsync(fight, Imprevisible, UnEnemigoVivo(fight));
        }

        public static async Task WaveArrivedAsync(FightInstance fight, int wave)
        {
            // The initial group is wave zero. Check on actual arrival, including early
            // clears. Vibzilance (31078) applies 56, removed by 31081 grade 2.
            const Challenges.BossRule bombzerman = Challenges.BossRule.VulnerableAtSecondWave;
            if (wave == 1 && RuleInPlay(fight, bombzerman) &&
                fight.Rojo.Any(f => f.MonsterId == 8052 && f.IsAlive && !f.EsInvocado && f.Buffs.TieneEstado(56)))
                await BreakRuleAsync(fight, bombzerman, "the second wave arrived while the boss was invulnerable");

            // A new wave can bring a lower or a higher level: Cruel and Maniac point again.
            await SendLevelOrderTargetsAsync(fight);
            if (WithRule(fight, Challenges.BossRule.ClearWaveBeforeNextArrival).Count == 0) return;
            if (fight.Rojo.Any(enemy => enemy.IsAlive && !enemy.EsInvocado && enemy.Wave < wave))
                await BreakRuleAsync(fight, Challenges.BossRule.ClearWaveBeforeNextArrival,
                                     "a new wave arrives before the previous one is defeated");
        }

        /// <summary>
        /// An ally is about to play: Assassin's Eye points out the enemy nearest to him, which is what
        /// its description asks for, «the closest to him at the start of each turn».
        /// </summary>
        public static async Task AllyTurnStartedAsync(FightInstance fight,
                                                      Fighter quien)
        {
            if (quien.TeamId != 0 || !Alguno(fight)) return;
            if (quien.IsAlive && !quien.EsInvocado && Vivo(fight, Contamination)
                && Contaminated.TryGetValue(fight, out var wounded)
                && wounded.TryGetValue(quien.Id, out int elapsed))
            {
                wounded[quien.Id] = elapsed + 1;
                if (elapsed + 1 >= 3)
                    await BreakAsync(fight, Contamination, $"{quien.Name} reached the third turn after being hit", quien.Name);
            }

            await AreaAllyStartAsync(fight, quien);

            // Rakoopeur's weakness rows 215..219 (spell 23632). Stacks of
            // the same element count once. Character equipment is irrelevant.
            if (RuleInPlay(fight, Challenges.BossRule.AtMostTwoWeaknesses) &&
                quien.Buffs.Puestos.Where(b => b.EffectId is >= 215 and <= 219 &&
                                                b.Cuanto < 0 && b.Vivo(fight.RoundNumber))
                                  .Select(b => b.EffectId).Distinct().Skip(2).Any())
                await BreakRuleAsync(fight, Challenges.BossRule.AtMostTwoWeaknesses,
                                     $"{quien.Name} starts with three different weaknesses");

            MidSpecialAllyTurnStarted(fight, quien);

            if (!FirstTurnOf(fight, quien))
            {
                foreach (int id in WithRule(fight, Challenges.BossRule.StartAdjacentToBossFromRound2AndKillBossLast))
                {
                    if (!fight.Rojo.Any(enemy => enemy.IsAlive && Challenges.Get(id)!.Monsters.Contains(enemy.MonsterId)
                        && MapGeometry.Distance(quien.CellId, enemy.CellId) == 1))
                        await BreakOneAsync(fight, id, $"{quien.Name} starts away from the boss");
                }
            }

            if (!Vivo(fight, AsesinoAOjo)) return;

            await SenalarAsync(fight, AsesinoAOjo, MasCercano(fight, quien));
        }

        /// <summary>
        /// Somebody's turn ends. The position challenges, which are half of them, are judged here.
        /// </summary>
        public static async Task TurnEndedAsync(FightInstance fight, Fighter quien)
        {
            if (!Alguno(fight)) return;
            if (quien.TeamId != 0)
            {
                if (quien.MonsterId == 5990 && quien.IsAlive && !quien.Buffs.TieneEstado(1559)
                    && Notes(fight).CollectionRound != fight.RoundNumber)
                    await BreakRuleAsync(fight, Challenges.BossRule.MiseryFirstAndCollect,
                                         "Misery finished her turn without Collection");
                await EarlySpecialTurnEndedAsync(fight, quien);
                LateSpecialEnemyTurnEnded(fight, quien);
                if (quien.MonsterId == 7210 && quien.IsAlive && LateSpecialInPlay(fight, 1098))
                    await MarkAllyAsync(fight, 1098);
                MidSpecialEnemyTurnEnded(fight, quien);
                if (quien.MonsterId is 6387 or 6463 && quien.IsAlive && LateSpecialInPlay(fight, 515)
                    && !quien.Buffs.TieneEstado(2086))
                    await BreakOneAsync(fight, 515, "Kabushido did not use Shishi Sonson");
                // «Kardorim must never finish his turn adjacent to a fighter» (1121929) counts, in
                // the official game, the players only: ending beside a player breaks it, ending
                // beside one of his own Kardoribs does not (screenshots of the official game).
                if (quien.MonsterId == Kardorim && quien.IsAlive && Adyacente(fight, quien, 0))
                {
                    await BreakRuleAsync(fight, Challenges.BossRule.KardorimSpecial,
                                         $"{quien.Name} ends next to a player");
                }
                return;
            }
            
            // Summons do not fail challenges
            if (quien.EsInvocado) return;

            await AreaAllyEndAsync(fight, quien);

            if (LateSpecialInPlay(fight, 1046) && !LateState(fight).MinaComplete &&
                LateState(fight).RequiredElement.ContainsKey(quien.Id))
                await BreakRuleAsync(fight, Challenges.BossRule.HellMinaElement,
                                     $"{quien.Name} missed Hell Mina's required element");

            // Zombi: exactly one MP used a turn ("TM=1"), whatever he has left or was given.
            if (Vivo(fight, Zombi) && fight.TurnUsedMp != 1)
            {
                await BreakAsync(fight, Zombi,
                                 $"{quien.Name} has used {fight.TurnUsedMp} MP");
            }

            // Statue: end where you started.
            if (Vivo(fight, Estatua) && quien.CellId != fight.TurnStartCell)
            {
                await BreakAsync(fight, Estatua, $"{quien.Name} has moved");
            }

            // Nomad: the reverse of Zombie, ALL of them have to be used ("TM=m&TT=0") -- what he was
            // given too -- and none lost to a tackle: «La huida parcial hace que el reto fracase».
            if (Vivo(fight, Nomada) && (quien.CurrentMP > 0 || fight.TurnTackles > 0))
            {
                await BreakAsync(fight, Nomada,
                                 $"{quien.Name} has {quien.CurrentMP} MP to spare and was tackled {fight.TurnTackles} time(s)");
            }

            bool pegadoAEnemigo = Adyacente(fight, quien, 1);
            bool pegadoAAliado = Adyacente(fight, quien, 0);

            if (Vivo(fight, Audaz) && !pegadoAEnemigo)
                await BreakAsync(fight, Audaz, $"{quien.Name} ends far from every enemy");

            if (Vivo(fight, Prudente) && pegadoAEnemigo)
                await BreakAsync(fight, Prudente, $"{quien.Name} ends up next to an enemy");

            if (Vivo(fight, Pegajoso) && !pegadoAAliado)
                await BreakAsync(fight, Pegajoso, $"{quien.Name} ends without any ally alongside");

            if (Vivo(fight, Anacoreta) && pegadoAAliado)
                await BreakAsync(fight, Anacoreta, $"{quien.Name} ends up next to an ally");

            if (Vivo(fight, MismoLinaje) && !AlineadoConUnAliado(fight, quien, diagonal: false))
                await BreakAsync(fight, MismoLinaje, $"{quien.Name} ends without lining up with anybody");

            if (Vivo(fight, Diagonal) && !AlineadoConUnAliado(fight, quien, diagonal: true))
                await BreakAsync(fight, Diagonal, $"{quien.Name} ends without any ally on a diagonal");

            if (Vivo(fight, EntreLasSombras) && !JuntoAObstaculo(fight, quien.CellId))
                await BreakAsync(fight, EntreLasSombras, $"{quien.Name} ends in the open");

            // Two for one: whoever finishes one off in his turn finishes «un (y solo un) segundo».
            int kills = Notes(fight).TurnKills;
            if (Vivo(fight, DosPorUno) && (kills == 1 || kills > 2))
                await BreakAsync(fight, DosPorUno, $"{quien.Name} finishes off {kills} in his turn");

            if (Vivo(fight, LineaDeMira) && !LoVeAlgunEnemigo(fight, quien))
                await BreakAsync(fight, LineaDeMira, $"no enemy can see {quien.Name}");

            // «en línea de visión con un enemigo visible»: an invisible one does not count here.
            if (Vivo(fight, SiNoSeVe) && LoVeAlgunEnemigo(fight, quien, onlyVisible: true))
                await BreakAsync(fight, SiNoSeVe, $"an enemy can see {quien.Name}");

            // Conqueror: if you finished somebody off this turn, you end on his cell.
            if (Vivo(fight, Conquistador) && fight.KillCells.Count > 0
                && !fight.KillCells.Contains(quien.CellId))
            {
                await BreakAsync(fight, Conquistador,
                                 $"{quien.Name} finished one off but does not end on the dead one's cell");
            }

            await BossPositionAsync(fight, quien);
        }

        /// <summary>
        /// The boss challenges that look at where the turn ends and only say so in their
        /// description. Cousins of the ones above: in line or diagonal, near or far, but with
        /// respect to the enemies or with a number of cells of their own.
        /// </summary>
        private static async Task BossPositionAsync(FightInstance fight, Fighter quien)
        {
            if (!AnyRule(fight)) return;

            bool inLineWithEnemy = InLine(fight.Rojo, quien, diagonal: false);
            bool diagonalToEnemy = InLine(fight.Rojo, quien, diagonal: true);
            bool inLineWithAlly = InLine(fight.Azul, quien, diagonal: false);
            bool diagonalToAlly = InLine(fight.Azul, quien, diagonal: true);
            int toEnemy = Nearest(fight.Rojo, quien);
            int toAlly = Nearest(fight.Azul, quien);
            var notes = Notes(fight);

            async Task BreakIf(bool broken, Challenges.BossRule rule, string why)
            {
                if (broken) await BreakRuleAsync(fight, rule, $"{quien.Name} {why}");
            }

            await BreakIf(!inLineWithEnemy, Challenges.BossRule.EndInLineWithEnemy, "ends without lining up with any enemy");
            await BreakIf(!diagonalToEnemy, Challenges.BossRule.EndDiagonalToEnemy, "ends without any enemy on a diagonal");
            await BreakIf(inLineWithEnemy, Challenges.BossRule.NeverInLineWithEnemy, "ends in line with an enemy");
            await BreakIf(inLineWithEnemy || diagonalToEnemy, Challenges.BossRule.NeverLineOrDiagonalEnemy,
                          "ends in line or on a diagonal with an enemy");
            await BreakIf(inLineWithAlly, Challenges.BossRule.NeverInLineWithAlly, "ends in line with an ally");
            await BreakIf(inLineWithEnemy || inLineWithAlly, Challenges.BossRule.NeverLineEnemyOrAlly,
                          "ends in line with somebody");
            await BreakIf(diagonalToEnemy || diagonalToAlly, Challenges.BossRule.NeverDiagonalEnemyOrAlly,
                          "ends on a diagonal with somebody");
            await BreakIf(toEnemy > 5, Challenges.BossRule.EndNearEnemy5, "ends more than 5 cells from every enemy");
            await BreakIf(toAlly <= 3, Challenges.BossRule.EndFarFromAllies3, "ends 3 cells or fewer from an ally");
            if (LateSpecialInPlay(fight, 1079) && notes.StartCells.TryGetValue(quien.Id, out int original))
                await CheckDieFaceAsync(fight, original, quien.CellId);
            await BreakIf(toAlly <= 4, Challenges.BossRule.EndFarFromAllies4, "ends 4 cells or fewer from an ally");
            await BreakIf(!notes.BeganInLineWithEnemy && !inLineWithEnemy, Challenges.BossRule.BeginOrEndInLineWithEnemy,
                          "neither starts nor ends in line with an enemy");

            // One who was not there at the start -- a summon -- has no start cell to keep.
            await BreakIf(notes.StartCells.TryGetValue(quien.Id, out int start) && quien.CellId != start,
                          Challenges.BossRule.EndOnStartCell, "does not end on its starting cell");
        }

        /// <summary>Is he one of the lowest-level allies? Several can be tied.</summary>
        private static bool EsDeLosMasBajos(FightInstance fight, Fighter quien)
        {
            int menor = int.MaxValue;
            foreach (var uno in fight.Azul) if (uno.IsAlive && uno.Level < menor) menor = uno.Level;
            return quien.Level <= menor;
        }

        /// <summary>
        /// An ENEMY's turn starts. It is only needed for Blitzkrieg: whoever you hit, you finish off
        /// before his turn comes.
        /// </summary>
        /// <summary>The fighters that have started a turn, fight by fight.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FightInstance, HashSet<long>> TurnsStarted = new();

        /// <summary>
        /// Whether this is the fighter's first turn start in the fight. The client's scripts for the
        /// specials judged «from the second turn» (spells 25944, 26029, 25953) watch each fighter's
        /// turn starts with a delay of one: a summon that comes in later is let off its own first
        /// turn, as everybody is in round one.
        /// </summary>
        private static bool FirstTurnOf(FightInstance fight, Fighter fighter)
        {
            var started = TurnsStarted.GetValue(fight, _ => new HashSet<long>());
            lock (started) return started.Add(fighter.Id);
        }

        public static async Task EnemyTurnStartedAsync(FightInstance fight,
                                                       Fighter enemigo)
        {
            if (!Alguno(fight) || enemigo.TeamId == 0) return;
            await AreaTurnAsync(fight, enemigo);

            // Check before the ordinary turn-start cleanup removes the copies.
            if (enemigo.MonsterId == 3238 && !enemigo.EsIlusion &&
                enemigo.Ilusiones.Any(id => fight.Buscar(id) is { EsIlusion: true, IsAlive: true }))
                await BreakRuleAsync(fight, Challenges.BossRule.RoninNoLivingCopies,
                                     "Ronin starts with a living illusion");

            await EarlySpecialEnemyTurnStartedAsync(fight, enemigo);
            if (enemigo.MonsterId == 2848 && LateSpecialInPlay(fight, 1040))
                await MarkAllyAsync(fight, 1040);
            if (enemigo.MonsterId == 7210 && LateSpecialInPlay(fight, 1098))
                await CheckSightTargetAsync(fight, enemigo);
            await LateSpecialEnemyTurnStartedAsync(fight, enemigo);
            if (LateSpecialInPlay(fight, 1009) && enemigo.IsAlive &&
                LateState(fight).SwapDeadline.TryGetValue(enemigo.Id, out int due) && fight.RoundNumber >= due)
                await BreakRuleAsync(fight, Challenges.BossRule.ChouqueSwapDeadline,
                                     "swapped pirate survived two turns");
            await MidSpecialEnemyTurnStartedAsync(fight, enemigo);

            if (LateSpecialInPlay(fight, 1011) && enemigo.IsAlive && LateState(fight).Displacers.Contains(enemigo.Id))
                await BreakRuleAsync(fight, Challenges.BossRule.ReturnDisplacement,
                                     $"{enemigo.Name} was not moved before its turn");

            if (!FirstTurnOf(fight, enemigo) && enemigo.IsAlive && AnyRule(fight))
            {
                if (!Adyacente(fight, enemigo, 0) && !Adyacente(fight, enemigo, 1))
                    await BreakRuleAsync(fight, Challenges.BossRule.EnemiesStartAdjacentFromRound2,
                                         $"{enemigo.Name} starts away from every fighter");

                if (WithRule(fight, Challenges.BossRule.EnemiesStartInAllySightFromRound2).Count > 0)
                {
                    if (!fight.Azul.Any(ally => ally.IsAlive && HasSight(fight, ally, enemigo)))
                    {
                        await BreakRuleAsync(fight, Challenges.BossRule.EnemiesStartInAllySightFromRound2,
                                             $"{enemigo.Name} starts out of every ally's sight");
                    }
                }
            }

            if (Vivo(fight, Blitzkrieg) && enemigo.IsAlive && fight.Wounded.Contains(enemigo.Id))
            {
                await BreakAsync(fight, Blitzkrieg,
                                 $"{enemigo.Name} got to play and was still alive");
            }
        }

        // Charge éclair's child 12219 (grade 2) has one line for each of states 956..959.
        // Its caster is Julith, so the ordinary outgoing hit check cannot see the combination.
        internal static async Task JulithChargeAsync(FightInstance fight, Fighter caster, Fighter target)
        {
            if (caster.MonsterId != 5663 || target.TeamId != 0 ||
                !RuleInPlay(fight, Challenges.BossRule.OneElementPerAlly)) return;
            int states = 0;
            for (int id = 956; id <= 959; ++id)
                if (target.Buffs.TieneEstado(id) && ++states > 1)
                {
                    await BreakRuleAsync(fight, Challenges.BossRule.OneElementPerAlly,
                                         $"{target.Name} took a multi-element Charge éclair");
                    return;
                }
        }

        internal static async Task WeaponEffectAsync(FightInstance fight, Fighter actor)
        {
            if (actor.TeamId == 0 && fight.CurrentFighter == actor)
                await BreakRuleAsync(fight, Challenges.BossRule.OnlySpellDamageAndHealing,
                                     $"{actor.Name} dealt damage or healed with a weapon");
        }

        /// <summary>
        /// Somebody loses life. Untouchable comes from here -- if the one losing it is an ally -- and
        /// Elemental, which looks at what the hit is made with.
        /// </summary>
        public static async Task DamagedAsync(FightInstance fight,
                                              Fighter quien, int cuanto, Fighter quienPega, int elemento,
                                              int shieldLoss = 0)
        {
            if (!Alguno(fight)) return;
            if (quien.TeamId == 0 && !quien.EsInvocado && quien.IsAlive && (cuanto > 0 || shieldLoss > 0)
                && Vivo(fight, Contamination))
                Contaminated.GetOrCreateValue(fight).TryAdd(quien.Id, 0);


            if (quien.TeamId == 1 && quienPega is { TeamId: 0 } && (cuanto > 0 || shieldLoss > 0))
            {
                if (quien.MonsterId is >= 4279 and <= 4281 && LateSpecialInPlay(fight, 1025)
                    && elemento != PushElement && MapGeometry.Distance(quienPega.CellId, quien.CellId) == 1)
                {
                    var hits = LateState(fight).FleaRounds;
                    if (hits.TryGetValue(quien.Id, out int round) && round == fight.RoundNumber)
                        await BreakRuleAsync(fight, Challenges.BossRule.FleaOncePerRound,
                                             "same flea hit in melee twice this round");
                    hits[quien.Id] = fight.RoundNumber;
                }
                await CountSpecialDamageLinesAsync(fight, quienPega, quien);
                await CheckMarkedHitAsync(fight, quienPega, quien);
                await CheckDiseaseDamageAsync(fight, quienPega, quien);

                // Hundimiento (506) applies 4256, which Special spell 25955 checks on the attacker.
                if (quien.MonsterId != 457 && quienPega.Buffs.TieneEstado(4256))
                    await BreakRuleAsync(fight, Challenges.BossRule.DownfallDamageOnlyToShinLarva,
                                         $"{quienPega.Name} damages another enemy while affected by Downfall");
            }

            // Julith (763) tracks each fighter separately. Ignore pushes and prevented hits.
            if (quien.TeamId == 1 && quienPega is { TeamId: 0 } && elemento is >= 0 and <= 4
                && (cuanto > 0 || shieldLoss > 0) && RuleInPlay(fight, Challenges.BossRule.OneElementPerAlly))
            {
                if (!fight.JulithElements.TryAdd(quienPega.Id, elemento)
                    && fight.JulithElements[quienPega.Id] != elemento)
                    await BreakRuleAsync(fight, Challenges.BossRule.OneElementPerAlly,
                                         $"{quienPega.Name} changed element");
            }

            // Germe (16951) selects one of four elemental lines, then kills the bud.
            if (quien.TeamId == 0 && quienPega is { MonsterId: 6328 } && (cuanto > 0 || shieldLoss > 0)
                && RuleInPlay(fight, Challenges.BossRule.OneBudHitPerAlly)
                && !Notes(fight).BudVictims.Add(quien.Id))
                await BreakRuleAsync(fight, Challenges.BossRule.OneBudHitPerAlly,
                                     $"{quien.Name} was hit by a second bud");

            if (quien.TeamId == 1 && quien.MonsterId == Chadarib && (cuanto > 0 || shieldLoss > 0))
                await BreakRuleAsync(fight, Challenges.BossRule.KardorimSpecial,
                                     $"{quien.Name} takes damage");

            if (quien.MonsterId == 780 && (cuanto > 0 || shieldLoss > 0) && LateSpecialInPlay(fight, 1027)
                && fight.Rojo.Any(IsLivingDoll))
                await BreakRuleAsync(fight, Challenges.BossRule.SkeunkDolls, "hit Skeunk before the last doll");

            if (cuanto <= 0) return;

            EarlySpecialEnemyDamaged(fight, quien, cuanto);
            await TotemLifeLostAsync(fight, quien);
            await MidSpecialDamageAsync(fight, quien, quienPega);
            await BossDamageAsync(fight, quien, quienPega, elemento);
            await EarlySpecialBossDamagedAsync(fight, quien, cuanto);
            await AreaDamageAsync(fight, quien, quienPega, elemento);

            // Ally fighter took damage: Untouchable failed
            if (quien.TeamId == 0)
            {
                if (Vivo(fight, Intocable))
                    await BreakAsync(fight, Intocable, $"{quien.Name} has lost {cuanto} life", quien.Name);
                return;
            }

            // From this point on, only check challenges affecting ally team
            if (quienPega == null || quienPega.TeamId != 0) return;

            // Elemental: «Lorsqu'un combattant allié inflige des dommages dans un élément, il doit utiliser
            // uniquement cet élément». Each fighter with the first of their own, not all with the same one.
            if (Vivo(fight, Elemental) && !quien.EsInvocado && elemento > 0
                && !fight.DamageElements.TryAdd(quienPega.Id, elemento) && fight.DamageElements[quienPega.Id] != elemento)
            {
                await BreakAsync(fight, Elemental,
                                 $"{quienPega.Name} hits with element {elemento} and before it was " +
                                 $"with {fight.DamageElements[quienPega.Id]}", quienPega.Name);
            }

            // Each his own monster: «Cuando un luchador aliado ataca a un enemigo, ningún otro luchador
            // aliado debe atacar a dicho enemigo». A summon's blows are its master's.
            if (Vivo(fight, CadaUnoConSuMonstruo))
            {
                long owner = OwnerOf(quienPega);
                var claims = Notes(fight).Claims;
                if (claims.TryGetValue(quien.Id, out long had) && had != owner)
                    await BreakAsync(fight, CadaUnoConSuMonstruo, $"{quienPega.Name} hits {quien.Name}, somebody else's",
                                     fight.Buscar(owner)?.Name ?? quienPega.Name);
                else
                    claims[quien.Id] = owner;
            }
        }

        /// <summary>Whose a blow or a kill is: a summon's are its master's.</summary>
        private static long OwnerOf(Fighter fighter) => fighter.EsInvocado && fighter.Invocador != 0 ? fighter.Invocador : fighter.Id;

        /// <summary>Push damage travels with no element: that is how the fight sends it.</summary>
        private const int PushElement = -1;

        private static async Task CountSpecialDamageLinesAsync(FightInstance fight,
                                                                Fighter source, Fighter target)
        {
            await CountMaxiluboHitAsync(fight, source, target);

            if (RuleInPlay(fight, Challenges.BossRule.UshOneHitPerEnemyPerRound))
            {
                var rounds = Notes(fight).UshLastHitRound ??= new();
                if (rounds.TryGetValue(target.Id, out int lastRound) && lastRound == fight.RoundNumber)
                    await BreakRuleAsync(fight, Challenges.BossRule.UshOneHitPerEnemyPerRound,
                                         $"{target.Name} takes another hit in round {lastRound}");
                rounds[target.Id] = fight.RoundNumber;
            }
        }

        internal static async Task CountMaxiluboHitAsync(FightInstance fight,
                                                          Fighter source, Fighter target)
        {
            if (source.TeamId != 0 || target.TeamId != 1
                || !RuleInPlay(fight, Challenges.BossRule.MaxiluboThreeHitsPerEnemy)) return;
            var hits = Notes(fight).MaxiluboHits ??= new();
            var pair = (source.Id, target.Id);
            int count = hits.GetValueOrDefault(pair) + 1;
            hits[pair] = count;
            if (count > 3)
                await BreakRuleAsync(fight, Challenges.BossRule.MaxiluboThreeHitsPerEnemy,
                                     $"{source.Name} hits {target.Name} more than three times in a turn");
        }

        internal static Task AppearanceChangedAsync(FightInstance fight, Fighter target,
                                                    int spell, int appearance)
        {
            // Soplido del Trankitronko (607) applies the Jalatrancueva appearance (876).
            if (target.TeamId != 0 || spell != 607 || appearance != 876) return Task.CompletedTask;
            return BreakRuleAsync(fight, Challenges.BossRule.NoAllyTransformedByTrankitronko,
                                  $"{target.Name} is transformed into a Jalatrancueva");
        }

        public static async Task DisplacedAsync(FightInstance fight, Fighter target,
                                                Fighter source, bool pushed = false, bool pulled = false)
        {
            Minawax.Move(target, source);
            if (!Alguno(fight)) return;

            if (LateSpecialInPlay(fight, 1011) && source != null)
            {
                if (source.TeamId == 1 && target.TeamId == 0)
                    LateState(fight).Displacers.Add(source.Id);
                if (source.TeamId == 0 && target.TeamId == 1)
                    LateState(fight).Displacers.Remove(target.Id);
            }

            EarlySpecialDisplaced(fight, target, pushed, pulled);
            await MidSpecialDisplacedAsync(fight, target, source);
            await WarWeaponDisplacedAsync(fight, target, source);

            if (target.TeamId == 0 && target != source)
                await BreakRuleAsync(fight, Challenges.BossRule.NoAllyDisplacement,
                                     $"{target.Name} is displaced");

            if (target.TeamId != 1 || (!pushed && !pulled)) return;
            await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyPushOrPull,
                                 $"{target.Name} is pushed or pulled");
            if (pushed && target.MonsterId == Chadarib)
                await BreakRuleAsync(fight, Challenges.BossRule.KardorimSpecial,
                                     $"{target.Name} is pushed");
        }

        /// <summary>
        /// The boss challenges that look at a blow: where it is dealt from, to whom, and with what.
        ///
        /// "Ranged" is not standing next to the one hit, at the moment of the blow. A poison or a
        /// glyph that hurts with its owner far away counts as ranged: it is the reading that breaks
        /// too often and never hands the challenge over.
        /// </summary>
        private static async Task BossDamageAsync(FightInstance fight,
                                                  Fighter quien, Fighter quienPega, int elemento)
        {
            if (!AnyRule(fight)) return;

            if (quienPega is { TeamId: 0 })
            {
                var (sourceX, sourceY) = MapGeometry.CellToPoint(quienPega.CellId);
                var (targetX, targetY) = MapGeometry.CellToPoint(quien.CellId);
                bool inLine = sourceX == targetX || sourceY == targetY;
                bool diagonal = Math.Abs(sourceX - targetX) == Math.Abs(sourceY - targetY);
                if (!inLine && !diagonal)
                    await BreakRuleAsync(fight, Challenges.BossRule.DamageInLineOrDiagonal,
                                         $"{quienPega.Name} deals damage off the line and diagonal");

                if (quien.TeamId == 1 && !inLine)
                    await BreakRuleAsync(fight, Challenges.BossRule.DamageInLine,
                                         $"{quienPega.Name} deals damage off the line");
                if (quien.TeamId == 1 && Nearest(fight.Azul, quienPega) <= 3)
                    await BreakRuleAsync(fight, Challenges.BossRule.DamageFarFromAllies,
                                         $"{quienPega.Name} deals damage within 3 cells of an ally");
                if (quien.TeamId == 1 && Nearest(fight.Rojo, quienPega) <= 3)
                    await BreakRuleAsync(fight, Challenges.BossRule.DamageFarFromEnemies,
                                         $"{quienPega.Name} deals damage within 3 cells of an enemy");
            }

            if (quien.TeamId == 0)
            {
                if (elemento == PushElement)
                {
                    await BreakRuleAsync(fight, Challenges.BossRule.NoPushDamageToAllies,
                                         $"{quien.Name} takes pushback damage");
                }
                return;
            }

            // The client's script (spell 26080) watches the Cucurbiturret 6233 alone; 6234 is
            // another monster of the fight.
            if (quien.MonsterId == 6233)
                await BreakRuleAsync(fight, Challenges.BossRule.NoDamageToCucurbiturrets,
                                     $"{quien.Name} takes damage");

            foreach (int id in WithRule(fight, Challenges.BossRule.OnlyDamageBossUntilItDies))
            {
                // Whoever deals it: the client's script (spell 26075) fails on any damage to an
                // enemy other than the boss, its own side's included.
                if (OtherThanLivingBoss(fight, quien, id))
                    await BreakOneAsync(fight, id, $"{quien.Name} takes damage before the boss dies");
            }

            foreach (int id in WithRule(fight, Challenges.BossRule.OnlyDamageBossWhileRoyalCarrotIsAlive))
            {
                if (!Challenges.Get(id)!.Monsters.Contains(quien.MonsterId) &&
                    fight.Rojo.Any(enemy => enemy.IsAlive && enemy.MonsterId == RoyalCarrot))
                    await BreakOneAsync(fight, id, $"{quien.Name} takes damage while a Royal Carrot is alive");
            }

            if (!Adyacente(fight, quien, 0) && !Adyacente(fight, quien, 1))
                await BreakRuleAsync(fight, Challenges.BossRule.DamageOnlyToAdjacentFighters,
                                     $"{quien.Name} takes damage while away from every fighter");

            if (quienPega is { TeamId: 1 } && quienPega != quien)
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyFriendlyFire,
                                     $"{quienPega.Name} damages its ally {quien.Name}");

            if (elemento == PushElement)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.NoPushDamageToEnemies,
                                     $"{quien.Name} takes pushback damage");
            }
            else if (quienPega is { TeamId: 0 })
            {
                // Spell 26079 groups the two schools by template, including the older variants.
                if (RuleInPlay(fight, Challenges.BossRule.WindSchoolDistance))
                {
                    bool distant = MapGeometry.Distance(quienPega.CellId, quien.CellId) > 1;
                    if (distant ? quien.MonsterId is 6204 or 6214 or 6215 or 2511 or 2398
                                : quien.MonsterId is 6212 or 6213 or 6216 or 6217 or 2512 or 2412)
                        await BreakRuleAsync(fight, Challenges.BossRule.WindSchoolDistance,
                                             $"{quien.Name} takes damage at the wrong distance");
                }
                bool ranged = MapGeometry.Distance(quienPega.CellId, quien.CellId) > 1;
                await BreakRuleAsync(fight,
                    ranged ? Challenges.BossRule.NoRangedDamageToEnemies : Challenges.BossRule.NoMeleeDamageToEnemies,
                    $"{quienPega.Name} damages {quien.Name} " + (ranged ? "at range" : "in close combat"));

                // "Mantícoro no debe recibir daños a distancia": only its own boss.
                if (ranged)
                {
                    foreach (int id in WithRule(fight, Challenges.BossRule.NoRangedDamageToBoss))
                    {
                        if (Challenges.Get(id)!.Monsters.Contains(quien.MonsterId))
                            await BreakOneAsync(fight, id, $"{quienPega.Name} damages {quien.Name} at range");
                    }
                }
            }

            if (quien.EsInvocado)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.NoDamageToEnemySummons,
                                     $"the summon {quien.Name} takes damage");
                return;
            }

            bool summonsStanding = false, othersStanding = false;
            foreach (var uno in fight.Rojo)
            {
                if (!uno.IsAlive || uno.Id == quien.Id) continue;
                if (uno.EsInvocado) summonsStanding = true;
                else if (uno.MonsterId != quien.MonsterId) othersStanding = true;
            }

            if (summonsStanding)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.NoDamageWhileEnemySummons,
                                     $"{quien.Name} takes damage with enemy summons standing");
            }

            // "La Rata Negra no debe sufrir daños antes de que los otros hayan sido eliminados."
            if (othersStanding)
            {
                foreach (int id in WithRule(fight, Challenges.BossRule.BossUntouchedUntilAlone))
                {
                    if (Challenges.Get(id)!.Monsters.Contains(quien.MonsterId))
                        await BreakOneAsync(fight, id, $"{quien.Name} takes damage and there are other enemies left");
                }
            }
        }

        private static bool OtherThanLivingBoss(FightInstance fight, Fighter target, int challengeId)
        {
            var bosses = Challenges.Get(challengeId)!.Monsters;
            return !bosses.Contains(target.MonsterId) &&
                   fight.Rojo.Any(enemy => enemy.IsAlive && bosses.Contains(enemy.MonsterId));
        }

        /// <summary>
        /// A heal. Heartless only allows healing oneself: if the healer and the healed are different
        /// allies, it breaks.
        /// </summary>
        public static async Task HealedAsync(FightInstance fight,
                                             Fighter quienCura, Fighter curado)
        {
            if (!Alguno(fight)) return;
            if (curado.TeamId == 1 && curado.MonsterId is >= 6467 and <= 6478 && !curado.EsInvocado
                && curado.Buffs.TieneEstado(2114))
                await AreaRegeneratedAsync(fight, curado);

            // Nova's heal (4689, effect 1109) is only available to blue Bonbombes.
            if (curado.TeamId == 0 && quienCura.MonsterId == 3725)
                await BreakRuleAsync(fight, Challenges.BossRule.NoBonbombHealing,
                                     $"{curado.Name} was healed by a Bonbombe");

            // The two boss challenges that let one side be healed by nobody, whoever heals.
            await BreakRuleAsync(fight,
                curado.TeamId == 0 ? Challenges.BossRule.NoHealAllies : Challenges.BossRule.NoHealEnemies,
                $"{curado.Name} gets healed by {quienCura.Name}");

            if (curado.TeamId == 0 && LateSpecialInPlay(fight, 1040) &&
                fight.Rojo.Any(m => m.MonsterId == 2848 && m.IsAlive) &&
                fight.ChallengeTargets.TryGetValue(1040, out long chosen) && chosen != curado.Id)
                await BreakRuleAsync(fight, Challenges.BossRule.RoyalHeal, "healed an unmarked ally");

            if (!Vivo(fight, SinCorazon)) return;
            if (curado.TeamId != 0 || quienCura.TeamId != 0 || quienCura.Id == curado.Id) return;

            await BreakAsync(fight, SinCorazon,
                             $"{quienCura.Name} ha curado a {curado.Name}", quienCura.Name);
        }

        /// <summary>An ALLY dies. Only Survivor looks at it.</summary>
        public static async Task AllyDiedAsync(FightInstance fight, Fighter quien,
                                               Fighter? killer)
        {
            if (!Alguno(fight) || quien.TeamId != 0) return;
            if (Contaminated.TryGetValue(fight, out var wounded)) wounded.Remove(quien.Id);


            if (LateSpecialInPlay(fight, 1098) && fight.ChallengeTargets.TryGetValue(1098, out long marked)
                && marked == quien.Id)
                await BreakRuleAsync(fight, Challenges.BossRule.BelladonnaSight, "the marked ally died");

            if (quien.EsInvocado && killer is { TeamId: 1 })
                await BreakRuleAsync(fight, Challenges.BossRule.NoAllySummonKilledByEnemy,
                                     $"{killer.Name} kills the allied summon {quien.Name}");

            if (!quien.EsInvocado && fight.RoundNumber < 6)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.NobodyKilledBeforeRound6,
                                     $"{quien.Name} falls in round {fight.RoundNumber}, before round 6");
            }

            if (Vivo(fight, Superviviente) && !quien.EsInvocado)
                await BreakAsync(fight, Superviviente, $"{quien.Name} has fallen", quien.Name);
        }

        /// <summary>
        /// An ally casts something. The three «do not repeat» and «finish off before changing
        /// target» challenges come from here.
        /// </summary>
        public static async Task CastAsync(FightInstance fight, Fighter quien,
                                           int hechizo, Fighter? victima, int vecesEsteTurno)
        {
            if (!Alguno(fight) || quien.TeamId != 0) return;

            // What a summon casts fails no challenge, as what it does at its turn's end (TurnEndedAsync).
            if (quien.EsInvocado) return;

            // Versatile: the same action only once per turn.
            if (Vivo(fight, Versatil) && vecesEsteTurno > 1)
                await BreakAsync(fight, Versatil, $"{quien.Name} repeats spell {hechizo}", quien.Name);

            // Thrifty: the same, but for the WHOLE fight and not just for the turn. The count is kept for
            // the whole fight, not for each ally separately; with a single character it makes no
            // difference, and with several it is the stricter of the two readings.
            bool repetido = !fight.SpellsEverUsed.Add(hechizo);
            if (repetido && Vivo(fight, Ahorrador))
                await BreakAsync(fight, Ahorrador, $"spell {hechizo} had already been used", quien.Name);

            if (victima == null || victima.TeamId == 0) return;

            // Blitzkrieg: it is noted that this one has already been hit.
            fight.Wounded.Add(victima.Id);

            // Duel: the enemy one ally starts on, nobody else touches.
            if (Vivo(fight, Duelo))
            {
                if (!fight.FirstAttacker.TryGetValue(victima.Id, out long primero))
                {
                    fight.FirstAttacker[victima.Id] = quien.Id;
                }
                else if (primero != quien.Id)
                {
                    await BreakAsync(fight, Duelo,
                                     $"{quien.Name} hits {victima.Name}, who was somebody else's", quien.Name);
                }
            }

            // Unpredictable and Assassin's Eye: attacks go to the one pointed out and nobody else.
            foreach (int reto in new[] { Imprevisible, AsesinoAOjo })
            {
                if (!Vivo(fight, reto)) continue;
                if (!fight.ChallengeTargets.TryGetValue(reto, out long senalado)) continue;
                if (senalado == victima.Id) continue;

                await BreakAsync(fight, reto,
                                 $"{quien.Name} hits {victima.Name} instead of the marked one", quien.Name);
            }

            // Focus: whoever you start hitting, you finish.
            if (Vivo(fight, Focalizacion))
            {
                if (fight.ChallengeFocus == 0 || !SigueVivo(fight, fight.ChallengeFocus))
                {
                    fight.ChallengeFocus = victima.Id;
                }
                else if (fight.ChallengeFocus != victima.Id)
                {
                    await BreakAsync(fight, Focalizacion,
                                     $"{quien.Name} switches target without finishing off the previous one", quien.Name);
                }
            }

            // Elitist: «All attacks must be focused on the designated target until it dies». The
            // target is the one the server pointed out at the start (FightStartedAsync), not the
            // first one hit; once it is down, DiedAsync meets the challenge.
            if (Vivo(fight, Elitista) && fight.ChallengeTargets.TryGetValue(Elitista, out long elegido)
                && elegido != victima.Id && SigueVivo(fight, elegido))
            {
                await BreakAsync(fight, Elitista,
                                 $"{quien.Name} hits {victima.Name} instead of the designated target", quien.Name);
            }
        }

        /// <summary>An enemy falls: order of levels, with a weapon, and next to an obstacle.</summary>
        public static async Task DiedAsync(FightInstance fight, Fighter victima,
                                           bool conArma, Fighter? quienRemata = null, bool direct = false)
        {
            Minawax.Death(victima, quienRemata, conArma && direct);
            if (!Alguno(fight) || victima.TeamId == 0) return;

            await EarlySpecialMonsterDiedAsync(fight, victima);
            if (LateSpecialInPlay(fight, 1027) && IsDoll(victima))
            {
                if (!fight.ChallengeTargets.TryGetValue(1027, out long next) || next != victima.Id)
                    await BreakRuleAsync(fight, Challenges.BossRule.SkeunkDolls, "wrong doll defeated");
                else
                    await MarkNextDollAsync(fight, victima);
            }
            await EarlySpecialDiedAsync(fight, victima, quienRemata);
            await CheckSpecialFinishAsync(fight, victima, quienRemata);
            await PuppetDiedAsync(fight, victima);
            await AreaDeathAsync(fight, victima, quienRemata);
            await DazahkAndWarEnemyDiedAsync(fight, victima, quienRemata);
            await MidSpecialZombieEnemyDiedAsync(fight, victima, victima.Buffs.TieneEstado(74));
            if (victima.MonsterId is 6490 or 6496 && quienRemata?.TeamId != 0)
                await BreakRuleAsync(fight, victima.MonsterId == 6496 ? Challenges.BossRule.InkRegency
                                                                     : Challenges.BossRule.PaperRegency,
                                     "Lotus counterpart was not killed by an ally");
            await MidSpecialKaoEnemyDiedAsync(fight, victima);

            fight.Wounded.Remove(victima.Id);
            await CheckMarkedKillAsync(fight, victima);
            fight.KilledOnRound[victima.Id] = fight.RoundNumber;
            if (quienRemata != null && quienRemata.TeamId == 0)
            {
                fight.Killers.Add(OwnerOf(quienRemata)); // a summon's kill counts for its owner
                fight.KillCells.Add(victima.CellId);

                var notes = Notes(fight);
                notes.KillOwners.Add(OwnerOf(quienRemata));
                var playing = fight.CurrentFighter;
                if (playing != null && playing.TeamId == 0 && OwnerOf(playing) == OwnerOf(quienRemata)) notes.TurnKills++;

                // Mirror: «otro aliado debe estar colocado en simetría detrás de este luchador
                // enemigo» -- the killer's cell reflected through the one who falls.
                if (Vivo(fight, Espejo))
                {
                    int behind = Jondo.Unity.World.Maps.MapGeometry.Reflejar(quienRemata.CellId, victima.CellId);
                    bool mirrored = behind >= 0 && fight.Azul.Any(a => a.IsAlive && a.Id != quienRemata.Id && a.CellId == behind);
                    if (!mirrored)
                        await BreakAsync(fight, Espejo, $"{quienRemata.Name} finishes {victima.Name} off with nobody behind it", quienRemata.Name);
                }
            }

            // Who is still standing, summons left out: they count on neither side of a kill order
            // (a boss's KillLast skips them too), and the one who falls still has his own summons
            // around here, since they only drop after this (CaenSusInvocadosAsync).
            bool quedanEnemigos = fight.Rojo.Any(uno => uno.IsAlive && !uno.EsInvocado && uno.Id != victima.Id);

            await KillOrderAsync(fight, victima);

            foreach (int id in WithRule(fight, Challenges.BossRule.StartAdjacentToBossFromRound2AndKillBossLast))
            {
                if (quedanEnemigos && Challenges.Get(id)!.Monsters.Contains(victima.MonsterId))
                    await BreakOneAsync(fight, id, $"{victima.Name} dies before the other enemies");
            }

            foreach (int id in WithRule(fight, Challenges.BossRule.OnlyDamageBossUntilItDies))
            {
                if (OtherThanLivingBoss(fight, victima, id))
                    await BreakOneAsync(fight, id, $"{victima.Name} dies before the boss");
            }

            if (victima.MonsterId == AshiMagari)
                await BreakRuleAsync(fight, Challenges.BossRule.KeepAshiMagariAlive, $"{victima.Name} dies");

            if (quienRemata is { TeamId: 0 })
            {
                if (victima.MonsterId == Scythetic && victima.EsInvocado)
                    await BreakRuleAsync(fight, Challenges.BossRule.KeepSummonedScythesAlive,
                                         $"{quienRemata.Name} kills {victima.Name}");
                if (victima.MonsterId is Boncherub or Brakdevil)
                    await BreakRuleAsync(fight, Challenges.BossRule.KeepCelestialSummonsAlive,
                                         $"{quienRemata.Name} kills {victima.Name}");
            }

            foreach (int id in WithRule(fight, Challenges.BossRule.BossLastAndBelowHalfForOtherKills))
            {
                var bossIds = Challenges.Get(id)!.Monsters;
                bool bossDied = bossIds.Contains(victima.MonsterId);
                bool failed = bossDied ? quedanEnemigos : !fight.Rojo.Any(enemy =>
                    bossIds.Contains(enemy.MonsterId) && enemy.IsAlive && 2L * enemy.CurrentHP < enemy.MaxHP);
                if (failed)
                    await BreakOneAsync(fight, id, $"{victima.Name} falls before the boss condition is met");
            }

            // The boss challenges that look at who falls: nobody before round 6, and the enemy
            // summons, which no ally may finish off.
            if (!victima.EsInvocado && fight.RoundNumber < 6)
            {
                string early = $"{victima.Name} falls in round {fight.RoundNumber}, before round 6";
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyKilledBeforeRound6, early);
                await BreakRuleAsync(fight, Challenges.BossRule.NobodyKilledBeforeRound6, early);
            }
            if (victima.EsInvocado && quienRemata != null && quienRemata.TeamId == 0)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemySummonKilledByAlly,
                                     $"{quienRemata.Name} finishes off the summon {victima.Name}");
            }

            // A summon's death settles no kill order: First, Last, Hitman, Elitist, Cruel and Maniac
            // only look at the monsters of the group.
            if (!victima.EsInvocado) await KillOrderOfTheGroupAsync(fight, victima, quienRemata, quedanEnemigos);

            // Unpredictable and Assassin's Eye: «or when the previous enemy is killed» -- another
            // one is pointed out at once, not at the next round or turn.
            if (Vivo(fight, Imprevisible) && EsElSenalado(fight, Imprevisible, victima.Id))
                await SenalarAsync(fight, Imprevisible, UnEnemigoVivo(fight));
            if (Vivo(fight, AsesinoAOjo) && EsElSenalado(fight, AsesinoAOjo, victima.Id))
            {
                var quien = fight.CurrentFighter is { TeamId: 0, IsAlive: true } playing ? playing
                          : quienRemata is { TeamId: 0, IsAlive: true } ? quienRemata : null;
                if (quien != null) await SenalarAsync(fight, AsesinoAOjo, MasCercano(fight, quien));
            }

            // The little ones first: finishing off is up to the lowest-level ally.
            if (Vivo(fight, LosPequenosAntes) && quienRemata != null && !EsDeLosMasBajos(fight, quienRemata))
            {
                await BreakAsync(fight, LosPequenosAntes,
                                 $"{quienRemata.Name} finishes it off, and is not the lowest level one", quienRemata.Name);
            }

            // Barbaric: finishing off with a weapon.
            if (Vivo(fight, Barbaro) && !conArma)
                await BreakAsync(fight, Barbaro, $"{victima.Name} falls to a spell", quienRemata?.Name);

            // Pinned: every enemy has to fall next to an obstacle.
            if (Vivo(fight, MerecidoPin) && !JuntoAObstaculo(fight, victima.CellId))
                await BreakAsync(fight, MerecidoPin, $"{victima.Name} falls in the open", quienRemata?.Name);

            // Clean hands: «sin causarles daños directos». Traps, glyphs, poisons, pushes, reflected
            // damage and summons are allowed; an ally's own spell or weapon is not.
            if (Vivo(fight, ManosLimpias) && direct && quienRemata != null && !quienRemata.EsInvocado)
                await BreakAsync(fight, ManosLimpias, $"{quienRemata.Name} hits {victima.Name} directly", quienRemata.Name);
        }

        /// <summary>
        /// A monster of the group falls (no summon): the challenges about WHO falls WHEN.
        /// </summary>
        private static async Task KillOrderOfTheGroupAsync(FightInstance fight, Fighter victima,
                                                           Fighter? quienRemata, bool quedanEnemigos)
        {
            // First: the one pointed out has to be the very first to fall. Once he has, nothing can
            // break it any more, and it is met then.
            if (Vivo(fight, Primero))
            {
                if (!EsElSenalado(fight, Primero, victima.Id))
                    await BreakAsync(fight, Primero,
                                     $"{victima.Name} has fallen before the marked one", quienRemata?.Name);
                else
                    await MeetAsync(fight, Primero, $"the marked one {victima.Name} falls first");
            }

            // Last: the one pointed out has to fall last, that is with nobody else standing.
            if (Vivo(fight, Ultimo) && EsElSenalado(fight, Ultimo, victima.Id) && quedanEnemigos)
            {
                await BreakAsync(fight, Ultimo,
                                 $"the marked one {victima.Name} falls and there are enemies left", quienRemata?.Name);
            }

            // Hitman: the ones pointed out fall in order, and as soon as one falls another is pointed out.
            if (Vivo(fight, AsesinoASueldo))
            {
                if (!EsElSenalado(fight, AsesinoASueldo, victima.Id))
                {
                    await BreakAsync(fight, AsesinoASueldo,
                                     $"{victima.Name} has fallen, and was not the marked one", quienRemata?.Name);
                }
                else if (quedanEnemigos)
                {
                    await SenalarAsync(fight, AsesinoASueldo, UnEnemigoVivo(fight));
                }
            }

            // Elitist: all attacks on the designated target until it dies. It has died, so nothing
            // can break it any more.
            if (Vivo(fight, Elitista) && EsElSenalado(fight, Elitista, victima.Id))
                await MeetAsync(fight, Elitista, $"the designated target {victima.Name} falls");

            // Cruel: «increasing order by level», Maniac: «decreasing». Each death is judged against
            // the enemies STILL STANDING, not against the previous death: the one who falls must
            // be of the lowest (Cruel) or highest (Maniac) level left, and an equal level is fine.
            // Comparing with the last death let the first kill through whatever it was, and
            // Cruel took an intermediate first and then the highest.
            var standing = fight.Rojo.Where(enemy => enemy.IsAlive && !enemy.EsInvocado && enemy.Id != victima.Id).ToList();
            var lower = standing.FirstOrDefault(enemy => enemy.Level < victima.Level);
            if (Vivo(fight, Cruel) && lower != null)
                await BreakAsync(fight, Cruel,
                                 $"{victima.Name} (level {victima.Level}) falls while {lower.Name} (level {lower.Level}) stands", quienRemata?.Name);
            var higher = standing.FirstOrDefault(enemy => enemy.Level > victima.Level);
            if (Vivo(fight, Ordenado) && higher != null)
                await BreakAsync(fight, Ordenado,
                                 $"{victima.Name} (level {victima.Level}) falls while {higher.Name} (level {higher.Level}) stands", quienRemata?.Name);
            if (quedanEnemigos) await SendLevelOrderTargetsAsync(fight);
        }

        /// <summary>
        /// A boss's "Primero" and "Último". They point at nobody by lot as the generic ones do:
        /// the criterion carries the monster -- "CK#147,1", the Jalató Real falls first -- and the
        /// client already names it in the description, so there is no kwm to send.
        ///
        /// Summons count on neither side: a summoned jalató that falls before the boss is not
        /// "another one before", nor is one still standing "another one after".
        /// </summary>
        private static async Task KillOrderAsync(FightInstance fight, Fighter victima)
        {
            if (victima.EsInvocado) return;

            foreach (var (id, _) in fight.ChallengesFixed.ToArray())
            {
                if (fight.ChallengesBroken.Contains(id)) continue;
                var reto = Challenges.Get(id);
                if (reto == null) continue;

                if (reto.KillFirst.Count > 0 && !reto.KillFirst.Contains(victima.MonsterId))
                {
                    bool alreadyDown = false;
                    foreach (var uno in fight.Rojo)
                    {
                        if (uno.Id != victima.Id && !uno.IsAlive && !uno.EsInvocado
                            && reto.KillFirst.Contains(uno.MonsterId)) { alreadyDown = true; break; }
                    }
                    if (!alreadyDown)
                    {
                        await BreakOneAsync(fight, id,
                                            $"{victima.Name} has fallen before the one that had to fall first");
                    }
                }
                else if (reto.KillFirst.Count > 0 && AsksOnlyToKillFirst(reto))
                {
                    // The one that had to fall first has: nothing else it asks can go wrong now.
                    await MeetOneAsync(fight, id, $"{victima.Name} falls first");
                }

                if (reto.KillLast.Count > 0 && reto.KillLast.Contains(victima.MonsterId))
                {
                    bool anotherStanding = false;
                    foreach (var uno in fight.Rojo)
                    {
                        if (uno.Id != victima.Id && uno.IsAlive && !uno.EsInvocado
                            && !reto.KillLast.Contains(uno.MonsterId)) { anotherStanding = true; break; }
                    }
                    if (anotherStanding)
                    {
                        await BreakOneAsync(fight, id,
                                            $"{victima.Name} had to fall last and there are enemies left");
                    }
                }
            }
        }

        /// <summary>
        /// It is over. Whatever has not been broken, met; and if the fight was lost, everything failed,
        /// which is what the real server sends: a run of failure kwl right at the end.
        ///
        /// Returns the BONUS the met ones have earned, added up, as a percentage. Challenges add up
        /// with each other: two at 80 and 65 give 145% extra.
        ///
        /// And this is where achievements are recorded. The challenges the place imposes carry an
        /// achievement and are done once: once one is met, it is written for that character and he does
        /// not get it again. Until now nobody wrote that table, because there was no way of knowing
        /// whether a challenge had been met.
        /// </summary>
        public static async Task<int> FightEndedAsync(GameSession session, FightInstance fight, bool won)
        {
            if (fight.ChallengesFixed.Count == 0) return 0;

            // Settlement runs once per participant under the fight turn. Build the whole replay
            // before sending anything, so a failed first send cannot truncate a teammate's replay.
            if (!_ends.TryGetValue(fight.FightId, out var judged))
            {
                judged = await JudgeAsync(fight, won, fight.CurrentFighter?.Name ?? session.State.CharacterName);
                _ends[fight.FightId] = judged;
            }

            RecordDoneFor(fight, session.CharacterId);
            foreach (var message in judged.Frames) await session.SendAsync(message);
            return judged.Extra;
        }

        private static async Task<EndVerdict> JudgeAsync(FightInstance fight, bool won, string characterName)
        {
            var end = new EndVerdict();

            if (won && RuleInPlay(fight, Challenges.BossRule.EachAllyGhouled))
            {
                var untouched = fight.Azul.FirstOrDefault(a => !a.EsInvocado && !a.IsMonster &&
                    !Notes(fight).Ghouled.Contains(a.Id));
                if (untouched != null)
                    foreach (int id in WithRule(fight, Challenges.BossRule.EachAllyGhouled))
                        await BreakOneAsync(fight, id, "an ally was never ghouled", untouched.Name, end.Frames);
            }

            if (won && Notes(fight).AlliesWithoutChocomatosis is { Count: > 0 } missing)
            {
                var ally = fight.Buscar(missing.First());
                foreach (int id in WithRule(fight, Challenges.BossRule.EachAllyEntersChocomatosis))
                    await BreakOneAsync(fight, id, "an ally never entered Chocomatosis", ally?.Name ?? characterName, end.Frames);
            }

            // These two can only be judged at the end, because until it is over it cannot be known.

            // A positive objective never succeeds merely because the fight ended.
            foreach (var (id, _) in fight.ChallengesFixed.ToArray())
                if (RequiresAreaSuccess(id) && !fight.ChallengesBroken.Contains(id))
                    await BreakOneAsync(fight, id, "area objective not achieved", characterName, end.Frames);

            // Distribution: every ally has to have finished somebody off.
            // A summon's kills count for its owner, and a summon itself is not asked for one.
            if (won && Vivo(fight, Reparto))
            {
                foreach (var aliado in fight.Azul)
                {
                    if (aliado.EsInvocado || fight.Killers.Contains(aliado.Id)) continue;
                    await BreakAsync(fight, Reparto, $"{aliado.Name} has not finished anybody off", aliado.Name, end.Frames);
                    break;
                }
            }

            // Each his own monster: every ally character finished one off, himself or by a summon.
            if (won && Vivo(fight, CadaUnoConSuMonstruo))
            {
                var owners = Notes(fight).KillOwners;
                var idle = fight.Azul.FirstOrDefault(a => !a.EsInvocado && !owners.Contains(a.Id));
                if (idle != null)
                    await BreakAsync(fight, CadaUnoConSuMonstruo, $"{idle.Name} has not finished anybody off", idle.Name, end.Frames);
            }

            // Two for one: the last kill, in a turn the fight did not let end, needed its second.
            if (won && Vivo(fight, DosPorUno) && Notes(fight).TurnKills == 1)
                await BreakAsync(fight, DosPorUno, "the last enemy fell alone in its turn", characterName, end.Frames);

            // Dum: all of them have to fall in the same round.
            if (won && Vivo(fight, Dum))
            {
                int primera = -1;
                foreach (var ronda in fight.KilledOnRound.Values)
                {
                    if (primera < 0) primera = ronda;
                    else if (ronda != primera)
                    {
                        await BreakAsync(fight, Dum, $"they fell in different rounds ({primera} and {ronda})",
                                         characterName, end.Frames);
                        break;
                    }
                }
            }

            int extra = 0;
            foreach (var (id, percent) in fight.ChallengesFixed)
            {
                // Every participant must receive a terminal state, including for a challenge
                // broken earlier by a different session (or missed while reconnecting).
                // Preserve early successes even on defeat, but only reward a won fight.
                bool metEarly = fight.ChallengesMet.Contains(id);
                bool brokenEarlier = fight.ChallengesBroken.Contains(id);
                bool cumplido = metEarly || (won && !brokenEarlier);
                fight.ChallengesBroken.Add(id);

                // End-only failures already recorded their result and notice above. All other
                // verdicts, including earlier failures, must be present in the replay for every client.
                if (!end.Frames.OfType<Game.ChallengeResultEvent>().Any(frame => frame.ChallengeId == id))
                {
                    end.Frames.Add(new Game.ChallengeResultEvent(id, cumplido));
                }

                var reto = Challenges.Get(id);
                if (!brokenEarlier || (metEarly && won))
                    Console.WriteLine($"[Challenges] «{reto?.Name ?? id.ToString()}» " +
                                      (cumplido ? $"CUMPLIDO (+{percent} %)."
                                                : "failed (the fight was lost)."));

                if (!won || !cumplido) continue;
                extra += percent;
                end.Won.Add(id);

                // The ones the place imposes are the ones carrying an achievement.
                if (reto != null && reto.CarriesAchievement)
                {
                    end.Achievements.Add(id);
                    Console.WriteLine($"[Challenges] Achievement «{reto.Name}» earned; it will not come up again.");
                }
            }
            end.Extra = extra;
            return end;
        }

        /// <summary>What the end of a fight judged, to be sent the same to each of its players.</summary>
        private sealed class EndVerdict
        {
            public List<Game.GameEvent> Frames { get; } = [];
            public List<int> Achievements { get; } = new List<int>();

            /// <summary>Every challenge validated, not only the ones that carry an achievement.</summary>
            public List<int> Won { get; } = new List<int>();

            public int Extra { get; set; }
        }

        private static readonly ConcurrentDictionary<long, EndVerdict> _ends = new ConcurrentDictionary<long, EndVerdict>();

        /// <summary>
        /// The challenges validated at the end of this fight, once <see cref="FightEndedAsync"/>
        /// has judged it; empty before, and for a fight with none. The achievements that count a
        /// monster "beaten with a challenge won" (Ef) are fed from here.
        /// </summary>
        public static IReadOnlyCollection<int> WonIn(FightInstance fight)
            => _ends.TryGetValue(fight.FightId, out var end) ? end.Won : (IReadOnlyCollection<int>)System.Array.Empty<int>();

        /// <summary>
        /// The challenges of this fight that carry an achievement, written down as done for one more
        /// of its characters -- a controlled companion with no session to go through <see cref="FightEndedAsync"/>
        /// --, as they are for each player: the place does not impose them on him again.
        /// </summary>
        public static void RecordDoneFor(FightInstance fight, long characterId)
        {
            if (!_ends.TryGetValue(fight.FightId, out var end)) return;
            foreach (int done in end.Achievements) DatabaseManager.MarkChallengeDone(characterId, done);
        }

        /// <summary>The fight is over for everybody: its verdicts go.</summary>
        public static void Forget(FightInstance fight)
        {
            ForgetMidSpecials(fight);
            _ends.TryRemove(fight.FightId, out _);
            _notes.TryRemove(fight.FightId, out _);
        }

        // ─── What the boss rules need remembered ─────────────────────────────────

        /// <summary>What a fight writes down for the boss rules and nobody else needs.</summary>
        private sealed class FightNotes
        {
            /// <summary>Ally → the cell the fight started on.</summary>
            public Dictionary<long, int> StartCells { get; } = new Dictionary<long, int>();

            /// <summary>Whether the one playing began his turn in line with an enemy.</summary>
            public bool BeganInLineWithEnemy { get; set; }

            /// <summary>Enemy → the ally (a summon's master) who first hit him: Each his own monster.</summary>
            public Dictionary<long, long> Claims { get; } = new Dictionary<long, long>();

            /// <summary>The allies (summons' masters) who finished somebody off.</summary>
            public HashSet<long> BudVictims { get; } = new();
            public HashSet<long> KillOwners { get; } = new HashSet<long>();

            /// <summary>The kills of whoever plays, in this turn: Two for one.</summary>
            public int TurnKills { get; set; }

            public Dictionary<(long Source, long Target), int>? MaxiluboHits { get; set; }
            public Dictionary<long, int>? UshLastHitRound { get; set; }
            public HashSet<long> Ghouled { get; } = new();
            public int CollectionRound { get; set; } = -1;
            public HashSet<long>? AlliesWithoutChocomatosis { get; set; }
        }

        private static readonly ConcurrentDictionary<long, FightNotes> _notes = new ConcurrentDictionary<long, FightNotes>();

        private static FightNotes Notes(FightInstance fight) => _notes.GetOrAdd(fight.FightId, _ => new FightNotes());

        /// <summary>The challenges fixed and not broken that are judged by that rule.</summary>
        private static List<int> WithRule(FightInstance fight, Challenges.BossRule rule)
        {
            var found = new List<int>();
            foreach (var (id, _) in fight.ChallengesFixed)
            {
                if (fight.ChallengesBroken.Contains(id)) continue;
                if (Challenges.Get(id)?.Rule == rule) found.Add(id);
            }
            return found;
        }

        // 25981 requires an actual displacement. 26070/26043 also forbid a
        // failed attempt. Carrying and throwing are separate from these moves.
        internal static async Task ForcedMoveAsync(FightInstance fight, Fighter source, Fighter target, bool moved)
        {
            if (target.TeamId != 1 || !Alguno(fight)) return;
            await BreakRuleAsync(fight, Challenges.BossRule.FairBrawl, "attempt to move an enemy");
            if (source.TeamId != 0) return;
            await BreakRuleAsync(fight, Challenges.BossRule.GloursonRestraint, "ally tried to move an enemy");
            if (moved)
                await BreakRuleAsync(fight, Challenges.BossRule.TakeRoot, "enemy displaced by ally");
        }

        // Circulez and Liberté prohibit attempts, including a complete dodge.
        // Silf's objective instead requires an actual AP loss.
        internal static async Task RemovalAsync(FightInstance fight, Fighter source, Fighter target,
                                                int stat, int change, int dodged)
        {
            if (target.TeamId != 1 || (change >= 0 && dodged <= 0) || !Alguno(fight)) return;
            if (stat is 1 or 19 or 23)
            {
                await BreakRuleAsync(fight, Challenges.BossRule.FairBrawl, "enemy targeted by a removal");
                if (source.TeamId == 0)
                    await BreakRuleAsync(fight, Challenges.BossRule.GloursonRestraint, "ally attempted a removal");
            }
            if (source.TeamId != 0) return;
            if (stat == 23)
                await BreakRuleAsync(fight, Challenges.BossRule.TakeRoot, "ally attempted MP removal");
            if (stat == 1 && change < 0)
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyApLoss, "enemy lost AP");
            if (stat == 23)
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyMpAttempt, "MP removal attempted");
            if (stat is 23 or 19)
                await BreakRuleAsync(fight, Challenges.BossRule.NoEnemyMpOrRangeAttempt, "MP or range removal attempted");
        }

        private static bool RuleInPlay(FightInstance fight, Challenges.BossRule rule)
            => fight.ChallengesFixed.Any(challenge => !fight.ChallengesBroken.Contains(challenge.Id)
                && Challenges.Get(challenge.Id)?.Rule == rule);

        /// <summary>Whether one with a boss rule is still in play: so as not to work things out for nothing.</summary>
        private static bool AnyRule(FightInstance fight)
        {
            foreach (var (id, _) in fight.ChallengesFixed)
            {
                if (fight.ChallengesBroken.Contains(id)) continue;
                var reto = Challenges.Get(id);
                if (reto != null && reto.Rule != Challenges.BossRule.None) return true;
            }
            return false;
        }

        private static async Task BreakRuleAsync(FightInstance fight,
                                                 Challenges.BossRule rule, string why)
        {
            foreach (int id in WithRule(fight, rule)) await BreakOneAsync(fight, id, why);
        }

        /// <summary>Whether he is in line -- or diagonal -- with one of those still standing.</summary>
        private static bool InLine(IEnumerable<Fighter> fighters, Fighter quien, bool diagonal)
        {
            var (x, y) = MapGeometry.CellToPoint(quien.CellId);
            foreach (var otro in fighters)
            {
                if (!otro.IsAlive || otro.Id == quien.Id) continue;
                var (ox, oy) = MapGeometry.CellToPoint(otro.CellId);

                if (diagonal)
                {
                    int dx = Math.Abs(ox - x), dy = Math.Abs(oy - y);
                    if (dx != 0 && dx == dy) return true;
                }
                else if (ox == x || oy == y) return true;
            }
            return false;
        }

        /// <summary>How many cells away the nearest of those is. With none, very far.</summary>
        private static int Nearest(IEnumerable<Fighter> fighters, Fighter quien)
        {
            int best = int.MaxValue;
            foreach (var otro in fighters)
            {
                if (!otro.IsAlive || otro.Id == quien.Id) continue;
                int distance = MapGeometry.Distance(quien.CellId, otro.CellId);
                if (distance < best) best = distance;
            }
            return best;
        }

        /// <summary>
        /// The bonus a won fight's challenges will give, worked out without judging anything aloud:
        /// the ones not broken, less "Reparto" when an ally finished nobody, "Dum" when they fell
        /// on different rounds, "Cada uno con su monstruo" and "El dos por uno" likewise -- the ones
        /// <see cref="FightEndedAsync"/> can only judge at the end.
        /// </summary>
        public static int EndBonus(FightInstance fight, bool won)
        {
            if (!won) return 0;
            int extra = 0;
            foreach (var (id, percent) in fight.ChallengesFixed)
            {
                if (fight.ChallengesBroken.Contains(id) && !fight.ChallengesMet.Contains(id)) continue;
                if (RequiresAreaSuccess(id) && !fight.ChallengesMet.Contains(id)) continue;
                if (id == Reparto && fight.Azul.Any(a => !a.EsInvocado && !fight.Killers.Contains(a.Id))) continue;
                if (id == CadaUnoConSuMonstruo && fight.Azul.Any(a => !a.EsInvocado && !Notes(fight).KillOwners.Contains(a.Id))) continue;
                if (id == DosPorUno && Notes(fight).TurnKills == 1) continue;
                if (id == Dum && fight.KilledOnRound.Values.Distinct().Count() > 1) continue;
                extra += percent;
            }
            return extra;
        }

        // ─── Pieces ─────────────────────────────────────────────────────────────

        /// <summary>Is there anything to watch in this fight?</summary>
        private static bool Alguno(FightInstance fight)
            => fight.ChallengesFixed.Count > fight.ChallengesBroken.Count;

        /// <summary>Is that challenge in play and not broken yet?</summary>
        /// <remarks>
        /// Asked by KIND and not by number: the "Prudente" the Jalató Real imposes is 121 and is
        /// judged as 40 is, so it counts as alive if either of the two is. Which is equivalent to
        /// which, <see cref="Challenges.KindOf"/> says.
        /// </remarks>
        private static bool Vivo(FightInstance fight, int id)
        {
            foreach (var (suyo, _) in fight.ChallengesFixed)
            {
                if (Challenges.KindOf(suyo) == id && !fight.ChallengesBroken.Contains(suyo)) return true;
            }
            return false;
        }

        private static bool SigueVivo(FightInstance fight, long fighterId)
        {
            foreach (var uno in fight.Rojo) if (uno.Id == fighterId) return uno.IsAlive;
            return false;
        }

        /// <summary>
        /// Pointing out an enemy for a challenge, and telling the client with the kwm so that it puts
        /// the mark on him.
        ///
        /// The target travels with its identifier and with ITS CELL, but the cell is a snapshot of the
        /// moment: the server does NOT send it again when the target walks. It was checked by following
        /// the creature through the capture -- it moved from 262 to 218 and no challenge message came
        /// out -- and whoever keeps track of it is the client, by the identifier. The two messages that
        /// carry different cells come from two reconnections, and each one is the whole snapshot.
        ///
        /// Pointing out again in the middle of a fight IS NOT MEASURED: in the 305 captures there is
        /// not one pair of messages of the same challenge with a different target. What Hitman's
        /// description does say is that «every time the indicated enemy is eliminated, a new enemy is
        /// immediately indicated», so it is done, and through this same message, which is the only one
        /// that can carry it.
        /// </summary>
        private static async Task SenalarAsync(FightInstance fight, int reto,
                                               Fighter? aQuien)
        {
            if (aQuien == null) return;

            fight.ChallengeTargets[reto] = aQuien.Id;

            int porcentaje = 0;
            foreach (var (id, pct) in fight.ChallengesFixed) if (id == reto) porcentaje = pct;

            await FightHandler.SendChallengeUpdateAsync(fight, TargetEvent(reto, porcentaje, [aQuien]));

            Console.WriteLine($"[Challenges] «{Challenges.Get(reto)?.Name ?? reto.ToString()}» marks " +
                              $"{aQuien.Name}.");
        }

        /// <summary>Any one of those still standing. At random, which is the honest thing.</summary>
        private static Fighter? UnEnemigoVivo(FightInstance fight)
        {
            // A monster of the group, never a summon: First, Last, Hitman and Elitist ask for the
            // order the group falls in, which summons have no part in.
            var vivos = new List<Fighter>();
            foreach (var uno in fight.Rojo) if (uno.IsAlive && !uno.EsInvocado) vivos.Add(uno);
            return vivos.Count == 0 ? null : vivos[_dado.Next(vivos.Count)];
        }

        /// <summary>The living enemy nearest to <paramref name="quien"/>, for Assassin's Eye.</summary>
        private static Fighter? MasCercano(FightInstance fight, Fighter quien)
        {
            Fighter? masCerca = null;
            int mejor = int.MaxValue;
            foreach (var enemigo in fight.Rojo)
            {
                if (!enemigo.IsAlive) continue;
                int lejos = MapGeometry.Distance(quien.CellId, enemigo.CellId);
                if (lejos < mejor) { mejor = lejos; masCerca = enemigo; }
            }
            return masCerca;
        }

        /// <summary>The shared die: several fights and sessions draw from it at once, and a plain
        /// Random used from two threads breaks for good and draws zeros.</summary>
        private static readonly Random _dado = Random.Shared;

        /// <summary>Is that fighter pointed out for that challenge?</summary>
        private static bool EsElSenalado(FightInstance fight, int reto, long quien)
            => fight.ChallengeTargets.TryGetValue(reto, out long suyo) && suyo == quien;

        /// <summary>
        /// A spell of the client fails a challenge: effect 2877, FightInvalidateChallenge, its value
        /// the challenge (2876, FightValidateChallenge, is its pair: the two names stand side by side
        /// in the client's ActionId list, between "Enseña el hechizo" 2875 and 2880). The bosses'
        /// own scripts carry it -- the Dojo del Viento disciples' 17028/17029 when one falls, Zuhul's
        /// 33698 by the upgrades he holds --, so nothing is wired here for any one
        /// challenge: whatever the script names breaks, if this fight has it fixed and it still
        /// stands, the way any rule breaks it. A challenge the fight does not have is not touched.
        ///
        /// One with a rule of its own (<see cref="Challenges.BossRule"/>) is judged by that rule
        /// alone: the rule reads the challenge's whole text, the script not always. The yokianzhis'
        /// 18867 (Memoria de Orukam, Recuerdo de Imagiro) fails 525 and 528 on any death of its
        /// bearer, while their text -- "antes del inicio del turno 6" -- and their rule stop at
        /// round 6: a yokianzhi falling in round 7 would break what is already won.
        /// </summary>
        public static async Task FailAsync(FightInstance fight, int id, string why)
        {
            if (id <= 0 || !fight.ChallengesFixed.Any(challenge => challenge.Id == id)) return;
            if (Challenges.Get(id) is { Rule: not Challenges.BossRule.None } ruled)
            {
                Program.LogDebug($"[Challenges] «{ruled.Name}» is left to its rule {ruled.Rule}: {why}.");
                return;
            }
            await BreakOneAsync(fight, id, why);
        }

        /// <summary>«No se ha conseguido el reto $challenge{1} por culpa de <b>{0}</b>.»</summary>
        private const int ChallengeFailedMessage = 188;

        /// <summary>
        /// Breaking a challenge: it is announced once, at the moment, and not looked at again.
        ///
        /// And after the kwl a chat notice goes out saying WHOSE FAULT it was, which is something that
        /// shows in the captures and we had not seen: in the dungeon, when an area spell killed three at
        /// once and blew the order challenge, the server sent
        ///
        ///   kwl 0823
        ///   lqn 10bc01 220c "Hero-Example" 2202 "35"
        ///
        /// that is message 188 with the culprit's name and the challenge number. Both in the same
        /// millisecond, and the kwl AHEAD of the three deaths: the server considers the challenge broken
        /// on the hit, not on the death.
        /// </summary>
        private static async Task BreakAsync(FightInstance fight, int id,
                                             string porque, string? culpable = null, List<Game.GameEvent>? record = null)
        {
            // Every one of that kind: the generic one and the boss's break for the same thing, together.
            var sameKind = new List<int>();
            foreach (var (suyo, _) in fight.ChallengesFixed)
            {
                if (Challenges.KindOf(suyo) == id) sameKind.Add(suyo);
            }

            foreach (int uno in sameKind) await BreakOneAsync(fight, uno, porque, culpable, record);
        }

        /// <summary>Breaks ONE challenge, by its number: what <see cref="BreakAsync"/> does to each.</summary>
        private static async Task BreakOneAsync(FightInstance fight, int id,
                                                string porque, string? culpable = null, List<Game.GameEvent>? record = null)
        {
            if (!fight.ChallengesBroken.Add(id)) return;

            var broken = new Game.ChallengeResultEvent(id, false);
            if (string.IsNullOrEmpty(culpable)) culpable = fight.CurrentFighter?.Name;
            var notice = new Game.TextInformationEvent(Game.TextInformationType.TextInformationMessage,
                ChallengeFailedMessage, [culpable ?? "", id.ToString()]);
            if (record != null)
            {
                // End-only failures are delivered by the per-player replay, never broadcast.
                record.Add(broken);
                record.Add(notice);
            }
            else
            {
                await FightHandler.SendChallengeUpdateAsync(fight, broken);
                await FightHandler.SendChallengeUpdateAsync(fight, notice);
            }

            Console.WriteLine($"[Challenges] «{Challenges.Get(id)?.Name ?? id.ToString()}» BROKEN: {porque}.");
        }

        /// <summary>
        /// Meeting a challenge before the end, the moment nothing left can break it: the client
        /// draws it green then, as the real game does when the one that had to fall first falls.
        /// Until then it shows «in progress», since a success otherwise only goes at the end.
        /// </summary>
        private static async Task MeetAsync(FightInstance fight, int id, string porque)
        {
            var sameKind = new List<int>();
            foreach (var (suyo, _) in fight.ChallengesFixed)
            {
                if (Challenges.KindOf(suyo) == id) sameKind.Add(suyo);
            }

            foreach (int uno in sameKind) await MeetOneAsync(fight, uno, porque);
        }

        /// <summary>Meets ONE challenge, by its number: what <see cref="MeetAsync"/> does to each.</summary>
        private static async Task MeetOneAsync(FightInstance fight, int id, string porque)
        {
            if (!fight.ChallengesBroken.Add(id)) return;
            fight.ChallengesMet.Add(id);

            await FightHandler.SendChallengeUpdateAsync(fight, new Game.ChallengeResultEvent(id, true));
            Console.WriteLine($"[Challenges] «{Challenges.Get(id)?.Name ?? id.ToString()}» met already: {porque}.");
        }

        /// <summary>
        /// Whether a boss's «CK#» asks for nothing but its monster falling first, and so is met
        /// when it does: not when it also wants one last, a turn limit or a rule of its own.
        /// </summary>
        private static bool AsksOnlyToKillFirst(Challenges.Challenge reto)
            => reto.KillLast.Count == 0 && reto.TurnLimit == 0 && reto.Rule == Challenges.BossRule.None
               && !reto.PartySizeOnly && Challenges.KindOf(reto.Id) == 0;

        /// <summary>Does he have somebody of that side next to him? Next to is one cell, no diagonals.</summary>
        private static bool Adyacente(FightInstance fight, Fighter quien, int bando)
        {
            var lista = bando == 0 ? fight.Azul : fight.Rojo;
            foreach (var otro in lista)
            {
                if (!otro.IsAlive || otro.Id == quien.Id) continue;
                if (MapGeometry.Distance(quien.CellId, otro.CellId) == 1) return true;
            }
            return false;
        }

        /// <summary>
        /// Is he lined up with some ally? Straight means sharing a row or a column; diagonal, being
        /// the same distance apart on both.
        /// </summary>
        private static bool AlineadoConUnAliado(FightInstance fight, Fighter quien, bool diagonal)
        {
            var (x, y) = MapGeometry.CellToPoint(quien.CellId);
            foreach (var otro in fight.Azul)
            {
                if (!otro.IsAlive || otro.Id == quien.Id) continue;
                var (ox, oy) = MapGeometry.CellToPoint(otro.CellId);

                if (diagonal)
                {
                    int dx = Math.Abs(ox - x), dy = Math.Abs(oy - y);
                    if (dx != 0 && dx == dy) return true;
                }
                else if (ox == x || oy == y) return true;
            }
            return false;
        }

        /// <summary>Can some enemy see him from where he is?</summary>
        private static bool LoVeAlgunEnemigo(FightInstance fight, Fighter quien, bool onlyVisible = false)
            => fight.Rojo.Any(enemigo => enemigo.IsAlive
                                         && !(onlyVisible && MonsterTactics.IsInvisible(enemigo))
                                         && HasSight(fight, enemigo, quien));

        /// <summary>
        /// Whether nothing stands between two fighters, by the rule the spells are cast with: the
        /// board's opaque cells block, and so does any living, non-invisible fighter in between --
        /// a Sadida's tree, a summon, an ally.
        /// </summary>
        private static bool HasSight(FightInstance fight, Fighter from, Fighter to)
        {
            var walls = MapManager.GetLosBlockers(fight.ArenaMapId);
            return MapGeometry.HasLineOfSight(from.CellId, to.CellId,
                cell => (walls != null && walls.Contains(cell))
                        || fight.Todos.Any(f => f != from && f != to && f.IsAlive && f.Occupies(cell)
                                                && !MonsterTactics.IsInvisible(f)));
        }

        /// <summary>
        /// Is the cell next to an obstacle? Holes count and so do the map's edges, which is what the
        /// challenge's description says: an edge cell has fewer than four neighbours, and that already
        /// leaves it next to something.
        /// </summary>
        private static bool JuntoAObstaculo(FightInstance fight, int cell)
        {
            if (!MapManager.FightWalkableCells.TryGetValue(fight.MapId, out var pisables)) return false;

            int vecinas = 0;
            foreach (int vecina in MapGeometry.GetNeighbors(cell))
            {
                vecinas++;
                if (!pisables.Contains(vecina)) return true;
            }
            return vecinas < 4;
        }
    }
}
