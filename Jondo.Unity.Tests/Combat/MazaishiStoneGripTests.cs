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
    /// The colossal mazaishi's behaviour spell, Stone Grip (17098): invulnerable from the start
    /// (state 56), and two 792 armed at the cast on every enemy ("A", zone a). Tackled by him (T),
    /// the enemy casts 17099 g1: state 1998 on himself and the colossus's 56 disabled for the round.
    /// Using an MP then (CMPARR) casts 17099 g2 -> g3, which only takes on whoever holds 1998: a
    /// 5-cell push, two cut stones (6377, spell 17100) and 1998 gone. Each stone's own behaviour
    /// (17101) takes 20 tackle from the colossus. The guide: invulnerable until you escape his
    /// melee; each escape summons a stone and he loses 20 tackle per stone.
    /// </summary>
    [Collection("MapManager")]
    public class MazaishiStoneGripTests
    {
        private const int Colossus = 6363;
        private const int CutStone = 6377;
        private const int StoneGrip = 17098;
        private const int StoneTackle = 17101;
        private const int Held = 1998;
        private const int Invulnerable = 56;
        private const int ColossusTackle = 50;

        private const int Kuatinbe = 6250;
        private const int Pandasiman = 17066;

        private static bool HasData => SpellEffects.De(StoneGrip, 1).Count > 0
                                       && SpellEffects.De(17099, 3).Count > 0
                                       && SpellEffects.De(17100, 1).Count > 0;

        private static Fighter Character(long id, int cell) => new()
        {
            Id = id, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 200,
            MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5,
        };

        private static Fighter Monster(long id, int template, int cell) => new()
        {
            Id = id, CellId = cell, MaxHP = 3000, CurrentHP = 3000, Level = 130, IsMonster = true,
            MonsterId = template, MaxAP = 10, CurrentAP = 10, MaxMP = 5, CurrentMP = 5,
        };

        /// <summary>
        /// A character next to the colossus, a cell to walk to out of his contact, and the colossus's
        /// behaviour cast as the fight's start casts it.
        /// </summary>
        private static async Task<(FightInstance Fight, Fighter Character, Fighter Boss, int Away)> TheFightAsync()
        {
            var fight = new FightInstance(1, 1);
            var character = Character(10, 300);
            var boss = Monster(-1, Colossus, 314);
            Assert.Equal(1, MapGeometry.Distance(character.CellId, boss.CellId));
            int away = MapGeometry.GetNeighbors(character.CellId).First(c => MapGeometry.Distance(c, boss.CellId) > 1);
            // Half his points kept: (50 + 2) / (2 x (50 + 2)).
            character.Otras[Tackle.EscapeCharacteristic] = ColossusTackle;
            boss.Otras[Tackle.TackleCharacteristic] = ColossusTackle;
            fight.AddPlayer(character);
            fight.AddMonster(boss);
            fight.StartFight();
            boss.Conducta = (StoneGrip, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            return (fight, character, boss, away);
        }

        private static int Stones(FightInstance fight)
            => fight.Todos.Count(f => f.IsAlive && f.MonsterId == CutStone);

        /// <summary>The behaviour makes him invulnerable and arms Stone Grip on his enemy.</summary>
        [Fact]
        public async Task The_behaviour_arms_stone_grip_on_his_enemies()
        {
            if (!HasData) return;
            var (_, character, boss, _) = await TheFightAsync();

            Assert.True(boss.Buffs.TieneEstado(Invulnerable));
            Assert.Contains(character.Buffs.ActiveSpells, h => h.Hechizo == StoneGrip && h.Lanzador == boss.Id);
            Assert.DoesNotContain(boss.Buffs.ActiveSpells, h => h.Hechizo == StoneGrip);
        }

        /// <summary>An MP used without being held first takes on nobody: no push, no stone.</summary>
        [Fact]
        public async Task Using_an_MP_without_being_held_does_nothing()
        {
            if (!HasData) return;
            var (fight, character, boss, _) = await TheFightAsync();

            await FightHandler.StepsWalkedAsync(null, fight, character, 1);

            Assert.Equal(300, character.CellId);
            Assert.Equal(0, Stones(fight));
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));
        }

        /// <summary>
        /// A walk out of his contact is tackled, and the tackle (T) marks the character and lifts the
        /// colossus's invulnerability. The MP he then uses pushes him, brings two cut stones and
        /// clears the mark; each stone takes 20 tackle from the colossus.
        /// </summary>
        [Fact]
        public async Task Escaping_his_melee_lifts_the_invulnerability_and_brings_two_stones()
        {
            if (!HasData) return;
            var (fight, character, boss, away) = await TheFightAsync();

            var walked = await FightHandler.WalkPathAsync(fight, character, new[] { character.CellId, away });

            Assert.Equal(new[] { 300, away }, walked);
            Assert.True(character.CurrentMP < 4);
            Assert.True(character.Buffs.TieneEstado(Held));
            Assert.False(boss.Buffs.TieneEstado(Invulnerable));

            await FightHandler.StepsWalkedAsync(null, fight, character, walked.Count - 1);

            Assert.NotEqual(away, character.CellId);
            Assert.Equal(2, Stones(fight));
            Assert.False(character.Buffs.TieneEstado(Held));
            Assert.Equal(ColossusTackle - 2 * 20, FightHandler.TackleOf(boss, fight.RoundNumber));
        }

        /// <summary>
        /// A quest's passive that is the monster's own behaviour spell is not put on him again as an
        /// attitude: the behaviour already casts and arms it, and as an attitude its rows answered
        /// his own moves (tackled, the colossus lifted his own invulnerability). Another spell still is.
        /// </summary>
        [Fact]
        public void A_passive_that_is_the_behaviour_spell_is_not_doubled()
        {
            var fight = new FightInstance(1, 1);
            var character = Character(10, 300);
            var boss = Monster(-1, Colossus, 314);
            boss.Conducta = (StoneGrip, 1);
            fight.AddPlayer(character);
            fight.AddMonster(boss);

            FightHandler.ApplyRules(fight, character, new FightInstance.QuestRules(
                new int[0], new[] { (Colossus, StoneGrip), (Colossus, StoneTackle) }, new (int, int)[0], 0));

            Assert.DoesNotContain(StoneGrip, boss.Buffs.Actitudes);
            Assert.Contains(StoneTackle, boss.Buffs.Actitudes);
        }

        /// <summary>
        /// Master Kuatinbe's Pandasiman (17066), whose quest fight named it as a passive too: held as
        /// his behaviour alone, being tackled still drops his invulnerability (17067).
        /// </summary>
        [Fact]
        public async Task Kuatinbe_behaviour_alone_drops_his_invulnerability_when_tackled()
        {
            if (SpellEffects.De(Pandasiman, 1).Count == 0 || SpellEffects.De(17067, 1).Count == 0) return;
            var fight = new FightInstance(1, 1);
            var character = Character(10, 300);
            var master = Monster(-1, Kuatinbe, 314);
            fight.AddPlayer(character);
            fight.AddMonster(master);
            fight.StartFight();
            master.Conducta = (Pandasiman, 1);
            FightHandler.ApplyRules(fight, character, new FightInstance.QuestRules(
                new int[0], new[] { (Kuatinbe, Pandasiman) }, new (int, int)[0], 0));
            Assert.Empty(master.Buffs.Actitudes);

            await FightHandler.LanzarLaConductaAsync(null, fight, master);
            Assert.True(master.Buffs.TieneEstado(Invulnerable));

            await FightHandler.DispararAsync(null, fight, master, FightHandler.TackledTrigger);

            Assert.False(master.Buffs.TieneEstado(Invulnerable));
        }
    }
}
