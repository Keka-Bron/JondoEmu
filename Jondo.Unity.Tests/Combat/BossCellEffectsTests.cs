using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The bosses' cell effects of the 3.8 data, on the rows of the spells that use them: the
    /// relative zone ('c'), the marks that only show (4040, 4074) and their dispels (2048, 2118),
    /// the cells off the board (4075/4076), the body's cells left to the panel (2191/2193), the facing teleport
    /// (4080), "follow the target" (2187), the spell immunity (1044), the counter going down
    /// (CTD) and the percentages of characteristics (2804, 2834-2841, 2848, 2868, 4041), with the
    /// look row 149 under "c,f". A row the loaded data does not have leaves its test with
    /// nothing to check: most of them are in the 3.8 data alone.
    /// </summary>
    [Collection("MapManager")]
    public class BossCellEffectsTests
    {
        private static Fighter Fighter(long id, int team, int cell, int monster = 0) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3,
            IsMonster = monster > 0, MonsterId = monster,
        };

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        /// <summary>The <paramref name="nth"/> row of one effect in a spell grade, or null when the data has none.</summary>
        private static SpellEffect Row(int spell, int grade, int effect, int nth = 0)
            => SpellEffects.De(spell, grade).Where(r => r.EffectId == effect).Skip(nth).FirstOrDefault();

        private static List<Outcome> Resolve(FightInstance fight, Fighter caster, Fighter target, int spell, int grade,
                                             SpellEffect row, int aimed)
            => EffectEngine.ResolveEffects(fight, caster, spell, grade, target, EffectEngine.AlLanzar, fight.RoundNumber,
                                           new[] { row }, aimedCell: aimed);

        /// <summary>A hundred of earth damage, as DamagePercentageTests casts it.</summary>
        private static readonly SpellEffect Hundred = new()
        {
            EffectId = 97, EffectUid = 900101, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
        };

        private static async Task<int> Blow(FightInstance fight, Fighter caster, Fighter target)
        {
            int before = target.CurrentHP;
            await FightHandler.HurtAsync(null, fight, caster, 1, 1, target, target.CellId, tirada: new[] { Hundred });
            int taken = before - target.CurrentHP;
            target.CurrentHP = before;
            return taken;
        }

        // ─── Zone 'c' ───

        /// <summary>
        /// The client's relative zone (dzl.vbm): pairs of steps from the centre, written for one
        /// way and turned a quarter at a time to the way of the cast; written for no way (-1), as
        /// 227 of the 246 rows are, never turned.
        /// </summary>
        [Fact]
        public void A_relative_zone_turns_with_the_way_of_the_cast()
        {
            const int centre = 300;
            var (x, y) = MapGeometry.CellToPoint(centre);
            int ahead = MapGeometry.PointToCell(x + 1, y);
            int behind = MapGeometry.PointToCell(x, y + 2);   // cast from here, the way is (0,-1): way 3

            Assert.Equal(new[] { ahead }, Zone.RelativeCells(centre, centre, new[] { 1, 0 }, writtenFor: 1, facing: 1));
            Assert.Equal(new[] { MapGeometry.PointToCell(x, y - 1) }, Zone.RelativeCells(behind, centre, new[] { 1, 0 }, 1, -1));
            Assert.Equal(new[] { ahead }, Zone.RelativeCells(behind, centre, new[] { 1, 0 }, -1, -1));
            Assert.Empty(Zone.RelativeCells(centre, centre, new[] { 40, 40 }, -1, -1));
            Assert.True(Zone.IsKnown(Zone.Relative));
        }

        /// <summary>
        /// The "[!] Dard Manager" (33770): from cell 153 each grade's 'c' kill zone (141) takes in
        /// the three cells the same grade's ';' rows cast it on next (2960 at 155, 171, 213 for
        /// grade 2; 478, 436, 424; 501, 459, 443).
        /// </summary>
        [Fact]
        public void The_dard_manager_s_relative_zones_take_in_its_own_fixed_cells()
        {
            for (int grade = 2; grade <= 4; grade++)
            {
                var kill = SpellEffects.De(33770, grade).FirstOrDefault(r => r.Forma == Zone.Relative);
                if (kill == null) return;
                Assert.Equal(-1, kill.RelativeWrittenFor);
                Assert.Equal(24, kill.RelativeOffsets.Count);
                Assert.Empty(kill.CeldasFijas);

                var cells = EffectEngine.CasillasDelEfecto(kill, 153, 153, facing: 5);
                Assert.Equal(12, cells.Count);
                var fixedCells = SpellEffects.De(33770, grade).Where(r => r.EffectId == 2960 && r.Forma == ';')
                                             .SelectMany(r => r.CeldasFijas).ToList();
                Assert.Equal(3, fixedCells.Count);
                Assert.All(fixedCells, c => Assert.Contains(c, cells));
            }
        }

        /// <summary>
        /// Trituración (33187), the Dard's kill lines: its three 'c' rows are written for ways 5, 7
        /// and 1, and from the posts its Túnel (33279-33281, 4080) takes it to -- 545, 518, 126 --
        /// facing those ways, each one lies whole on the board.
        /// </summary>
        [Fact]
        public void The_dard_s_kill_lines_lie_on_the_board_from_their_posts()
        {
            var rows = SpellEffects.De(33187, 1).Where(r => r.Forma == Zone.Relative).ToList();
            if (rows.Count == 0) return;
            foreach (var (way, post) in new[] { (5, 545), (7, 518), (1, 126) })
            {
                var row = Assert.Single(rows, r => r.RelativeWrittenFor == way);
                var cells = EffectEngine.CasillasDelEfecto(row, post, post, facing: way);
                Assert.Equal(27, cells.Count);
                Assert.All(cells, c => Assert.True(MapGeometry.IsValid(c)));
            }
        }

        // ─── 4080 ───

        /// <summary>
        /// Túnel (33279 grades 7 and 8): the Dard goes to the aimed post and faces the die's way,
        /// so the kill line written for that way is the one that lands on the board.
        /// </summary>
        [Fact]
        public void The_tunnel_takes_the_dard_to_its_post_facing_the_die_s_way()
        {
            var row = Row(33279, 7, EffectSupport.TeleportFacing);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var dard = Fighter(-1, 1, 300, 5000);
            var foe = Fighter(1, 0, 400);
            fight.AddOpponent(dard); fight.AddPlayer(foe);

            var moved = Assert.Single(Resolve(fight, dard, dard, 33279, 7, row, 545));
            Assert.Equal(545, dard.CellId);
            Assert.Equal(row.DiceSide, dard.LastFacing);
            Assert.Equal((300, 545), (moved.CasillaDesde, moved.CasillaHasta));

            // A post somebody stands on is not taken.
            Assert.Empty(Resolve(fight, dard, dard, 33279, 7, row, foe.CellId));
            Assert.Equal(545, dard.CellId);
        }

        // ─── 4040, 4074, 2048 ───

        /// <summary>
        /// The Jail Manager's (31992 grade 1) prison glyph: its sixteen fixed cells, its value, a
        /// mark that casts nothing, and drawn as a prison glyph.
        /// </summary>
        [Fact]
        public void The_jail_manager_lays_a_prison_glyph_that_fires_nothing()
        {
            foreach (var (spell, grade) in new[] { (31992, 1), (33148, 1) })
            {
                var row = Row(spell, grade, EffectSupport.PrisonGlyph);
                if (row == null) continue;
                var fight = new FightInstance(1, 1);
                var boss = Fighter(-1, 1, 300, 5000);
                fight.AddOpponent(boss); fight.AddPlayer(Fighter(1, 0, 555));

                var laid = Assert.Single(Resolve(fight, boss, boss, spell, grade, row, 300)).ShownMark;
                Assert.NotNull(laid);
                Assert.Equal(EffectSupport.PrisonGlyph, laid.Tipo);
                Assert.Equal(row.Value, laid.Color);
                Assert.Equal(spell, laid.HechizoQueLoPuso);
                if (row.Forma == ';') Assert.Equal(row.CeldasFijas.OrderBy(c => c), laid.Casillas.OrderBy(c => c));
                Assert.All(laid.Casillas, c => Assert.Empty(fight.LosQuePisa(c)));
                Assert.All(laid.Casillas, c => Assert.Empty(fight.LosQueEmpiezan(c)));
                Assert.NotNull(CombatMarks.Shown(laid));
            }
        }

        /// <summary>
        /// The Gardien de la Source (33103) lays preview marks, and Huracán Esmeralda (33105, 2048
        /// with 33103 in its die) takes them off: drawn by a protocol with a preview kind only.
        /// </summary>
        [Fact]
        public void A_preview_mark_shows_and_the_named_dispel_takes_it()
        {
            var lay = Row(33103, 1, EffectSupport.PreviewMark);
            var dispel = Row(33105, 1, EffectSupport.DispelPreviewMarks);
            if (lay == null || dispel == null) return;
            var fight = new FightInstance(1, 1);
            var guardian = Fighter(-1, 1, 300, 5000);
            fight.AddOpponent(guardian); fight.AddPlayer(Fighter(1, 0, 555));

            var mark = Assert.Single(Resolve(fight, guardian, guardian, 33103, 1, lay, 300)).ShownMark;
            Assert.Equal(EffectSupport.PreviewMark, mark.Tipo);
            Assert.Equal(1099, mark.Color);
            Assert.Contains(mark, fight.Glifos);
            Assert.Equal(Enum.IsDefined(typeof(FightMarkType), "Preview"), CombatMarks.Shown(mark) != null);

            // 2018 leaves it (a preview is no glyph); 2048 of another spell leaves it too.
            Resolve(fight, guardian, guardian, 1, 1, new SpellEffect { EffectId = 2018, TargetMask = "C", Triggers = "I" }, 300);
            Assert.Contains(mark, fight.Glifos);
            var otherSpell = new SpellEffect { EffectId = EffectSupport.DispelPreviewMarks, DiceNum = 1, TargetMask = "C", Triggers = "I" };
            Assert.Empty(Resolve(fight, guardian, guardian, 1, 1, otherSpell, 300));

            var gone = Resolve(fight, guardian, guardian, 33105, 1, dispel, guardian.CellId).Single(o => o.GlifosQuitados.Count > 0);
            Assert.Equal(new[] { mark }, gone.GlifosQuitados);
            Assert.DoesNotContain(mark, fight.Glifos);
        }

        // ─── 2118 ───

        /// <summary>
        /// The Amalgalma's 32954 (2118, 32827 in its die): the glyph of spell 32827 on the aimed
        /// cell goes; one elsewhere, one of another spell and a trap stay.
        /// </summary>
        [Fact]
        public void Dispel_glyphs_on_the_cell_takes_the_named_glyph_there()
        {
            var row = Row(32954, 1, EffectSupport.DispelGlyphsOnCell);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var boss = Fighter(-1, 1, 300, 5000);
            var foe = Fighter(1, 0, 555);
            fight.AddOpponent(boss); fight.AddPlayer(foe);
            var there = fight.Poner(new Glifo(boss.Id, new[] { 320, 321 }, row.DiceNum, 1, 0, 0, "", Disparo.AlEmpezarElTurno) { Tipo = 401, HechizoQueLoPuso = 32877 });
            var elsewhere = fight.Poner(new Glifo(boss.Id, new[] { 330 }, row.DiceNum, 1, 0, 0, "", Disparo.AlEmpezarElTurno) { Tipo = 401 });
            var another = fight.Poner(new Glifo(foe.Id, new[] { 320 }, 1, 1, 0, 0, "", Disparo.AlEmpezarElTurno) { Tipo = 401 });
            var trap = fight.Poner(new Glifo(boss.Id, new[] { 320 }, row.DiceNum, 1, 0, 0, "", Disparo.AlPisar) { Tipo = 400 });

            var gone = Assert.Single(Resolve(fight, boss, boss, 32954, 1, row, 320)).GlifosQuitados;
            Assert.Equal(new[] { there }, gone);
            Assert.Contains(elsewhere, fight.Glifos);
            Assert.Contains(another, fight.Glifos);
            Assert.Contains(trap, fight.Glifos);
        }

        // ─── 4075 / 4076 ───

        /// <summary>
        /// The Titan's preview scripts (33303, 33304 grade 1): 4076 takes its six fixed cells off
        /// the board, nobody's way crosses them, and 4075 gives them back.
        /// </summary>
        [Fact]
        public void Cells_go_off_the_board_and_come_back()
        {
            var off = Row(33303, 1, EffectSupport.DisableCell);
            var on = Row(33304, 1, EffectSupport.EnableCell);
            if (off == null || on == null) return;
            var fight = new FightInstance(1, 1);
            var titan = Fighter(-1, 1, 300, 5000);
            fight.AddOpponent(titan); fight.AddPlayer(Fighter(1, 0, 555));

            var switched = Assert.Single(Resolve(fight, titan, titan, 33303, 1, off, off.CeldasFijas[0])).CellsSwitched;
            Assert.Equal(off.CeldasFijas.OrderBy(c => c), switched.OrderBy(c => c));
            Assert.Equal(off.CeldasFijas.OrderBy(c => c), fight.DisabledCells.OrderBy(c => c));

            Assert.Single(Resolve(fight, titan, titan, 33304, 1, on, on.CeldasFijas[0]));
            Assert.Empty(fight.DisabledCells);
        }

        /// <summary>A cell off the board is no way through: the walk up to a target goes round it.</summary>
        [Fact]
        public void A_walk_goes_round_a_cell_off_the_board()
        {
            var fight = new FightInstance(1, 1);
            var walker = Fighter(-1, 1, 300, 5000);
            var target = Fighter(1, 0, Beside(300, 3, 0));
            fight.AddOpponent(walker); fight.AddPlayer(target);
            var straight = FightHandler.ApproachPath(fight, walker, target);
            Assert.NotNull(straight);
            int middle = straight[1];

            fight.DisabledCells.Add(middle);
            var round = FightHandler.ApproachPath(fight, walker, target);
            Assert.NotNull(round);
            Assert.DoesNotContain(middle, round);
        }

        // ─── 2191 / 2193 ───

        /// <summary>
        /// The Thresholds Manager (31309, Gargandyas's, in the 3.6 data too): its 2191, cast on a
        /// cell through its 2960, makes that cell the caster's body -- he stands on it, a blow
        /// aimed there reaches him -- and its 2193 gives it back. Taken twice, the cell is not
        /// told twice.
        /// </summary>
        [Fact]
        public async Task A_hitbox_row_gives_the_caster_its_cell_and_takes_it_back()
        {
            Assert.Contains(EffectSupport.CreateHitbox, EffectSupport.HandledDirectly);
            Assert.Contains(EffectSupport.RemoveHitbox, EffectSupport.HandledDirectly);
            Assert.True(EffectEngine.VaAlSuelo(EffectSupport.CreateHitbox));
            Assert.True(EffectEngine.VaAlSuelo(EffectSupport.RemoveHitbox));
            var take = Row(31309, 3, EffectSupport.CreateHitbox);
            var give = Row(31309, 4, EffectSupport.RemoveHitbox);
            if (take == null || give == null) return;
            var fight = new FightInstance(1, 1);
            var boss = Fighter(-1, 1, 300, 5000);
            var player = Fighter(1, 0, 555);
            fight.AddOpponent(boss); fight.AddPlayer(player);

            Assert.Equal(new[] { 316 }, Assert.Single(Resolve(fight, boss, boss, 31309, 3, take, 316)).HitboxCells);
            Assert.True(boss.Occupies(316));
            Assert.Empty(Resolve(fight, boss, boss, 31309, 3, take, 316));
            int before = boss.CurrentHP;
            await FightHandler.HurtAsync(null, fight, player, 1, 1, null, 316, tirada: new[] { Hundred });
            Assert.True(boss.CurrentHP < before);

            Assert.Equal(new[] { 316 }, Assert.Single(Resolve(fight, boss, boss, 31309, 4, give, 316)).HitboxCells);
            Assert.Empty(boss.ExtraCells);
            Assert.False(boss.Occupies(316));
        }

        /// <summary>The client is told each cell of a body as the fight action of the same name, and reads it back.</summary>
        [Fact]
        public void A_body_s_cell_goes_out_as_its_own_fight_action()
        {
            var wire = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            var taken = Assert.IsType<GameActionFightEvent>(wire.Decode(wire.Encode(new(CombatActions.CreateHitbox(-2, 160)))).Content);
            Assert.Equal((-2L, EffectSupport.CreateHitbox), (taken.SourceId, taken.ActionType));
            Assert.Equal(160, Assert.IsType<FightActionCaseCreateHitbox>(taken.Payload).Value.Cell);
            var given = Assert.IsType<GameActionFightEvent>(wire.Decode(wire.Encode(new(CombatActions.RemoveHitbox(-2, 160)))).Content);
            Assert.Equal(EffectSupport.RemoveHitbox, given.ActionType);
            Assert.Equal(160, Assert.IsType<FightActionCaseRemoveHitbox>(given.Payload).Value.Cell);
        }

        /// <summary>
        /// Zuhul's post (npc_fights.json) and his fights' board, «Zuhul's Terrace» (243013122): 166 is
        /// the one cell that board flags for the monsters' side. It was 153 on the terraces' hidden
        /// map 243019270 before; 153 is not ground of the real board and 14 of the zone's cells fell
        /// off it from there.
        /// </summary>
        private const int ZuhulPost = 166;
        private const long TerraceBoard = 243013122;

        /// <summary>
        /// Zuhul's red zone: his quest fights' 33182 makes fifteen by three cells in front of him
        /// his body (the relative zone's pairs, dx -7..7 and dy -7..-5 from his post), and a blow
        /// on the farthest of them reaches him, once even when an area takes several. From his
        /// post all 45 are on the map (from the old post 153 one fell off it, so it was 44), and
        /// every one of them is ground of his board: the cells a player hits him on.
        /// </summary>
        [Fact]
        public async Task Zuhul_s_red_zone_is_his_body_in_front_of_him()
        {
            var zone = Row(33182, 1, EffectSupport.CreateHitbox);
            if (zone == null) return;
            var fight = new FightInstance(1, 243014150, TerraceBoard);
            var zuhul = Fighter(-2, 1, ZuhulPost, 8427);
            var player = Fighter(1, 0, 555);
            fight.AddOpponent(zuhul); fight.AddPlayer(player);

            var (x, y) = MapGeometry.CellToPoint(ZuhulPost);
            var band = Enumerable.Range(-7, 15).SelectMany(dx => new[] { -7, -6, -5 }.Select(dy => MapGeometry.PointToCell(x + dx, y + dy)))
                                 .Where(MapGeometry.IsValid).OrderBy(c => c).ToList();
            Assert.Equal(45, band.Count);
            var body = Assert.Single(Resolve(fight, zuhul, zuhul, 33182, 1, zone, ZuhulPost)).HitboxCells;
            Assert.Equal(band, body.OrderBy(c => c));
            Assert.Equal(band, zuhul.ExtraCells.OrderBy(c => c));
            if (!MapManager.WalkableCells.ContainsKey(TerraceBoard)) MapManager.Initialize();
            var ground = MapManager.GetFightWalkable(TerraceBoard);
            if (ground != null) Assert.All(band, c => Assert.Contains(c, ground));

            int far = band.OrderByDescending(c => MapGeometry.Distance(c, ZuhulPost)).First();
            int single = await HurtOn(fight, player, zuhul, far, Hundred);
            Assert.True(single > 0);
            var wide = new SpellEffect
            {
                EffectId = 97, EffectUid = 900102, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
                Forma = Zone.Circulo, Tamano = 2, PasoDeCaida = 10, TopeDeCaida = 4,
            };
            Assert.Equal(single, await HurtOn(fight, player, zuhul, far, wide));

            // The fight lays it the way it starts: his behaviour spell (33104, grade 2 in his quest
            // fights) casts 33182 at once.
            var fresh = new FightInstance(2, 243014150, TerraceBoard);
            var guardian = Fighter(-2, 1, ZuhulPost, 8427);
            guardian.Conducta = (33104, 2);
            fresh.AddOpponent(guardian); fresh.AddPlayer(Fighter(1, 0, 555));
            await FightHandler.LanzarLaConductaAsync(null, fresh, guardian);
            Assert.Equal(band, guardian.ExtraCells.OrderBy(c => c));
        }

        private static async Task<int> HurtOn(FightInstance fight, Fighter caster, Fighter target, int cell, SpellEffect row)
        {
            int before = target.CurrentHP;
            await FightHandler.HurtAsync(null, fight, caster, 1, 1, null, cell, tirada: new[] { row });
            int taken = before - target.CurrentHP;
            target.CurrentHP = before;
            return taken;
        }

        /// <summary>
        /// Zuhul's Matriz Turquesa (33090, «Encoquillé») shuts a character in and kills him at
        /// Zuhul's next turn unless freed; Joris's Precisión de Aguabrial (33333) frees him -- «le
        /// plus simple» (Dofus pour les noobs, «Un vent de liberté»): its 406 rows take the
        /// matrix's rows off everybody, the shell's state with them.
        /// </summary>
        [Fact]
        public async Task Joris_s_precision_frees_the_one_zuhul_shut_in()
        {
            if (Row(33090, 1, EffectSupport.AddState) == null || Row(33333, 1, EffectSupport.RemoveSpellEffects) == null) return;
            const int shell = 7226;
            var fight = new FightInstance(1, 243014150, TerraceBoard);
            var zuhul = Fighter(-2, 1, ZuhulPost, 8427);
            var player = Fighter(1, 0, 300);
            var joris = Fighter(-1, 0, Beside(300, 2, 0), 8435);
            fight.AddOpponent(zuhul); fight.AddPlayer(player); fight.AddPlayer(joris);

            await FightHandler.CastAtAsync(null, fight, zuhul, 33090, 1, player.CellId);
            Assert.True(player.Buffs.TieneEstado(shell));

            await FightHandler.CastAtAsync(null, fight, joris, 33333, 1, player.CellId);
            Assert.False(player.Buffs.TieneEstado(shell));
            Assert.All(new[] { zuhul, player, joris }, f => Assert.False(f.Buffs.LlevaDelHechizo(33090)));
            Assert.All(new[] { zuhul, player, joris }, f => Assert.False(f.Buffs.LlevaDelHechizo(33092)));
        }

        /// <summary>
        /// The shell's counter goes down by one with each blow of an ally, from V to I, and the fifth frees him
        /// (Dofus pour les noobs, «Zuhul, gardien de la Source»). 33091 grade 2, which puts the number's state,
        /// begins by taking off what its own spell left, and the blows grade 1 had counted went with it: the
        /// counter stood at four for good.
        /// </summary>
        [Fact]
        public async Task Five_blows_of_his_allies_free_the_one_zuhul_shut_in()
        {
            if (Row(33089, 1, EffectSupport.TriggerSpell) == null || Row(33090, 1, Counters.Open) == null || Row(33091, 2, EffectSupport.RemoveSpellEffects) == null) return;
            var fight = new FightInstance(1, 243014150, TerraceBoard);
            var zuhul = Fighter(-2, 1, ZuhulPost, 8427);
            zuhul.GradeIndex = 5;
            var player = Fighter(1, 0, 300);
            player.CurrentHP = 4000;
            var ally = Fighter(2, 0, Beside(300, 2, 0));
            fight.AddOpponent(zuhul); fight.AddPlayer(player); fight.AddPlayer(ally);
            await FightHandler.CastAtAsync(null, fight, zuhul, 33089, 1, ZuhulPost);
            Assert.Equal(5, Counters.Of(player.Buffs, 33090, fight.RoundNumber));

            var blow = new SpellEffect { EffectId = 97, EffectUid = 900103, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "a,A" };
            int[] shells = { 7228, 7229, 7230, 7231, 7232 };
            for (int blows = 0; blows < 5; blows++)
            {
                Assert.Equal(5 - blows, Counters.Of(player.Buffs, 33090, fight.RoundNumber));
                Assert.Equal(new[] { shells[blows] }, shells.Where(player.Buffs.TieneEstado));
                Assert.True(player.Buffs.TieneEstado(7226));
                await FightHandler.HurtAsync(null, fight, ally, 1, 1, player, player.CellId, tirada: new[] { blow });
            }
            Assert.Null(Counters.Of(player.Buffs, 33090, fight.RoundNumber));
            Assert.DoesNotContain(shells.Append(7226), player.Buffs.TieneEstado);
            Assert.DoesNotContain(player.Buffs.Puestos, row => row.HechizoOrigen is 33090 or 33091 or 33092);
        }

        /// <summary>
        /// The Turquoise matrix shuts one character in: one at random beside Joris in the quests («Un vent de
        /// liberté»), the one with the least life in the temple's fight, his sixth grade («Zuhul, gardien de la
        /// Source»). Its row names every enemy player, and all of them were shut in.
        /// </summary>
        [Fact]
        public async Task The_turquoise_matrix_shuts_one_character_in()
        {
            if (Row(33089, 1, EffectSupport.TriggerSpell) == null) return;
            var chosen = new HashSet<long>();
            foreach (int grade in new[] { 1, 5 })
            for (int cast = 0; cast < 40; cast++)
            {
                var fight = new FightInstance(1, 243014150, TerraceBoard);
                var zuhul = Fighter(-2, 1, ZuhulPost, 8427);
                zuhul.GradeIndex = grade;
                fight.AddOpponent(zuhul);
                var players = Enumerable.Range(1, 4).Select(i => Fighter(i, 0, Beside(300, 2 * i, 0))).ToList();
                players[2].CurrentHP = 1200;
                foreach (var one in players) fight.AddPlayer(one);
                await FightHandler.CastAtAsync(null, fight, zuhul, 33089, 1, ZuhulPost);
                var shut = Assert.Single(players, one => one.Buffs.TieneEstado(7226));
                if (grade == 5) Assert.Same(players[2], shut); else chosen.Add(shut.Id);
            }
            Assert.True(chosen.Count > 1, "always the same one");
        }

        /// <summary>
        /// Zuhul's Typhoon (33060) strikes at the next turn whoever stood within three cells of its target when
        /// it was cast, wherever they have gone since: the guide's words for the game as it is.
        /// </summary>
        [Fact]
        public async Task The_typhoon_strikes_those_who_were_near_when_it_was_cast()
        {
            if (SpellEffects.De(33060, 2).FirstOrDefault(r => r.EffectId == 98 && r.Delay == 1) == null) return;
            var fight = new FightInstance(1, 243014150, TerraceBoard);
            var zuhul = Fighter(-2, 1, ZuhulPost, 8427);
            var target = Fighter(1, 0, 300);
            var near = Fighter(2, 0, Beside(300, 2, 0));
            var far = Fighter(3, 0, Beside(300, 6, 0));
            fight.AddOpponent(zuhul);
            foreach (var one in new[] { target, near, far }) fight.AddPlayer(one);
            await FightHandler.CastAtAsync(null, fight, zuhul, 33060, 2, target.CellId);
            Assert.Contains(near.Buffs.Puestos, row => row.EffectId == 98);
            Assert.DoesNotContain(far.Buffs.Puestos, row => row.EffectId == 98);
        }

        // ─── 2187 ───

        /// <summary>
        /// The Dragoprisma Rojo's grade 4 (2187) and the "[!] Suivre l'entité la plus proche"
        /// (31280 grade 3): the caster walks up to the target with the MP it holds, spending them.
        /// </summary>
        [Fact]
        public async Task Follow_the_target_walks_the_caster_up_to_him()
        {
            foreach (var (spell, grade) in new[] { (32978, 4), (31280, 3) })
            {
                var row = Row(spell, grade, EffectSupport.CasterFollowsTarget);
                if (row == null) continue;
                var fight = new FightInstance(1, 1);
                var prisma = Fighter(-1, 1, 300, 5000);
                var attacker = Fighter(1, 0, Beside(300, 4, 0));
                fight.AddOpponent(prisma); fight.AddPlayer(attacker);

                var follows = Assert.Single(Resolve(fight, prisma, attacker, spell, grade, row, attacker.CellId));
                Assert.True(follows.ApproachesTarget);
                Assert.Same(attacker, follows.Sobre);
                Assert.Same(prisma, follows.Caster);
                Assert.Equal(300, prisma.CellId);

                await FightHandler.ApproachAsync(null, fight, prisma, attacker);
                Assert.Equal(1, MapGeometry.Distance(prisma.CellId, attacker.CellId));
                Assert.Equal(0, prisma.CurrentMP);
            }
        }

        // ─── 1044 ───

        /// <summary>
        /// "Inmunidad: #1" (1044): Defensa de los Reyes (9048, 13346 in its die) and the Matriz
        /// Turquesa (33090, 24390 in its die) make their target immune to the die's spell: that
        /// spell's rows no longer name him, another spell's still do.
        /// </summary>
        [Fact]
        public void Immunity_to_a_spell_keeps_its_rows_off_the_bearer()
        {
            foreach (var (spell, grade) in new[] { (9048, 1), (33090, 1) })
            {
                var row = Row(spell, grade, EffectSupport.SpellImmunity);
                if (row == null) continue;

                // What the die's spell does to him, cast by a foe three cells away, with the row
                // on him or without it (put on him as its spell puts it on its own target).
                int Taken(bool immune)
                {
                    var fight = new FightInstance(1, 1);
                    var bearer = Fighter(1, 0, 300);
                    var foe = Fighter(-1, 1, Beside(300, 3, 0), 5000);
                    fight.AddPlayer(bearer); fight.AddOpponent(foe);
                    if (immune)
                    {
                        var onHim = new SpellEffect
                        {
                            EffectId = row.EffectId, EffectUid = row.EffectUid, DiceNum = row.DiceNum,
                            Duration = row.Duration == 0 ? 1 : row.Duration, TargetMask = "C", Triggers = "I",
                        };
                        Assert.Single(Resolve(fight, bearer, bearer, spell, grade, onHim, bearer.CellId));
                        Assert.True(EffectEngine.ImmuneToTheSpell(bearer, row.DiceNum, fight.RoundNumber));
                        Assert.False(EffectEngine.ImmuneToTheSpell(bearer, row.DiceNum + 1, fight.RoundNumber));
                    }
                    return EffectEngine.Resolver(fight, foe, row.DiceNum, 1, bearer, EffectEngine.AlLanzar, fight.RoundNumber,
                                                 celdaApuntada: bearer.CellId).Count(o => o.Sobre == bearer);
                }

                int free = Taken(false);
                int immune = Taken(true);
                if (free == 0) continue;   // the die's spell is not in the loaded data, or names nobody there
                Assert.Equal(0, immune);
            }
        }

        // ─── CTD ───

        /// <summary>
        /// The Matriz Turquesa (33090) opens its counter at 5 (4070) and hangs its 33091 grade 2
        /// under "CTD33090"; 33091 grade 1 takes one off (4072): the counter went down, from 5 to 4.
        /// </summary>
        [Fact]
        public void A_counter_that_goes_down_says_so()
        {
            Assert.Equal("CTD33090", SpellHalos.CounterWentDown(33090));
            var open = Row(33090, 1, Counters.Open);
            var take = Row(33091, 1, Counters.Take);
            if (open == null || take == null) return;
            Assert.Contains(SpellEffects.De(33090, 1), r => r.Triggers == "CTD33090");
            Assert.True(SpellEffects.De(33090, 1).First(r => r.Triggers == "CTD33090").RespondeA(SpellHalos.CounterWentDown(33090)));

            var fight = new FightInstance(1, 1);
            var bearer = Fighter(1, 0, 300);
            fight.AddPlayer(bearer); fight.AddOpponent(Fighter(-1, 1, 555, 5000));
            var asCast = new SpellEffect { EffectId = open.EffectId, DiceNum = open.DiceNum, DiceSide = open.DiceSide, Value = open.Value, Duration = open.Duration, TargetMask = "C", Triggers = "I" };
            Resolve(fight, bearer, bearer, 33090, 1, asCast, bearer.CellId);

            var down = Assert.Single(Resolve(fight, bearer, bearer, 33091, 1, take, bearer.CellId));
            Assert.Equal((33090, 4), down.CounterChanged);
            Assert.Equal(5, down.CounterBefore);
        }

        // ─── Percentages of characteristics ───

        /// <summary>The Effects table's characteristics of the percentage rows, with their signs.</summary>
        [Fact]
        public void The_percentage_rows_land_on_their_characteristics()
        {
            if (DatabaseManager.EffectMeta(2848).Characteristic == 0) return;
            Assert.Equal((135, 1), DatabaseManager.EffectMeta(2848));    // +% PM
            Assert.Equal((135, -1), DatabaseManager.EffectMeta(2849));   // -% PM
            Assert.Equal((127, 1), DatabaseManager.EffectMeta(2834));    // +% fuerza
            Assert.Equal((126, 1), DatabaseManager.EffectMeta(2836));    // +% agilidad
            Assert.Equal((129, 1), DatabaseManager.EffectMeta(2838));    // +% inteligencia
            Assert.Equal((128, 1), DatabaseManager.EffectMeta(2840));    // +% suerte
            Assert.Equal((140, 1), DatabaseManager.EffectMeta(2868));    // tamaño +%
            Assert.Equal((140, -1), DatabaseManager.EffectMeta(2871));   // tamaño -%
        }

        /// <summary>
        /// The Dragoprisma Rojo's +100 % MP (32978 grade 4, 2848): a turn with twice his own MP,
        /// as the Prismantique "récupère ses PM de base" after spending them.
        /// </summary>
        [Fact]
        public void A_percentage_of_mp_adds_that_share_of_his_own_to_a_turn()
        {
            var row = Row(32978, 4, 2848) ?? Row(12374, 1, 2848);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var prisma = Fighter(-1, 1, 300, 5000);
            fight.AddOpponent(prisma); fight.AddPlayer(Fighter(1, 0, 555));

            Resolve(fight, prisma, prisma, 32978, 4, row, prisma.CellId);
            Assert.Equal(row.DiceNum, prisma.Buffs.De(Jondo.Unity.World.Fights.Fighter.MovementPointsPercent, fight.RoundNumber));
            int expected = prisma.MaxMP + prisma.MaxMP * row.DiceNum / 100;
            Assert.Equal(expected, EffectEngine.PuntosQueCuentan(fight, prisma, 23, fight.RoundNumber));
            prisma.StartTurn(fight.RoundNumber);
            Assert.Equal(expected, prisma.CurrentMP);
        }

        /// <summary>
        /// The Amalgalma Artificial's +30 % of each characteristic (32946 grade 1, 2834 to 2840):
        /// 30 % of his own points more in each element, and a blow that grows with them.
        /// </summary>
        [Fact]
        public async Task A_percentage_of_a_characteristic_adds_that_share_of_his_own()
        {
            var rows = new[] { 2834, 2836, 2838, 2840 }.Select(e => Row(32946, 1, e)).ToList();
            if (rows.Any(r => r == null)) rows = new List<SpellEffect> { Row(12355, 1, 2834) };
            if (rows.Any(r => r == null)) return;
            var fight = new FightInstance(1, 1);
            var boss = Fighter(-1, 1, 300, 5000);
            boss.Strength = 200; boss.Agility = 100; boss.Intelligence = 50; boss.Chance = 10;
            var foe = Fighter(1, 0, Beside(300, 3, 0));
            fight.AddOpponent(boss); fight.AddPlayer(foe);
            int plain = await Blow(fight, boss, foe);

            foreach (var row in rows) Resolve(fight, boss, boss, 32946, 1, row, boss.CellId);
            int share = rows[0].DiceNum;
            Assert.Equal(200 + 200 * share / 100, EffectEngine.PointsOfElement(boss, 1, fight.RoundNumber));
            if (rows.Count == 4)
            {
                Assert.Equal(100 + 100 * share / 100, EffectEngine.PointsOfElement(boss, 4, fight.RoundNumber));
                Assert.Equal(50 + 50 * share / 100, EffectEngine.PointsOfElement(boss, 2, fight.RoundNumber));
                Assert.Equal(10 + 10 * share / 100, EffectEngine.PointsOfElement(boss, 3, fight.RoundNumber));
            }
            Assert.Equal(plain + 100 * (200 * share / 100) / 100, await Blow(fight, boss, foe));
        }

        /// <summary>
        /// The Carbosaurios' +50 % of all damage (32795 grade 6, 4041, on itself while in state
        /// 7145 -- its "*E7145"): a hundred becomes 150.
        /// </summary>
        [Fact]
        public async Task A_percentage_of_all_damage_multiplies_the_blow()
        {
            var row = Row(32795, 6, 4041);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var boss = Fighter(-1, 1, 300, 5000);
            var foe = Fighter(1, 0, Beside(300, 3, 0));
            fight.AddOpponent(boss); fight.AddPlayer(foe);
            int plain = await Blow(fight, boss, foe);

            Assert.Empty(Resolve(fight, boss, boss, 32795, 6, row, boss.CellId));
            Resolve(fight, boss, boss, 32795, 6,
                    new SpellEffect { EffectId = 950, Value = 7145, Duration = -1, TargetMask = "C", Triggers = "I" }, boss.CellId);
            Assert.Single(Resolve(fight, boss, boss, 32795, 6, row, boss.CellId));
            Assert.Equal(row.DiceNum, boss.Buffs.De(FightHandler.AllDamagePercent, fight.RoundNumber));
            Assert.Equal(plain * (100 + row.DiceNum) / 100, await Blow(fight, boss, foe));
        }

        /// <summary>
        /// Horizón's +50 % ranged damage (5880 grade 1, 2804): already a row on 120 that the blow
        /// reads -- at range the blow grows, next door it does not.
        /// </summary>
        [Fact]
        public async Task A_percentage_of_ranged_damage_grows_the_ranged_blow_only()
        {
            var row = Row(5880, 1, 2804);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var striker = Fighter(-1, 1, 300, 5000);
            var giver = Fighter(-2, 1, 200, 5000);
            var far = Fighter(1, 0, Beside(300, 3, 0));
            var near = Fighter(2, 0, Beside(300, 1, 0));
            fight.AddOpponent(striker); fight.AddOpponent(giver); fight.AddPlayer(far); fight.AddPlayer(near);
            int atRange = await Blow(fight, striker, far), nextDoor = await Blow(fight, striker, near);

            Resolve(fight, giver, striker, 5880, 1, row, striker.CellId);
            Assert.Equal(atRange * (100 + row.DiceNum) / 100, await Blow(fight, striker, far));
            Assert.Equal(nextDoor, await Blow(fight, striker, near));
        }

        /// <summary>
        /// Megaleote's size (15182 grade 1, 2868): a row on 140 for the panel; nothing in a blow
        /// or a walk reads a fighter's size.
        /// </summary>
        [Fact]
        public void A_size_row_is_a_row_on_the_size()
        {
            var row = Row(15182, 1, 2868);
            if (row == null) return;
            var fight = new FightInstance(1, 1);
            var boss = Fighter(-1, 1, 300, 5000);
            fight.AddOpponent(boss); fight.AddPlayer(Fighter(1, 0, 555));

            Assert.Single(Resolve(fight, boss, boss, 15182, 1, row, boss.CellId));
            Assert.Equal(row.DiceNum, boss.Buffs.De(140, fight.RoundNumber));
        }

        /// <summary>
        /// The Gameplay Lagartocón (33418 grade 1): "149 3522 on c,f8421" changes the caster's look
        /// unless the caster is monster 8421.
        /// </summary>
        [Fact]
        public void A_look_row_under_c_f_changes_the_caster_unless_he_is_the_named_monster()
        {
            var row = Row(33418, 1, EffectSupport.ChangeAppearance);
            if (row == null) return;
            Assert.Equal("c,f8421", row.TargetMask);

            var fight = new FightInstance(1, 1);
            var other = Fighter(-1, 1, 300, 5000);
            var named = Fighter(-2, 1, 310, 8421);
            fight.AddOpponent(other); fight.AddOpponent(named); fight.AddPlayer(Fighter(1, 0, 555));

            var looked = Assert.Single(Resolve(fight, other, other, 33418, 1, row, other.CellId));
            Assert.Equal(row.Value, looked.Apariencia);
            Assert.Empty(Resolve(fight, named, named, 33418, 1, row, named.CellId));
        }
    }
}
