using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Items
{
    /// <summary>
    /// The Source sets of client 3.8 and the Dofus de la Fuente. The level-200 sets give a dofus's
    /// spell (1175) with two pieces and keep it with three, beside an AP: «Recuerdos de Ninma» (1121)
    /// Amarillo Ocre's 8394, «Cenizas de Guira» (1119) Púrpura Profundo's 8395. The rows are the
    /// client's itemsets, as AssetImport/catalogue.py writes them into item_sets.json; the 3.6 world
    /// has no such sets, so they are counted from here.
    /// </summary>
    public class SourceSetTests
    {
        private const string SourceSets = """
            {"1107":{"items":[34719,34720,34721],"bonuses":{"2":[[174,50],[138,10]],"3":[[182,1],[138,20],[174,100]]}},
             "1119":{"items":[34737,34738,34739],"bonuses":{"2":[[138,80],[1175,8395]],"3":[[138,80],[111,1],[1175,8395]]}},
             "1121":{"items":[34743,34744,34745],"bonuses":{"2":[[111,1],[1175,8394]],"3":[[111,2],[1175,8394]]}}}
            """;

        private const int GivesASpell = SpellEffects.EfectoQueRegalaHechizo;
        private const int ActionPoints = 111;
        private const int AmarilloOcre = 8394, PurpuraProfundo = 8395, DofusDeLaFuente = 31720;
        private static readonly int[] Ninma = { 34743, 34744, 34745 };
        private static readonly int[] Guira = { 34737, 34738, 34739 };
        private static readonly int[] Carbosaurio = { 34719, 34720, 34721 };

        private static readonly System.Func<IEnumerable<int>, List<(int Effect, long Value)>> Count = ItemSets.CountedBy(SourceSets);

        /// <summary>Pieces worn from slot 0 on, nothing else on them.</summary>
        private static List<(int Position, int Template, IReadOnlyList<Equipment.ItemEffect> Effects)> Worn(params int[] templates)
            => templates.Select((template, slot) => (slot, template, (IReadOnlyList<Equipment.ItemEffect>)new List<Equipment.ItemEffect>())).ToList();

        private static List<int> Attitudes(IEnumerable<(int Position, int Template, IReadOnlyList<Equipment.ItemEffect> Effects)> items)
            => SpellEffects.AttitudesOf(items, worn => Count(worn));

        [Fact]
        public void A_set_bonus_is_counted_by_its_pieces_worn()
        {
            Assert.Empty(Count(Ninma.Take(1)));
            Assert.Equal(new (int, long)[] { (ActionPoints, 1), (GivesASpell, AmarilloOcre) }, Count(Ninma.Take(2)));
            Assert.Equal(new (int, long)[] { (ActionPoints, 2), (GivesASpell, AmarilloOcre) }, Count(Ninma));

            Assert.DoesNotContain(Count(Guira.Take(2)), b => b.Effect == ActionPoints);
            Assert.Contains((ActionPoints, 1L), Count(Guira));
            Assert.Contains((GivesASpell, (long)PurpuraProfundo), Count(Guira));
        }

        [Fact]
        public void Two_pieces_give_the_set_s_dofus_spell_in_a_fight_and_one_does_not()
        {
            Assert.Empty(Attitudes(Worn(Ninma[0])));
            Assert.Equal(new[] { AmarilloOcre }, Attitudes(Worn(Ninma[0], Ninma[1])));
            Assert.Equal(new[] { AmarilloOcre }, Attitudes(Worn(Ninma)));
            Assert.Equal(new[] { AmarilloOcre, PurpuraProfundo }, Attitudes(Worn(Ninma[0], Ninma[1], Guira[0], Guira[1])));

            // The low-level Source sets give characteristics only.
            Assert.Empty(Attitudes(Worn(Carbosaurio)));
        }

        [Fact]
        public void Pieces_in_the_bag_make_no_set()
        {
            var items = Worn(Ninma[0], Ninma[1]);
            items[1] = (Equipment.Bag, Ninma[1], items[1].Effects);

            Assert.Empty(Attitudes(items));
        }

        [Fact]
        public void A_spell_given_by_its_dofus_and_by_a_set_is_given_once()
        {
            var ochre = new List<Equipment.ItemEffect> { new(GivesASpell, 0, AmarilloOcre, 1) };
            var source = new List<Equipment.ItemEffect>
            {
                new(GivesASpell, 0, DofusDeLaFuente, 1),
                new(CombatExperience.ExperienceMultiplierEffect, 105, 0, 0),
            };
            var items = Worn(Ninma[0], Ninma[1]);
            items.Add((9, 7754, ochre));
            items.Add((10, 34577, source));

            Assert.Equal(new[] { AmarilloOcre, DofusDeLaFuente }, Attitudes(items));
        }

        /// <summary>
        /// The set update carries the set's spell as a dofus carries its own, the spell and its grade on
        /// the die; a characteristic stays a loose number.
        /// </summary>
        [Fact]
        public void A_set_s_spell_is_shown_on_the_die()
        {
            var spell = ItemEffectMessages.FromCatalogue.Effect(ItemSets.AsItemEffect(GivesASpell, AmarilloOcre));
            var dice = Assert.IsType<ObjectEffectCaseValueDice>(spell!.EffectCase);
            Assert.Equal(AmarilloOcre, dice.Value.Num);
            Assert.Equal(ItemSets.SpellGrade, dice.Value.Side);

            var ap = ItemEffectMessages.FromCatalogue.Effect(ItemSets.AsItemEffect(ActionPoints, 1));
            Assert.Equal(1, Assert.IsType<ObjectEffectCaseValueInt>(ap!.EffectCase).Value);
        }
    }
}
