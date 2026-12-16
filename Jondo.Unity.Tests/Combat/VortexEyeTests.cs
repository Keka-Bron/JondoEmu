using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Vortex's Eye (dimension dungeon, room 143393281, fought on the arena 143393285): the boss
    /// 3835 holds a clock. Auroraire 3833 walks one hour at the start of every character's turn
    /// (spell 4996) and swaps with whoever stands on the hour it reaches; every monster leaves a
    /// glyph where it starts its turn (5002 -> 5012 -> glyph 5011) and a character walking into it
    /// swaps with that monster, advances the clock and both get the monster's boost. The boss is
    /// unmovable and invulnerable while he raises the fallen (5003): a revived monster carries the
    /// state of the hour it fell at (5001/5000) and the buff of that hour (5002), and gets the star
    /// (234) when the clock comes back to that hour. Killed again under the star, it comes back
    /// as an inert corpse (6611, 56, turn skipped) that no longer keeps the boss's 236; once
    /// nothing does, 5060 sends the characters back to their starting cells, the boss skips one
    /// turn and loses his invulnerability (406 5006). Everything here is the spell data played by
    /// the engine; nothing is scripted for this boss.
    /// </summary>
    [Collection("MapManager")]
    public class VortexEyeTests
    {
        private const long Room = 143393281, Arena = 143393285;
        private const int Vortex = 3835, Auroraire = 3833;
        private const int Star = 234, Corpse = 6611, Invulnerable = 56, Unmovable = 97, Clock = 236;
        private static readonly int[] HourCells = { 173, 176, 220, 292, 376, 444, 484, 481, 436, 365, 281, 212 };
        private readonly ITestOutputHelper _out;
        public VortexEyeTests(ITestOutputHelper output) => _out = output;

        private sealed class Setup
        {
            public FightInstance Fight;
            public Fighter P1, P2, Boss;
            public List<Fighter> Mobs = new();
            public Fighter Aur => Fight.Todos.FirstOrDefault(f => f.MonsterId == Auroraire);
        }

        private static async Task<Setup> StartAsync(long id, params (int monster, int cell)[] mobs)
        {
            if (SpellEffects.De(4996, 1).Count == 0) return null;
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(Vortex) == null) return null;
            if (MapManager.GetFightWalkable(Arena) == null) MapManager.Initialize();
            if (MapManager.GetFightWalkable(Arena) == null) return null;

            var s = new Setup { Fight = new FightInstance(id, Room, Arena) };
            s.P1 = new Fighter { Id = id * 10 + 1, TeamId = 0, CellId = 381, Level = 200, MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 5000 };
            s.P2 = new Fighter { Id = id * 10 + 2, TeamId = 0, CellId = 387, Level = 200, MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 4000 };
            s.Fight.AddPlayer(s.P1); s.Fight.AddPlayer(s.P2);
            s.Boss = Monster(Vortex, -1, 230);
            s.Fight.AddMonster(s.Boss);
            for (int i = 0; i < mobs.Length; i++)
            {
                var m = Monster(mobs[i].monster, -2 - i, mobs[i].cell);
                s.Mobs.Add(m);
                s.Fight.AddMonster(m);
            }
            s.Fight.StartFight();
            foreach (var m in s.Fight.Todos.Where(f => f.IsMonster).ToList())
                await FightHandler.LanzarLaConductaAsync(null, s.Fight, m);
            s.Fight.CloseTheStart();
            return s;
        }

        private static Fighter Monster(int monsterId, long id, int cell) =>
            FightHandler.BuildMonsterFighter(new MobSpawnManager.MobMember
            { Monster = MobSpawnManager.GetMonsterData(monsterId), GradeIndex = 0 }, id, cell);

        /// <summary>The part of FightHandler's turn start and end these mechanics go through.</summary>
        private static async Task StartTurnAsync(FightInstance fight)
        {
            var who = fight.CurrentFighter;
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, who);
            who.StartTurn(fight.RoundNumber);
            if (who.CasillaAlEmpezarCombate < 0) who.CasillaAlEmpezarCombate = who.CellId;
            await FightHandler.QuitarLosGlifosCaducadosAsync(fight, who);
            await FightHandler.DispararLosGlifosAsync(null, fight, who, alPisar: false);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlEmpezarElTurno);
        }

        private static async Task EndTurnAsync(FightInstance fight)
        {
            await FightHandler.DispararAsync(null, fight, fight.CurrentFighter, EffectEngine.AlAcabarElTurno);
            fight.CloseTheTurn();
            fight.NextTurn();
        }

        private static async Task TurnAsync(FightInstance fight)
        {
            await StartTurnAsync(fight);
            await EndTurnAsync(fight);
        }

        private static async Task UntilTurnOfAsync(FightInstance fight, Fighter who, int max = 40)
        {
            for (int i = 0; i < max && fight.CurrentFighter != who; i++) await TurnAsync(fight);
            Assert.Same(who, fight.CurrentFighter);
        }

        private static int HourOf(Fighter f) =>
            Enumerable.Range(221, 12).Where(f.Buffs.TieneEstado).Select(s => s - 220).SingleOrDefault();

        private void Log(Setup s, string what)
        {
            var aur = s.Aur;
            _out.WriteLine($"r{s.Fight.RoundNumber} {what}: aur {(aur == null ? "none" : $"@{aur.CellId} h{HourOf(aur)}")} " +
                           string.Join("; ", s.Fight.Todos.Select(f => $"{f.Id}/{f.MonsterId}@{f.CellId} hp{f.CurrentHP}{(f.IsAlive ? "" : " DEAD")} [{string.Join(",", f.Buffs.Estados)}]")));
        }

        // «L'Auroraire avance d'une heure au début du tour de chaque personnage et échange sa place
        // avec ce qui se trouve sur la case d'arrivée.»
        [Fact]
        public async Task Auroraire_walks_one_hour_per_character_turn_and_swaps_with_the_occupant()
        {
            var s = await StartAsync(9_903_801, (3834, 176));
            if (s == null) return;
            Assert.NotNull(s.Aur);
            Assert.Equal(12, HourOf(s.Aur));

            await UntilTurnOfAsync(s.Fight, s.P1);
            int before = HourOf(s.Aur);
            await StartTurnAsync(s.Fight);
            Log(s, "p1 turn start");
            int hour = before % 12 + 1;
            Assert.Equal(hour, HourOf(s.Aur));
            Assert.Equal(HourCells[hour - 1], s.Aur.CellId);
            await EndTurnAsync(s.Fight);

            // The mob was put on hour 2: whoever's turn comes next pushes the clock onto it.
            var mob = s.Mobs[0];
            int auroraireWas = s.Aur.CellId;
            await UntilTurnOfAsync(s.Fight, s.P2);
            int h2 = HourOf(s.Aur);
            bool mobOnNext = mob.CellId == HourCells[h2 % 12];
            await StartTurnAsync(s.Fight);
            Log(s, "p2 turn start");
            Assert.Equal(h2 % 12 + 1, HourOf(s.Aur));
            Assert.Equal(HourCells[h2 % 12], s.Aur.CellId);
            if (mobOnNext) Assert.Equal(auroraireWas, mob.CellId);
        }

        // «Chaque monstre laisse un glyphe à l'endroit où il commence son tour ; un personnage qui
        // y entre échange sa place avec ce monstre, l'Auroraire avance d'une heure et les deux
        // reçoivent le bonus du glyphe.» (Aerosol 3834: +1 MP.)
        [Fact]
        public async Task Walking_into_a_monster_glyph_swaps_with_it_advances_the_clock_and_boosts_both()
        {
            var s = await StartAsync(9_903_802, (3834, 228));
            if (s == null) return;
            var mob = s.Mobs[0];
            await UntilTurnOfAsync(s.Fight, mob);
            await TurnAsync(s.Fight);
            var glyph = s.Fight.Glifos.SingleOrDefault(g => g.Hechizo == 5011 && g.Dueno == mob.Id);
            Assert.NotNull(glyph);
            int glyphCell = glyph.Casillas.First();
            Assert.Equal(228, glyphCell);

            await UntilTurnOfAsync(s.Fight, s.P1);
            await StartTurnAsync(s.Fight);
            Assert.NotNull(s.Fight.Glifos.SingleOrDefault(g => g.Hechizo == 5011 && g.Dueno == mob.Id));
            // The monster has walked off its glyph; the character walks in.
            mob.CellId = 398;
            int hour = HourOf(s.Aur);
            int mpBefore = s.P1.CurrentMP;
            s.P1.CellId = glyphCell;
            await FightHandler.DispararLosGlifosAsync(null, s.Fight, s.P1, alPisar: true);
            Log(s, "p1 walked into the glyph");

            Assert.Equal(398, s.P1.CellId);
            Assert.Equal(glyphCell, mob.CellId);
            Assert.Equal(hour % 12 + 1, HourOf(s.Aur));
            Assert.True(s.P1.CurrentMP > mpBefore || s.P1.Buffs.Puestos.Any(b => b.EffectId == 128),
                "the character gets the Aerosol's +1 MP");
            Assert.Contains(mob.Buffs.Puestos, b => b.EffectId == 128);
        }

        // «Vortex commence avec 0 PM, il est indéplaçable et invulnérable.»
        [Fact]
        public async Task Vortex_starts_without_MP_unmovable_and_invulnerable()
        {
            var s = await StartAsync(9_903_803, (3834, 228));
            if (s == null) return;
            Assert.True(s.Boss.Buffs.TieneEstado(Invulnerable));
            Assert.True(s.Boss.Buffs.TieneEstado(Unmovable));
            Assert.True(s.Boss.Buffs.TieneEstado(Clock));
            Assert.Contains(s.Boss.Buffs.Puestos, b => b.EffectId == 169 && b.HechizoOrigen == 5006);
        }

        private static readonly Dictionary<int, Func<Fighter, bool>> HourBuff = new()
        {
            [1] = f => f.Buffs.Puestos.Any(b => b.EffectId == 418),
            [2] = f => f.Buffs.TieneEstado(96),
            [3] = f => f.Buffs.Puestos.Any(b => b.EffectId == 126),
            [4] = f => f.Buffs.Puestos.Any(b => b.EffectId == 128),
            [5] = f => f.Buffs.Puestos.Any(b => b.EffectId == 1163),
            [6] = f => f.Buffs.Puestos.Any(b => b.EffectId == 123),
            [7] = f => f.Buffs.Puestos.Any(b => b.EffectId == 420),
            [8] = f => f.Buffs.Puestos.Any(b => b.EffectId == 111),
            [9] = f => f.Buffs.Puestos.Any(b => b.EffectId == 118),
            [10] = f => f.Buffs.TieneEstado(157),
            [11] = f => f.Buffs.Puestos.Any(b => b.EffectId == 1078),
            [12] = f => f.Buffs.Puestos.Any(b => b.EffectId == 119),
        };

        private async Task<int> KillAndWaitForTheRaiseAsync(Setup s, Fighter victim)
        {
            await UntilTurnOfAsync(s.Fight, s.P1);
            await StartTurnAsync(s.Fight);
            int hour = HourOf(s.Aur);
            await FightHandler.TestKillAsync(null, s.Fight, victim, s.P1);
            Assert.False(victim.IsAlive);
            Assert.True(victim.Buffs.TieneEstado(220 + hour), "the corpse holds the hour it fell at");
            await EndTurnAsync(s.Fight);
            await UntilTurnOfAsync(s.Fight, s.Boss);
            await StartTurnAsync(s.Fight);
            Log(s, $"boss raised after a kill at hour {hour}");
            await EndTurnAsync(s.Fight);
            return hour;
        }

        // «Vortex réanime chaque monstre éliminé ; les monstres réanimés obtiennent le buff de
        // l'heure à laquelle ils ont été éliminés.» Revived at 20 to 30 % of their life (5003, 780).
        [Fact]
        public async Task A_killed_monster_comes_back_with_the_buff_of_the_hour_it_fell_at()
        {
            var s = await StartAsync(9_903_804, (3836, 228));
            if (s == null) return;
            var victim = s.Mobs[0];
            int hour = await KillAndWaitForTheRaiseAsync(s, victim);

            Assert.True(victim.IsAlive);
            Assert.InRange(victim.CurrentHP * 100.0 / victim.MaxHP, 19.5, 30.5);
            Assert.True(victim.Buffs.TieneEstado(220 + hour), "the hour state comes back with him");
            Assert.True(HourBuff[hour](victim), $"the buff of hour {hour}");
            Assert.False(victim.Buffs.TieneEstado(Corpse));
        }

        // «Tout au long du combat, il va ressusciter tous les monstres que vous tuez»: the ones
        // that fell together come back together, each where he fell.
        [Fact]
        public async Task Those_who_fell_in_one_turn_all_come_back_where_they_fell()
        {
            var s = await StartAsync(9_903_809, (3836, 228), (3834, 229), (3837, 242));
            if (s == null) return;
            await UntilTurnOfAsync(s.Fight, s.P1);
            await StartTurnAsync(s.Fight);
            int hour = HourOf(s.Aur);
            var cells = s.Mobs.ToDictionary(m => m, m => m.CellId);
            foreach (var mob in s.Mobs) await FightHandler.TestKillAsync(null, s.Fight, mob, s.P1);
            Assert.All(s.Mobs, m => Assert.False(m.IsAlive));
            await EndTurnAsync(s.Fight);
            await UntilTurnOfAsync(s.Fight, s.Boss);
            await StartTurnAsync(s.Fight);

            Assert.All(s.Mobs, m =>
            {
                Assert.True(m.IsAlive);
                Assert.Equal(cells[m], m.CellId);
                Assert.True(m.Buffs.TieneEstado(220 + hour));
            });
        }

        // His clock (236) is kept after round 25 by «h,m,d,e6611» (5008): a monster that has come
        // back is still one of them, and only a corpse is not.
        [Fact]
        public async Task A_monster_brought_back_keeps_the_clock_running_until_it_is_a_corpse()
        {
            var s = await StartAsync(9_903_810, (3836, 228));
            if (s == null) return;
            var mob = s.Mobs[0];
            await KillAndWaitForTheRaiseAsync(s, mob);
            Assert.True(mob.IsAlive && mob.EsInvocado && !mob.Buffs.TieneEstado(Corpse));

            for (int i = 0; i < 400 && s.Fight.RoundNumber < 30; i++)
            {
                mob.CurrentHP = mob.MaxHP;
                await TurnAsync(s.Fight);
            }
            Log(s, "round 30");
            Assert.True(mob.IsAlive);
            Assert.True(s.Boss.Buffs.TieneEstado(Clock) && s.Boss.Buffs.TieneEstado(Unmovable), "the phase goes on");

            // Down at the start of his turn, it is raised before the clock is looked at.
            mob.Buffs.QuitarEstado(Star);
            await UntilTurnOfAsync(s.Fight, s.P1);
            await StartTurnAsync(s.Fight);
            mob.Buffs.QuitarEstado(Star);
            await FightHandler.TestKillAsync(null, s.Fight, mob, s.P1);
            Assert.False(mob.IsAlive);
            await EndTurnAsync(s.Fight);
            for (int i = 0; i < 20 && s.Fight.CurrentFighter != s.Boss; i++) await TurnAsync(s.Fight);
            await TurnAsync(s.Fight);
            Assert.True(mob.IsAlive && !mob.Buffs.TieneEstado(Corpse));
            Assert.True(s.Boss.Buffs.TieneEstado(Clock) && s.Boss.Buffs.TieneEstado(Unmovable), "raised, it still keeps it");

            await FightHandler.GiveStateAsync(s.Fight, mob, Corpse, -1);
            for (int i = 0; i < 40 && s.Boss.Buffs.TieneEstado(Unmovable); i++) await TurnAsync(s.Fight);
            Assert.InRange(s.Fight.RoundNumber, 31, 34);
            Assert.False(s.Boss.Buffs.TieneEstado(Unmovable));
        }

        // «Un monstre éliminé une seconde fois à une heure où il l'a déjà été ne revient plus» --
        // in this version's data he comes back as an inert corpse (6611, invulnerable, turn
        // skipped) that no longer keeps the boss's clock running (5008 skips e6611).
        [Fact]
        public async Task Killed_again_under_its_star_a_monster_only_comes_back_as_an_inert_corpse()
        {
            var s = await StartAsync(9_903_805, (3836, 228));
            if (s == null) return;
            var victim = s.Mobs[0];
            int hour = await KillAndWaitForTheRaiseAsync(s, victim);
            Assert.True(victim.IsAlive);

            // The clock comes back to his hour at one of the character's turn starts: the star,
            // until the next character's turn start moves the clock on.
            for (int i = 0; i < 20; i++)
            {
                await UntilTurnOfAsync(s.Fight, s.P1);
                await StartTurnAsync(s.Fight);
                if (victim.Buffs.TieneEstado(Star)) break;
                await EndTurnAsync(s.Fight);
            }
            Log(s, "starred");
            Assert.True(victim.Buffs.TieneEstado(Star));
            Assert.Equal(hour, HourOf(s.Aur));
            await FightHandler.TestKillAsync(null, s.Fight, victim, s.P1);
            await EndTurnAsync(s.Fight);
            await UntilTurnOfAsync(s.Fight, s.Boss);
            await StartTurnAsync(s.Fight);
            Log(s, "raised after the starred kill");
            await EndTurnAsync(s.Fight);

            Assert.True(victim.Buffs.TieneEstado(Corpse));
            Assert.True(victim.Buffs.TieneEstado(Invulnerable));
            Assert.Contains(victim.Buffs.Puestos, b => b.EffectId == 140);

            // The corpse no longer renews the boss's clock: past round 25 the phase ends, the
            // corpse goes for good (141) and hands the buff of its hour to the boss (5009).
            for (int i = 0; i < 200 && s.Boss.Buffs.TieneEstado(Unmovable); i++) await TurnAsync(s.Fight);
            Log(s, "phase over");
            Assert.False(s.Boss.Buffs.TieneEstado(Unmovable));
            Assert.True(s.Fight.RoundNumber >= 25);
            Assert.False(victim.IsAlive);
            Assert.True(HourBuff[hour](s.Boss), "the boss takes the buff of the corpse's hour");
        }
            // «Une fois le dernier monstre éliminé, Vortex reste invulnérable et passe un tour, les
        // personnages reviennent sur leurs cases de départ, puis il perd son invulnérabilité.»
        // The clock state 236 lasts 25 rounds from the start (5006) and is renewed by every monster
        // still standing (5008 -> 5007, delay 25); without it, 5060 ends the phase.
        [Fact]
        public async Task With_no_monster_left_the_characters_go_back_and_Vortex_loses_his_invulnerability()
        {
            var s = await StartAsync(9_903_806, (3836, 228));
            if (s == null) return;
            var mob = s.Mobs[0];
            await UntilTurnOfAsync(s.Fight, s.P1);
            await StartTurnAsync(s.Fight);
            int startP1 = s.P1.CasillaAlEmpezarCombate;
            Assert.Equal(381, startP1);
            await FightHandler.GiveStateAsync(s.Fight, mob, Corpse, -1); // already a corpse for good
            await EndTurnAsync(s.Fight);

            int phaseRound = -1;
            for (int i = 0; i < 200 && phaseRound < 0; i++)
            {
                if (s.Fight.CurrentFighter == s.P1 || s.Fight.CurrentFighter == s.P2)
                    s.Fight.CurrentFighter.CellId = s.Fight.CurrentFighter == s.P1 ? 342 : 343;
                bool bossTurn = s.Fight.CurrentFighter == s.Boss;
                await StartTurnAsync(s.Fight);
                if (bossTurn && !s.Boss.Buffs.TieneEstado(Unmovable)) { phaseRound = s.Fight.RoundNumber; Log(s, "phase end"); }
                else await EndTurnAsync(s.Fight);
            }
            Assert.True(phaseRound >= 25, $"phase ended at round {phaseRound}");
            Assert.Equal(startP1, s.P1.CellId);
            Assert.Equal(s.P2.CasillaAlEmpezarCombate, s.P2.CellId);
            Assert.True(s.Boss.Buffs.TieneEstado(Invulnerable), "still invulnerable for this turn");
            Assert.Contains(s.Boss.Buffs.Puestos, b => b.EffectId == 140);
            Assert.DoesNotContain(s.Boss.Buffs.Puestos, b => b.EffectId == 169 && b.HechizoOrigen == 5006);
            await EndTurnAsync(s.Fight);

            await UntilTurnOfAsync(s.Fight, s.Boss);
            await StartTurnAsync(s.Fight);
            Log(s, "next boss turn");
            Assert.False(s.Boss.Buffs.TieneEstado(Invulnerable));
            Assert.DoesNotContain(s.Boss.Buffs.Puestos, b => b.EffectId == 140);
        }
            // Vortex's own spells while he is invulnerable: 5062 has the Auroraire cast 5061, which
        // erodes and hits (776, 97, 1096) the characters on its lines, and 5064, aimed at a revived
        // monster (74), puts 76 on the characters within two cells of it (5063).
        [Fact]
        public async Task Vortex_spells_5062_and_5064_reach_the_Auroraire_and_the_revived()
        {
            var s = await StartAsync(9_903_807, (3836, 228));
            if (s == null) return;
            var aur = s.Aur;
            s.P1.CellId = aur.CellId + 14;
            int hp = s.P1.CurrentHP;
            await FightHandler.AplicarEfectosAsync(null, s.Fight, s.Boss, 5062, 1, aur, EffectEngine.AlLanzar, aur.CellId);
            Log(s, "5062 on the Auroraire");
            Assert.True(s.P1.CurrentHP < hp, "the Auroraire's 5061 hits the character on its line");
            Assert.Contains(s.P1.Buffs.Puestos, b => b.EffectId == 776);
            s.P1.CellId = 381;

            var victim = s.Mobs[0];
            await KillAndWaitForTheRaiseAsync(s, victim);
            Assert.True(victim.Buffs.TieneEstado(74));
            s.P2.CellId = victim.CellId + 14;
            await FightHandler.AplicarEfectosAsync(null, s.Fight, s.Boss, 5064, 1, victim, EffectEngine.AlLanzar, victim.CellId);
            Log(s, "5064 on the revived");
            Assert.True(s.P2.Buffs.TieneEstado(76));
            Assert.False(s.P1.Buffs.TieneEstado(76));
        }
    }
}
