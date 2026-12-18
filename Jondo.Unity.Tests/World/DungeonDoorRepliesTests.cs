using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Finding a guardian's "use the keyring" and "hand over the key" replies among everything else.
    /// </summary>
    /// <remarks>
    /// Driven by Mawy Ingals' real declared replies, copied out of NpcTemplates 780 with their
    /// translation keys. She guards the Granero del Girasol Hambriento, and she is the case that
    /// exposed this: the player saw one option, "No.", out of the nineteen she declares.
    ///
    /// She is also the awkward case rather than the easy one, which is why she is the fixture. She
    /// declares each of the two sentences TWICE -- once for her dungeon and once for its Expedición
    /// version -- so a naive "find the wording" returns two answers and has to choose.
    /// </remarks>
    public class DungeonDoorRepliesTests
    {
        // (reply id, translation key), verbatim from NpcTemplates 780.
        private static readonly (long Reply, long Text)[] Mawy =
        {
            (6615, 29432),      // Utilizar el manojo de llaves.
            (10474, 21218),     // Cuéntame más cosas sobre los alrededores, por favor.
            (8870, 24268),      // Retomar la Mazmorra de los Campos donde la dejaste.
            (11162, 27151),     // Teletransportar a los miembros del grupo.
            (2802, 386714),     // Darle la llave y entrar.
            (36911, 749485),    // Hablemos del recrudecimiento de parásitos.
            (74101, 1070585),   // Me gustaría salir de expedición.
            (20906, 425815),    // Sí.
            (20907, 425806),    // No.
            (8869, 24319),      // Sí, quiero volver a esta sala.
            (20904, 425811),    // Sí.
            (20905, 425817),    // No.
            (36910, 749484),    // Ir a visitar a Megustam Laspelas.
            (74097, 1070580),   // Retomar la Mazmorra de los Campos donde la dejaste. (expedition)
            (74100, 1070584),   // Darle la llave y entrar.                            (expedition)
            (15920, 366337),    // Salir.
            (74096, 1070579),   // Sí, quiero volver a esta sala.                      (expedición)
            (74098, 1070582),   // Sí.                                                 (expedition)
            (74099, 1070583),   // No.                                                 (expedition)
        };

        // The translation keys those two sentences have, for Mawy. The real table has 126 keys
        // carrying the keyring sentence across the game; only hers are needed here.
        private static readonly HashSet<long> KeyringTexts = new HashSet<long> { 29432, 1070586 };
        private static readonly HashSet<long> KeyTexts = new HashSet<long> { 386714, 1070584 };

        private static DungeonDoor.Options? PickFrom((long Reply, long Text)[] rows)
            => DungeonDoor.Pick(rows.Select(r => r.Reply).ToArray(),
                                rows.Select(r => r.Text).ToArray(),
                                KeyringTexts, KeyTexts);

        [Fact]
        public void Mawy_offers_to_bring_the_party_to_her_door()
        {
            var options = DungeonDoor.Pick(Mawy.Select(r => r.Reply).ToArray(),
                                           Mawy.Select(r => r.Text).ToArray(),
                                           KeyringTexts, KeyTexts, partyCallTexts: new HashSet<long> { 27151 });

            Assert.NotNull(options);
            Assert.Equal(11162, options!.PartyCall);
            Assert.Equal(0, PickFrom(Mawy)!.PartyCall);
        }

        [Fact]
        public void A_keeper_who_only_calls_the_party_keeps_every_call()
        {
            // Joris (8035) keeps no key and no keyring: «Teletransportar a los miembros del grupo»
            // brings the party to each of the Source's terraces, and he declares it four times
            // (client 3.8), one per stage of Zuhul's story. Each one a line offers has to work.
            var partyTexts = new HashSet<long> { 1202090, 1231836, 1232193, 1233486 };
            (long, long)[] joris =
            {
                (83586, 1202090), (83637, 1231814), (83641, 1231818), (94410, 1231836),
                (94413, 1232193), (94577, 1233486),
            };
            var options = DungeonDoor.Pick(joris.Select(r => r.Item1).ToArray(),
                                           joris.Select(r => r.Item2).ToArray(),
                                           KeyringTexts, KeyTexts, partyCallTexts: partyTexts);

            Assert.NotNull(options);
            Assert.False(options!.Asks);
            Assert.Equal(83586, options.PartyCall);
            Assert.Equal(new long[] { 83586, 94410, 94413, 94577 }, options.PartyCalls.OrderBy(r => r));
            Assert.Equal(0, options.Key + options.Keyring + options.Resume);
        }

        [Fact]
        public void Mawy_offers_the_keyring_and_the_key_of_her_own_dungeon()
        {
            var options = PickFrom(Mawy);

            Assert.NotNull(options);
            Assert.Equal(6615, options!.Keyring);
            Assert.Equal(2802, options.Key);
        }

        [Fact]
        public void And_not_the_expedition_ones()
        {
            // 74100 says the same sentence and opens a different dungeon: the Expedición version,
            // which the data marks as not taking the keyring at all. Handing it to the client here
            // would send the player into the wrong run.
            var options = PickFrom(Mawy);

            Assert.NotEqual(74100, options!.Key);
            Assert.True(options.Key < DungeonDoor.Expedition);
        }

        [Fact]
        public void A_keeper_with_only_newer_replies_keeps_them()
        {
            // The Altar de la Despedida's keeper (7701) came with the newer generation: his resume
            // and key replies all sit above the line, and dropping them left his door shut.
            var resumeTexts = new HashSet<long> { 1134612, 1140262 };
            (long, long)[] keeper =
            {
                (79934, 1134612), (79937, 1070584), (80522, 1140262), (80525, 1070584),
            };
            var options = DungeonDoor.Pick(keeper.Select(r => r.Item1).ToArray(),
                                           keeper.Select(r => r.Item2).ToArray(),
                                           KeyringTexts, KeyTexts, resumeTexts: resumeTexts);

            Assert.NotNull(options);
            Assert.Equal(79937, options!.Key);
            Assert.Equal(79934, options.Resume);
            Assert.Equal(0, options.Keyring);
        }

        [Fact]
        public void Two_of_the_same_wording_is_not_reported_as_a_clean_pick()
        {
            // Mawy has one of each once the Expedición block is dropped, so this is honest work
            // rather than a guess. The 15 guardians that keep more than one after that guard
            // several base dungeons, and this flag is what tells them apart in the log.
            Assert.False(PickFrom(Mawy)!.Ambiguous);

            var twice = new[] { (100L, 29432L), (200L, 29432L), (300L, 386714L) };
            var options = DungeonDoor.Pick(twice.Select(r => r.Item1).ToArray(),
                                           twice.Select(r => r.Item2).ToArray(),
                                           KeyringTexts, KeyTexts);

            Assert.True(options!.Ambiguous);
            Assert.Equal(100, options.Keyring);   // the lowest, which is the older content
        }

        [Fact]
        public void An_npc_that_says_neither_is_not_a_guardian()
        {
            var ordinary = new[] { (10474L, 21218L), (20907L, 425806L) };

            Assert.Null(DungeonDoor.Pick(ordinary.Select(r => r.Item1).ToArray(),
                                         ordinary.Select(r => r.Item2).ToArray(),
                                         KeyringTexts, KeyTexts));
        }

        [Fact]
        public void A_guardian_with_only_a_keyring_reply_still_counts()
        {
            // 50 of the 119 are like this: they take the keyring and never declare a "hand over the
            // key" line. Returning null for them would take the keyring option away from most of
            // the dungeons that accept it.
            var onlyKeyring = new[] { (6615L, 29432L), (20907L, 425806L) };

            var options = DungeonDoor.Pick(onlyKeyring.Select(r => r.Item1).ToArray(),
                                           onlyKeyring.Select(r => r.Item2).ToArray(),
                                           KeyringTexts, KeyTexts);

            Assert.NotNull(options);
            Assert.Equal(6615, options!.Keyring);
            Assert.Equal(0, options.Key);
        }

        [Fact]
        public void Her_yeses_are_known_so_her_first_line_does_not_offer_them()
        {
            // «Sí.» answers her «¿Seguro que quieres utilizar una llave para entrar?», «Sí, quiero volver
            // a esta sala.» her «¿Quieres volver a $map#1?». A guardian whose last reply is one of them
            // offered it beside the key, as his farewell, agreeing to nothing.
            var yesTexts = new HashSet<long> { 425815, 425811, 24319, 1070579, 1070582 };
            var options = DungeonDoor.Pick(Mawy.Select(r => r.Reply).ToArray(),
                                           Mawy.Select(r => r.Text).ToArray(),
                                           KeyringTexts, KeyTexts, yesTexts);

            Assert.Equal(new long[] { 8869, 20904, 20906, 74096, 74098 }, options!.Yes.OrderBy(r => r));
            Assert.DoesNotContain(20907L, options.Yes);   // «No.» still leaves
            Assert.Empty(PickFrom(Mawy)!.Yes);            // nothing known, nothing dropped
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void Mismatched_or_empty_lists_do_not_throw(int howMany)
        {
            // The two arrays are filled in the same loop, so they should always match; "should"
            // is not a reason to index past the end of one of them.
            Assert.Null(DungeonDoor.Pick(new long[howMany], System.Array.Empty<long>(),
                                         KeyringTexts, KeyTexts));
            Assert.Null(DungeonDoor.Pick(null!, null!, KeyringTexts, KeyTexts));
        }
    }

    /// <summary>
    /// The guardians who word the hand-over of their key their own way, read from the game's text table.
    /// </summary>
    /// <remarks>
    /// In the MapManager collection because it loads the world's NPCs, which other tests of that
    /// collection load too.
    /// </remarks>
    [Collection("MapManager")]
    public class DungeonDoorWordingTests
    {
        [Fact]
        public void Hywan_Kenoby_takes_the_key_in_his_own_words()
        {
            Npcs.Initialize();
            DungeonDoor.Initialize();
            var hywan = DungeonDoor.For(1363);
            if (!hywan.Asks) return;   // no world base to read

            // «Darle la llave para entrar.», beside «Utilizar el manojo de llaves.»: the Sakaï mine.
            Assert.Equal(8146, hywan.Keyring);
            Assert.Equal(8145, hywan.Key);
        }

        /// <summary>
        /// The doorman of the goblins' Akademia only says «Darle la llave.». Without it he offered
        /// the keyring alone, and with this week's free entry spent nobody got in, key or no key.
        /// </summary>
        [Fact]
        public void The_Akademia_doorman_takes_the_key_on_a_plain_give_him_the_key()
        {
            Npcs.Initialize();
            DungeonDoor.Initialize();
            var doorman = DungeonDoor.For(6674);
            if (!doorman.Asks) return;   // no world base to read

            Assert.Equal(67777, doorman.Keyring);
            Assert.Equal(67773, doorman.Key);
        }

        [Fact]
        public void The_guardians_with_a_sentence_of_their_own_take_the_key_too()
        {
            Npcs.Initialize();
            DungeonDoor.Initialize();
            if (!DungeonDoor.For(6674).Asks) return;   // no world base to read

            Assert.Equal(3032, DungeonDoor.For(818).Key);    // «Entregar las llaves y entrar en la mazmorra.»
            Assert.Equal(8211, DungeonDoor.For(1300).Key);   // «Aceptar y entrar con la llave.»
            Assert.Equal(2847, DungeonDoor.For(784).Key);    // «Presentar la llave y entrar.», the lower of two
        }

        /// <summary>
        /// A quest reply that opens with the same words does not make a door of its NPC.
        /// </summary>
        [Fact]
        public void Give_the_key_to_the_captain_is_not_a_door()
        {
            Npcs.Initialize();
            DungeonDoor.Initialize();
            if (!DungeonDoor.For(6674).Asks) return;   // no world base to read

            Assert.False(DungeonDoor.For(2880).Asks);   // «Darle la llave al capitán.»
            Assert.False(DungeonDoor.For(6401).Asks);   // «Darle la llave de Brakmar.»
        }
    }
}
