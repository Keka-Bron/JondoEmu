using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    [Collection("MapManager")]
    public class ElementalDamageBuffTests
    {
        private readonly FightInstance _fight = new(1, 1);
        private readonly Fighter _caster = new() { Id = 1, Level = 200, MaxHP = 5000, CurrentHP = 5000 };
        private readonly Fighter _target = new() { Id = 2, Level = 200, MaxHP = 5000, CurrentHP = 5000 };

        public ElementalDamageBuffTests()
        {
            _fight.AddPlayer(_caster);
            _fight.AddOpponent(_target);
            _caster.CellId = 300;
            _target.CellId = 301;
        }

        private void Add(int stat, int amount, int start = 1, int end = -1, bool pending = false)
            => _caster.Buffs.Poner(new Buff
            {
                Caracteristica = stat, Cuanto = amount, MaxStacks = -1,
                EmpiezaEnRonda = start, CaducaEnRonda = end, Pendiente = pending,
            }, _fight.SiguienteEmbrujo);

        private async Task<int> Hit(int effect, ElementType element, bool critical = false, Fighter caster = null)
        {
            var blow = new SpellEffect
            {
                EffectId = effect, EffectUid = 900001, Element = (int)element, DiceNum = 100, TargetMask = "A",
            };
            int before = _target.CurrentHP;
            await FightHandler.HurtAsync(null, _fight, caster ?? _caster, 900001, 1, _target, _target.CellId,
                                         critico: critical, tirada: new[] { blow });
            return before - _target.CurrentHP;
        }

        [Theory]
        [InlineData(97, ElementType.Earth, 88, 12)]
        [InlineData(97, ElementType.Earth, 88, -12)]
        [InlineData(99, ElementType.Fire, 89, 12)]
        [InlineData(99, ElementType.Fire, 89, -12)]
        [InlineData(96, ElementType.Water, 90, 12)]
        [InlineData(96, ElementType.Water, 90, -12)]
        [InlineData(98, ElementType.Air, 91, 12)]
        [InlineData(98, ElementType.Air, 91, -12)]
        [InlineData(100, ElementType.Neutral, 92, 12)]
        [InlineData(100, ElementType.Neutral, 92, -12)]
        public async Task Elemental_damage_adds_to_general_and_critical_damage(int effect, ElementType element, int stat, int amount)
        {
            Add(16, 5);
            Add(86, 7);
            Add(stat, amount);

            Assert.Equal(105 + amount, await Hit(effect, element));
            Assert.Equal(112 + amount, await Hit(effect, element, critical: true));
        }

        [Fact]
        public async Task Only_matching_active_rows_stack_with_gear_until_swept()
        {
            _caster.FireDamage = 7;
            Add(88, 20);
            Add(89, 30, pending: true);
            Add(89, 40, start: 2);
            Assert.Equal(107, await Hit(99, ElementType.Fire));

            // A row due this round still counts until its caster's turn sweeps it.
            Add(89, 12, end: _fight.RoundNumber);
            Assert.Equal(119, await Hit(99, ElementType.Fire));
            _caster.Buffs.Barrer(_fight.RoundNumber);
            Assert.Equal(107, await Hit(99, ElementType.Fire));
        }

        [Fact]
        public async Task A_bomb_uses_its_summoners_elemental_damage()
        {
            var bomb = new Fighter
            {
                Id = -1, MonsterId = 3112, IsMonster = true, Invocador = _caster.Id, CurrentHP = 90, MaxHP = 90,
            };
            _fight.AddPlayer(bomb);
            bomb.CellId = 302;
            _caster.FireDamage = 7;
            Add(89, 12);

            Assert.Equal(119, await Hit(99, ElementType.Fire, caster: bomb));
        }

        [Fact]
        public async Task A_share_of_eroded_life_ignores_elemental_damage()
        {
            Assert.Equal(100, _target.Erosionar(1000, 10));
            _caster.AirDamage = 7;
            Add(91, 12);

            Assert.Equal(100, await Hit(1093, ElementType.Air));
        }

        [Fact]
        public async Task The_fire_damage_row_of_spell_28978_increases_the_next_fire_hit()
        {
            var fire = Assert.Single(SpellEffects.De(28978, 10), row => row.EffectId == 424);
            EffectEngine.Resolver(_fight, _caster, 28978, 10, _caster, EffectEngine.AlLanzar, _fight.RoundNumber,
                                  celdaApuntada: _caster.CellId, efectosSorteados: new[] { fire });

            Assert.Equal(250, _caster.Buffs.De(89, _fight.RoundNumber));
            Assert.Equal(350, await Hit(99, ElementType.Fire));
        }
    }
}
