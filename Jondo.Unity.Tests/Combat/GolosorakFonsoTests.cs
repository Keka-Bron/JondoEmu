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
    /// Golosorak (3373, the wanted Glourdorak) is invulnerable for the whole fight. His Golosfulgor
    /// (2545) puts Fonso Cacnoob (93) on a player and arms 2551 "under TE" on «L,e94» (somebody who
    /// does not carry Pacette Foinoube yet); a player who ends his turn beside him with 93 casts
    /// 2551, which lifts the invulnerability (952 on 56) for a turn. «Le personnage qui a l'état
    /// Fonso Cacnoob doit alors terminer son tour en mêlée avec Glourdorak» (Dofus pour les noobs,
    /// «On recherche Glourdorak»). The mask was read again at the end of his turn, with 94 already
    /// on him, and nothing ever happened.
    /// </summary>
    [Collection("MapManager")]
    public class GolosorakFonsoTests
    {
        private const int Golosorak = 3373, Golosfulgor = 2545, Invulnerable = 56, Fonso = 93;
        private const long Map = 110895617;

        [Fact]
        public async Task A_player_with_Fonso_ending_his_turn_beside_him_lifts_his_invulnerability()
        {
            if (!SpellEffects.De(Golosfulgor, 2).Any(row => row.EffectId == 792)) return;   // no spell data

            var boss = new Fighter
            {
                Id = -1, TeamId = 1, CellId = 316, IsMonster = true, MonsterId = Golosorak, Level = 200,
                MaxHP = 34000, CurrentHP = 34000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            int next = MapGeometry.GetNeighbors(316).First();
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = next, MaxHP = 5000, CurrentHP = 5000, Level = 200,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
            };
            var fight = new FightInstance(990_003_373, Map);
            fight.AddPlayer(player);
            fight.AddOpponent(boss);
            fight.StartFight();

            boss.Buffs.PonerEstado(Invulnerable);
            Assert.True(boss.Buffs.TieneEstado(Invulnerable));

            await FightHandler.AplicarEfectosAsync(null, fight, boss, Golosfulgor, 2, player,
                                                   EffectEngine.AlLanzar, player.CellId);
            Assert.True(player.Buffs.TieneEstado(Fonso));

            // His next turn: Pacette Foinoube (94), put "in 1 turn", is on him by now.
            player.Buffs.PonerEstado(94);

            await FightHandler.EngancheAsync(null, fight, player, EffectEngine.AlAcabarElTurno);
            Assert.False(SpellStates.IsInvulnerable(boss));
        }
    }
}
