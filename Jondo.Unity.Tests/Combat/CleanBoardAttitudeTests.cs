using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The harness's clean board (FightHandler.FreshTurnAsync) keeps the rows of each fighter's
    /// attitudes at the grade he holds them, and those the fight started with, and takes off what an
    /// attitude's other grades left since: the Beliade passive's answers to her belaura's size and to
    /// Discordia, which outlived the counter they answered. A belaura is then as at the start, and
    /// whoever stands in it now has come in.
    /// </summary>
    /// <remarks>
    /// Which attitudes have rows at another grade than the one they are held at (read off SpellLevels,
    /// the chains 792/1160/2160... naming an attitude at another grade; 3.6 and 3.8 world.db): of the
    /// class passives, the Beliade's 33268 (grades 2-5) and the Selatrop's 14631 (grade 2, a portal
    /// gone through); of the initial spells, the ones that move between their own grades (the Ocra's
    /// 32462 and 32480, the Steamer's 29145 on state 5282, the Sadida's 29642/29667/29668, the
    /// Forgelance's 24390, the Beliade's 33247, 33307, 33316, 33317, 33433); and many items' and
    /// summons' own spells. All of them are cast by what happened in the fight -- a trigger, another
    /// spell -- and go now like any spell's rows, unless the fight started with them. What does not
    /// change is pinned here: the rows at the held grade, at any grade from the start, and a kept board.
    /// </remarks>
    public class CleanBoardAttitudeTests
    {
        private const int BeliadePassive = 33268;   // «Los Linajes Beliades»
        private const int IgnemikhalBelaura = 33264;   // the lineage's belaura: 403 of halo 14, shape C2
        private const int BelauraSize = 33276;   // the counter of its size: opens at 2, bottom 1, top 4
        private const int Inspiracion = 33235;
        private const int Belaura = 14;
        private const int Syncro = 24941;   // the Xelor's syncro, held at his level's grade (one of its thirteen)
        private const int CaptureNet = 32711;   // a capture's permission, its grades 2-5 chained at the start
        private const int EnterSpell = 6346;   // stands in for the belaura's enter spell (33272) on 3.6 data

        private static int _uid;

        private static Fighter Person(long id, int team, int cell) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 3000, CurrentHP = 3000, Level = 200,
            MaxAP = 7, CurrentAP = 7, MaxMP = 3, CurrentMP = 3, Initiative = id > 0 ? 1000 : 1,
            IsMonster = id < 0, MonsterId = id < 0 ? 494 : 0,
        };

        private static Buff Row(Fighter on, int effect, int spell, int grade, long caster, int dice = 0, int side = 0, int value = 0, int state = 0)
            => on.Buffs.Poner(new Buff
            {
                EffectId = effect, EffectUid = 900_000 + ++_uid, MaxStacks = -1, Quien = caster, HechizoOrigen = spell, NivelOrigen = grade,
                CaducaEnRonda = -1, Dado = dice, Cara = side, Valor = value, Estado = state,
            }, () => 900_000 + ++_uid);

        private static (FightInstance Fight, Fighter Me, Fighter Foe) Board(long me, int myCell, int foeCell)
        {
            var fight = new FightInstance(me % 100_000, 990_022_000 + me % 1000);
            var mine = Person(me, 0, myCell);
            var foe = Person(-1, 1, foeCell);
            fight.AddPlayer(mine);
            fight.AddOpponent(foe);
            fight.StartFight();
            return (fight, mine, foe);
        }

        private static int Cell(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        [Theory]
        // As before: what an attitude puts at the grade he holds it stays, whatever that grade --
        // the Xelor's syncro at its tenth, whose telefrag states were lost when it was wiped.
        [InlineData(Syncro, 10, 10, true)]
        [InlineData(CaptureNet, 1, 1, true)]
        // An attitude's other grades, cast since by what happened in the fight: the Beliade's
        // passive answering her belaura's size (2) and Discordia (3), the Selatrop's bonus for a
        // portal gone through (14631 grade 2), the Ocra's damage after a blow (32480 grade 2).
        [InlineData(BeliadePassive, 1, 2, false)]
        [InlineData(BeliadePassive, 1, 3, false)]
        [InlineData(14631, 1, 2, false)]
        [InlineData(32480, 1, 2, false)]
        // Held at its tenth, a row of the syncro's first grade is another grade's.
        [InlineData(Syncro, 10, 1, false)]
        public async Task A_clean_board_keeps_an_attitudes_rows_at_the_grade_it_is_held(int spell, int held, int grade, bool stays)
        {
            var (fight, me, _) = Board(54_000_022_000 + spell % 1000 * 10 + grade, 300, 500);
            me.Buffs.PonerActitud(spell, held);
            await using var wire = await PortalTests.Wire.Open(me.Id);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);

            var row = Row(me, 950, spell, grade, me.Id, value: 7105, state: 7105);
            var spells = Row(me, 138, 13247, 1, me.Id, 100, 0, 0);   // any spell's, not an attitude's
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);

            Assert.Equal(stays, me.Buffs.Puestos.Contains(row));
            Assert.DoesNotContain(spells, me.Buffs.Puestos);
        }

        [Fact]
        public async Task A_clean_board_keeps_and_puts_back_what_the_fight_started_with_at_any_grade()
        {
            var (fight, me, _) = Board(54_000_022_101, 300, 500);
            me.Buffs.PonerActitud(CaptureNet);
            // Its grade 5 chained at the start by its grade 1 (2160): the permission's state 7114.
            var permission = Row(me, 950, CaptureNet, 5, me.Id, value: 7114, state: 7114);
            await using var wire = await PortalTests.Wire.Open(me.Id);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);
            Assert.Contains(permission, me.Buffs.Puestos);

            // A spell took it off since: the clean board is the fight's start, and it comes back.
            me.Buffs.QuitarFila(permission);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);
            Assert.Contains(permission, me.Buffs.Puestos);
        }

        [Fact]
        public async Task A_kept_board_keeps_an_attitudes_rows_at_every_grade()
        {
            var (fight, me, _) = Board(54_000_022_102, 300, 500);
            me.Buffs.PonerActitud(BeliadePassive);
            await using var wire = await PortalTests.Wire.Open(me.Id);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);

            var shape = Row(me, Halos.SetShape, BeliadePassive, 2, me.Id, Belaura, 0);
            var hook = new Buffs.ActiveSpell { Hechizo = BeliadePassive, Grado = 3, CaducaEnRonda = -1 };
            me.Buffs.ActiveSpells.Add(hook);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me, keepBoard: true);

            Assert.Contains(shape, me.Buffs.Puestos);
            Assert.Contains(hook, me.Buffs.ActiveSpells);
        }

        [Fact]
        public async Task A_clean_board_takes_off_the_hooks_of_an_attitudes_other_grades_and_keeps_its_own()
        {
            var (fight, me, _) = Board(54_000_022_103, 300, 500);
            me.Buffs.PonerActitud(BeliadePassive);
            var atTheStart = new Buffs.ActiveSpell { Hechizo = BeliadePassive, Grado = 4, CaducaEnRonda = -1 };
            me.Buffs.ActiveSpells.Add(atTheStart);
            await using var wire = await PortalTests.Wire.Open(me.Id);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);

            var own = new Buffs.ActiveSpell { Hechizo = BeliadePassive, Grado = 1, CaducaEnRonda = -1 };
            var handedOver = new Buffs.ActiveSpell { Hechizo = BeliadePassive, Grado = 3, CaducaEnRonda = -1 };
            me.Buffs.ActiveSpells.Add(own);
            me.Buffs.ActiveSpells.Add(handedOver);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, me);

            Assert.Contains(own, me.Buffs.ActiveSpells);
            Assert.Contains(atTheStart, me.Buffs.ActiveSpells);
            Assert.DoesNotContain(handedOver, me.Buffs.ActiveSpells);
        }

        /// <summary>
        /// Measured on the 3.8 sweep (beliade-spells, H3): after a refresh the board kept the passive's
        /// 404, 7434, 7277, 434 and 7289 while the counter was back at 2 -- Inspiración refused for
        /// state 7289, Ovación for 7434, every belaura row of Hacha de Ámbar and Uroboro missing.
        /// </summary>
        [Fact]
        public async Task A_clean_board_brings_the_belaura_back_on_and_whoever_stands_in_it_comes_in_once()
        {
            // Halo 14 with an enter spell this data has (6346 grade 2: +50 power to a,A, with no end) and the shapes C1-C3.
            using var halos = new HaloTable(Belaura, (EnterSpell, 2), ('C', 1), ('C', 2), ('C', 3));
            var (fight, beliade, foe) = Board(54_000_022_104, 300, Cell(300, 6, 0));
            beliade.Buffs.PonerActitud(BeliadePassive);
            beliade.Buffs.PonerActitud(IgnemikhalBelaura);
            // The start: the lineage's belaura on her (shape 1, C2) and the passive's size counter at 2.
            Row(beliade, Halos.Shape, IgnemikhalBelaura, 1, beliade.Id, Belaura, 1);
            Row(beliade, Counters.Open, BelauraSize, 1, beliade.Id, 2, 1, 4);
            fight.HasHalosOrCounters = true;
            await using var wire = await PortalTests.Wire.Open(beliade.Id);
            await FightHandler.SyncHalosAsync(wire.Session.Stream, fight);
            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, beliade);
            Assert.Equal(new[] { (Belaura, beliade.Id, beliade.Id) }, fight.InsideHalos.ToArray());

            // An earlier try: the foe came into the belaura, Inspiración took the size to 1 (and the
            // passive's grade 2 answered: shape C1, state 7289), then Discordia handed it over
            // (grade 3: hers off, state 7434). Everybody went out of a belaura switched off.
            foe.CellId = Cell(300, 2, 0);
            await FightHandler.SyncHalosAsync(wire.Session.Stream, fight);
            Assert.Contains((Belaura, beliade.Id, foe.Id), fight.InsideHalos);
            Row(beliade, Counters.Take, Inspiracion, 1, beliade.Id, BelauraSize, 0, 1);
            var shape = Row(beliade, Halos.SetShape, BeliadePassive, 2, beliade.Id, Belaura, 0);
            var small = Row(beliade, 950, BeliadePassive, 2, beliade.Id, value: 7289, state: 7289);
            var off = Row(beliade, Halos.Off, BeliadePassive, 3, beliade.Id, Belaura);
            var handed = Row(beliade, 950, BeliadePassive, 3, beliade.Id, value: 7434, state: 7434);
            await FightHandler.SyncHalosAsync(wire.Session.Stream, fight);
            Assert.Empty(fight.InsideHalos);
            Assert.Equal(1, Counters.Of(beliade.Buffs, BelauraSize, fight.RoundNumber));

            await FightHandler.FreshTurnAsync(wire.Session.Stream, fight, beliade);

            Assert.DoesNotContain(beliade.Buffs.Puestos, r => r == shape || r == small || r == off || r == handed);
            Assert.Equal(2, Counters.Of(beliade.Buffs, BelauraSize, fight.RoundNumber));
            Assert.Equal(new Halos.Halo(Belaura, beliade.Id, 1), Assert.Single(Halos.Of(beliade.Buffs, fight.RoundNumber)));
            Assert.True(fight.InsideHalos.SetEquals(new[] { (Belaura, beliade.Id, beliade.Id), (Belaura, beliade.Id, foe.Id) }));
            // What coming in gives, once each: the foe came in again; she, in since the start, kept hers.
            Assert.Single(foe.Buffs.Puestos, r => r.HechizoOrigen == EnterSpell && r.Quien == beliade.Id);
            Assert.Single(beliade.Buffs.Puestos, r => r.HechizoOrigen == EnterSpell);
        }

        /// <summary>
        /// The client's halos (datos/spell_halos.json) for one test: a 3.6 data root has none. Only the
        /// halo given is there; the others read as none, as they do without the file.
        /// </summary>
        private sealed class HaloTable : IDisposable
        {
            private static readonly FieldInfo Table = typeof(SpellHalos).GetField("_halos", BindingFlags.NonPublic | BindingFlags.Static)!;
            private readonly object? _before;

            public HaloTable(int halo, (int Spell, int Grade) enter, params (int Form, int Size)[] shapes)
            {
                _before = Table.GetValue(null);
                Table.SetValue(null, new Dictionary<int, SpellHalos.Info> { [halo] = new(enter, (0, 0), shapes) });
            }

            public void Dispose() => Table.SetValue(null, _before);
        }
    }
}
