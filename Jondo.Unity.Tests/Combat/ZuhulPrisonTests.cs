using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Turquoise reinforcement of the Titan Zuhul (advanced mode, alteration 907, state 7216), on the
    /// client 3.8.2.5 rows of its spells (ZuhulPrisonRows.json, from world.db SpellLevels) and the ground
    /// of its board, «Zuhul's Terrace» (243013122, map_fight_cells), written over the test world.
    /// Dofus pour les noobs, «Zuhul, gardien de la Source»: the Matrice Turquoise «emprisonne les 2
    /// personnages avec le plus de PV et les téléporte hors de la map en haut à gauche»; a Reptikal and
    /// a Scorpioche are summoned in that prison, invulnerable until a one-cell blue glyph in the middle
    /// of the board is set off; «S'il reste un monstre quand Zuhul joue son troisième tour de jeu, alors
    /// les deux personnages sont OS». The client: 33375 casts 33376 on Zuhul when he holds 7216; 33376
    /// gives the board the 3x3 square at dx -10..-8, dy -8..-6 from him (4075, FightEnableCell: the
    /// cells are mov=0 on the client's map), sends the prisoners to its centre (1160 33377 -> 2960 at
    /// 130 -> 4), summons the pair on it (33378, 2960 then 181 over the square), makes them invulnerable
    /// (33379: 56, 7308), lays the glyph (33380) and the kill of the square two rounds later (33604 g1,
    /// 141). Killing both (33383, «EK:i,E7308», counter 2) runs 33384 g2: out of the prison to 157
    /// (4068), the reinforcement's rows taken off (406 33376...), the square off the board (4076).
    /// The test world has no Turquoise templates (8375, 8376): two templates it has stand in for them.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public class ZuhulPrisonTests
    {
        private const int Invulnerable = 56, Turquoise = 7216, Prisoner = 7309, Shielded = 7308;
        private const int ZuhulPost = 166, PrisonExit = 157;
        private const long Summit = 243139584, ZuhulBoard = 243013122;
        private const int Reptikal = 8376, Scorpioche = 8375, ReptikalStandIn = 31, ScorpiocheStandIn = 34;

        /// <summary>The square from Zuhul's post, as the rows' relative zone names it; its centre is 33377 g2's fixed cell.</summary>
        private static readonly int[] Square = { 158, 144, 129, 116, 102, 117, 131, 145, 130 };

        private static readonly (int Spell, int Grade)[] LeftEmpty = { (33579, 2), (33089, 1) };

        private static void WriteRows()
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "Combat", "ZuhulPrisonRows.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var row in doc.RootElement.EnumerateObject())
            {
                if (row.Name == "ignorePrisonGlyph")
                {
                    // The client levels that go through the prisons (SpellLevels.IgnorePrisonGlyph).
                    foreach (var level in row.Value.EnumerateArray().Select(v => v.GetString()!.Split(':')))
                        SpellEffects.WriteGoesThroughPrisons(int.Parse(level[0]), int.Parse(level[1]));
                    continue;
                }
                var key = row.Name.Split(':');
                if (key[0] == "ground")
                {
                    MapManager.FightWalkableCells[long.Parse(key[1])] = row.Value.EnumerateArray().Select(c => c.GetInt32()).ToHashSet();
                    continue;
                }
                string rows = row.Value.GetRawText()
                    .Replace("\"diceNum\":" + Reptikal + ",", "\"diceNum\":" + ReptikalStandIn + ",")
                    .Replace("\"diceNum\":" + Scorpioche + ",", "\"diceNum\":" + ScorpiocheStandIn + ",");
                SpellEffects.Write(int.Parse(key[0]), int.Parse(key[1]), rows);
            }
            foreach (var (spell, grade) in LeftEmpty) SpellEffects.Write(spell, grade, "[]");
        }

        private static void Forget()
        {
            SpellEffects.ForgetWritten();
            MapManager.FightWalkableCells.Remove(ZuhulBoard);
        }

        private static Fighter Player(long id, int cell, int life) => new()
        {
            Id = id, TeamId = 0, CellId = cell, Level = 200, Breed = 8,
            MaxHP = life, CurrentHP = life, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        /// <summary>
        /// The summit's fight with the reinforcement borne: Zuhul on his post with 7216 (the
        /// reinforcement's spell puts it on everybody), three players on the board, and his
        /// behaviour's turn of the cycle that casts 33375 at the fight's start.
        /// </summary>
        private static async Task<(FightInstance Fight, Fighter Zuhul, Fighter[] Players)> StartAsync()
        {
            var fight = new FightInstance(1, Summit, ZuhulBoard);
            var zuhul = new Fighter
            {
                Id = -1, TeamId = 1, CellId = ZuhulPost, IsMonster = true, MonsterId = 8427, Level = 200,
                MaxHP = 100000, CurrentHP = 100000, MaxAP = 20, CurrentAP = 20, MaxMP = 0, CurrentMP = 0,
            };
            var players = new[] { Player(10, 445, 30000), Player(11, 515, 50000), Player(12, 500, 40000) };
            foreach (var p in players) fight.AddPlayer(p);
            fight.AddOpponent(zuhul);
            fight.StartFight();
            foreach (var f in fight.Todos) f.Buffs.PonerEstado(Turquoise);
            zuhul.Conducta = (33375, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, zuhul);
            return (fight, zuhul, players);
        }

        private static List<Fighter> Pair(FightInstance fight)
            => fight.Todos.Where(f => f.IsAlive && f.EsInvocado && f.MonsterId is ReptikalStandIn or ScorpiocheStandIn).ToList();

        /// <summary>Turns played as the fight plays them, nobody acting, until <paramref name="round"/> is over.</summary>
        private static async Task PlayThroughAsync(FightInstance fight, int round)
        {
            for (int turn = 0; fight.RoundNumber <= round && turn < 80; turn++)
            {
                var who = fight.CurrentFighter;
                await FightHandler.ApplyDuePendingAsync(null, fight);
                var before = new HashSet<int>(who.Buffs.Estados);
                FightHandler.TurnStartSweep(fight, who);
                var fell = new HashSet<int>(before.Except(who.Buffs.Estados));
                await FightHandler.TurnStartHooksAsync(null, fight, who, (who.Id, fell));
                await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
            }
        }

        private static readonly SpellEffect Huge = new()
        {
            EffectId = 97, EffectUid = 900301, DiceNum = 900000, DiceSide = 900000, Element = 1, TargetMask = "A",
        };

        /// <summary>
        /// The square is the one the live fight marked (4040 on 158...130, its centre the fixed 130 of
        /// 33377 g2, the exit 157 of 33384 g3 beside Zuhul): none of it is ground of the board.
        /// The reinforcement makes it ground, the two players with the most life go into it with the
        /// prisoner's state, and the pair stands in it, invulnerable. Before, 4075 only gave back
        /// cells a 4076 had taken, so the square stayed off the board: the teleport and the summons
        /// were refused and the delayed kill found nobody (the live fight: marks, then nothing).
        /// </summary>
        [Fact]
        public async Task The_matrix_shuts_the_two_with_the_most_life_in_the_prison_with_the_pair()
        {
            WriteRows();
            try
            {
                var (x, y) = MapGeometry.CellToPoint(ZuhulPost);
                var fromThePost = new[] { (-8, -8), (-9, -8), (-10, -8), (-10, -7), (-10, -6), (-9, -6), (-8, -6), (-8, -7), (-9, -7) }
                    .Select(d => MapGeometry.PointToCell(x + d.Item1, y + d.Item2)).ToArray();
                Assert.Equal(Square, fromThePost);
                var ground = MapManager.GetFightWalkable(ZuhulBoard);
                Assert.DoesNotContain(ground, c => Square.Contains(c));
                Assert.Contains(PrisonExit, ground);

                var (fight, zuhul, players) = await StartAsync();
                var shut = players.Where(p => p.Buffs.TieneEstado(Prisoner)).ToList();
                Assert.Equal(new long[] { 11, 12 }, shut.Select(p => p.Id).OrderBy(i => i));
                Assert.All(shut, p => Assert.Contains(p.CellId, Square));
                Assert.Contains(shut, p => p.CellId == 130);
                Assert.DoesNotContain(players[0].CellId, Square);

                var pair = Pair(fight);
                Assert.Equal(new[] { ReptikalStandIn, ScorpiocheStandIn }, pair.Select(m => m.MonsterId).OrderBy(m => m == ScorpiocheStandIn));
                Assert.All(pair, m => Assert.Contains(m.CellId, Square));
                Assert.All(pair, m => Assert.True(m.Buffs.TieneEstado(Invulnerable) && m.Buffs.TieneEstado(Shielded)));
                Assert.All(Square, c => Assert.Contains(c, MapManager.GetFightWalkable(fight)));
            }
            finally { Forget(); }
        }

        /// <summary>
        /// The pair still standing when the third round comes: 33604 g1 kills «a,A» over the square,
        /// both sides, so the two prisoners die and the pair with them (the guide: «S'il reste un
        /// monstre quand Zuhul joue son troisième tour de jeu, alors les deux personnages sont OS»).
        /// </summary>
        [Fact]
        public async Task The_prisoners_die_on_the_third_round_while_the_pair_stands()
        {
            WriteRows();
            try
            {
                var (fight, _, players) = await StartAsync();
                var pair = Pair(fight);
                await PlayThroughAsync(fight, 2);
                Assert.All(players, p => Assert.True(p.IsAlive));
                await PlayThroughAsync(fight, 3);
                Assert.True(players[0].IsAlive);
                Assert.False(players[1].IsAlive);
                Assert.False(players[2].IsAlive);
                Assert.All(pair, m => Assert.False(m.IsAlive));
            }
            finally { Forget(); }
        }

        /// <summary>
        /// The prison is barred both ways while it lies: 33376 o5/o6 lay it as two prison glyphs (4040)
        /// with dice 0/0, which the client keeps as «no entry, no exit» (CellMarkData's
        /// m_forbiddenEntryPrisonIds / m_forbiddenExitPrisonIds). Live, a prisoner walked 144 -> 170 and
        /// struck the Dard from outside, and nothing kept the one outside from walking in.
        /// </summary>
        [Fact]
        public async Task Nobody_walks_out_of_the_prison_nor_into_it()
        {
            WriteRows();
            try
            {
                var (fight, _, players) = await StartAsync();
                var pair = Pair(fight);
                var prisoners = players.Where(p => p.Buffs.TieneEstado(Prisoner)).ToList();
                Assert.Equal(2, prisoners.Count);
                // Laid out so that nobody holds anybody back: the pair in the far corner of the
                // square, a prisoner on 129 beside the board's 143, the one outside on 157 beside 144.
                pair[0].CellId = 102; pair[1].CellId = 117;
                prisoners[0].CellId = 129; prisoners[1].CellId = 158;
                players[0].CellId = 157;

                var session = Server.Network.GameSession.SinSocket();
                Assert.False(await FightHandler.TestWalkAsync(session, fight, players[0], 144));
                Assert.Equal(157, players[0].CellId);
                Assert.False(await FightHandler.TestWalkAsync(session, fight, prisoners[0], 143));
                Assert.Equal(129, prisoners[0].CellId);
                // Inside, he walks as he likes.
                Assert.True(await FightHandler.TestWalkAsync(session, fight, prisoners[0], 144));
                Assert.Equal(144, prisoners[0].CellId);
            }
            finally { Forget(); }
        }

        /// <summary>
        /// A push does not take a prisoner across the border either: it stops on it as on an obstacle.
        /// No spell the client lets past a prison (ignorePrisonGlyph) pushes or pulls.
        /// </summary>
        [Fact]
        public async Task A_push_stops_at_the_prison_s_border()
        {
            WriteRows();
            try
            {
                var (fight, _, players) = await StartAsync();
                var pair = Pair(fight);
                var prisoners = players.Where(p => p.Buffs.TieneEstado(Prisoner)).ToList();
                pair[0].CellId = 116; pair[1].CellId = 117;
                prisoners[0].CellId = 129; prisoners[1].CellId = 158;
                await FightHandler.AplicarEfectosAsync(null, fight, pair[0], 1, 1, prisoners[0], EffectEngine.AlLanzar,
                    prisoners[0].CellId, tirada: new[] { new SpellEffect { EffectId = 5, DiceNum = 3, TargetMask = "a,A", Triggers = "I" } });
                Assert.Contains(prisoners[0].CellId, Square);
            }
            finally { Forget(); }
        }

        /// <summary>
        /// Nobody stands on a big body's cells (Zuhul's 33182 band, 2191): the harness's walk kept to
        /// fighters' own cells and walked a player onto 159, and 33377's «a,A» on the cell of the one
        /// standing there reached Zuhul too -- he teleported himself into his prison and his own 33604
        /// killed him two rounds later (live fight, round 9). A push stops against the body too.
        /// </summary>
        [Fact]
        public async Task Nobody_is_walked_or_pushed_onto_zuhul_s_body()
        {
            WriteRows();
            try
            {
                var fight = new FightInstance(1, Summit, ZuhulBoard);
                var zuhul = new Fighter
                {
                    Id = -1, TeamId = 1, CellId = ZuhulPost, IsMonster = true, MonsterId = 8427, Level = 200,
                    MaxHP = 100000, CurrentHP = 100000, MaxAP = 20, CurrentAP = 20, MaxMP = 0, CurrentMP = 0,
                };
                zuhul.ExtraCells.Add(159);
                var walker = Player(10, 173, 30000);
                var pusher = Player(11, 186, 30000);
                fight.AddPlayer(walker); fight.AddPlayer(pusher);
                fight.AddOpponent(zuhul);
                fight.StartFight();

                Assert.False(await FightHandler.TestWalkAsync(Server.Network.GameSession.SinSocket(), fight, walker, 159));
                Assert.Equal(173, walker.CellId);
                await FightHandler.AplicarEfectosAsync(null, fight, pusher, 1, 1, walker, EffectEngine.AlLanzar,
                    walker.CellId, tirada: new[] { new SpellEffect { EffectId = 5, DiceNum = 3, TargetMask = "a,A", Triggers = "I" } });
                Assert.NotEqual(159, walker.CellId);
            }
            finally { Forget(); }
        }

        /// <summary>
        /// The one left outside walks onto the blue glyph (33380, one of its cells at random), which
        /// takes the pair's 56 off (33674: 951 56 on «E7308»); the prisoners kill the pair and come
        /// out beside 157, the square is off the board again, and the third round kills nobody.
        /// </summary>
        [Fact]
        public async Task Killing_the_pair_frees_the_prisoners_and_closes_the_prison()
        {
            WriteRows();
            try
            {
                var (fight, zuhul, players) = await StartAsync();
                var pair = Pair(fight);
                Assert.Equal(2, pair.Count);
                var glyph = Assert.Single(fight.Glifos, g => g.Hechizo == 33380);
                int glyphCell = Assert.Single(glyph.Casillas);
                // From the cell beside it, as the glyph is anywhere in the middle of the board.
                var ground = MapManager.GetFightWalkable(fight);
                players[0].MoverA(MapGeometry.GetNeighbors(glyphCell).First(c => ground.Contains(c) && fight.Todos.All(f => f.CellId != c)));
                Assert.True(await FightHandler.TestWalkAsync(Server.Network.GameSession.SinSocket(), fight, players[0], glyphCell));
                Assert.Equal(glyphCell, players[0].CellId);
                Assert.All(pair, m => Assert.False(m.Buffs.TieneEstado(Invulnerable)));
                foreach (var m in pair)
                {
                    await FightHandler.HurtAsync(null, fight, players[1], 1, 1, m, m.CellId, tirada: new[] { Huge });
                    Assert.False(m.IsAlive);
                }

                Assert.All(players.Skip(1), p =>
                {
                    Assert.DoesNotContain(p.CellId, Square);
                    Assert.True(MapGeometry.Distance(p.CellId, PrisonExit) <= 2);
                });
                Assert.DoesNotContain(MapManager.GetFightWalkable(fight), c => Square.Contains(c));

                await PlayThroughAsync(fight, 3);
                Assert.All(players, p => Assert.True(p.IsAlive));
            }
            finally { Forget(); }
        }

        /// <summary>A spell no client level lets through a prison's walls (not in the fixture's list).</summary>
        private const int Walled = 990301;

        /// <summary>A state an area row puts on whoever it reaches, to see whom it reached.</summary>
        private const int Reached = 990302;

        private static SpellEffect OnEveryEnemy => new()
        {
            EffectId = EffectSupport.AddState, Value = Reached, Duration = 2, TargetMask = "A", Triggers = "I",
            Forma = 'C', Tamano = 63,
        };

        /// <summary>
        /// The square bars spells both ways too (33376's 4040 rows, spell rule 0: the client's
        /// m_forbiddenSpellCastIntoPrisonIds and ...OutOfPrisonIds): no cast at a prisoner from the
        /// board nor at the board from the square, and an area leaves out the cells across the wall
        /// from its caster -- Zuhul's blows on «A» reached the two shut in it live. The levels the
        /// client marks ignorePrisonGlyph go through: the kill of the square (33604) and the rest of
        /// its machinery.
        /// </summary>
        [Fact]
        public async Task No_spell_crosses_the_prison_s_walls_but_its_own_machinery()
        {
            WriteRows();
            try
            {
                var (fight, zuhul, players) = await StartAsync();
                var pair = Pair(fight);
                var prisoners = players.Where(p => p.Buffs.TieneEstado(Prisoner)).ToList();
                pair[0].CellId = 102; pair[1].CellId = 117;
                prisoners[0].CellId = 129; prisoners[1].CellId = 158;
                players[0].CellId = 157;

                Assert.False(FightPrisons.MayCast(fight, Walled, 1, players[0].CellId, prisoners[0].CellId));
                Assert.False(FightPrisons.MayCast(fight, Walled, 1, prisoners[0].CellId, players[0].CellId));
                Assert.False(FightPrisons.MayCast(fight, Walled, 1, zuhul.CellId, prisoners[1].CellId));
                Assert.True(FightPrisons.MayCast(fight, Walled, 1, prisoners[0].CellId, pair[0].CellId));
                Assert.True(FightPrisons.MayCast(fight, 33604, 1, zuhul.CellId, prisoners[0].CellId));

                await FightHandler.AplicarEfectosAsync(null, fight, zuhul, Walled, 1, zuhul, EffectEngine.AlLanzar,
                    zuhul.CellId, tirada: new[] { OnEveryEnemy });
                Assert.True(players[0].Buffs.TieneEstado(Reached));
                Assert.All(prisoners, p => Assert.False(p.Buffs.TieneEstado(Reached)));

                await FightHandler.AplicarEfectosAsync(null, fight, zuhul, 33604, 1, zuhul, EffectEngine.AlLanzar,
                    zuhul.CellId, tirada: new[] { OnEveryEnemy });
                Assert.All(prisoners, p => Assert.True(p.Buffs.TieneEstado(Reached)));
            }
            finally { Forget(); }
        }

        private static Glifo Prison(int id, int walking, int spells, params int[] cells)
            => new(-1, cells, 33148, 1, 0, -1, "a,A", Disparo.AlPisar)
               {
                   Id = id, Tipo = EffectSupport.PrisonGlyph, PrisonWalking = walking, PrisonSpells = spells,
               };

        /// <summary>
        /// A prison's one-way rules, as the client fills its cells from them (gbc.bjct..bjcy): walking
        /// 1 bars the way out and 2 the way in, spells 1 the casts in and 2 the casts out. Zuhul's
        /// Ébène rupture (33148 o12/o13, dice 1/2) splits the board in two halves nobody walks out of
        /// nor casts out of.
        /// </summary>
        [Fact]
        public void A_one_way_prison_keeps_its_own_way()
        {
            var noWayOut = new List<Glifo> { Prison(1, FightPrisons.OutOrInto, FightPrisons.InOrOutOf, 100, 101) };
            Assert.False(FightPrisons.MayWalk(noWayOut, 100, 200));
            Assert.True(FightPrisons.MayWalk(noWayOut, 200, 100));
            Assert.True(FightPrisons.MayWalk(noWayOut, 100, 101));
            Assert.False(FightPrisons.SpellCrosses(noWayOut, 100, 200));
            Assert.True(FightPrisons.SpellCrosses(noWayOut, 200, 100));

            var noWayIn = new List<Glifo> { Prison(1, FightPrisons.InOrOutOf, FightPrisons.OutOrInto, 100, 101) };
            Assert.True(FightPrisons.MayWalk(noWayIn, 100, 200));
            Assert.False(FightPrisons.MayWalk(noWayIn, 200, 100));
            Assert.True(FightPrisons.SpellCrosses(noWayIn, 100, 200));
            Assert.False(FightPrisons.SpellCrosses(noWayIn, 200, 100));

            // The rupture's two halves: from one half to the other is out of the first.
            var halves = new List<Glifo>
            {
                Prison(1, FightPrisons.OutOrInto, FightPrisons.InOrOutOf, 100, 101),
                Prison(2, FightPrisons.OutOrInto, FightPrisons.InOrOutOf, 200, 201),
            };
            Assert.False(FightPrisons.MayWalk(halves, 101, 200));
            Assert.False(FightPrisons.SpellCrosses(halves, 201, 100));
            Assert.True(FightPrisons.SpellCrosses(halves, 300, 100));
        }

        /// <summary>A spell standing for 33170 g2's last row, and the one it casts.</summary>
        private const int RuptureEnd = 990303, CycleStart = 990304;

        /// <summary>
        /// The Matrix comes once when the Ébène rupture ends: 33170 g2 casts the cycle again
        /// («792 33357-2 under TB, delay 1, trigger duration 1», 33357 g2 casting 33375, the Matrix,
        /// at once). The rupture ends when its second Vestige dies, in a player's turn after
        /// Zuhul's: the row's hook was held through Zuhul's turn of the round after next as well,
        /// went off at that turn start too, and the live summit fight had the Matrix in rounds 7
        /// and 8, a second square laid while the first stood.
        /// </summary>
        [Fact]
        public void The_matrix_comes_once_when_the_ebony_rupture_ends()
        {
            SpellEffects.Write(RuptureEnd, 1,
                "[{\"effectUid\":990303,\"effectId\":792,\"order\":0,\"targetMask\":\"C\",\"duration\":0,\"delay\":1," +
                "\"triggers\":\"TB\",\"effectTriggerDuration\":1,\"diceNum\":" + CycleStart + ",\"diceSide\":1,\"value\":999," +
                "\"zoneDescr\":{\"cellIds\":[],\"shape\":80,\"param1\":1,\"param2\":0}}]");
            SpellEffects.Write(CycleStart, 1, "[]");
            try
            {
                var fight = new FightInstance(1, Summit, ZuhulBoard);
                var zuhul = new Fighter
                {
                    Id = -1, TeamId = 1, CellId = ZuhulPost, IsMonster = true, MonsterId = 8427, Level = 200,
                    MaxHP = 100000, CurrentHP = 100000, MaxAP = 20, CurrentAP = 20, MaxMP = 0, CurrentMP = 0,
                };
                var player = Player(10, 445, 30000);
                fight.AddOpponent(zuhul); fight.AddPlayer(player);
                fight.StartFight();
                int round = fight.RoundNumber;

                // Off the Vestige's death, in the player's turn after Zuhul's.
                var outcomes = EffectEngine.Resolver(fight, zuhul, RuptureEnd, 1, zuhul, EffectEngine.AlLanzar, round,
                                                     celdaApuntada: zuhul.CellId);
                FightHandler.EngancharLoPendiente(outcomes, RuptureEnd, 1, zuhul.Id, round, offATrigger: true,
                                                  inItsCastersTurn: false, afterItsCastersTurn: true);
                var hook = Assert.Single(zuhul.Buffs.ActiveSpells, h => h.Hechizo == RuptureEnd && h.Filas != null);

                // Zuhul's turn start of the next round: it goes off there.
                AdvanceTo(fight, zuhul, round + 1);
                FightHandler.TurnStartSweep(fight, zuhul);
                Assert.Contains(hook, zuhul.Buffs.ActiveSpells);
                Assert.True(hook.Vivo(round + 1));

                // And his turn start of the round after: gone before the turn's hooks go off.
                AdvanceTo(fight, zuhul, round + 2);
                FightHandler.TurnStartSweep(fight, zuhul);
                Assert.DoesNotContain(hook, zuhul.Buffs.ActiveSpells);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        private static void AdvanceTo(FightInstance fight, Fighter who, int round)
        {
            for (int turn = 0; turn < 40 && !(fight.RoundNumber == round && fight.CurrentFighter == who); turn++)
                fight.NextTurn();
            Assert.Equal(round, fight.RoundNumber);
            Assert.Same(who, fight.CurrentFighter);
        }
    }
}
