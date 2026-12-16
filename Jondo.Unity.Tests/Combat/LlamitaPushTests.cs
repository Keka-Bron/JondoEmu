using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Llamitas of «Quemadura celestial» (2048): their line teleport is aimed at themselves, so the
    /// direction comes from the white glyph (11662) whose state their large Llama carries, as many cells
    /// as the zone is long (the guide: «aller sur le glyphe vers le haut pour déplacer les boules vers le haut»).
    /// </summary>
    [Collection("MapManager")]
    public class LlamitaPushTests
    {
        private const int WhiteGlyph = 11662;
        private const int Centre = 520;
        private static readonly int[] GlyphCells = { 507, 534, 506, 535 };   // grades 1-4 by the data (states 886, 887, 889, 888; 11665)

        private static (FightInstance Fight, Fighter Large, Fighter Small)? Board(int grade)
        {
            var rows = SpellEffects.De(WhiteGlyph, grade);
            var state = rows.FirstOrDefault(r => r.EffectId == Jondo.Unity.World.Combat.EffectSupport.AddState);
            if (state == null) return null;   // no content
            var fight = new FightInstance(9_999_781, 1, 1);
            var large = new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = 5447, CellId = 450, MaxHP = 5500, CurrentHP = 5500, Level = 200 };
            var small = new Fighter { Id = -7, TeamId = 1, IsMonster = true, MonsterId = 5520, CellId = 451, MaxHP = 1, CurrentHP = 1, Level = 1, Invocador = -1 };
            fight.AddMonster(large); fight.AddMonster(small);
            large.Buffs.PonerEstado(state.Value);
            // the four white glyphs: one mark per grade on its own cell
            for (int g = 1; g <= 4; g++)
            {
                var mark = new Glifo(-3, new[] { GlyphCells[g - 1] }, WhiteGlyph, g, 0, 99, "a,A", Disparo.AlPisar) { Centro = GlyphCells[g - 1] };
                fight.Glifos.Add(mark);
            }
            return (fight, large, small);
        }

        [Theory]
        [InlineData(1, 0, 1)]    // each glyph cell lies on one side of the centre cell 520
        [InlineData(2, 0, -1)]
        [InlineData(3, -1, 0)]
        [InlineData(4, 1, 0)]
        public void The_glyph_the_large_llama_names_gives_the_direction(int grade, int dx, int dy)
        {
            var b = Board(grade);
            if (b == null) return;
            var (fight, _, small) = b.Value;
            var (sx, sy) = MapGeometry.CellToPoint(small.CellId);
            // the data's own cells say it too: the glyph cell is one step from the centre
            var (gx, gy) = MapGeometry.CellToPoint(GlyphCells[grade - 1]);
            var (cx, cy) = MapGeometry.CellToPoint(Centre);
            Assert.Equal((dx, dy), (gx - cx, gy - cy));
            int two = EffectEngine.DestinoPorGlifoDeDireccion(fight, small, new SpellEffect { Forma = Zone.Linea, Tamano = 2 });
            Assert.Equal(MapGeometry.PointToCell(sx + 2 * dx, sy + 2 * dy), two);
            int one = EffectEngine.DestinoPorGlifoDeDireccion(fight, small, new SpellEffect { Forma = Zone.Linea, Tamano = 1 });
            Assert.Equal(MapGeometry.PointToCell(sx + dx, sy + dy), one);
        }

        [Fact]
        public void A_summon_with_no_glyph_state_does_not_move()
        {
            var fight = new FightInstance(9_999_782, 1, 1);
            var large = new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = 5447, CellId = 450 };
            var small = new Fighter { Id = -7, TeamId = 1, IsMonster = true, MonsterId = 5520, CellId = 451, Invocador = -1 };
            fight.AddMonster(large); fight.AddMonster(small);
            Assert.Equal(-1, EffectEngine.DestinoPorGlifoDeDireccion(fight, small, new SpellEffect { Forma = Zone.Linea, Tamano = 2 }));
        }

        [Fact]
        public void A_still_monster_list_reads_its_rows()
        {
            var rows = MonsterStillness.Parse("{\"still\":[{\"monster\":5520},{\"why\":\"no monster\"},{\"monster\":5521}]}");
            Assert.Equal(new[] { 5520, 5521 }, rows);
        }

        [Fact]
        public async System.Threading.Tasks.Task The_end_of_the_turn_takes_the_player_back_to_the_middle_and_leaves_the_small_llamas()
        {
            var back = SpellEffects.De(WhiteGlyph, 6).FirstOrDefault(r => r.EffectId == 1099);
            if (back == null || !MonsterStillness.Is(5520)) return;   // no content
            var fight = new FightInstance(9_999_783, 195300367);
            var player = new Fighter { Id = 13, TeamId = 0, CellId = Centre, MaxHP = 100, CurrentHP = 100, Level = 200 };
            var large = new Fighter { Id = -3, TeamId = 1, IsMonster = true, MonsterId = 5449, CellId = 522, MaxHP = 5500, CurrentHP = 5500, Level = 200 };
            var small = new Fighter { Id = -7, TeamId = 1, IsMonster = true, MonsterId = 5520, CellId = 452, MaxHP = 1, CurrentHP = 1, Level = 1, Invocador = -3 };
            fight.AddPlayer(player); fight.AddMonster(large); fight.AddMonster(small);
            (player.CellId, large.CellId, small.CellId) = (Centre, 522, 452);
            fight.StartFight();
            foreach (var who in new[] { player, large, small }) who.CasillaAlEmpezarTurno = MonsterStillness.TurnStartOf(who);
            player.CellId = 535; small.CellId = 466;   // on the white glyph, the small one pushed
            await Jondo.Unity.Server.Handlers.FightHandler.AplicarEfectosAsync(null, fight, large, WhiteGlyph, 5, player, EffectEngine.AlLanzar, player.CellId, false);
            Assert.Equal(Centre, player.CellId);
            Assert.Equal(466, small.CellId);
        }

        [Fact]
        public void Leaving_an_aura_takes_off_the_states_with_no_end_of_that_spell_only()
        {
            var fighter = new Fighter { Id = -7, TeamId = 1, IsMonster = true, MonsterId = 5520, CellId = 451 };
            int n = 0;
            fighter.Buffs.Poner(new Buff { EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, EffectUid = 1, Estado = 890, HechizoOrigen = 11660, NivelOrigen = 3, CaducaEnRonda = -1 }, () => ++n);
            fighter.Buffs.Poner(new Buff { EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, EffectUid = 2, Estado = 891, HechizoOrigen = 11661, NivelOrigen = 1, CaducaEnRonda = -1 }, () => ++n);
            fighter.Buffs.Poner(new Buff { EffectId = Jondo.Unity.World.Combat.EffectSupport.AddState, EffectUid = 3, Estado = 892, HechizoOrigen = 11660, NivelOrigen = 1, CaducaEnRonda = 5 }, () => ++n);
            foreach (int st in new[] { 890, 891, 892 }) fighter.Buffs.PonerEstado(st);
            var gone = fighter.Buffs.QuitarEstadosSinFinDelHechizo(11660);
            Assert.Single(gone);
            Assert.Equal(890, gone[0].Estado);
            Assert.False(fighter.Buffs.TieneEstado(890));
            Assert.True(fighter.Buffs.TieneEstado(891));   // another spell's state stays
            Assert.True(fighter.Buffs.TieneEstado(892));   // a state with an end stays
        }
    }
}
