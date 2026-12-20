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

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// Breaking items at the grinder, against the capture (Interactivos varios/"triturador-romper
    /// objetos-2 tandas"): three items, seven lines, and the coefficient the server reported for
    /// each in kfp.
    /// </summary>
    [Collection("forgemagic")]
    public class BreakingTests
    {
        private const int Initiative = 174, Chance = 123, Evasion = 752, WaterDamage = 426;
        private const int Agility = 119, Wisdom = 124, Intelligence = 126;

        private static void Runes()
        {
            Forgemagic.Declare(Initiative, 0.1);
            Forgemagic.Declare(Chance, 1);
            Forgemagic.Declare(Evasion, 4);
            Forgemagic.Declare(WaterDamage, 5);
            Forgemagic.Declare(Agility, 1);
            Forgemagic.Declare(Wisdom, 3);
            Forgemagic.Declare(Intelligence, 1);
            Breaking.Declare(
                new Forgemagic.Rune(7448, Initiative, 10), new Forgemagic.Rune(1525, Chance, 1),
                new Forgemagic.Rune(11637, Evasion, 1), new Forgemagic.Rune(11661, WaterDamage, 1),
                new Forgemagic.Rune(1524, Agility, 1), new Forgemagic.Rune(1521, Wisdom, 1),
                new Forgemagic.Rune(1522, Intelligence, 1));
        }

        private static Effect E(int effect, int value) => new Effect(effect, value, 0, 0);

        /// <summary>Always this value: 0.999 rounds every line down, 0 rounds every line up.</summary>
        private sealed class Fixed : Random
        {
            private readonly double _value;
            public Fixed(double value) => _value = value;
            public override double NextDouble() => _value;
        }

        private static void Holds(int level, Effect[] item, double coefficient, Dictionary<int, int> got)
        {
            var low = Breaking.Yield(level, item, coefficient, new Fixed(0.999));
            var high = Breaking.Yield(level, item, coefficient, new Fixed(0.0));
            foreach (int rune in low.Keys.Union(high.Keys).Union(got.Keys))
            {
                int n = got.TryGetValue(rune, out int g) ? g : 0;
                int least = low.TryGetValue(rune, out int l) ? l : 0;
                int most = high.TryGetValue(rune, out int h) ? h : 0;
                Assert.InRange(n, least, most);
            }
        }

        [Fact]
        public async Task Focused_grinder_consumes_the_selected_stack_and_reports_only_the_focused_rune()
        {
            Runes();
            const long id = 8_810_100_100;
            await using var pipe = await ClientPipe.OpenAsync(id, id, 54530069);
            try
            {
                using var actor = SessionContext.Push(pipe.Session);
                var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                var cape = Equipment.Create(pipe.Session, 8258, 2, [E(Chance, 25), E(Agility, 15)])!;
                pipe.Session.State.Workshop = new WorkshopHandler.Bench { Breaker = true, SkillId = Breaking.Skill };
                await pipe.DispatchAsync(new ExchangeObjectMoveRequest(1, checked((int)cape.Uid)), entry);
                await pipe.NextEvent<ExchangeObjectsAddedEvent>();
                await pipe.DispatchAsync(new ExchangeDecraftRequest(false, 2, Chance), entry);
                Assert.Equal(2, cape.Quantity);
                await pipe.DispatchAsync(new ExchangeDecraftRequest(true, 2, Chance), entry);
                Assert.Equal(new ExchangeReadyEvent(true, id), await pipe.NextEvent<ExchangeReadyEvent>());
                var remainder = await pipe.NextEvent<ObjectQuantityEvent>();
                Assert.Empty(remainder.StorageQuantities);
                Assert.Equal(1, remainder.Object.Quantity);
                var arrived = (await pipe.NextEvent<ObjectAddedEvent>()).Object.Item;
                await pipe.NextEvent<InventoryWeightEvent>();
                var broken = Assert.Single((await pipe.NextEvent<ExchangeDecraftResultEvent>()).Results);
                Assert.Equal(cape.Uid, broken.ObjectUid);
                Assert.Equal(broken.BonusMin, broken.BonusMax);
                Assert.Equal(new Rune(1525, arrived.Quantity), Assert.Single(broken.Runes));
                Assert.Equal(1525, arrived.Gid);
            }
            finally { RecyclingTests.ClearBag(id); Breaking.Erase(8258); }
        }

        [Fact]
        public void The_formula_holds_on_the_seven_captured_lines()
        {
            Runes();
            // Amuleto campesino, level 20, 40.29%: one Ini and two Sue.
            Holds(20, new[] { E(Initiative, 64), E(Chance, 11), E(Evasion, 3), E(WaterDamage, 2) }, 0.40288699,
                  new Dictionary<int, int> { [7448] = 1, [1525] = 2 });
            // Capa de esponja, level 20, 65.52%: six Sue and three Agi.
            Holds(20, new[] { E(Chance, 25), E(Agility, 15) }, 0.65522200,
                  new Dictionary<int, int> { [1525] = 6, [1524] = 3 });
            // Broche Heta, level 28, 235.95%: eighteen Sa and five Inte.
            Holds(28, new[] { E(Wisdom, 17), E(Intelligence, 2) }, 2.35947490,
                  new Dictionary<int, int> { [1521] = 18, [1522] = 5 });
        }

        [Fact]
        public void The_fraction_is_the_chance_of_one_more()
        {
            Runes();
            // Wisdom 17 at level 28 and 236%: 17.63 Sa, so 17 or 18 and nothing else.
            var down = Breaking.Yield(28, new[] { E(Wisdom, 17) }, 2.3594749, new Fixed(0.64));
            var up = Breaking.Yield(28, new[] { E(Wisdom, 17) }, 2.3594749, new Fixed(0.62));
            Assert.Equal(17, down[1521]);
            Assert.Equal(18, up[1521]);
        }

        /// <summary>
        /// Focus on wisdom: the Broche Heta's wisdom keeps its 52.9 of weight and takes half of its
        /// intelligence's 4.34, all of it in Sa runes: 18.36 of them, and no Inte.
        /// </summary>
        [Fact]
        public void A_focus_turns_half_of_the_rest_into_the_focused_rune()
        {
            Runes();
            var item = new[] { E(Wisdom, 17), E(Intelligence, 2) };
            var down = Breaking.Yield(28, item, 2.3594749, new Fixed(0.999), focus: Wisdom);
            var up = Breaking.Yield(28, item, 2.3594749, new Fixed(0.0), focus: Wisdom);
            Assert.Equal(18, down[1521]);
            Assert.Equal(19, up[1521]);
            Assert.False(down.ContainsKey(1522));

            // A focus on something the item does not carry breaks it as usual.
            var elsewhere = Breaking.Yield(28, item, 2.3594749, new Fixed(0.999), focus: Chance);
            Assert.Equal(17, elsewhere[1521]);
            Assert.Equal(4, elsewhere[1522]);
        }

        // ─── The coefficient ────────────────────────────────────────────────────────────────

        private const int Untouched = 900002, Reloaded = 900003, Floored = 900004, Heta = 900005;

        [Fact]
        public void A_template_broken_loses_coefficient_and_wins_it_back_at_three_points_an_hour()
        {
            Breaking.Erase(Untouched);
            try
            {
                var now = DateTime.UtcNow;
                Assert.Equal(1.0, Breaking.CoefficientOf(Untouched, now), 9);

                Breaking.Broke(Untouched, 10, now);
                double after = Breaking.CoefficientOf(Untouched, now);
                Assert.Equal(Math.Pow(0.99, 10), after, 9);

                Assert.Equal(0.03, Breaking.RecoveryPerHour, 9);
                Assert.Equal(after + 2 * 0.03, Breaking.CoefficientOf(Untouched, now.AddHours(2)), 9);

                // 0.0956 short of full takes 3.19 hours; the rest of the 5 hours grows 1 point each.
                double toFull = (1 - after) / 0.03;
                Assert.Equal(1 + (5 - toFull) * 0.01, Breaking.CoefficientOf(Untouched, now.AddHours(5)), 9);
            }
            finally { Breaking.Erase(Untouched); }
        }

        [Fact]
        public void Above_full_it_grows_one_point_an_hour_up_to_four_thousand_percent()
        {
            Assert.Equal(0.01, Breaking.GrowthPerHour, 9);
            Assert.Equal(1.24, Breaking.Advance(1.0, 24), 9);
            Assert.Equal(2.5, Breaking.Advance(2.0, 50), 9);
            // 3900 points take 3900 hours; nothing passes the ceiling after that.
            Assert.Equal(40.0, Breaking.Advance(1.0, 3900), 9);
            Assert.Equal(Breaking.MostCoefficient, Breaking.Advance(1.0, 1_000_000), 9);
            Assert.Equal(40.0, Breaking.MostCoefficient, 9);
            // In one go or in pieces, the same value.
            Assert.Equal(Breaking.Advance(Breaking.Advance(0.5, 10), 30), Breaking.Advance(0.5, 40), 9);
        }

        [Fact]
        public void Breaking_never_takes_the_coefficient_under_one_percent()
        {
            Breaking.Erase(Floored);
            try
            {
                var now = DateTime.UtcNow;
                Breaking.Broke(Floored, 100_000, now);
                Assert.Equal(Breaking.LeastCoefficient, Breaking.CoefficientOf(Floored, now), 9);
                Assert.Equal(0.01, Breaking.LeastCoefficient, 9);
                Breaking.Broke(Floored, 1, now);
                Assert.Equal(0.01, Breaking.CoefficientOf(Floored, now), 9);
            }
            finally { Breaking.Erase(Floored); }
        }

        [Fact]
        public void A_stored_coefficient_survives_a_restart_and_keeps_its_time()
        {
            Breaking.Erase(Reloaded);
            try
            {
                var then = DateTime.UtcNow.AddHours(-10);
                Breaking.Broke(Reloaded, 50, then);
                double broken = Math.Pow(0.99, 50);

                Breaking.Forget();   // a restart: nothing left in memory
                Assert.Equal(broken + 10 * 0.03, Breaking.CoefficientOf(Reloaded, then.AddHours(10)), 6);

                // A template first asked for keeps that first time across a restart too.
                Breaking.Erase(Reloaded);
                Assert.Equal(1.0, Breaking.CoefficientOf(Reloaded, then), 9);
                Breaking.Forget();
                Assert.Equal(1.1, Breaking.CoefficientOf(Reloaded, then.AddHours(10)), 6);
            }
            finally { Breaking.Erase(Reloaded); }
        }

        /// <summary>
        /// The Broche Heta of the capture, at 236%: a template left alone at 100% gets there in
        /// 136 hours, under six days, and its wisdom 17 at level 28 gives 17.64 Sa, so 18 on a
        /// roll under the fraction.
        /// </summary>
        [Fact]
        public void A_template_left_alone_reaches_the_captured_heta_coefficient_and_its_runes()
        {
            Runes();
            Breaking.Erase(Heta);
            try
            {
                var start = DateTime.UtcNow;
                Assert.Equal(1.0, Breaking.CoefficientOf(Heta, start), 9);
                var later = start.AddHours(136);
                Assert.True(later - start < TimeSpan.FromDays(6));

                Breaking.Forget();
                double coefficient = Breaking.CoefficientOf(Heta, later);
                Assert.Equal(2.36, coefficient, 6);

                Assert.Equal(18, Breaking.Yield(28, new[] { E(Wisdom, 17) }, coefficient, new Fixed(0.62))[1521]);
                Assert.Equal(17, Breaking.Yield(28, new[] { E(Wisdom, 17) }, coefficient, new Fixed(0.65))[1521]);
            }
            finally { Breaking.Erase(Heta); }
        }

        [Fact]
        public void Maluses_weapon_damage_and_runeless_lines_give_nothing()
        {
            Runes();
            Forgemagic.Declare(157, -0.5, bonusType: -1);
            Forgemagic.Declare(96, 2, category: 2);
            var nothing = Breaking.Yield(200, new[] { E(157, 50), new Effect(96, 0, 10, 20), E(999999, 30) }, 1, new Fixed(0));
            Assert.Empty(nothing);
            Assert.False(Breaking.Breakable(new[] { E(157, 50) }));
            Assert.True(Breaking.Breakable(new[] { E(Chance, 1) }));
        }

        // ─── The grinder's messages ─────────────────────────────────────────────────────────

        [Fact]
        public void The_grinder_takes_an_item_without_the_float()
            => Assert.Equal(Convert.FromHexString("0a1b083f2a1708c24012042019587b1204200f5877180120d7e482ff01"),
                            WorkshopProtocol.BuildAdded(8258, new[] { E(Chance, 25), E(Agility, 15) }, 1, 534819415,
                                                        withFloat: false));

        [Fact]
        public void The_break_report_carries_each_item_its_runes_and_its_coefficient()
        {
            float coefficient = BitConverter.ToSingle(Convert.FromHexString("3447ce3e"));
            byte[] built = WorkshopProtocol.BuildBroken(new[]
            {
                (534819413L, (IReadOnlyList<(int, int)>)new List<(int, int)> { (7448, 1), (1525, 2) }, coefficient),
            });
            // The real one writes the coefficient a hair apart in f5 (3d instead of 34): the
            // same 40.29% read twice. Everything up to it is the same byte for byte.
            byte[] captured = Convert.FromHexString("0a1e08d5e482ff011a0508983a10011a0508f50b1002253447ce3e2d3d47ce3e");
            Assert.Equal(captured.Length, built.Length);
            Assert.Equal(captured.Take(captured.Length - 4), built.Take(built.Length - 4));
        }
    }
}
