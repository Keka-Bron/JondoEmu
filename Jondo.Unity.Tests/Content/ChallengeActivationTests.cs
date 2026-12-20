using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The activation's place leaves, "Gm=d" (a dungeon's room) and "Gm=id,&lt;map&gt;" (that map),
    /// with which client 3.8.2.5's dungeon challenges name their normal mode's boss room instead
    /// of a monster. Twelve of those rows, as that client's table has them, go into a copy of the
    /// loaded table; the loaded one is read back at the end.
    /// </summary>
    [Collection("Challenges table")]   // Challenges.Initialize reloads a static table
    public class ChallengeActivationTests
    {
        // Pozo de las Sombralmas: the normal mode's boss room (dungeon 210) and the adventure
        // mode's (209), each a dungeon of one room; and the Carga de la Historiadora's (216).
        private const long Sombralmas = 246415360, SombralmasAdventure = 246415620, Historiadora = 246155264;
        private const int SombralmasBoss = 8394, HistoriadoraBoss = 8421;

        /// <summary>Client 3.8.2.5's challenges 2136-2147, with the fields the loader reads.</summary>
        private const string Rows38 = """
            {
              "2136": { "nombre": "Último", "descripcion": "{0} debe ser eliminado el último.", "categoria": 3,
                        "activacion": "Gm=id,246415360&Gm=d", "cumplimiento": "SW<1,1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2137": { "nombre": "Audaz", "descripcion": "Los luchadores aliados deben terminar su turno en una casilla adyacente a la de un enemigo.", "categoria": 3,
                        "activacion": "Gm=id,246415360&Gm=d", "cumplimiento": "TD<2,hc0,e1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2138": { "nombre": "Trío", "descripcion": "Vencer a todos los monstruos con 3 personajes como máximo y en menos de {1} turnos.", "categoria": 3,
                        "activacion": "GN<4,0&Gm=id,246415360&Gm=d", "cumplimiento": "ST<60", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2139": { "nombre": "Amigos del alma", "descripcion": "Todos los luchadores aliados deben recibir el amalgalma de una sombralma.", "categoria": 3,
                        "activacion": "Gm=id,246415360&Gm=d", "cumplimiento": "Ma=1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2140": { "nombre": "Primero", "descripcion": "{0} debe ser eliminado el primero.", "categoria": 3,
                        "activacion": "Gm=id,246155264&Gm=d", "cumplimiento": "CK#8421,1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2141": { "nombre": "Trío", "descripcion": "Vencer a todos los monstruos con 3 personajes como máximo y en menos de {1} turnos.", "categoria": 3,
                        "activacion": "GN<3,0&Gm=id,246155264&Gm=d", "cumplimiento": "ST<40", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2142": { "nombre": "Audaz", "descripcion": "Los luchadores aliados deben terminar su turno en una casilla adyacente a la de un enemigo.", "categoria": 3,
                        "activacion": "Gm=id,246155264&Gm=d", "cumplimiento": "TD<2,hc0,e1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2143": { "nombre": "Síncrisis por un tubo", "descripcion": "Ganar el combate contra la Carga de la Historiadora activando una síncrisis en 5 monstruos o más en una activación.", "categoria": 3,
                        "activacion": "Gm=id,246155264&Gm=d", "cumplimiento": "Ma=1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2144": { "nombre": "Primero", "descripcion": "{0} debe ser eliminado el primero.", "categoria": 3,
                        "activacion": "Gm=id,245628928&Gm=d", "cumplimiento": "CK#8383,1", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2145": { "nombre": "Estatua", "descripcion": "Los luchadores aliados deben acabar su turno en la misma casilla donde lo empezaron hasta que acabe el combate.", "categoria": 3,
                        "activacion": "Gm=id,245628928&Gm=d", "cumplimiento": "Tm<1,0", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2146": { "nombre": "Trío", "descripcion": "Vencer a todos los monstruos con 3 personajes como máximo y en menos de {1} turnos.", "categoria": 3,
                        "activacion": "GN<4,0&Gm=id,245628928&Gm=d", "cumplimiento": "ST<80", "solo_mazmorra": true, "monstruos_requeridos": [] },
              "2147": { "nombre": "Pirofilia", "descripcion": "Ningún luchador enemigo debe sufrir daños estando en forma apagada.", "categoria": 3,
                        "activacion": "Gm=id,245628928&Gm=d", "cumplimiento": "Ma=1", "solo_mazmorra": true, "monstruos_requeridos": [] }
            }
            """;

        // The Arena Vitrificada's one room (dungeon 212), the Escondite del Viento Viajero's first
        // room and boss room (dungeon 214), and their bosses.
        private const long Arena = 245628928, EsconditeFirst = 245891072, EsconditeBoss = 245893120;
        private const int ArenaBoss = 8383, EsconditeBossMonster = 8426;

        private static bool RealTable => File.Exists(Paths.Resolve("retos_3.6.10.10.json"));

        /// <summary>The loaded table with the twelve rows added, read in its place while <paramref name="check"/> runs.</summary>
        private static void WithRows38(Action check)
        {
            string path = Path.Combine(Path.GetTempPath(), $"retos-38-{Guid.NewGuid():N}.json");
            try
            {
                var table = RealTable
                    ? JsonNode.Parse(File.ReadAllText(Paths.Resolve("retos_3.6.10.10.json")))!.AsObject()
                    : new JsonObject();
                if (table["retos"] is not JsonObject retos) table["retos"] = retos = new JsonObject();
                foreach (var (id, row) in JsonNode.Parse(Rows38)!.AsObject()) retos[id] = row!.DeepClone();
                File.WriteAllText(path, table.ToJsonString());

                Challenges.Initialize(path);
                Challenges.OnlyOffer(ChallengeWatcher.Watched);
                check();
            }
            finally
            {
                Challenges.Initialize();
                Challenges.OnlyOffer(ChallengeWatcher.Watched);
                File.Delete(path);
            }
        }

        /// <summary>The eight's ids a fight there gets, in order.</summary>
        private static int[] Imposed(long map, bool dungeon, bool bossRoom, int players, int boss)
            => Challenges.Imposed(new[] { boss }, new Challenges.Place(map, dungeon, bossRoom), Array.Empty<int>(), players, 1)
                         .Select(reto => reto.Id).Where(id => id is >= 2136 and <= 2143).OrderBy(id => id).ToArray();

        [Fact]
        public void A_map_challenge_comes_on_the_map_it_names_and_nowhere_else()
        {
            WithRows38(() =>
            {
                // "Trío" asks for three at most ("GN<4,0"); "Amigos del alma" is a "Ma=1" that
                // nobody judges: a script no spell casts (33737) is all that fails it.
                var three = Imposed(Sombralmas, true, true, 3, SombralmasBoss);
                Assert.Contains(2138, three);
                Assert.DoesNotContain(2139, three);
                Assert.DoesNotContain(2140, three);
                // With the generic ones loaded, "Último" and "Audaz" are judged as the twins whose
                // criteria they carry: SW<1,1 is Blitzkrieg's, TD<2,hc0,e1 Audaz's.
                if (RealTable) Assert.Equal(new[] { 2136, 2137, 2138 }, three);

                Assert.DoesNotContain(2138, Imposed(Sombralmas, true, true, 4, SombralmasBoss));
                Assert.Empty(Imposed(SombralmasAdventure, true, true, 3, SombralmasBoss));
                // "Gm=d": on a map that is no dungeon's room, none.
                Assert.Empty(Imposed(Sombralmas, false, false, 3, SombralmasBoss));

                var two = Imposed(Historiadora, true, true, 2, HistoriadoraBoss);
                Assert.Contains(2140, two);       // CK#8421,1: the Carga first
                Assert.Contains(2141, two);       // GN<3,0: two at most
                Assert.DoesNotContain(2143, two);
                Assert.DoesNotContain(2136, two);
                Assert.DoesNotContain(2141, Imposed(Historiadora, true, true, 3, HistoriadoraBoss));
            });
        }

        [Fact]
        public void A_map_challenge_is_imposed_by_the_content_and_never_offered()
        {
            WithRows38(() =>
            {
                var trio = Challenges.Get(2138)!;
                Assert.Equal(new long[] { Sombralmas }, trio.Maps.ToArray());
                Assert.True(trio.ImposedByContent);
                Assert.False(trio.NeedsMonster);
                Assert.False(trio.Offerable);
                Assert.Equal(60, trio.TurnLimit);
                Assert.Equal(0, Challenges.KindOf(2139));
                Assert.True(Challenges.NamesTheMap(Historiadora));
                Assert.False(Challenges.NamesTheMap(SombralmasAdventure));

                // Done once, it is not imposed again: an achievement is done once.
                var done = Challenges.Imposed(new[] { SombralmasBoss }, new Challenges.Place(Sombralmas, true, true),
                                              new[] { 2138 }, 3, 1);
                Assert.DoesNotContain(done, reto => reto.Id == 2138);

                // Without a place, the "Gm" leaves let it through, and no monster carries it.
                Assert.True(Challenges.FitsParty(trio, (3, 1)));
                Assert.False(Challenges.FitsParty(trio, (3, 1), new Challenges.Place(SombralmasAdventure, true, true)));
                Assert.DoesNotContain(Challenges.Imposed(new[] { SombralmasBoss }, Array.Empty<int>(), 3, 1),
                                      reto => reto.Id is >= 2136 and <= 2143);
            });
        }

        /// <summary>
        /// The «Estatua» and «Primero» offered in the Escondite's first room on a 3.8 run were the
        /// generic 2 and 3, offered anywhere above group level 4: the Arena's 2145 and 2144 carry
        /// the same names, and only the Arena's room imposes them.
        /// </summary>
        [Fact]
        public void The_Arena_s_namesakes_stay_in_the_Arena_while_the_generic_ones_are_offered_anywhere()
        {
            WithRows38(() =>
            {
                Assert.Equal("Estatua", Challenges.Get(2145)!.Name);
                Assert.Equal("Primero", Challenges.Get(2144)!.Name);
                foreach (int arena in new[] { 2144, 2145, 2146, 2147 })
                {
                    var reto = Challenges.Get(arena)!;
                    Assert.Equal(new long[] { Arena }, reto.Maps.ToArray());
                    Assert.False(reto.Offerable);
                    Assert.False(Challenges.FitsParty(reto, (1, 4), new Challenges.Place(EsconditeFirst, true, false)));
                    Assert.False(Challenges.FitsParty(reto, (1, 4), new Challenges.Place(EsconditeBoss, true, true)));
                }

                // What a level 200 group in the Escondite's first room can be offered: never the Arena's.
                var offered = Challenges.Candidates(200, (1, 4), Array.Empty<int>()).Select(reto => reto.Id).ToList();
                Assert.DoesNotContain(offered, id => id is >= 2144 and <= 2147);
                if (RealTable)
                {
                    // The generic namesakes: «Estatua» (2) and «Primero» (3) are offered there.
                    Assert.Contains(2, offered);
                    Assert.Contains(3, offered);
                    Assert.Equal("Estatua", Challenges.Get(2)!.Name);
                    Assert.Equal("Primero", Challenges.Get(3)!.Name);
                    // And the log names each by its id as well, so they cannot be mistaken.
                    Assert.Equal("«Estatua» (2) at 100 %", ChallengeHandler.Named(2, 100));
                    Assert.Equal("«Estatua» (2145) at 0 %", ChallengeHandler.Named(2145, 0));
                }

                int[] ArenaRows(long map, bool bossRoom, int boss, int players)
                    => Challenges.Imposed(new[] { boss }, new Challenges.Place(map, true, bossRoom), Array.Empty<int>(), players, 4)
                                 .Select(reto => reto.Id).Where(id => id is >= 2144 and <= 2147).OrderBy(id => id).ToArray();

                Assert.Empty(ArenaRows(EsconditeFirst, false, EsconditeBossMonster, 1));
                Assert.Empty(ArenaRows(EsconditeBoss, true, EsconditeBossMonster, 1));

                // In the Arena's own room: «Primero» (CK#8383) and «Trío» (three at most, under 80
                // rounds) are judged; «Pirofilia» is a "Ma=1" nobody judges, so it is not imposed.
                var home = ArenaRows(Arena, true, ArenaBoss, 1);
                Assert.Contains(2144, home);
                Assert.Contains(2146, home);
                Assert.DoesNotContain(2147, home);
                // «Estatua» is judged as the generic Estatua, whose completion it carries.
                if (RealTable) Assert.Contains(2145, home);
                Assert.DoesNotContain(2146, ArenaRows(Arena, true, ArenaBoss, 4));
            });
        }

        [Fact]
        public void A_monster_challenge_still_comes_in_its_boss_room_alone()
        {
            if (!RealTable) return;
            WithRows38(() =>
            {
                // Merkator's, as BossChallengeTests reads them without a place.
                var none = new int[0];
                var anywhere = Challenges.Imposed(new[] { 3534 }, none, 1, 1).Select(reto => reto.Id).OrderBy(id => id);
                var boss = Challenges.Imposed(new[] { 3534 }, new Challenges.Place(1, true, true), none, 1, 1)
                                     .Select(reto => reto.Id).OrderBy(id => id);
                Assert.Equal(anywhere, boss);
                Assert.NotEmpty(boss);
                Assert.Empty(Challenges.Imposed(new[] { 3534 }, new Challenges.Place(1, true, false), none, 1, 1));
            });
        }
    }
}
