using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Class spells reported from play: the Xelor's Teleportation on turn 1, Desecamiento's
    /// bounce off the Xelor's accomplice, and the Forgelance walking into its lance's aura.
    /// </summary>
    [Collection("MapManager")]
    public sealed class ReportedClassSpellTests
    {
        private const long Xelor = 990_019_101, Forge = 990_019_102, Foe = 990_019_103;
        private const int Teleportation = 13249, Telefrag = 13265, TeleportationStart = 23704;
        private const int Desecamiento = 13284, DesecamientoBounce = 30962, BounceMark = 6140, Accomplice = 5144;
        private const int Lanzapiedras = 23719, ForgelanceHeritage = 24387, NearLance = 3589, Disarmed = 3361;

        private static ConcurrentDictionary<long, FightInstance> Active
            => (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        private static Fighter Person(long id, int breed, int cell, int team = 0) => new()
        {
            Id = id, Breed = breed, CellId = cell, TeamId = team, Level = 200, MaxHP = 4000, CurrentHP = 4000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = team == 0 ? 9000 : 1,
        };

        private static Fighter Monster(long id, int cell) => new()
        {
            Id = id, IsMonster = true, MonsterId = 494, CellId = cell, TeamId = 1, Level = 50,
            MaxHP = 900, CurrentHP = 900, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
        };

        // ─── 1. Teleportation: InitialCooldown 1 on every grade ─────────────────────────────

        /// <summary>
        /// The tooltip's «initial cooldown» is the grade's InitialCooldown (13249: 1 on grades 1-3).
        /// The fight start sets it on every spell of the bar, and the cast is refused until the
        /// owner's first turn has ended.
        /// </summary>
        [Fact]
        public async Task Teleportation_is_born_waiting_and_refused_on_the_first_turn()
        {
            if (FightHandler.LimitesDeGrado(Teleportation, 1).LevelId == 0) return;   // no world base
            Assert.Equal(1, FightHandler.LimitesDeGrado(Teleportation, 1).EsperaInicial);

            long map = CharacterCreationHandler.StartingMap;
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            var floor = MapManager.GetFightWalkable(map);
            Assert.NotNull(floor);
            int from = floor!.OrderBy(c => c).First(c => Neighbour(floor, c, 2, 0) >= 0);
            int aim = Neighbour(floor, from, 2, 0);
            int far = floor.OrderByDescending(c => MapGeometry.Distance(from, c)).First();

            var fight = new FightInstance(990_019_1, map);
            var xelor = Person(Xelor, 5, from);
            xelor.GrantedSpells.Add((Teleportation, 1));
            fight.AddPlayer(xelor);
            fight.AddMonster(Monster(-1, far));
            xelor.CellId = from;
            Active[fight.FightId] = fight;

            await using var pipe = await ClientPipe.OpenAsync(8_900_019_101, Xelor, map, "Xelor");
            try
            {
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.FightId = fight.FightId;
                pipe.Session.State.CharacterLevel = 200;
                pipe.Session.State.Breed = 5;
                using (SessionContext.Push(pipe.Session))
                    await FightHandler.InTurnAsync(fight, () => FightHandler.StartFightAsync(fight));

                Assert.Equal(1, xelor.Recarga.GetValueOrDefault(Teleportation));
                Assert.Same(xelor, fight.CurrentFighter);
                Assert.Equal(1, fight.RoundNumber);

                int ap = xelor.CurrentAP;
                using (SessionContext.Push(pipe.Session))
                    await FightHandler.CastAsync(pipe.Session.Stream, fight, aim, Teleportation);
                Assert.Equal(ap, xelor.CurrentAP);
                Assert.Equal(from, xelor.CellId);
            }
            finally { Active.TryRemove(fight.FightId, out _); }
        }

        /// <summary>
        /// The one thing that frees Teleportation early is a telefrag: Telefrag (13265) casts 13263,
        /// «1045: Teleportation's cooldown to 0», on a Xelor in state 3461 and NOT in 2918. Both come
        /// from the initial spell 23704 at the fight's start, 2918 for one turn: a telefrag of the
        /// first turn leaves the initial cooldown alone, one of a later turn resets it.
        /// </summary>
        [Fact]
        public async Task A_first_turn_telefrag_keeps_the_initial_cooldown()
        {
            if (FightHandler.LimitesDeGrado(TeleportationStart, 1).LevelId == 0) return;   // no world base
            var xelor = Person(Xelor, 5, 300);
            var fight = new FightInstance(990_019_2, 990_019_002);
            fight.AddPlayer(xelor); xelor.CellId = 300;
            fight.AddMonster(Monster(-1, 330));
            await FightHandler.AplicarEfectosAsync(null, fight, xelor, TeleportationStart, 1, xelor,
                EffectEngine.AlLanzar, xelor.CellId);
            Assert.True(xelor.Buffs.TieneEstado(2918));
            Assert.True(xelor.Buffs.TieneEstado(3461));
            xelor.Recarga[Teleportation] = 1;

            await FightHandler.AplicarEfectosAsync(null, fight, xelor, Telefrag, 1, xelor,
                EffectEngine.AlLanzar, xelor.CellId);
            Assert.Equal(1, xelor.Recarga[Teleportation]);

            xelor.Buffs.QuitarEstadoConEmbrujos(2918);
            await FightHandler.AplicarEfectosAsync(null, fight, xelor, Telefrag, 1, xelor,
                EffectEngine.AlLanzar, xelor.CellId);
            Assert.Equal(0, xelor.Recarga[Teleportation]);
        }

        // ─── 2. Desecamiento off the accomplice ──────────────────────────────────────────────

        /// <summary>
        /// Desecamiento (13284 grade 1) aimed at the Xelor's accomplice (5144): its 2160 bounces to
        /// the nearest fighter within two cells, 30962 at grade 1 marks him (6140) and burns him in
        /// air. The client previews it on the board it holds, so the marks must be gone from it
        /// once the cast is over (the root's last «951 6140 on the whole board»): a mark left on a
        /// fighter would keep every later bounce, and its preview, off him.
        /// </summary>
        [Fact]
        public async Task Desecamiento_bounces_off_the_accomplice_and_leaves_no_mark()
        {
            if (FightHandler.LimitesDeGrado(DesecamientoBounce, 1).LevelId == 0) return;   // no world base
            var xelor = Person(Xelor, 5, 300);
            var (x, y) = MapGeometry.CellToPoint(300);
            var accomplice = new Fighter { Id = -9, IsMonster = true, MonsterId = Accomplice, TeamId = 0, Level = 200,
                MaxHP = 1000, CurrentHP = 1000, Invocador = Xelor, CellId = MapGeometry.PointToCell(x + 3, y) };
            var enemy = Monster(-1, MapGeometry.PointToCell(x + 4, y));
            var fight = new FightInstance(990_019_3, 990_019_003);
            fight.AddPlayer(xelor); xelor.CellId = 300;
            int cell = accomplice.CellId; fight.Invocar(accomplice, xelor); accomplice.CellId = cell;
            cell = enemy.CellId; fight.AddMonster(enemy); enemy.CellId = cell;

            await using var wire = await PortalTests.Wire.Open(Xelor);
            await FightHandler.AplicarEfectosAsync(wire.Session.Stream, fight, xelor, Desecamiento, 1, accomplice,
                EffectEngine.AlLanzar, accomplice.CellId);

            Assert.True(enemy.CurrentHP < enemy.MaxHP, "the bounce did not burn the enemy");
            Assert.Equal(accomplice.MaxHP, accomplice.CurrentHP);
            Assert.DoesNotContain(fight.Todos, f => f.Buffs.TieneEstado(BounceMark));
        }

        // ─── 4. The Rogue's bomb network ─────────────────────────────────────────────────────

        /// <summary>
        /// Detonador (13432 grade 3) on the first of three walled Explobombas (3112, grade 3): the
        /// whole network goes off, each bomb from its own cell in its own circle of two. An enemy
        /// two cells from the first bomb and five from the next takes the first explosion alone.
        /// </summary>
        [Fact]
        public void A_bomb_network_hurts_only_whom_each_explosion_reaches()
        {
            const int Detonador = 13432, Explobomba = 3112;
            if (FightHandler.LimitesDeGrado(Detonador, 3).LevelId == 0) return;   // no world base
            var fight = new FightInstance(990_019_6, 990_019_006);
            var rogue = Person(990_019_104, 18, 20);
            fight.AddPlayer(rogue); rogue.CellId = 20;
            var (x, y) = MapGeometry.CellToPoint(200);
            var bombs = new List<Fighter>();
            for (int i = 0; i < 3; i++)
            {
                var bomb = new Fighter { Id = -2 - i, TeamId = 0, IsMonster = true, MonsterId = Explobomba, GradeIndex = 3,
                    Invocador = rogue.Id, JuegaTurno = false, MaxHP = 500, CurrentHP = 500,
                    CellId = MapGeometry.PointToCell(x, y + i * 3) };
                bombs.Add(bomb);
                int at = bomb.CellId; fight.AddPlayer(bomb); bomb.CellId = at;
            }
            var enemy = Monster(-1, MapGeometry.PointToCell(x, y - 2));
            int cell = enemy.CellId; fight.AddMonster(enemy); enemy.CellId = cell;
            Assert.Equal(2, MapGeometry.Distance(enemy.CellId, bombs[0].CellId));
            Assert.True(MapGeometry.Distance(enemy.CellId, bombs[1].CellId) > 2);

            var outcomes = EffectEngine.Resolver(fight, rogue, Detonador, 3, bombs[0], EffectEngine.AlLanzar,
                fight.RoundNumber, celdaApuntada: bombs[0].CellId);

            Assert.All(bombs, bomb => Assert.Contains(outcomes, o => o.Fulmina && o.Sobre == bomb));
            var hits = outcomes.Where(o => o.Sobre == enemy && o.Efecto is { EffectId: >= 96 and <= 100 }).ToList();
            Assert.Single(hits);
            Assert.Same(bombs[0], hits[0].Caster);
        }

        // ─── 5. The Forgelance walking into its lance's aura ─────────────────────────────────

        /// <summary>
        /// Lanzapiedras (23719) thrown three cells away lays the Immortal Lance (7139) and its aura
        /// (24391 grade 2, a 3x3 square). Walking into the square gives the green «near the lance»
        /// state (3589) that lets the next spell take the lance back; walking out takes it away.
        /// </summary>
        [Fact]
        public async Task Walking_into_the_thrown_lances_aura_gives_the_near_state()
        {
            if (FightHandler.LimitesDeGrado(Lanzapiedras, 1).LevelId == 0) return;   // no world base
            long map = CharacterCreationHandler.StartingMap;
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            var floor = MapManager.GetFightWalkable(map);
            Assert.NotNull(floor);
            // Five cells in a row: the Forgelance on the first, the lance on the fifth.
            int from = floor!.OrderBy(c => c).First(c => Enumerable.Range(1, 4).All(i => Neighbour(floor, c, i, 0) >= 0));
            int lanceCell = Neighbour(floor, from, 4, 0), beside = Neighbour(floor, from, 3, 0);
            int far = floor.OrderByDescending(c => MapGeometry.Distance(from, c)).First();

            var fight = new FightInstance(990_019_4, map);
            var forge = Person(Forge, 20, from);
            var foe = Monster(-1, far);
            fight.AddPlayer(forge);
            fight.AddMonster(foe);
            forge.CellId = from; foe.CellId = far;
            fight.StartFight();
            Assert.Same(forge, fight.CurrentFighter);
            Active[fight.FightId] = fight;

            await using var pipe = await ClientPipe.OpenAsync(8_900_019_102, Forge, map, "Forja");
            try
            {
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.FightId = fight.FightId;
                var stream = pipe.Session.Stream;
                forge.Buffs.PonerActitud(ForgelanceHeritage);
                await FightHandler.AplicarEfectosAsync(stream, fight, forge, ForgelanceHeritage, 1, forge,
                    EffectEngine.AlLanzar, forge.CellId);
                await FightHandler.AplicarEfectosAsync(stream, fight, forge, Lanzapiedras, 1, null,
                    EffectEngine.AlLanzar, lanceCell, orderedForgelance: true);
                var lance = ForgelanceCombat.OwnLance(fight, forge);
                Assert.NotNull(lance);
                Assert.Equal(lanceCell, lance!.CellId);
                Assert.True(forge.Buffs.TieneEstado(Disarmed));
                Assert.False(forge.Buffs.TieneEstado(NearLance));

                var walk = new MapMovementRequest(map,
                    SimulatedPlayer.Corners(Enumerable.Range(0, 4).Select(i => Neighbour(floor, from, i, 0)).ToArray())
                        .Select(key => (int)key).ToArray(), false);
                using (var turn = await pipe.Session.EnterTurnAsync())
                    Assert.True(await MovementDispatch.TryHandleAsync(pipe.Session, new(walk, 1)));

                Assert.Equal(beside, forge.CellId);
                Assert.True(forge.Buffs.TieneEstado(NearLance), "walking into the aura gave no 3589");
            }
            finally { Active.TryRemove(fight.FightId, out _); }
        }

        /// <summary>
        /// Out of the aura the Disarmed state's «EOFF 3589» locks the lance spells (24591: their
        /// cooldown to 63); back in, «EON 3589» takes the lock off. Laid under his feet, walked
        /// away from and walked back into, the lance must leave him as he was when it was laid.
        /// </summary>
        [Fact]
        public async Task Walking_out_of_and_back_into_the_aura_locks_and_frees_the_lance_spells()
        {
            if (FightHandler.LimitesDeGrado(Lanzapiedras, 1).LevelId == 0) return;   // no world base
            long map = CharacterCreationHandler.StartingMap;
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            var floor = MapManager.GetFightWalkable(map);
            Assert.NotNull(floor);
            // Six cells in a row: the lance on the second, the Forgelance on the third.
            int c0 = floor!.OrderBy(c => c).First(c => Enumerable.Range(1, 5).All(i => Neighbour(floor, c, i, 0) >= 0));
            int Cell(int i) => Neighbour(floor, c0, i, 0);
            int far = floor.OrderByDescending(c => MapGeometry.Distance(c0, c)).First();

            var fight = new FightInstance(990_019_5, map);
            var forge = Person(Forge, 20, Cell(2));
            var foe = Monster(-1, far);
            fight.AddPlayer(forge);
            fight.AddMonster(foe);
            forge.CellId = Cell(2); foe.CellId = far;
            fight.StartFight();
            Active[fight.FightId] = fight;

            await using var pipe = await ClientPipe.OpenAsync(8_900_019_103, Forge, map, "Forja");
            try
            {
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.FightId = fight.FightId;
                var stream = pipe.Session.Stream;
                forge.Buffs.PonerActitud(ForgelanceHeritage);
                await FightHandler.AplicarEfectosAsync(stream, fight, forge, ForgelanceHeritage, 1, forge,
                    EffectEngine.AlLanzar, forge.CellId);
                await FightHandler.AplicarEfectosAsync(stream, fight, forge, Lanzapiedras, 1, null,
                    EffectEngine.AlLanzar, Cell(1), orderedForgelance: true);
                Assert.True(forge.Buffs.TieneEstado(NearLance));
                var laid = Locks(forge);

                await Walk(pipe, map, Cell(2), Cell(3), Cell(4), Cell(5));
                Assert.False(forge.Buffs.TieneEstado(NearLance));
                Assert.NotEmpty(Locks(forge));

                await Walk(pipe, map, Cell(5), Cell(4), Cell(3), Cell(2));
                Assert.Equal(Cell(2), forge.CellId);
                Assert.True(forge.Buffs.TieneEstado(NearLance), "walking back into the aura gave no 3589");
                Assert.Equal(laid, Locks(forge));
            }
            finally { Active.TryRemove(fight.FightId, out _); }

            static List<int> Locks(Fighter who) => who.Buffs.Puestos.Where(b => b.HechizoOrigen == 24591)
                .Select(b => b.EffectId).OrderBy(e => e).ToList();
        }

        private static async Task Walk(ClientPipe pipe, long map, params int[] path)
        {
            var walk = new MapMovementRequest(map, SimulatedPlayer.Corners(path).Select(key => (int)key).ToArray(), false);
            using var turn = await pipe.Session.EnterTurnAsync();
            Assert.True(await MovementDispatch.TryHandleAsync(pipe.Session, new(walk, 1)));
        }

        private static int Neighbour(IReadOnlySet<int> floor, int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            int other = MapGeometry.PointToCell(x + dx, y + dy);
            return other >= 0 && floor.Contains(other) ? other : -1;
        }
    }
}
