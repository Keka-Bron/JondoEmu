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
    /// of a monster. Eight of those rows, as that client's table has them, go into a copy of the
    /// loaded table; the loaded one is read back at the end.
    /// </summary>
    [Collection("Challenges table")]   // Challenges.Initialize reloads a static table
    public class ChallengeActivationTests
    {
        // Pozo de las Sombralmas: the normal mode's boss room (dungeon 210) and the adventure
        // mode's (209), each a dungeon of one room; and the Carga de la Historiadora's (216).
        private const long Sombralmas = 246415360, SombralmasAdventure = 246415620, Historiadora = 246155264;
        private const int SombralmasBoss = 8394, HistoriadoraBoss = 8421;

        /// <summary>Client 3.8.2.5's challenges 2136-2143, with the fields the loader reads.</summary>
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
                        "activacion": "Gm=id,246155264&Gm=d", "cumplimiento": "Ma=1", "solo_mazmorra": true, "monstruos_requeridos": [] }
            }
            """;

        private static bool RealTable => File.Exists(Paths.Resolve("retos_3.6.10.10.json"));

        /// <summary>The loaded table with the eight rows added, read in its place while <paramref name="check"/> runs.</summary>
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
