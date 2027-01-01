using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The eight damage percentages (DamagePercentages): read off the gear with the real server's
    /// signs, and multiplying the blow -- the striker's for a spell's or a weapon's blow, at melee or
    /// at range, and the target's the same two ways.
    /// </summary>
    [Collection("characteristic parity")]
    public class DamagePercentageTests
    {
        private static Fighter Character(long id, int team, int cell) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        private static Fighter Monster(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, MaxHP = 5000, CurrentHP = 5000, Level = 50,
            MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, IsMonster = true, MonsterId = 494,
        };

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        /// <summary>A hundred of earth damage, from a caster with nothing to grow it.</summary>
        private static readonly SpellEffect Hundred = new()
        {
            EffectId = 97, EffectUid = 900101, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
        };

        /// <summary>What one spell blow of a hundred takes from a target this far from the caster.</summary>
        private static async Task<int> SpellBlow(int dx, System.Action<Fighter, Fighter> set)
        {
            var fight = new FightInstance(1, 1);
            var caster = Character(1, 0, 300);
            var target = Monster(-1, Beside(300, dx, 0));
            fight.AddPlayer(caster); fight.AddOpponent(target);
            set(caster, target);
            await FightHandler.HurtAsync(null, fight, caster, 1, 1, target, target.CellId, tirada: new[] { Hundred });
            return 5000 - target.CurrentHP;
        }

        /// <summary>
        /// The client's catalogue, with the resistances turned round: the shields' "+X %
        /// resistencia distancia" (2807) lowers 121, as the real server's sheet does (-10 for the
        /// shields of "equipando todas los escudos").
        /// </summary>
        [Fact]
        public void A_resistance_lowers_the_multiplier_it_is_taken_by()
        {
            Assert.Equal((123, 1), DatabaseManager.EffectMeta(2812));   // +% daños a los hechizos
            Assert.Equal((120, 1), DatabaseManager.EffectMeta(2804));   // +% daños distancia
            Assert.Equal((121, -1), DatabaseManager.EffectMeta(2807));  // +% resistencia distancia
            Assert.Equal((121, 1), DatabaseManager.EffectMeta(2806));   // -% resistencia distancia
            Assert.Equal((124, -1), DatabaseManager.EffectMeta(2803));  // +% resistencia CaC
            Assert.Equal((141, -1), DatabaseManager.EffectMeta(2815));  // +% resistencia a hechizos
            Assert.Equal((142, -1), DatabaseManager.EffectMeta(2811));  // +% resistencia a armas
        }

        [Theory]
        [InlineData(2803, 2802, DamagePercentages.MeleeTaken, -1)]
        [InlineData(2807, 2806, DamagePercentages.RangedTaken, -1)]
        [InlineData(2811, 2810, DamagePercentages.WeaponsTaken, -1)]
        [InlineData(2815, 2814, DamagePercentages.SpellsTaken, -1)]
        [InlineData(2800, 2801, DamagePercentages.Melee, 1)]
        [InlineData(2804, 2805, DamagePercentages.Ranged, 1)]
        [InlineData(2808, 2809, DamagePercentages.Weapons, 1)]
        [InlineData(2812, 2813, DamagePercentages.Spells, 1)]
        public void Only_resistances_reverse_the_sign_of_an_item_bonus(int bonus, int penalty, int stat, int sign)
        {
            long Contribution(int effect)
            {
                var item = new Equipment.Item { Effects = { new(effect, 7, 0, 0) } };
                return Equipment.BonusesOf([(15, item)])[stat];
            }

            Assert.Equal(7 * sign, Contribution(bonus));
            Assert.Equal(-7 * sign, Contribution(penalty));
        }

        [Fact]
        public void Ordinary_bonuses_and_penalties_keep_their_sign_and_actions_are_excluded()
        {
            var item = new Equipment.Item { Effects = { new(111, 1, 0, 0), new(755, 4, 0, 0), new(101, 6, 0, 0) } };
            var bonuses = Equipment.BonusesOf([(1, item)]);
            Assert.Equal(1, bonuses[Stat.ActionPoints]); // AP cost (101) is not an AP bonus.
            Assert.Equal(-4, bonuses[79]); // Lock penalty.
        }

        [Theory]
        [InlineData(18697, 15, 93, 95)]
        [InlineData(18692, 15, 93, 100)]
        [InlineData(18697, Equipment.Bag, 100, 100)]
        public async Task A_perfect_shield_changes_the_sheet_and_the_fire_hit_only_when_worn(
            int gid, int slot, int melee, int ranged)
        {
            if (Forgemagic.InfoOf(2803).BonusType == 0) Forgemagic.Initialize();
            var template = Forgemagic.TemplateOf(gid);
            Assert.NotNull(template);
            var shield = new Equipment.Item { Uid = 1, Template = gid, Position = slot };
            shield.Effects.AddRange(Forgemagic.Perfect(template));
            Assert.Equal(7, Assert.Single(shield.Effects, e => e.Effect == 2803).Value);

            var session = GameSession.SinSocket();
            session.State.CharacterId = 8_941_780_003;
            session.State.CharacterLevel = 200;
            session.State.EquipmentItems[shield.Uid] = shield;
            using var context = SessionContext.Push(session);

            async Task<int> FireHit(int distance)
            {
                var fight = new FightInstance(1, 1);
                var caster = Character(1, 0, 300);
                var target = FightHandler.BuildPlayerFighter(session, fight);
                target.CellId = Beside(caster.CellId, distance, 0);
                fight.AddPlayer(caster);
                fight.AddOpponent(target);
                int before = target.CurrentHP;
                var fire = new SpellEffect { EffectId = 99, EffectUid = 900102, DiceNum = 100, DiceSide = 100,
                    Element = (int)ElementType.Fire, TargetMask = "A" };
                await FightHandler.HurtAsync(null, fight, caster, 1, 1, target, target.CellId, tirada: new[] { fire });
                return before - target.CurrentHP;
            }

            Assert.Equal((melee, ranged), (await FireHit(1), await FireHit(3)));
            var sheet = CharacteristicsMessages.Live.Snapshot(session).Stats;
            int Multiplier(int stat)
            {
                var row = sheet.Characteristics.Single(c => c.CharacteristicId == stat);
                var detail = Assert.IsType<CharacterCharacteristicCaseDetailed>(row.CharacteristicCase).Value;
                Assert.Equal(100, detail.Base);
                return detail.Base + detail.Equipment;
            }
            Assert.Equal(melee, Multiplier(DamagePercentages.MeleeTaken));
            Assert.Equal(ranged, Multiplier(DamagePercentages.RangedTaken));
        }

        [Fact]
        public void Two_pieces_of_set_507_lower_ranged_damage_taken()
        {
            // No individual effects: the 3% resistance comes from the set alone.
            var bonuses = Equipment.BonusesOf([(0, new Equipment.Item { Template = 27513 }),
                (1, new Equipment.Item { Template = 27510 })]);
            Assert.Equal(-3, bonuses[DamagePercentages.RangedTaken]);
        }

        [Fact]
        public void An_alteration_can_raise_both_ranged_damage_dealt_and_taken()
        {
            const long character = 8_941_780_004;
            try
            {
                Assert.NotNull(Alterations.Gain(character, 409, DateTime.UtcNow));
                var bonuses = Alterations.Bonuses(character);
                Assert.Equal(30, bonuses[DamagePercentages.Ranged]);
                Assert.Equal(30, bonuses[DamagePercentages.RangedTaken]);
            }
            finally { Alterations.Lose(character, 409); Alterations.Forget(character); }
        }

        [Fact]
        public void A_tax_collector_reads_resistance_and_damage_with_opposite_signs()
        {
            var item = new HavenBagStore.StoredItem { Quantity = 1, Effects = "[[2803,7,0,0],[2800,5,0,0]]" };
            var bonuses = TaxCollectorHandler.BonusesOf([item]);
            Assert.Equal(-7, bonuses[DamagePercentages.MeleeTaken]);
            Assert.Equal(5, bonuses[DamagePercentages.Melee]);
        }

        [Fact]
        public void A_blow_reads_its_kind_and_its_reach()
        {
            Assert.Equal((123, 125), DamagePercentages.Dealt(spell: true, melee: true));
            Assert.Equal((122, 120), DamagePercentages.Dealt(spell: false, melee: false));
            Assert.Equal((141, 121), DamagePercentages.Taken(spell: true, melee: false));
            Assert.Equal((142, 124), DamagePercentages.Taken(spell: false, melee: true));
        }

        /// <summary>"100 % daños a los hechizos" doubles a spell's blow.</summary>
        [Fact]
        public async Task Spell_damage_multiplies_a_spell_s_blow()
        {
            int bare = await SpellBlow(3, (_, _) => { });
            int doubled = await SpellBlow(3, (caster, _) => caster.Otras[DamagePercentages.Spells] = 100);
            Assert.Equal(100, bare);
            Assert.Equal(200, doubled);

            // A weapon's percentage does nothing to it.
            Assert.Equal(100, await SpellBlow(3, (caster, _) => caster.Otras[DamagePercentages.Weapons] = 100));
        }

        /// <summary>Melee damage counts side by side, ranged damage further off -- and not the other way.</summary>
        [Fact]
        public async Task Melee_and_ranged_damage_go_by_the_distance()
        {
            Assert.Equal(150, await SpellBlow(1, (caster, _) => caster.Otras[DamagePercentages.Melee] = 50));
            Assert.Equal(100, await SpellBlow(3, (caster, _) => caster.Otras[DamagePercentages.Melee] = 50));
            Assert.Equal(130, await SpellBlow(3, (caster, _) => caster.Otras[DamagePercentages.Ranged] = 30));
            Assert.Equal(100, await SpellBlow(1, (caster, _) => caster.Otras[DamagePercentages.Ranged] = 30));
        }

        /// <summary>
        /// The target's resistances in percent, as the gear leaves them -- 20 % against spells is 141
        /// at 80 -- and both ways at once with the striker's.
        /// </summary>
        [Fact]
        public async Task The_target_s_resistances_cut_the_blow()
        {
            Assert.Equal(80, await SpellBlow(3, (_, target) => target.Otras[DamagePercentages.SpellsTaken] = -20));
            Assert.Equal(90, await SpellBlow(3, (_, target) => target.Otras[DamagePercentages.RangedTaken] = -10));
            Assert.Equal(100, await SpellBlow(3, (_, target) => target.Otras[DamagePercentages.MeleeTaken] = -10));
            Assert.Equal(160, await SpellBlow(3, (caster, target) =>
            {
                caster.Otras[DamagePercentages.Spells] = 100;
                target.Otras[DamagePercentages.SpellsTaken] = -20;
            }));
        }
    }
}
