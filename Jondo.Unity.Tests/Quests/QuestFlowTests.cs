using System.IO;
using System.Linq;
using System.Text;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// What a quest element can now demand, start and let loose.
    /// </summary>
    /// <remarks>
    /// Three things were missing, and "Mort au rat" needs all three at once, which is why it is the
    /// case this was built against. Its walkthrough is: click the job posting on the tavern front
    /// -- that is what STARTS the quest, no NPC involved -- buy a lemonade from Grobid, go down to
    /// the cellar, and click the beer tap WHILE CARRYING the lemonade, at which point the rat comes
    /// out of hiding and can be fought.
    ///
    /// Against Ankama's own catalogue, quest 1633 reads:
    ///
    /// <code>
    ///   9895  texto libre   "Inspecciona el sótano"
    ///   9769  texto libre   "Haz salir a la rata de su escondite"
    ///   9770  combate       vence al 4113, la Rata Nsiosa
    ///   9771  hablar        ve a ver al NPC 2885
    /// </code>
    ///
    /// And the rat is in ZERO groups of the world, which is not an oversight: its place is behind
    /// the tap, not on a map. Before this, objective 9770 could not be finished by anybody.
    ///
    /// These tests are on the schema and the reading of it. Whether the rat actually appears is a
    /// question for the server and for a person with a client, and it is not claimed here.
    /// </remarks>
    public class QuestFlowTests
    {
        private static QuestBindingBook Read(string json)
        {
            string path = Path.Combine(Path.GetTempPath(), "jondo-bindings-" + Path.GetRandomFileName());
            File.WriteAllText(path, json, Encoding.UTF8);

            try { return QuestBindingContent.Load(path, _ => { }); }
            finally { File.Delete(path); }
        }

        private const string MortAuRat = @"{
          ""bindings"": [
            { ""objective"": 9769, ""quest"": 1633, ""kind"": ""click"",
              ""elements"": [ { ""map"": 153358340, ""element"": 500001 } ],
              ""requires"": [ { ""item"": 8259, ""count"": 1 } ],
              ""spends"": true,
              ""spawns"": { ""monster"": 4113, ""count"": 1 },
              ""why"": ""The cellar's tap, with the lemonade on top."" },
            { ""objective"": 9895, ""quest"": 1633, ""kind"": ""enter"", ""map"": 153358340,
              ""why"": ""Inspect the cellar: going down is enough."" }
          ]
        }";

        [Fact]
        public void An_element_can_demand_what_you_carry()
        {
            var binding = Read(MortAuRat).Of(9769);

            Assert.NotNull(binding);
            Assert.Single(binding!.Requires);
            Assert.Equal((8259, 1), binding.Requires[0]);
        }

        [Fact]
        public void And_say_whether_it_is_spent()
        {
            // Two different things, and the default is the careful one: showing something is not
            // handing it over. Only a row that says so takes it.
            Assert.True(Read(MortAuRat).Of(9769)!.SpendsRequired);
            Assert.False(Read(MortAuRat).Of(9895)!.SpendsRequired);
        }

        [Fact]
        public void An_element_can_let_a_monster_out()
        {
            var binding = Read(MortAuRat).Of(9769);

            Assert.Equal(4113, binding!.SpawnsMonster);
            Assert.Equal(1, binding.SpawnsCount);
        }

        [Fact]
        public void A_row_that_says_nothing_demands_and_spawns_nothing()
        {
            // The 20 rows already written say none of this, and they have to keep behaving exactly
            // as they did: no requirement, nothing spent, nothing let out, no quest handed over.
            var binding = Read(MortAuRat).Of(9895);

            Assert.Empty(binding!.Requires);
            Assert.False(binding.SpendsRequired);
            Assert.Equal(0, binding.SpawnsMonster);
            Assert.Equal(0, binding.Starts);
        }

        [Fact]
        public void An_element_can_hand_the_quest_over_itself()
        {
            // The job posting. No NPC says a word in this one.
            var binding = Read(@"{ ""bindings"": [
                { ""objective"": 9895, ""quest"": 1633, ""starts"": 1633,
                  ""elements"": [ { ""map"": 153357316, ""element"": 500002 } ] } ] }").Of(9895);

            Assert.Equal(1633, binding!.Starts);
        }

        [Fact]
        public void The_count_of_a_requirement_is_never_zero()
        {
            // "requires": [{"item": 8259}] means one, not none. A zero would make the check pass
            // for a player carrying nothing, which is the one outcome nobody wants from a row that
            // exists to demand something.
            var binding = Read(@"{ ""bindings"": [
                { ""objective"": 9769, ""quest"": 1633,
                  ""requires"": [ { ""item"": 8259 } ],
                  ""elements"": [ { ""map"": 1, ""element"": 2 } ] } ] }").Of(9769);

            Assert.Equal((8259, 1), binding!.Requires[0]);
        }

        [Fact]
        public void A_row_can_ask_for_an_item_worn()
        {
            // The South totem's bush only answers the Pala del Clan Terra held as the weapon:
            // carrying it is not enough, so the row names it under "worn" as well.
            var binding = Read(@"{ ""bindings"": [
                { ""objective"": 10000, ""quest"": 1656,
                  ""requires"": [ { ""item"": 17066 } ],
                  ""worn"": [ { ""item"": 16953 } ],
                  ""elements"": [ { ""map"": 72618500, ""element"": 2 } ] } ] }").Of(10000);

            Assert.Equal((16953, 1), Assert.Single(binding!.Worn));
            Assert.Equal((17066, 1), Assert.Single(binding.Requires));
        }

        [Fact]
        public void A_row_can_ask_for_bare_hands_and_for_several_presses()
        {
            var book = Read(@"{ ""bindings"": [
                { ""objective"": 8522, ""quest"": 1509, ""kind"": ""beat"", ""monster"": 3708, ""unarmed"": true, ""alone"": true },
                { ""objective"": 8509, ""quest"": 1508, ""times"": 3,
                  ""elements"": [ { ""map"": 128974852, ""element"": 484974 } ] } ] }");

            Assert.True(book.Of(8522)!.Unarmed);
            Assert.True(book.Of(8522)!.Alone);
            Assert.False(book.Of(8509)!.Alone);
            Assert.False(book.Of(8509)!.Unarmed);
            Assert.Equal(3, book.Of(8509)!.Times);
        }

        [Fact]
        public void A_fight_is_alone_with_summons_but_not_with_a_companion()
        {
            var fight = new Jondo.Unity.World.Fights.FightInstance(1, 1);
            fight.Azul.Add(new Jondo.Unity.World.Fights.Fighter { Id = 1 });
            fight.Azul.Add(new Jondo.Unity.World.Fights.Fighter { Id = -2, Invocador = 1 });
            Assert.True(Jondo.Unity.Server.Handlers.QuestWatcher.FoughtAlone(fight));
            fight.Azul.Add(new Jondo.Unity.World.Fights.Fighter { Id = -3 });
            Assert.False(Jondo.Unity.Server.Handlers.QuestWatcher.FoughtAlone(fight));
        }

        [Fact]
        public void A_walk_row_can_name_the_cells_it_ends_on()
        {
            // Pandawelo comes in when the Pandasamblea's carpet is stepped on, not on any step.
            var book = Read(@"{ ""bindings"": [
                { ""objective"": 16384, ""quest"": 2150, ""kind"": ""walk"", ""map"": 207618050, ""cells"": [ 301, 315 ] },
                { ""objective"": 19534, ""quest"": 2502, ""kind"": ""walk"", ""map"": 153092354 } ] }");

            var carpet = book.Of(16384)!;
            Assert.Equal(new[] { 301, 315 }, carpet.Cells);
            Assert.True(Jondo.Unity.Server.Managers.Quests.EndsOn(carpet, 315));
            Assert.False(Jondo.Unity.Server.Managers.Quests.EndsOn(carpet, 302));
            Assert.True(Jondo.Unity.Server.Managers.Quests.EndsOn(book.Of(19534)!, 302));
        }

        [Fact]
        public void A_click_row_can_wait_minutes_after_an_objective()
        {
            // «Claro como el aguardiente»: the vat is opened an hour after the brew was put to ferment.
            var book = Read(@"{ ""bindings"": [
                { ""objective"": 16733, ""quest"": 2170, ""kind"": ""click"", ""elements"": [ { ""map"": 1, ""element"": 2 } ], ""waited"": [ 16732, 60 ] } ] }");
            var vat = book.Of(16733)!;
            Assert.Equal(new[] { 16732, 60 }, vat.Waited);
            if (!System.IO.File.Exists(Jondo.Unity.Launcher.Paths.QuestsJson)) return;

            var log = new Jondo.Unity.World.Quests.QuestLog(new Jondo.Unity.World.Quests.QuestCatalogue(), () => 200, () => 1);
            if (log.Start(2170) == null) return;
            var run = log.Run(2170)!;
            Assert.False(Jondo.Unity.Server.Managers.Quests.WaitedEnough(vat, log));   // not put to ferment yet
            run.Done.Add(16732);
            run.DoneAt[16732] = System.DateTime.Now.AddMinutes(-59);
            Assert.False(Jondo.Unity.Server.Managers.Quests.WaitedEnough(vat, log));
            run.DoneAt[16732] = System.DateTime.Now.AddMinutes(-61);
            Assert.True(Jondo.Unity.Server.Managers.Quests.WaitedEnough(vat, log));
        }

        /// <summary>
        /// The Black Fire Well of «Deux souffles, une inspiration»: six Wukin's Thirst on the first
        /// look, then a lot of five gatherables of any of the realm's four kinds per click.
        /// </summary>
        [Fact]
        public void An_element_can_be_fed_lot_by_lot()
        {
            var book = Read(@"{
              ""bindings"": [
                { ""objective"": 17037, ""quest"": 2201, ""kind"": ""click"",
                  ""elements"": [ { ""map"": 210633218, ""element"": 520854 } ],
                  ""lots"": { ""token"": 24004, ""count"": 6, ""each"": 5, ""anyOf"": [ 23825, 23824, 23903, 23902 ] },
                  ""why"": ""The well."" },
                { ""objective"": 9895, ""quest"": 1633, ""kind"": ""enter"", ""map"": 153358340,
                  ""lots"": { ""count"": 6 }, ""why"": ""No token: no lots."" }
              ]
            }");

            var lots = book.Of(17037)!.Lots;
            Assert.NotNull(lots);
            Assert.Equal((24004, 6, 5), (lots!.Token, lots.Count, lots.Each));
            Assert.Equal(new[] { 23825, 23824, 23903, 23902 }, lots.AnyOf);
            Assert.Null(book.Of(9895)!.Lots);
        }
    }
}
