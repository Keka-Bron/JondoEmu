using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;
using Effect = Jondo.Unity.Server.Managers.Equipment.ItemEffect;
using Kind = Jondo.Unity.Server.Managers.Forgemagic.DraconicKind;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// The draconic runes of 3.8 (item type 341): an element turned into another, resistances into
    /// other resistances, or everything into power and damage, and the item closed for good.
    /// </summary>
    [Collection("forgemagic")]
    public class DraconicRuneTests
    {
        private const int Strength = 118, StrengthMalus = 157, Agility = 119, Chance = 123, Intelligence = 126, Vitality = 125;
        private const int EarthDamage = 422, FireDamage = 424, AirDamage = 428, Power = 138, Damage = 112;
        private const int EarthPercent = 210, WaterPercent = 211, FirePercent = 213, EarthFlat = 240, WaterFlat = 241;
        private const int Gid = 900100, ToAir = 4, ToFire = 2;

        private static void Weights()
        {
            foreach (int stat in new[] { Strength, Agility, Chance, Intelligence, 112, 422, 424, 426, 428, 210, 211, 213, 240, 241, Power })
                Forgemagic.Declare(stat, 1);
            Forgemagic.Declare(Vitality, 0.2);
            Forgemagic.Declare(StrengthMalus, 1, opposite: Strength, bonusType: -1);
            Forgemagic.Declare(Forgemagic.NoMoreSmithmagic, 0, category: 4, useDice: false);
            Forgemagic.Declare(Forgemagic.DraconicMark, 0, category: 4, useDice: false);
        }

        private static Effect E(int effect, int value) => new Effect(effect, value, 0, 0);

        /// <summary>A rune's template, the way ItemEffects keeps the six of them.</summary>
        private static Forgemagic.Dracorune Rune(int effect, int element, int ratio)
        {
            int gid = Gid + effect * 10 + element;
            Forgemagic.Declare(new Forgemagic.Template
            {
                Gid = gid, Level = 200, Type = Forgemagic.DraconicRuneType,
                Lines = new List<Forgemagic.TemplateLine>
                {
                    new(effect, 0, element, ratio),
                    new(Forgemagic.DraconicMark, 0, 0, 0),
                },
            });
            return Forgemagic.DracoruneOf(gid)!.Value;
        }

        private static Forgemagic.Dracorune Emerald => Rune(4081, ToAir, 100);
        private static Forgemagic.Dracorune Ivory => Rune(4082, 0, 100);
        private static Forgemagic.Dracorune Ebony => Rune(4083, 0, 70);

        private static Forgemagic.Template Ring(params Forgemagic.TemplateLine[] lines)
            => new Forgemagic.Template { Gid = 900101, Level = 200, Type = 9, Lines = lines };

        private static Forgemagic.DraconicChoice From(int source, int target = 0, Kind kind = Kind.Offence)
            => new(kind, source, target);

        private static (int, long)[] Lines(Forgemagic.Result result) => result.Effects.Select(e => (e.Effect, e.Value)).ToArray();

        /// <summary>The weights of 3.8 give 4081-4083 one point each, so a rune made at the grinder was rolled and came out blank.</summary>
        [Fact]
        public void A_rune_made_at_the_grinder_keeps_its_element_and_its_ratio()
        {
            Forgemagic.Declare(4081, 1, useDice: false);
            var template = new Forgemagic.Template
            {
                Gid = Gid + 7, Level = 200, Type = Forgemagic.DraconicRuneType,
                Lines = new List<Forgemagic.TemplateLine> { new(4081, 0, ToFire, 100) },
            };
            foreach (var line in new[] { Forgemagic.Roll(template, new Random(1))[0], Forgemagic.Perfect(template)[0] })
                Assert.Equal((100L, 0L, (long)ToFire), (line.Value, line.DiceNum, line.DiceSide));
        }

        [Fact]
        public void The_template_says_what_each_rune_does()
        {
            Weights();
            Assert.Equal((Kind.Offence, ToAir, 100), (Emerald.Kind, Emerald.Element, Emerald.Ratio));
            Assert.Equal((Kind.Defence, 100), (Ivory.Kind, Ivory.Ratio));
            Assert.Equal((Kind.Power, 70), (Ebony.Kind, Ebony.Ratio));
            Assert.Null(Forgemagic.RuneOf(Emerald.Gid));
            Assert.Null(Forgemagic.TranscendenceOf(Emerald.Gid));
        }

        [Fact]
        public void An_element_rune_turns_the_chosen_element_and_nothing_else()
        {
            Weights();
            var item = new[] { E(Vitality, 300), E(Strength, 57), E(Intelligence, 40), E(EarthDamage, 11), E(FireDamage, 9), E(EarthPercent, 7) };
            Assert.Null(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(1)));
            Assert.Equal(new (int, long)[]
            {
                (Vitality, 300), (Agility, 57), (Intelligence, 40), (AirDamage, 11), (FireDamage, 9), (EarthPercent, 7),
                (Forgemagic.DraconicMark, 0),
            }, Lines(Forgemagic.Turn(item, Emerald, From(1))));
        }

        [Fact]
        public void The_ivory_rune_turns_flat_and_percent_resistances()
        {
            Weights();
            var item = new[] { E(Strength, 57), E(EarthPercent, 7), E(EarthFlat, 12), E(FirePercent, 5) };
            var choice = From(1, 3, Kind.Defence);
            Assert.Null(Forgemagic.DraconicRefusal(Ring(), item, Ivory, choice));
            Assert.Equal(new (int, long)[]
            {
                (Strength, 57), (WaterPercent, 7), (WaterFlat, 12), (FirePercent, 5), (Forgemagic.DraconicMark, 0),
            }, Lines(Forgemagic.Turn(item, Ivory, choice)));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Ivory, From(1, ToFire, Kind.Defence)));
        }

        [Fact]
        public void The_ebony_rune_keeps_seventy_percent_of_the_best_of_each_kind()
        {
            Weights();
            var item = new[] { E(Vitality, 300), E(Strength, 100), E(Intelligence, 90), E(EarthDamage, 20), E(FireDamage, 18) };
            Assert.Null(Forgemagic.DraconicRefusal(Ring(), item, Ebony, null));
            Assert.Equal(new (int, long)[] { (Vitality, 300), (Power, 70), (Damage, 14), (Forgemagic.DraconicMark, 0) },
                         Lines(Forgemagic.Turn(item, Ebony, null)));
        }

        [Theory]
        [InlineData(Power)]
        [InlineData(Damage)]
        public void The_ebony_rune_refuses_an_item_with_power_or_damage(int already)
        {
            Weights();
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), new[] { E(Strength, 50), E(already, 5) }, Ebony, null));
        }

        [Fact]
        public void An_element_rune_refuses_an_item_that_already_has_its_element()
        {
            Weights();
            var item = new[] { E(Strength, 50), E(Agility, 1) };
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(1)));
            Assert.Null(Forgemagic.DraconicRefusal(Ring(), item, Rune(4081, ToFire, 100), From(1)));
        }

        [Fact]
        public void It_needs_a_choice_and_something_to_turn()
        {
            Weights();
            var item = new[] { E(Vitality, 300), E(Strength, 50) };
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, null));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(ToFire)));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(ToAir)));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(0)));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), item, Emerald, From(1, 4, Kind.Defence)));
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), new[] { E(Vitality, 300) }, Ebony, null));
        }

        [Fact]
        public void A_transcended_item_takes_one_and_a_turned_item_takes_nothing_more()
        {
            Weights();
            var transcended = new[] { E(Strength, 50), E(Forgemagic.NoMoreSmithmagic, 0) };
            Assert.Null(Forgemagic.DraconicRefusal(Ring(), transcended, Emerald, From(1)));

            var turned = Forgemagic.Turn(new[] { E(Strength, 50) }, Emerald, From(1)).Effects;
            Assert.NotNull(Forgemagic.DraconicRefusal(Ring(), turned, Rune(4081, ToFire, 100), From(ToAir)));
            Assert.NotNull(Forgemagic.TranscendenceRefusal(Ring(new Forgemagic.TemplateLine(Agility, 40, 60, 0)), turned,
                                                           new Forgemagic.Transcendence(1, Agility, 10, 40, 100)));
        }

        [Fact]
        public void The_sets_marked_impossible_take_none()
        {
            Weights();
            var template = Ring(new Forgemagic.TemplateLine(Forgemagic.NoDraconicRune, 0, 0, 0));
            Assert.NotNull(Forgemagic.DraconicRefusal(template, new[] { E(Strength, 50) }, Emerald, From(1)));
        }

        // ─── On somebody else's item ─────────────────────────

        /// <summary>A magus and a customer around a table: the customer's item on it, a rune in the magus' slot.</summary>
        private static async Task<(ClientPipe Magus, ClientPipe Customer, Commission Commission, Equipment.Item Item, Equipment.Item Rune)>
            AroundATableAsync(long id, bool customersRune = false)
        {
            Weights();
            int gid = Rune(4081, ToAir, 100).Gid;
            var magus = await ClientPipe.OpenAsync(id, id, 54530069);
            var customer = await ClientPipe.OpenAsync(id + 1, id + 1, 54530069);
            Equipment.Item item, rune;
            using (SessionContext.Push(customer.Session))
                item = Equipment.Create(customer.Session, 8229, 1, new List<Effect> { E(Strength, 40), E(Vitality, 100) })!;
            var owner = customersRune ? customer.Session : magus.Session;
            using (SessionContext.Push(owner)) rune = Equipment.Create(owner, gid, 1, new List<Effect>())!;
            var commission = new Commission
            {
                CrafterId = id, CustomerId = id + 1, InviterId = id, SkillId = 166, Accepted = true,
            };
            magus.Session.State.Commission = commission;
            customer.Session.State.Commission = commission;
            magus.Session.State.Workshop = new WorkshopHandler.Bench
            {
                SkillId = 166, Magus = true, Commission = commission, Item = item.Uid, RuneSlot = (rune.Uid, customersRune),
                Draconic = From(1),
            };
            return (magus, customer, commission, item, rune);
        }

        private static async Task LeaveAsync(ClientPipe magus, ClientPipe customer, long id)
        {
            await magus.DisposeAsync();
            await customer.DisposeAsync();
            RecyclingTests.ClearBag(id);
            RecyclingTests.ClearBag(id + 1);
        }

        private static GameEntryService Entry(ClientPipe pipe) => new(pipe.Session, new GameEntryBackend());

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task The_customer_decides_whether_the_magus_rune_goes_in(bool accepted)
        {
            const long id = 8_810_100_120;
            var (magus, customer, commission, item, rune) = await AroundATableAsync(id);
            try
            {
                await WorkshopHandler.CraftAsync(magus.Session, true);
                if (!WorkshopMessages.AsksForRunes)
                {
                    // Nobody to ask on this client: the magus' own rune is refused, unspent.
                    await customer.Until<ExchangeCraftResultEvent>();
                    Assert.Equal(40, item.Effects.Single(e => e.Effect == Strength).Value);
                    Assert.NotNull(Equipment.ByUid(magus.Session, rune.Uid));
                    return;
                }

                var asked = await customer.Until<ExchangeDraconicRuneProposalEvent>();
                Assert.Equal(1, Assert.IsType<DraconicRuneChoiceCaseOffence>(asked.Choice.Case).Value.SourceElement);
                Assert.Equal(40, item.Effects.Single(e => e.Effect == Strength).Value);   // nothing yet

                // Neither the magus nor an old question can say yes.
                await WorkshopHandler.AnswerRuneProposalAsync(magus.Session, asked.ProposalId, true);
                await WorkshopHandler.AnswerRuneProposalAsync(customer.Session, "another", true);
                Assert.NotNull(commission.Proposal);
                Assert.DoesNotContain(item.Effects, e => e.Effect == Agility);

                await customer.DispatchAsync(new ExchangeRuneProposalAnswerRequest(asked.ProposalId, accepted), Entry(customer));
                Assert.Null(commission.Proposal);
                if (accepted)
                {
                    await magus.Until<ExchangeCraftResultEvent>();
                    Assert.Equal(40, item.Effects.Single(e => e.Effect == Agility).Value);
                    Assert.Contains(item.Effects, e => e.Effect == Forgemagic.DraconicMark);
                    Assert.Null(Equipment.ByUid(magus.Session, rune.Uid));
                }
                else
                {
                    await magus.Until<ExchangeRuneProposalCancelledEvent>();
                    Assert.Equal(40, item.Effects.Single(e => e.Effect == Strength).Value);
                    Assert.NotNull(Equipment.ByUid(magus.Session, rune.Uid));
                }
            }
            finally { await LeaveAsync(magus, customer, id); }
        }

        [Fact]
        public async Task The_question_is_off_when_the_rune_leaves_the_table()
        {
            if (!WorkshopMessages.AsksForRunes) return;
            const long id = 8_810_100_130;
            var (magus, customer, commission, item, rune) = await AroundATableAsync(id);
            try
            {
                await WorkshopHandler.CraftAsync(magus.Session, true);
                var asked = await customer.Until<ExchangeDraconicRuneProposalEvent>();
                await magus.DispatchAsync(new ExchangeObjectMoveRequest(-1, checked((int)rune.Uid)), Entry(magus));
                await customer.Until<ExchangeRuneProposalCancelledEvent>();
                await magus.Until<ExchangeRuneProposalCancelledEvent>();
                Assert.Null(commission.Proposal);

                await WorkshopHandler.AnswerRuneProposalAsync(customer.Session, asked.ProposalId, true);
                Assert.DoesNotContain(item.Effects, e => e.Effect == Forgemagic.DraconicMark);
                Assert.NotNull(Equipment.ByUid(magus.Session, rune.Uid));
            }
            finally { await LeaveAsync(magus, customer, id); }
        }

        [Fact]
        public async Task A_yes_is_for_the_item_as_it_was_shown()
        {
            if (!WorkshopMessages.AsksForRunes) return;
            const long id = 8_810_100_140;
            var (magus, customer, _, item, rune) = await AroundATableAsync(id);
            try
            {
                await WorkshopHandler.CraftAsync(magus.Session, true);
                var asked = await customer.Until<ExchangeDraconicRuneProposalEvent>();
                using (SessionContext.Push(customer.Session))
                    Assert.True(Equipment.Rewrite(customer.Session, item, 1, new List<Effect> { E(Strength, 10) }));
                await WorkshopHandler.AnswerRuneProposalAsync(customer.Session, asked.ProposalId, true);
                Assert.Equal(10, Assert.Single(item.Effects).Value);
                Assert.NotNull(Equipment.ByUid(magus.Session, rune.Uid));
            }
            finally { await LeaveAsync(magus, customer, id); }
        }
    }
}
