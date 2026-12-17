using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The three wheels of «La fin... ou le commencement» (2050), whose threads are cut in fights with no
    /// blow to trade, by Dofus pour les noobs. «Ce qui a été» is a shell game: five wheels of 10 HP change
    /// places and the one that showed the red glyph last has to be struck, ten times before round 20.
    /// </summary>
    [Collection("MapManager")]
    public class WheelsOfFateTests
    {
        private const int Past = 5462, PastArena = 190843140, PastRules = 11591, Shells = 11696, Marked = 879;
        private static readonly int[] Copies = { 5639, 5640, 5517, 5641 };
        private static readonly int[] Places = { 325, 329, 428, 451, 510 };

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Wheel)?> PastAsync()
        {
            if (!SpellEffects.De(PastRules, 1).Any()) return null;   // no spell data
            MobSpawnManager.EnsureMonsterData();
            var player = new Fighter
            {
                Id = 9_205_001, Name = "P", Level = 200, MaxHP = 4000, CurrentHP = 4000, MaxAP = 11, CurrentAP = 11,
                MaxMP = 6, CurrentMP = 6, CellId = 411,
            };
            var wheel = new Fighter
            {
                Id = -1, Name = "W", IsMonster = true, MonsterId = Past, TeamId = 1, Level = 200, MaxHP = 10, CurrentHP = 10,
                MaxAP = 5, CurrentAP = 5, Conducta = (PastRules, 1), CellId = 451,
            };
            var fight = new FightInstance(2050, PastArena);
            fight.AddPlayer(player);
            fight.AddMonster(wheel);
            player.CellId = 411;
            wheel.CellId = 451;
            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, wheel);
            return (fight, player, wheel);
        }

        [Fact]
        public async Task The_wheel_is_five_around_the_player()
        {
            if (await PastAsync() is not var (fight, _, _)) return;
            var wheels = fight.Todos.Where(f => f.TeamId == 1 && f.IsAlive).ToList();
            Assert.Equal(Copies.Append(Past).OrderBy(x => x), wheels.Select(f => f.MonsterId).OrderBy(x => x));
            Assert.Equal(Places, wheels.Select(f => f.CellId).OrderBy(x => x));
        }

        [Fact]
        public async Task Only_the_marked_wheel_lays_the_red_glyph()
        {
            if (await PastAsync() is not var (fight, _, _)) return;
            var copies = fight.Todos.Where(f => Copies.Contains(f.MonsterId)).ToList();
            copies[1].Buffs.PonerEstado(Marked);
            foreach (var copy in copies)
            {
                var laid = EffectEngine.Resolver(fight, copy, Shells, 1, copy, EffectEngine.AlLanzar, 1, 0, copy.CellId)
                    .Where(c => c.Glifo != null).ToList();
                Assert.Equal(copy == copies[1], laid.Count > 0);
            }
        }

        [Fact]
        public void The_copies_never_leave_their_places()
        {
            Assert.All(Copies, copy => Assert.True(MonsterStillness.NeverWalks(copy)));
            Assert.All(Copies, copy => Assert.False(MonsterStillness.Is(copy)));
            Assert.False(MonsterStillness.NeverWalks(5520));
        }

        // ─── «Ce qui est»: four small wheels to draw onto the four glyph cells round the big one ───

        private const int Present = 5463, PresentArena = 189663240, PresentRules = 11698, Blow = 31110;

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Wheel)?> PresentAsync(int playerCell)
        {
            if (!SpellEffects.De(PresentRules, 1).Any() || !SpellEffects.De(Blow, 3).Any()) return null;   // no spell data
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(PresentArena)) return null;   // no world data
            MobSpawnManager.EnsureMonsterData();
            var player = new Fighter
            {
                Id = 9_205_002, Name = "P", Level = 200, MaxHP = 4000, CurrentHP = 4000, MaxAP = 11, CurrentAP = 11,
                MaxMP = 6, CurrentMP = 6,
            };
            var wheel = new Fighter
            {
                Id = -1, Name = "W", IsMonster = true, MonsterId = Present, TeamId = 1, Level = 200, MaxHP = 10, CurrentHP = 10,
                MaxAP = 5, CurrentAP = 5, Conducta = (PresentRules, 1),
            };
            var fight = new FightInstance(2050, PresentArena);
            fight.AddPlayer(player);
            fight.AddMonster(wheel);
            player.CellId = playerCell;
            wheel.CellId = 259;
            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, wheel);
            return (fight, player, wheel);
        }

        private static Fighter On(FightInstance fight, int cell) => fight.Todos.Single(f => f.IsAlive && f.CellId == cell);

        private static Task StrikeAsync(FightInstance fight, Fighter player, Fighter wheel)
            => FightHandler.HurtAsync(null, fight, player, Blow, 3, wheel, wheel.CellId);

        /// <summary>«Il suffit de la frapper en étant en ligne avec elle. Elle sera alors attirée à votre càc.»</summary>
        [Fact]
        public async Task A_small_wheel_struck_in_line_comes_next_to_the_striker()
        {
            if (await PresentAsync(312) is not var (fight, player, _)) return;
            var small = On(fight, 406);
            await StrikeAsync(fight, player, small);
            Assert.Equal(325, small.CellId);
            Assert.Equal(1, MapGeometry.Distance(player.CellId, small.CellId));
            Assert.Equal(small.MaxHP, small.CurrentHP);
        }

        [Fact]
        public async Task A_small_wheel_struck_out_of_line_stays()
        {
            if (await PresentAsync(231) is not var (fight, player, _)) return;
            var small = On(fight, 178);
            await StrikeAsync(fight, player, small);
            Assert.Equal(178, small.CellId);
        }

        [Fact]
        public async Task The_big_wheel_stops_when_its_four_glyph_cells_hold_the_small_ones()
        {
            if (await PresentAsync(312) is not var (fight, player, wheel)) return;
            var small = new[] { 178, 32, 385, 406 }.Select(cell => On(fight, cell)).ToList();
            small[0].CellId = 244;
            small[1].CellId = 245;
            small[2].CellId = 272;
            small[3].CellId = 246;
            player.CellId = 287;
            foreach (var one in small) await FightHandler.DispararAsync(null, fight, one, EffectEngine.AlEmpezarElTurno);
            Assert.True(wheel.IsAlive);

            await StrikeAsync(fight, player, small[3]);
            Assert.Equal(273, small[3].CellId);
            foreach (var one in small) await FightHandler.DispararAsync(null, fight, one, EffectEngine.AlEmpezarElTurno);
            Assert.False(wheel.IsAlive);
        }

        // ─── «Ce qui sera»: the green cell in ten turns, through the coloured glyphs of eight small wheels ───

        private const int Future = 5464, FutureArena = 189926915, FutureRules = 11632, Small = 5518, GreenCell = 69;
        private const int Turning = 11639, Brown = 880, Violet = 881, Red = 882, Blue = 883;

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Wheel)?> FutureAsync()
        {
            if (!SpellEffects.De(FutureRules, 1).Any() || !SpellEffects.De(Blow, 3).Any()) return null;   // no spell data
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(FutureArena)) return null;   // no world data
            MobSpawnManager.EnsureMonsterData();
            var player = new Fighter
            {
                Id = 9_205_003, Name = "P", Level = 200, MaxHP = 4000, CurrentHP = 4000, MaxAP = 11, CurrentAP = 11,
                MaxMP = 6, CurrentMP = 6,
            };
            var wheel = new Fighter
            {
                Id = -1, Name = "W", IsMonster = true, MonsterId = Future, TeamId = 1, Level = 200, MaxHP = 10, CurrentHP = 10,
                MaxAP = 5, CurrentAP = 5, Conducta = (FutureRules, 1),
            };
            var fight = new FightInstance(2050, FutureArena);
            fight.AddPlayer(player);
            fight.AddMonster(wheel);
            player.CellId = 490;
            wheel.CellId = 55;
            fight.StartFight();
            await FightHandler.LanzarLaConductaAsync(null, fight, wheel);
            return (fight, player, wheel);
        }

        private static int[] GlyphsOf(FightInstance fight, Fighter small)
            => fight.Glifos.Where(g => g.Dueno == small.Id).SelectMany(g => g.Casillas).OrderBy(c => c).ToArray();

        /// <summary>The picture of the fight's first turn (Dofus pour les noobs): two wheels of each colour.</summary>
        [Fact]
        public async Task The_small_wheels_lay_their_glyphs_as_in_the_guides_picture()
        {
            if (await FutureAsync() is not var (fight, _, _)) return;
            Assert.Equal(new[] { 107, 165, 249, 310, 313, 346, 394, 399 },
                         fight.Todos.Where(f => f.MonsterId == Small).Select(f => f.CellId).OrderBy(c => c));
            foreach (var (colour, cells) in new[] { (Brown, new[] { 346, 394 }), (Violet, new[] { 107, 399 }), (Red, new[] { 249, 310 }), (Blue, new[] { 165, 313 }) })
                Assert.All(cells, cell => Assert.True(On(fight, cell).Buffs.TieneEstado(colour)));

            // Violet runs both ways from its wheel; blue is a straight cross of three and a diagonal one of two.
            var violet = GlyphsOf(fight, On(fight, 107)).Select(MapGeometry.CellToPoint).ToList();
            var (x, y) = MapGeometry.CellToPoint(107);
            Assert.All(violet, point => Assert.Equal(y, point.Y));
            Assert.Contains(violet, point => point.X < x);
            Assert.Contains(violet, point => point.X > x);
            Assert.Equal(12 + 8, GlyphsOf(fight, On(fight, 313)).Length);
            Assert.Equal(12, GlyphsOf(fight, On(fight, 394)).Length);
            // No cell is drawn twice by one wheel.
            Assert.All(fight.Todos.Where(f => f.MonsterId == Small).ToList(),
                       small => Assert.Equal(GlyphsOf(fight, small).Distinct(), GlyphsOf(fight, small)));
        }

        /// <summary>«La couleur des glyphes change à chaque tour»: brown, violet, red, blue and brown again.</summary>
        [Fact]
        public async Task The_future_wheel_turns_the_colours_of_its_small_ones_every_turn()
        {
            if (await FutureAsync() is not var (fight, _, wheel)) return;
            wheel.SpellIds.Add(Turning);
            wheel.SpellGrades[Turning] = 1;
            var usable = FightHandler.TacticsOf(wheel).Where(s => SpellCriteria.Allows(wheel, s.Id, s.Grade)).ToList();
            Assert.Contains(usable, s => s.Id == Turning);
            var plan = MonsterTactics.PlanTurn(FightHandler.BoardOf(fight), wheel, usable);
            Assert.Contains(plan, a => a.Spell.Id == Turning && a.TargetCell == wheel.CellId);

            Assert.All(plan, a => Assert.Single(a.Path));   // and it never leaves the green cell
            Assert.True(MonsterStillness.NeverWalks(Future));

            var small = On(fight, 394);
            foreach (int colour in new[] { Violet, Red, Blue, Brown })
            {
                await FightHandler.AplicarEfectosAsync(null, fight, wheel, Turning, 1, wheel, EffectEngine.AlLanzar, wheel.CellId, false);
                Assert.Equal(new[] { colour }, new[] { Brown, Violet, Red, Blue }.Where(small.Buffs.TieneEstado));
                Assert.Single(fight.Glifos.Where(g => g.Dueno == small.Id).Select(g => g.Grado).Distinct());
            }
        }

        /// <summary>«Il est possible de déplacer une des petites machines en la frappant.»</summary>
        [Theory]
        [InlineData(394)]
        [InlineData(399)]
        [InlineData(310)]
        [InlineData(313)]
        public async Task A_small_wheel_struck_steps_one_cell_and_takes_its_glyph_along(int cell)
        {
            if (await FutureAsync() is not var (fight, player, _)) return;
            var small = On(fight, cell);
            var before = GlyphsOf(fight, small);
            await StrikeAsync(fight, player, small);
            Assert.Equal(1, MapGeometry.Distance(cell, small.CellId));
            Assert.NotEqual(before, GlyphsOf(fight, small));
            Assert.Equal(small.MaxHP, small.CurrentHP);
        }

        /// <summary>
        /// The toys of fate are invulnerable but to Artand's dice: nearly dead, he used to leave for a
        /// corner of the board and the last two of them could not be beaten any more.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Artand_does_not_flee_while_a_toy_needs_his_dice(bool shielded)
        {
            const long room = 189663240;
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(room)) return;   // no world data
            var fight = new FightInstance(2050, room, room);
            var artand = new Fighter
            {
                Id = -1, TeamId = 0, CellId = 392, IsMonster = true, MonsterId = 5272, Level = 200,
                MaxHP = 19000, CurrentHP = 2356, MaxAP = 10, CurrentAP = 10, MaxMP = 6, CurrentMP = 6,
                Strength = 800, Intelligence = 800, Chance = 800, Agility = 800,
            };
            foreach (int spell in new[] { 11718, 11719, 11720 })
            {
                artand.SpellIds.Add(spell);
                artand.SpellGrades[spell] = 1;
            }
            var toy = new Fighter
            {
                Id = -4, TeamId = 1, CellId = 386, IsMonster = true, MonsterId = 5466, Level = 200,
                MaxHP = 4400, CurrentHP = 4400, MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5,
            };
            fight.AddPlayer(new Fighter { Id = 10, TeamId = 0, MaxHP = 300, CurrentHP = 300, Level = 200 });
            fight.AddPlayer(artand);
            fight.AddOpponent(toy);
            artand.CellId = 392;
            toy.CellId = 386;
            if (shielded) toy.Buffs.PonerEstado(56);
            var spells = FightHandler.TacticsOf(artand);
            if (spells.All(s => s.Id != 11718)) return;   // no spell data
            int before = MapGeometry.Distance(392, 386);
            int after = MapGeometry.Distance(MonsterTactics.Reposition(FightHandler.BoardOf(fight), artand, spells).Last(), 386);
            if (shielded) Assert.True(after < before, $"{before} -> {after}");
            else Assert.True(after >= before, $"{before} -> {after}");
        }

        /// <summary>The same row form on the big llamas of «Quemadura celestial»: each calls its own small one.</summary>
        [Theory]
        [InlineData(5447, 5520)]
        [InlineData(5452, 5521)]
        [InlineData(5449, 5522)]
        [InlineData(5448, 5523)]
        [InlineData(5450, 5524)]
        [InlineData(5451, 5525)]
        public void Each_big_llama_calls_its_own_small_one(int big, int small)
        {
            var llama = new Fighter { Id = -1, IsMonster = true, MonsterId = big };
            var own = SpellEffects.De(11661, 1).Where(r => r.EffectId == 181 && EffectEngine.TheRowIsTheCasters(llama, r.TargetMask))
                .Select(r => r.DiceNum).Distinct().ToList();
            if (SpellEffects.De(11661, 1).Any()) Assert.Equal(new[] { small }, own);
        }

        [Theory]
        [InlineData("C,E879", false)]
        [InlineData("C,e879", true)]
        [InlineData("C,F5462", true)]
        [InlineData("C,F5639", false)]
        [InlineData("C,F50000", true)]        // a row that only draws
        [InlineData("a,A,E879", true)]        // whoever the glyph catches
        [InlineData("C,*F5462,F8113", true)]  // one of the monsters named, starred or not
        [InlineData("", true)]
        public void A_row_on_the_ground_that_names_only_its_caster_is_judged_on_him(string mask, bool his)
            => Assert.Equal(his, EffectEngine.TheRowIsTheCasters(new Fighter { Id = -1, IsMonster = true, MonsterId = Past }, mask));
    }
}
