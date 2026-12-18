using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The Dofus de la Fuente (item 34577, client 3.8): its 1175 gives the spell 31720, «Cuando el
    /// portador tiene menos de un 50% de vida, gana un 30% de resistencias (2 turnos, 1 vez por
    /// combate)» (its description, 1234560).
    /// </summary>
    /// <remarks>
    /// The three grades are the 3.8 client's SpellLevels rows, word for word: grade 1 hooks grade 2
    /// on every life change and at once ("...|I|LPU"); grade 2 casts grade 3 on its caster while his
    /// life is under half ("C,*V50"); grade 3 takes the spell's own effects away (406 31720, so the
    /// hook goes and it is once a fight) and gives 1076, +30% resistance to every element, for two
    /// turns. The 3.6 world has no such spell, so they are written for the test.
    /// </remarks>
    [Collection(WrittenSpellRows.Name)]
    public class SourceDofusTests
    {
        private const int Source = 31720;
        private const int EveryElementResistance = 1076;

        private const string Grade1 = """
            [{"m_flags":2,"effectUid":435020,"effectId":792,"order":0,"targetMask":"C","duration":0,"dispellable":3,"delay":0,"triggers":"V|VA|VM|VE|TB|TE|D|H|PD|DTB|DTE|DV|I|LPU","effectElement":-1,"spellId":31720,"effectTriggerDuration":63,"zoneDescr":{"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1},"value":999,"diceNum":31720,"diceSide":2}]
            """;

        private const string Grade2 = """
            [{"m_flags":0,"effectUid":435022,"effectId":792,"order":0,"targetMask":"C,*V50","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":31720,"effectTriggerDuration":0,"zoneDescr":{"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1},"value":0,"diceNum":31720,"diceSide":3}]
            """;

        private const string Grade3 = """
            [{"m_flags":79,"effectUid":435023,"effectId":406,"order":0,"targetMask":"C","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":31720,"effectTriggerDuration":0,"zoneDescr":{"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1},"value":31720,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":435021,"effectId":1076,"order":1,"targetMask":"C","duration":2,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":31720,"effectTriggerDuration":0,"zoneDescr":{"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1},"value":0,"diceNum":30,"diceSide":0}]
            """;

        private static void WriteTheClientRows()
        {
            SpellEffects.Write(Source, 1, Grade1);
            SpellEffects.Write(Source, 2, Grade2);
            SpellEffects.Write(Source, 3, Grade3);
        }

        private static Fighter Character(long id, int cell, int life) => new()
        {
            Id = id, TeamId = 0, CellId = cell, MaxHP = 2000, CurrentHP = life, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        private static Fighter Monster(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, MaxHP = 900, CurrentHP = 900, Level = 50,
            MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, IsMonster = true, MonsterId = 494,
        };

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        /// <summary>Worn into the fight, as the passives' cascade casts it before the first turn.</summary>
        private static async Task<(FightInstance Fight, Fighter Bearer)> Wearing(int life)
        {
            WriteTheClientRows();
            var fight = new FightInstance(1, 1);
            var bearer = Character(1, 300, life);
            fight.AddPlayer(bearer);
            fight.AddOpponent(Monster(-1, Beside(300, 2, 0)));
            bearer.Buffs.PonerActitud(Source, givenInRound: 1);
            await FightHandler.AplicarEfectosAsync(null, fight, bearer, Source, 1, bearer, EffectEngine.AlLanzar,
                                                   bearer.CellId, armar: false);
            return (fight, bearer);
        }

        private static int Resistances(Fighter bearer)
            => bearer.Buffs.Puestos.Count(b => b.EffectId == EveryElementResistance && b.HechizoOrigen == Source);

        [Fact]
        public async Task Above_half_his_life_a_blow_gives_nothing()
        {
            var (fight, bearer) = await Wearing(life: 2000);
            bearer.CurrentHP = 1000;   // exactly half is not under half

            await FightHandler.DispararAsync(null, fight, bearer, "D");
            await FightHandler.DispararAsync(null, fight, bearer, "LPU");

            Assert.Equal(0, Resistances(bearer));
            Assert.Contains(Source, bearer.Buffs.Actitudes);
        }

        [Fact]
        public async Task Under_half_his_life_he_gains_thirty_resistance_for_two_turns_once()
        {
            var (fight, bearer) = await Wearing(life: 2000);
            bearer.CurrentHP = 999;

            await FightHandler.DispararAsync(null, fight, bearer, "D");

            var resistance = Assert.Single(bearer.Buffs.Puestos, b => b.EffectId == EveryElementResistance && b.HechizoOrigen == Source);
            Assert.Equal(30, resistance.Cuanto);
            Assert.Equal(fight.RoundNumber + 2, resistance.CaducaEnRonda);   // two turns
            Assert.Equal(30, bearer.Buffs.De(101, fight.RoundNumber));   // characteristic 101: every element
            Assert.DoesNotContain(Source, bearer.Buffs.Actitudes);

            // "1 vez por combate": more blows, more turns, still under half -- nothing more.
            bearer.CurrentHP = 500;
            foreach (string trigger in new[] { "D", "V", "LPU", "TB", "TE", "D" })
                await FightHandler.DispararAsync(null, fight, bearer, trigger);
            Assert.Equal(1, Resistances(bearer));
        }

        [Fact]
        public async Task Starting_the_fight_under_half_fires_it_at_once()
        {
            var (fight, bearer) = await Wearing(life: 700);

            Assert.Equal(1, Resistances(bearer));
            Assert.DoesNotContain(Source, bearer.Buffs.Actitudes);

            await FightHandler.DispararAsync(null, fight, bearer, "D");
            Assert.Equal(1, Resistances(bearer));
        }
    }
}
