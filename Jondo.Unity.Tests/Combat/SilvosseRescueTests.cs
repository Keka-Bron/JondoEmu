using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Silvosse's rescue encounter uses the actual catalogue. This is a healing
    /// fight, not a damage race. None of the fixtures touch the live QA character.
    /// </summary>
    [Collection("MapManager")]
    public class SilvosseRescueTests
    {
        private const int Template = 7684, Verdant = 28357, BehaviourLevel = 75725;
        private static (FightInstance Fight, Fighter Player, Fighter Boss) Scene()
        {
            var fight = new FightInstance(7684, 232260610);
            var p = new Fighter
            {
                Id = 9_970_441, Name = "Healer", CellId = 301, Level = 200,
                MaxHP = 5000, CurrentHP = 5000, MaxAP = 12, CurrentAP = 12,
                MaxMP = 6, CurrentMP = 6, Breed = 8, Initiative = 1000,
            };
            var boss = new Fighter
            {
                Id = -1, Name = "Silvosse", IsMonster = true, MonsterId = Template,
                CellId = 300, Level = 200, MaxHP = 200000, CurrentHP = 200000,
                MaxAP = 16, CurrentAP = 16, MaxMP = 6, CurrentMP = 6,
                Conducta = SpellCriteria.SpellOfLevel(BehaviourLevel),
            };
            fight.AddPlayer(p); fight.AddMonster(boss);
            p.CellId = 301; boss.CellId = 300;
            fight.StartFight();
            return (fight, p, boss);
        }

        [Fact]
        public void Equipped_verdant_spell_uses_its_announced_grade_and_real_range()
        {
            var (fight, player, boss) = Scene();
            var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
            session.State.CharacterId = player.Id;
            session.State.EquipmentItems[1] = new Equipment.Item { Uid = 1, Template = 29135, Position = 9 };
            var other = GameSession.SinSocket();
            other.State.CharacterId = player.Id + 1;
            using var context = SessionContext.Push(other);
            Assert.Equal(1, FightHandler.CastingGradeOf(session, player, Verdant));
            Assert.Equal(4, FightHandler.ReachOf(session, fight, player, Verdant).Max);
            Assert.NotEqual(1, FightHandler.CastingGradeOf(session, boss, Verdant));
            session.State.EquipmentItems[1].Position = Equipment.Bag;
            Assert.NotEqual(1, FightHandler.CastingGradeOf(session, player, Verdant));
        }

        [Fact]
        public async Task Starting_behaviour_begins_at_one_percent_and_prevents_ordinary_damage()
        {
            var (fight, player, boss) = Scene();
            Assert.NotEqual(0, boss.Conducta.Spell);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            Assert.Equal(2000, boss.CurrentHP);
            Assert.Equal(200000, boss.MaxHP);
            Assert.True(boss.Buffs.TieneEstado(56));
            Assert.True(SpellStates.IsIncurable(boss));
        }

        [Fact]
        public async Task Verdant_heals_the_real_boss_but_keeps_him_invulnerable()
        {
            var (fight, player, boss) = Scene();
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            Assert.Equal(2000, boss.CurrentHP);
            await FightHandler.AplicarEfectosAsync(null, fight, player, Verdant, 1, boss,
                                                   EffectEngine.AlLanzar, boss.CellId);
            Assert.Equal(8000, boss.CurrentHP);
            Assert.True(boss.Buffs.TieneEstado(56));
            Assert.True(SpellStates.IsIncurable(boss));
        }

        [Fact]
        public async Task Reaching_full_life_resolves_the_rescue_on_the_boss_next_turn()
        {
            var (fight, player, boss) = Scene();
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            // Near-full HP is an engine test fixture, never a live quest shortcut.
            boss.CurrentHP = 198000;
            await FightHandler.AplicarEfectosAsync(null, fight, player, Verdant, 1, boss,
                                                   EffectEngine.AlLanzar, boss.CellId);
            Assert.Equal(200000, boss.CurrentHP);
            Assert.True(boss.IsAlive);
            Assert.True(player.IsAlive);
            await FightHandler.EngancheAsync(null, fight, boss, EffectEngine.AlEmpezarElTurno);
            Assert.False(boss.IsAlive);
            Assert.True(player.IsAlive);
        }
    }
}
