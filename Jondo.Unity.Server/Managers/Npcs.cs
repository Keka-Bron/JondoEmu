using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Each map's NPCs: where they are, what can be done with them and what they say.
    ///
    /// An NPC is one more actor of the jss, with the same envelope as the player or a group of
    /// monsters. The only thing that changes is which field appears inside f2.f1: f5 the player, f4 a
    /// monster group and f7 an NPC. Measured over ninety NPC actors on thirteen maps of the
    /// tournament server's capture.
    ///
    /// The name does NOT travel. In the whole thread not a single NPC name goes: the actor only carries the
    /// template id and the client takes from its own data the name, the drawing, the dialogue and
    /// the actions. That is why choosing a template the client already knows is enough.
    ///
    /// The contextual id is negative and local to the map. The real server hands out -20000, -20001... in
    /// order, and the same number repeats on different maps without a problem. Here it is done the same. It does not
    /// clash with the monsters because those use their own range, from -1000000 downwards.
    /// </summary>
    public static class Npcs
    {
        /// <summary>The bones of somebody who is there and is not seen.</summary>
        public const long NoFigure = 761;

        /// <summary>An NPC placed on a map.</summary>
        public sealed class Spawn
        {
            public long MapId;
            public int NpcId;
            public int Cell;
            public int Orientation;

            /// <summary>The negative the client refers to it by within this map.</summary>
            public long ContextualId;

            /// <summary>The bone in the BoneId column, which is what the map load's jpv uses.</summary>
            public int BoneId;

            /// <summary>The row's Look as is, without falling back to the template. The jpv asks for it.</summary>
            public string RawLook = "";

            /// <summary>The look, already split up: "{5949|||200}". It is the first variant's.</summary>
            public long Bones;
            public long[] Skins = Array.Empty<long>();
            public long[] Colors = Array.Empty<long>();
            public long[] Scales = Array.Empty<long>();

            /// <summary>All the looks it can have, with their condition. Almost always one.</summary>
            public List<LookVariant> Variants = new();

            /// <summary>When it is there for a character (quest terms); empty for always. See <see cref="VisibleNow"/>.</summary>
            public string Criterion = "";
        }

        /// <summary>
        /// Jondo's own placement criterion, never the client's: the NPC stands there once no monster
        /// group does. A dungeon room's NPC who speaks of the room's fight as won -- Al Howin, whose
        /// every line mourns the Devhorror of his room 4 -- was there before it, offering to fight him.
        /// </summary>
        public const string RoomBeaten = "JR=1";

        /// <summary>
        /// Whether this placement is there for the character of the session: an NPC a quest brings
        /// in (the tutorial's Ganymed after the chafers) is drawn, talked to and marked only when
        /// its criterion holds.
        /// </summary>
        public static bool VisibleNow(Spawn spawn)
            => VisibleAsThingsStand(spawn)
               || !string.IsNullOrEmpty(spawn.Criterion) && QuestHoles.StillWaits(spawn, () => VisibleAsThingsStand(spawn));

        internal static bool VisibleAsThingsStand(Spawn spawn)
        {
            if (spawn.MapId == SkaleTraining.Room && SkaleTraining.IsRecruit(spawn.NpcId))
                return SkaleTraining.Current(Managers.Quests.Log) == spawn.NpcId;
            if (!NpcHarvests.Visible(spawn.MapId, spawn.NpcId, Jondo.Unity.Server.Network.SessionContext.State.CharacterId)) return false;
            if (spawn.NpcId is 1527 or 1528 or 1529 && !KwismasRace.Visible(spawn,
                Jondo.Unity.Server.Network.SessionContext.State.CharacterId, Managers.Quests.Log?.Run(KwismasRace.Quest))) return false;
            if (!FleasterHideAndSeek.Visible(spawn, Jondo.Unity.Server.Network.SessionContext.State.CharacterId)) return false;
            if (!NpcWanderers.Visible(spawn.NpcId, spawn.MapId, Jondo.Unity.Server.Network.SessionContext.State.CharacterId)) return false;
            if (NpcSulks.Away(Jondo.Unity.Server.Network.SessionContext.State.CharacterId, spawn.NpcId)) return false;
            if (string.IsNullOrEmpty(spawn.Criterion)) return true;
            if (spawn.Criterion == RoomBeaten) return !MobSpawnManager.HasGroups(spawn.MapId);
            if (spawn.Criterion.Contains("Rd=", StringComparison.Ordinal))
                return PlayerCriteria.Met(spawn.Criterion, spawn.MapId);
            if (KeepsItsDoor(spawn)) return true;
            var log = Managers.Quests.Log;
            if (log == null) return false;
            var verdict = Jondo.Unity.World.Quests.QuestCriterion.Judge(spawn.Criterion, log);
            return !verdict.Broke && verdict.Met;
        }

        /// <summary>
        /// A dungeon's guardian on its own door is there for everybody, whatever quest also has
        /// him give: the Aquadome's guardian hands a quest of the Merkator chain over, so his
        /// placement was read as that quest's giver's and only shown to whoever had it open, and
        /// nobody else found a way in.
        /// </summary>
        internal static bool KeepsItsDoor(Spawn spawn)
            => DungeonManager.AtEntrance(spawn.MapId, spawn.NpcId) != null
               && (DungeonDoor.For(spawn.NpcId).Asks || Handlers.DungeonHandler.NamesItsDoors(spawn.NpcId, spawn.MapId));

        /// <summary>One of an NPC's looks, with what is needed to see it that way.</summary>
        public sealed class LookVariant
        {
            public long Bones;
            public long[] Skins = Array.Empty<long>();
            public long[] Colors = Array.Empty<long>();
            public long[] Scales = Array.Empty<long>();

            /// <summary>
            /// What hangs from this look, the fifth slot («1@0={266|||80}»): the pet at its feet (1), the
            /// rider on its back (2), by the hook's category and index. Simple's Arbabra is one.
            /// </summary>
            public List<(int Category, int Index, LookVariant Look)> Attached = new();

            /// <summary>Empty in the default one, which is the one whoever meets no other gets.</summary>
            public string Criterion = "";
        }

        /// <summary>What the NPC's template says about it.</summary>
        public sealed class Template
        {
            public int Id;
            public string Look = "";
            public int Gender;

            /// <summary>What can be done to it. It is the number the client sends in the iov's f1.</summary>
            public int[] Actions = Array.Empty<int>();

            /// <summary>The question it opens with, if it has dialogue.</summary>
            public long DialogMessageId;

            /// <summary>The replies offered to the player.</summary>
            public long[] Replies = Array.Empty<long>();

            /// <summary>
            /// The translation key beside each reply, in the same order as <see cref="Replies"/>.
            /// </summary>
            /// <remarks>
            /// Kept because a reply id on its own says nothing about what the reply is, and one
            /// caller needs to know: the dungeon door has to find "Utilizar el manojo de llaves"
            /// and "Darle la llave y entrar" among everything else the guardian can say. Those ids
            /// are per-NPC -- 121 different ones across the game for the keyring alone -- so they
            /// cannot be written down; the WORDING is fixed, so they can be looked up.
            /// </remarks>
            public long[] ReplyTexts = Array.Empty<long>();

            /// <summary>Every message the template declares (dialogMessages), and the translation key of each.</summary>
            public long[] Messages = Array.Empty<long>();

            /// <summary>The translation key beside each message, in the same order as <see cref="Messages"/>.</summary>
            public long[] MessageTexts = Array.Empty<long>();
        }

        /// <summary>Buy and sell: the action that answers with the catalogue.</summary>
        public const int Trade = 1;

        /// <summary>
        /// «Trocar»: the exchange window with the NPC (3.7, 2026-11-21: Trok, Kwaker Vans, Farle Ingals and
        /// the dragons' champion answer it with jyp, the exchange opened, and nothing else).
        /// </summary>
        public const int Exchange = 2;

        /// <summary>Talk: the one that opens the dialogue.</summary>
        public const int Talk = 3;

        /// <summary>The appearance shop, which on the wire behaves just like the normal one.</summary>
        public const int TradeCosmetics = 11;

        /// <summary>
        /// The NPCs as one set: <see cref="Initialize"/> fills a new one on its own thread and
        /// publishes it whole, so whoever reads meanwhile -- a map being sent, the temple's saint,
        /// a test running beside -- sees the old NPCs or the new ones, never a dictionary half
        /// cleared and half filled, which throws as soon as it is read.
        /// </summary>
        private sealed class Tables
        {
            public readonly Dictionary<long, List<Spawn>> ByMap = new();
            public readonly Dictionary<int, Template> Templates = new();
        }

        private static volatile Tables _published = new();
        [ThreadStatic] private static Tables? _building;
        private static Tables Current => _building ?? _published;

        private static Dictionary<long, List<Spawn>> _byMap => Current.ByMap;
        private static Dictionary<int, Template> _templates => Current.Templates;

        public static int Count { get; private set; }

        public static void Initialize()
        {
            AlmanaxTemple.Forget();

            var fresh = new Tables();
            _building = fresh;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                Read(connection);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NPCs] Could not be read: {ex.Message}");
            }
            finally
            {
                _building = null;
            }
            _published = fresh;
        }

        private static void Read(SqliteConnection connection)
        {
            var spawns = connection.CreateCommand();
            spawns.CommandText =
                "SELECT MapId, NpcId, CellId, Orientation, Look, BoneId FROM NpcSpawns ORDER BY MapId, Id;";
            using (var reader = spawns.ExecuteReader())
            {
                while (reader.Read())
                {
                    // The sellers another has absorbed are not placed on the map: their catalogue already
                    // is in the one kept, and leaving them there would be the same shop window twice
                    // on two adjacent cells.
                    if (Vendors.IsAbsorbed(reader.GetInt32(1))) continue;

                    long mapId = reader.GetInt64(0);
                    if (!_byMap.TryGetValue(mapId, out var here))
                    {
                        here = new List<Spawn>();
                        _byMap[mapId] = here;
                    }

                    // Where Jondo puts it rules over what the table says.
                    //
                    // NpcSpawns's placement was generated for 52 sellers in
                    // contiguous blocks of five per family, and when they were merged by category 29
                    // stopped being seeded without recalculating anything: of each block the first remained and
                    // four gaps in a row behind it. The good cells are in
                    // datos/vendedores_jondo.json, which is versioned.
                    int npcId = reader.GetInt32(1);
                    var sitio = Vendors.PlacementOf(npcId);

                    var spawn = new Spawn
                    {
                        MapId = mapId,
                        NpcId = npcId,
                        Cell = sitio?.Cell ?? reader.GetInt32(2),
                        Orientation = sitio?.Orientation ?? reader.GetInt32(3),
                        ContextualId = ActorIds.NpcDelMapa(here.Count),
                        RawLook = reader.IsDBNull(4) ? "" : reader.GetString(4),
                        BoneId = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                    };

                    // The row's Look rules, and if it comes empty the template's is used.
                    ReadLook(spawn.RawLook, spawn);
                    here.Add(spawn);
                }
            }

            // Only the templates that are needed: there are 6,468 in the base and a few are used here.
            // The world's ones are seeded HERE, before gathering the templates: if they came after
            // they would be left without a look, because what is read from NpcTemplates is only what is
            // needed for the ones already placed.
            SembrarLosDelMundo(connection);
            FleasterHideAndSeek.RefreshHideouts();
            SembrarLasLuminomaquinas();
            NpcDialogues.Load();

            var wanted = new HashSet<int>(PlacedLater);
            foreach (var here in _byMap.Values)
            {
                foreach (var spawn in here) wanted.Add(spawn.NpcId);
            }

            foreach (int npcId in wanted)
            {
                var template = connection.CreateCommand();
                template.CommandText = "SELECT Look, Data FROM NpcTemplates WHERE Id = $id;";
                template.Parameters.AddWithValue("$id", npcId);
                using var reader = template.ExecuteReader();
                if (!reader.Read()) continue;

                var read = new Template
                {
                    Id = npcId,
                    Look = reader.IsDBNull(0) ? "" : reader.GetString(0),
                };
                ReadData(reader.IsDBNull(1) ? "" : reader.GetString(1), read);
                _templates[npcId] = read;
            }

            // Those that did not bring a look of their own inherit their template's.
            foreach (var here in _byMap.Values)
            {
                foreach (var spawn in here)
                {
                    if (spawn.Bones != 0) continue;
                    if (_templates.TryGetValue(spawn.NpcId, out var template)) ReadLook(template.Look, spawn);
                }
            }

            Count = 0;
            foreach (var here in _byMap.Values) Count += here.Count;

            Console.WriteLine($"[NPCs] {Count} placed on {_byMap.Count} maps, " +
                              $"{_templates.Count} templates.");
        }

        /// <summary>
        /// Seeds the NPCs that Ankama places around the world, through the content layers.
        /// </summary>
        /// <remarks>
        /// The world's NPCs, with the cell and the orientation they had on Ankama's server.
        ///
        /// They are not placed by eye. Each time the player entered a map, the real server
        /// declared in the jss the NPCs there were; sweeping the 305 captures gives 422 on 202
        /// maps, of 327 distinct templates, and this is that sweep as is.
        ///
        /// The look does not come in the file because it comes from the template —all 327 have a Look— and
        /// the dialogue does not either: 246 of the 327 bring one written in NpcTemplates and the NPC
        /// handler already knows how to read it. The other 81 stay silent.
        ///
        /// It is NOT checked that the cell is walkable, and on purpose: an NPC can be standing
        /// on a cell the player does not step on, and in fact only 151 of the 422 are. What
        /// rules is the capture.
        ///
        /// If a map already had NPCs seeded from NpcSpawns —the Amakna zaap one, with our
        /// sellers— it is left as it is and nothing is added to it. In the captures that map does not have
        /// a single NPC, so today nothing is overwritten, but the rule holds for the day it does.
        ///
        /// This used to read datos/npcs_reales.json straight off the disk. It now goes through
        /// NpcSpawnContent, which merges that file — the measured layer, 422 placements read off
        /// the captures — with content/npcs/spawns.json, the authored one. Same placements, plus
        /// whatever a person has decided on top, and every row remembers which of the two it came
        /// from.
        ///
        /// Nothing else changes: the map is still seeded before the templates are loaded, so each
        /// spawn inherits its look further down.
        ///
        /// One content tree serves every client version, so a row may name an NPC or a map this
        /// world does not have (the Source NPCs of a newer client, on a base without them). Such a
        /// row is left out, all of them named on one log line, instead of standing as a blank NPC
        /// on a map nobody can reach.
        /// </remarks>
        private static void SembrarLosDelMundo(SqliteConnection connection)
        {
            var spawns = Jondo.Unity.World.Content.NpcSpawnContent.Load(
                Paths.WorldNpcsJson,
                Paths.ContentFile(Jondo.Unity.World.Content.NpcSpawnContent.AuthoredFile),
                Console.WriteLine,
                Paths.WorldNpcsDerivedJson,
                Paths.ContentFile(Jondo.Unity.World.Content.NpcSpawnContent.OfficialFile));

            if (spawns.Count == 0)
            {
                Console.WriteLine("[NPCs] No world placements at all: neither the measured file " +
                                  "nor the authored one had any.");
                return;
            }

            // Maps that already carry NPCs of ours are left alone by the measured placements. Today
            // that is only the Amakna zaap map, with the vendors; the captures put no NPC there, so
            // nothing is overwritten, but the rule holds for the day one is. An authored placement
            // still goes in beside the vendors: «Proteger y servir» has its thief Bella Kah on that
            // very map, [-1,0].
            var nuestros = new HashSet<long>(_byMap.Keys);
            var templates = IdsIn(connection, "SELECT Id FROM NpcTemplates;");
            var maps = IdsIn(connection, "SELECT MapId FROM MapPositions;");
            var absent = new List<string>();

            int puestos = 0, saltados = 0, absorbidos = 0;
            try
            {
                foreach (var (_, row) in spawns.Rows)
                {
                    var entrada = row.Value;
                    long mapId = entrada.MapId;
                    if (nuestros.Contains(mapId) && row.From.Layer != Jondo.Unity.World.Content.ContentLayer.Authored)
                    {
                        saltados++;
                        continue;
                    }

                    // A world without that NPC or that map: the row is for another client version.
                    // An empty set means the table could not be read, and then nothing is judged.
                    int quien = entrada.NpcIn(templates);
                    if ((templates.Count > 0 && !templates.Contains(quien)) ||
                        (maps.Count > 0 && !maps.Contains(mapId)))
                    {
                        absent.Add($"{entrada.NpcId}@{mapId}");
                        continue;
                    }

                    // An absorbed seller is not seeded HERE either, not only in NpcSpawns.
                    //
                    // The seller maps of Ankama's tournament server are in the
                    // captures -that is where the catalogue came from- so the 29 absorbed ones came back
                    // in through this door. And with an empty shop, because their catalogue went to
                    // the one that absorbed them: on opening them the server says «has a shop
                    // action but sells nothing» and the player gets nothing.
                    if (Vendors.IsAbsorbed(quien)) { absorbidos++; continue; }

                    if (!_byMap.TryGetValue(mapId, out var aqui))
                    {
                        aqui = new List<Spawn>();
                        _byMap[mapId] = aqui;
                    }

                    // Without a look: the step further down gives it one, the one that inherits the
                    // template's Look. That is why this has to run before loading the templates.
                    aqui.Add(new Spawn
                    {
                        MapId = mapId,
                        NpcId = quien,
                        Cell = entrada.Cell,
                        Orientation = entrada.Orientation,
                        ContextualId = ActorIds.NpcDelMapa(aqui.Count),
                        Criterion = entrada.Criterion ?? "",
                    });
                    puestos++;
                }

                Count += puestos;
                var censo = spawns.Census();
                Console.WriteLine($"[NPCs] {puestos} from the world, where Ankama had them" +
                                  (saltados > 0 ? $", {saltados} on a map of ours" : "") +
                                  (absorbidos > 0 ? $", {absorbidos} absorbed by another vendor" : "") + ".");
                Console.WriteLine($"[Content] npc spawns: {censo[Jondo.Unity.World.Content.ContentLayer.Measured]} measured, " +
                                  $"{censo[Jondo.Unity.World.Content.ContentLayer.Authored]} authored, " +
                                  $"{spawns.ErasedCount} erased by hand.");
                if (absent.Count > 0)
                    Console.WriteLine($"[NPCs] {absent.Count} placements left out, their NPC or map is not in " +
                                      $"this world: {string.Join(", ", absent)}.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NPCs] World placements could not be seeded: {ex.Message}");
            }
        }

        /// <summary>
        /// The ids one query returns, or none if the table cannot be read (a test base without it).
        /// </summary>
        private static HashSet<long> IdsIn(SqliteConnection connection, string sql)
        {
            var ids = new HashSet<long>();
            try
            {
                var command = connection.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                while (reader.Read()) ids.Add(reader.GetInt64(0));
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[NPCs] {sql} could not be read: {ex.Message}");
                ids.Clear();
            }
            return ids;
        }

        /// <summary>
        /// The Sima's luminomachines, one per lit floor.
        /// </summary>
        /// <remarks>
        /// They do not go through the hand-written layer because there is nothing to write: their place is WORKED OUT
        /// from the base -the floor, its lowest map, the walkable cell closest to the centre- and
        /// leaving it in a file would be five magic numbers that age badly. Where and why
        /// is in <see cref="Luminomachines.Place"/>, which is what decides it.
        ///
        /// Here, like the world's ones: without a look, which it inherits from the template in the step further
        /// down. That is why this runs before loading the templates and not after.
        /// </remarks>
        private static void SembrarLasLuminomaquinas()
        {
            try
            {
                Luminomachines.Place();
                foreach (var machine in Luminomachines.Placed)
                {
                    Poner(machine.MapId, Jondo.Unity.World.Content.Luminomachine.NpcId, machine.Cell);
                }

                RaidChests.Place();
                foreach (var chest in RaidChests.Placed)
                {
                    Poner(chest.MapId, Jondo.Unity.World.Content.RaidChest.NpcId, chest.Cell);
                }

                // And Belladona, beside her chessboard in the Patio de Efedra (GuildRaidEfedra).
                if (GuildRaidEfedra.NpcPlace() is { } belladona)
                    Poner(belladona.MapId, GuildRaidEfedra.Npc, belladona.Cell);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Raids] Could not place the machines and the chests: {ex.Message}");
            }
        }

        /// <summary>An NPC of the raids' furniture, on its map.</summary>
        private static void Poner(long mapId, int npcId, int cell)
        {
            if (mapId <= 0) return;
            if (!_byMap.TryGetValue(mapId, out var aqui))
            {
                aqui = new List<Spawn>();
                _byMap[mapId] = aqui;
            }

            aqui.Add(new Spawn
            {
                MapId = mapId,
                NpcId = npcId,
                Cell = cell,
                Orientation = DefaultOrientation,
                ContextualId = ActorIds.NpcDelMapa(aqui.Count),
            });
        }

        /// <summary>Facing south-east, which is what whoever does not say otherwise gets.</summary>
        private const int DefaultOrientation = 1;

        /// <summary>
        /// Places an NPC on a dream room map, if it is not there already.
        /// </summary>
        /// <remarks>
        /// Apart from the three normal layers on purpose. Those describe the world, which is
        /// the same for everyone; this belongs to ONE run: the Rey Gob appears at the fountain, and the
        /// Dispensador de favores at the favour, of the dream of whoever opened it, and it has no reason to
        /// be there for anybody else.
        ///
        /// The look is inherited from the template just like in the normal load, because otherwise the
        /// client receives an actor with nothing to draw.
        /// </remarks>
        public static void PonerDelSueno(long mapId, int npcId, int cell, int orientation)
        {
            lock (_byMap)
            {
                if (!_byMap.TryGetValue(mapId, out var aqui))
                {
                    aqui = new List<Spawn>();
                    _byMap[mapId] = aqui;
                }

                foreach (var puesto in aqui)
                {
                    if (puesto.NpcId == npcId && puesto.Cell == cell) return;
                }

                var plantilla = TemplateOf(npcId);
                var spawn = new Spawn
                {
                    MapId = mapId,
                    NpcId = npcId,
                    Cell = cell,
                    Orientation = orientation,
                    ContextualId = ActorIds.NpcDelMapa(aqui.Count),
                    RawLook = plantilla?.Look ?? "",
                };

                // The look cut into bones, skins, colours and scale, as every other spawn has it.
                // Only the raw text was copied, and an NPC with bone 0 is the question mark the
                // client draws for a look it cannot find: the Rey Gob came out as one. The real
                // one is bone 6243, skin 1665, six colours and 110 of scale -- the template's.
                ReadLook(spawn.RawLook, spawn);
                spawn.BoneId = (int)spawn.Bones;
                aqui.Add(spawn);
            }

            Console.WriteLine($"[Dreams] NPC {npcId} placed on map {mapId}, cell {cell}.");
        }

        /// <summary>The maps that have some NPC placed.</summary>
        /// <remarks>
        /// A copy: walking it, <see cref="Of"/> may put the day's saint in a room of the temple.
        /// </remarks>
        public static IEnumerable<long> Maps
        {
            get { lock (_byMap) return _byMap.Keys.ToArray(); }
        }

        private sealed record SubAreas(Dictionary<long, List<Spawn>> Of, int Maps, ILookup<int, long> Index);
        private static SubAreas? _subAreas;

        /// <summary>The maps of a subarea that have some NPC placed.</summary>
        internal static IEnumerable<long> MapsOfSubArea(int subAreaId)
        {
            var known = _subAreas;
            if (known == null || !ReferenceEquals(known.Of, _byMap) || known.Maps != _byMap.Count)
            {
                var maps = Maps.ToArray();
                _subAreas = known = new(_byMap, maps.Length, maps.ToLookup(map => MapManager.GetMapInfo(map)?.SubAreaId ?? 0));
            }
            return known.Index[subAreaId];
        }

        /// <summary>
        /// A map that will have NPCs by turns -- the temple's rooms, a saint each day --, with its list
        /// from the start: a day's placement then replaces a list, it does not grow the table that
        /// every socket reads.
        /// </summary>
        internal static void Reserve(long mapId)
        {
            lock (_byMap)
            {
                if (!_byMap.ContainsKey(mapId)) _byMap[mapId] = new List<Spawn>();
            }
        }

        /// <summary>
        /// The cells the NPCs placed on a map stand on, whatever their criterion: the ones a monster
        /// group has to leave clear. No temple saint is placed for it, unlike <see cref="Of"/>.
        /// </summary>
        public static int[] CellsOn(long mapId)
        {
            lock (_byMap) return _byMap.TryGetValue(mapId, out var here) ? here.Select(s => s.Cell).ToArray() : Array.Empty<int>();
        }

        /// <summary>Every NPC placed in the world, map by map.</summary>
        public static IEnumerable<Spawn> AllSpawns
        {
            get
            {
                foreach (var here in _byMap.Values)
                    foreach (var spawn in here) yield return spawn;
            }
        }

        public static IReadOnlyList<Spawn> Of(long mapId)
        {
            AlmanaxTemple.KeepSaint(mapId);
            return _byMap.TryGetValue(mapId, out var here) ? here : (IReadOnlyList<Spawn>)Array.Empty<Spawn>();
        }

        /// <summary>The NPCs on a map that are there for the character of the session. Empty if there are none.</summary>
        public static IReadOnlyList<Spawn> OnMap(long mapId)
        {
            return Of(mapId).Where(VisibleNow).ToList();
        }

        /// <summary>Who the negative the client has just clicked is -- if it is there for him.</summary>
        public static Spawn? Find(long mapId, long contextualId)
        {
            AlmanaxTemple.KeepSaint(mapId);
            if (!_byMap.TryGetValue(mapId, out var here)) return null;
            var spawn = here.Find(s => s.ContextualId == contextualId);
            return spawn != null && VisibleNow(spawn) ? spawn : null;
        }

        /// <summary>
        /// NPCs that stand on no map when the server starts and are placed later -- the dream's
        /// Rey Gob and Dispensador de favores -- whose templates are read all the same. Only the
        /// placed ones' were, and the Rey Gob came out with no template, no look, and the question
        /// mark for a face.
        /// </summary>
        private static readonly int[] PlacedLater = { Dreams.ReyGob, Dreams.Bog, Dreams.Gobledore, Dreams.Gobserico, Dreams.FavorNpc };

        public static Template? TemplateOf(int npcId)
            => _templates.TryGetValue(npcId, out var template) ? template
               : _onDemand.TryGetValue(npcId, out var later) ? later : null;

        /// <summary>
        /// The templates read after the start, for NPCs an administrator puts on a map: kept apart
        /// from the ones read at boot, which nothing writes to once the server is up and so can be
        /// read from every socket without a lock.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Template> _onDemand = new();

        /// <summary>This NPC's template, read from the base if no NPC of it stood anywhere at boot.</summary>
        public static Template? EnsureTemplate(int npcId)
        {
            var known = TemplateOf(npcId);
            if (known != null) return known;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Look, Data FROM NpcTemplates WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", npcId);
                using var reader = command.ExecuteReader();
                if (!reader.Read()) return null;
                var read = new Template { Id = npcId, Look = reader.IsDBNull(0) ? "" : reader.GetString(0) };
                ReadData(reader.IsDBNull(1) ? "" : reader.GetString(1), read);
                return _onDemand.GetOrAdd(npcId, read);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NPCs] Could not read template {npcId}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Puts an NPC on a map while the server runs -- an administrator's, on the cell he stands
        /// on -- until the server stops. Null when the NPC has no template, or one of it already
        /// stands on that cell.
        /// </summary>
        /// <remarks>
        /// The map's list is replaced, never changed in place: the actor list of the map is built
        /// on other sockets by walking it, and a list that changes under a walk throws.
        /// </remarks>
        public static Spawn? PlaceAtRuntime(long mapId, int npcId, int cell, int orientation)
        {
            var template = EnsureTemplate(npcId);
            if (template == null || mapId <= 0) return null;

            lock (_byMap)
            {
                var here = _byMap.TryGetValue(mapId, out var list) ? new List<Spawn>(list) : new List<Spawn>();
                if (here.Any(s => s.NpcId == npcId && s.Cell == cell)) return null;

                // A contextual id nobody on the map has: after a removal the count no longer is one.
                int position = here.Count;
                while (here.Any(s => s.ContextualId == ActorIds.NpcDelMapa(position))) position++;

                var spawn = new Spawn
                {
                    MapId = mapId,
                    NpcId = npcId,
                    Cell = cell,
                    Orientation = orientation,
                    ContextualId = ActorIds.NpcDelMapa(position),
                    RawLook = template.Look,
                };
                ReadLook(spawn.RawLook, spawn);
                spawn.BoneId = (int)spawn.Bones;
                here.Add(spawn);
                _byMap[mapId] = here;
                return spawn;
            }
        }

        /// <summary>
        /// Takes a dream's NPC off a room map -- a goblin whose power was taken, or one another
        /// dream left there --, returning the actors taken off.
        /// </summary>
        public static List<long> QuitarDelSueno(long mapId, int npcId)
        {
            var gone = new List<long>();
            lock (_byMap)
            {
                if (!_byMap.TryGetValue(mapId, out var list)) return gone;
                var here = new List<Spawn>(list);
                foreach (var spawn in here.Where(s => s.NpcId == npcId)) gone.Add(spawn.ContextualId);
                if (gone.Count == 0) return gone;
                here.RemoveAll(s => s.NpcId == npcId);
                _byMap[mapId] = here;
            }
            return gone;
        }

        /// <summary>Takes an NPC off its map until the server stops. False when it was not there.</summary>
        public static bool RemoveAtRuntime(long mapId, long contextualId)
        {
            lock (_byMap)
            {
                if (!_byMap.TryGetValue(mapId, out var list)) return false;
                var here = new List<Spawn>(list);
                if (here.RemoveAll(s => s.ContextualId == contextualId) == 0) return false;
                _byMap[mapId] = here;
                return true;
            }
        }

        /// <summary>Every template that has been read, for the passes that have to look at all of them.</summary>
        public static IEnumerable<Template> Templates => _templates.Values;

        /// <summary>
        /// An NPC's look, which can be SEVERAL with a condition each.
        /// </summary>
        /// <remarks>
        /// The look in the client's own notation: "{bones|skins|colours|scales}".
        ///
        /// Each slot can carry several comma-separated numbers, and almost all go empty: of
        /// the fifty-six NPCs of the capture none carries skins and only five carry colours.
        ///
        /// Forty-eight templates of the 6,467 bring the look written as a comma-separated
        /// list, each one with its criterion behind a dollar sign:
        ///
        ///   {10152|||95$1;0;0;RV&lt;7,Raid_Score,5000},{10151|||95$1;0;0;RV&gt;7,Raid_Score,4999&amp;...}
        ///
        /// That is the raid's chest, which fills up according to the score. Before, this cut
        /// at the FIRST bracket and the LAST, so in a template with several it swallowed the
        /// five at once and an impossible look came out; now they are read one by one.
        ///
        /// The first rules while nobody picks another: in 47 of the 48 the first carries no criterion
        /// —it is the usual one— and the one that does carry it is this chest, whose first is the empty
        /// chest's. Both things want the same: with nothing to ask, the default one.
        /// </remarks>
        private static void ReadLook(string look, Spawn spawn)
        {
            if (string.IsNullOrEmpty(look)) return;

            var variants = Variantes(look);
            if (variants.Count == 0) return;

            spawn.Variants = variants;
            spawn.Bones = variants[0].Bones;
            spawn.Skins = variants[0].Skins;
            spawn.Colors = variants[0].Colors;
            spawn.Scales = variants[0].Scales;
        }

        /// <summary>The looks above, split by their bracket level and not by commas.</summary>
        /// <remarks>
        /// By bracket level because a look can carry another inside —an NPC's mount
        /// is <c>1@0={195|||110}</c>— and the commas inside separate nothing.
        /// </remarks>
        internal static List<LookVariant> Variantes(string look)
        {
            var fuera = new List<LookVariant>();
            int depth = 0, start = -1;

            for (int i = 0; i < look.Length; i++)
            {
                char c = look[i];
                if (c == '{')
                {
                    if (depth == 0) start = i + 1;
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0 && start >= 0)
                    {
                        fuera.Add(Variante(look.Substring(start, i - start)));
                        start = -1;
                    }
                }
            }

            return fuera;
        }

        /// <summary>A single look: the numbers in front of the dollar sign and the criterion behind.</summary>
        private static LookVariant Variante(string contenido)
        {
            string criterio = "";
            int depth = 0, dolar = -1;

            for (int i = 0; i < contenido.Length; i++)
            {
                char c = contenido[i];
                if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (c == '$' && depth == 0) { dolar = i; break; }
            }

            if (dolar >= 0)
            {
                // Behind the dollar sign go «order;?;?;criterion», and the criterion is everything left
                // after the third semicolon: it can carry its own inside.
                string cola = contenido.Substring(dolar + 1);
                contenido = contenido.Substring(0, dolar);

                int at = 0;
                for (int saltos = 0; saltos < 3 && at >= 0; saltos++)
                {
                    int next = cola.IndexOf(';', at);
                    at = next < 0 ? -1 : next + 1;
                }

                if (at >= 0 && at <= cola.Length) criterio = cola.Substring(at);
            }

            string[] parts = contenido.Split('|');
            long bones = parts.Length > 0 ? First(parts[0]) : 0;
            long[] skins = parts.Length > 1 ? Numbers(parts[1]) : Array.Empty<long>();
            return new LookVariant
            {
                Bones = bones,
                Skins = skins,
                Colors = WithBreedColors(bones, skins, parts.Length > 2 ? Colores(parts[2]) : Array.Empty<long>()),
                Scales = parts.Length > 3 ? Numbers(parts[3]) : Array.Empty<long>(),
                Attached = parts.Length > 4 ? Attachments(string.Join('|', parts.Skip(4))) : new(),
                Criterion = criterio,
            };
        }

        /// <summary>The fifth slot of a look: «category@index={look}», as many as it carries.</summary>
        private static List<(int Category, int Index, LookVariant Look)> Attachments(string slot)
        {
            var found = new List<(int, int, LookVariant)>();
            for (int at = 0; at < slot.Length;)
            {
                int open = slot.IndexOf('{', at);
                if (open < 0) break;
                int close = open, depth = 0;
                for (; close < slot.Length; close++)
                {
                    if (slot[close] == '{') depth++;
                    else if (slot[close] == '}' && --depth == 0) break;
                }
                if (close == slot.Length) break;

                string[] hook = slot[at..open].Trim(',', '=', ' ').Split('@');
                if (hook.Length == 2 && int.TryParse(hook[0], out int category) && int.TryParse(hook[1], out int index))
                    found.Add((category, index, Variante(slot[(open + 1)..close])));
                at = close + 1;
            }
            return found;
        }

        /// <summary>
        /// Which of an NPC's looks whoever asks gets to see, or null for the usual one.
        /// </summary>
        /// <remarks>
        /// The default is the first, and null is returned instead of it so that the caller does not
        /// have to copy anything: if nobody wins, what the spawn already brought stays.
        ///
        /// The ones that carry NO criterion are not chosen, they are inherited: they are the usual one, and asking them
        /// would give yes before looking at the rest. And what cannot be answered does not win either, which
        /// is what leaves the empty chest for whoever is in no raid.
        /// </remarks>
        public static LookVariant VariantFor(Spawn spawn, Jondo.Unity.World.Content.Criterion.Resolver resolver)
        {
            if (spawn == null || spawn.Variants.Count <= 1) return null;

            foreach (var variant in spawn.Variants)
            {
                if (variant.Criterion.Length == 0) continue;
                if (Jondo.Unity.World.Content.Criterion.Met(variant.Criterion, resolver)) return variant;
            }

            return null;
        }

        /// <summary>
        /// The colours of a look that wears a breed's body, with the breed's own where it names none.
        /// </summary>
        /// <remarks>
        /// Half of the NPCs with a breed's body name only the colours that set them apart: Jennifer has
        /// her dark hair (2) and nothing for skin, belt or trousers. The client paints a slot that does
        /// not arrive grey; the breed's defaults of its own data are the colours she is drawn with.
        /// </remarks>
        internal static long[] WithBreedColors(long bones, long[] skins, long[] colors)
        {
            if (bones != 1) return colors;
            var body = BreedLookCatalog.BodyColors(skins);
            if (body == null) return colors;

            var named = new HashSet<long>(colors.Select(color => color >> 24));
            return colors.Concat(body.Select((rgb, at) => (at + 1L) << 24 | rgb).Where(color => !named.Contains(color >> 24)))
                         .OrderBy(color => color >> 24).ToArray();
        }

        private static long First(string part)
        {
            var numbers = Numbers(part);
            return numbers.Length > 0 ? numbers[0] : 0;
        }

        /// <summary>
        /// A look's colours, in the shape the client expects.
        ///
        /// The colour section of a look is NOT a list of numbers: they are
        /// «index=value» pairs, and the value comes in decimal or in hexadecimal with a hash. The
        /// angry Bontarian is {1|90,2140|2=16305204,3=3772345,4=14024699,6=#8F5203|53}.
        ///
        /// It was read with Numbers(), which expects loose comma-separated numbers: it did not parse
        /// a single one, not one colour arrived, and the client drew the look without tints, that is GREY.
        /// Measured over the 6,468 NPCs of the catalogue: 2,045 carry colours and ALL 2,045 use the
        /// pair form. Not one uses a flat list, so they were all coming out grey.
        ///
        /// On the wire the colour goes with its index in the high byte —(index &lt;&lt; 24) | rgb—,
        /// which is the same arithmetic CharacterLookBuilder.IndexColors does for the player's
        /// character. The difference is where the index comes from: there it is the position in the
        /// list, and here it comes WRITTEN and is not consecutive. The Bontarian uses 2, 3, 4 and
        /// 6, and skips 1 and 5; numbering them by position, his tints would go to the
        /// wrong slots.
        /// </summary>
        private static long[] Colores(string parte)
        {
            if (string.IsNullOrWhiteSpace(parte)) return Array.Empty<long>();

            var fuera = new List<long>();
            int posicion = 0;
            foreach (string trozo in parte.Split(','))
            {
                string p = trozo.Trim();
                if (p.Length == 0) continue;
                posicion++;

                // Without the «index=» in front it is numbered by position, which is what the player's
                // look does. Today not one NPC uses it; it stays in case the data ever changes.
                long indice = posicion;
                string valor = p;

                int igual = p.IndexOf('=');
                if (igual > 0)
                {
                    if (long.TryParse(p.Substring(0, igual).Trim(), out long suyo)) indice = suyo;
                    valor = p.Substring(igual + 1).Trim();
                }

                if (!LeerColor(valor, out long rgb)) continue;
                fuera.Add((indice << 24) | (rgb & 0xFFFFFF));
            }
            return fuera.ToArray();
        }

        /// <summary>A colour, in decimal or in hexadecimal with a hash in front.</summary>
        private static bool LeerColor(string texto, out long rgb)
        {
            rgb = 0;
            if (string.IsNullOrEmpty(texto)) return false;

            if (texto[0] == '#')
            {
                return long.TryParse(texto.Substring(1),
                                     System.Globalization.NumberStyles.HexNumber,
                                     System.Globalization.CultureInfo.InvariantCulture, out rgb);
            }
            return long.TryParse(texto, out rgb);
        }

        private static long[] Numbers(string part)
        {
            if (string.IsNullOrWhiteSpace(part)) return Array.Empty<long>();

            string[] pieces = part.Split(',');
            var fuera = new List<long>(pieces.Length);
            foreach (string piece in pieces)
            {
                if (long.TryParse(piece.Trim(), out long value)) fuera.Add(value);
            }
            return fuera.ToArray();
        }

        /// <summary>
        /// What is needed from the template's Data: the actions and the dialogue.
        ///
        /// The actions matter because the f1 the client sends in the iov is exactly the
        /// template's actions[0] —checked on the fifty-one shop NPCs of the
        /// capture, fifty-one out of fifty-one— so an NPC that does not declare the action does not
        /// even offer the option in the right-click menu.
        /// </summary>
        private static void ReadData(string json, Template template)
        {
            if (string.IsNullOrEmpty(json)) return;

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                template.Actions = Array_(root, "actions");
                if (root.TryGetProperty("gender", out var gender) && gender.ValueKind == JsonValueKind.Number)
                {
                    template.Gender = gender.GetInt32();
                }

                // dialogData is a list of blocks and of each one the messageId is what matters.
                if (root.TryGetProperty("dialogData", out var dialog)
                    && dialog.TryGetProperty("Array", out var blocks)
                    && blocks.ValueKind == JsonValueKind.Array)
                {
                    foreach (var block in blocks.EnumerateArray())
                    {
                        if (block.TryGetProperty("messageId", out var messageId)
                            && messageId.ValueKind == JsonValueKind.Number)
                        {
                            template.DialogMessageId = messageId.GetInt64();
                            break;
                        }
                    }
                }

                // dialogMessages, the same [messageId, textId] pairs: the banker's refusal is found by
                // its wording among them (Bankers).
                var (messages, messageTexts) = Pairs(root, "dialogMessages");
                template.Messages = messages;
                template.MessageTexts = messageTexts;

                // dialogReplies is a list of [replyId, textId] pairs. BOTH are
                // kept: the id is what one answers with, and the text key is the only thing saying
                // which reply it is. See Template.ReplyTexts.
                if (root.TryGetProperty("dialogReplies", out var replies)
                    && replies.TryGetProperty("Array", out var list)
                    && list.ValueKind == JsonValueKind.Array)
                {
                    var fuera = new List<long>();
                    var textos = new List<long>();
                    foreach (var reply in list.EnumerateArray())
                    {
                        if (!reply.TryGetProperty("values", out var values)) continue;
                        if (!values.TryGetProperty("Array", out var pair)) continue;
                        if (pair.ValueKind != JsonValueKind.Array) continue;

                        long id = 0, texto = 0;
                        int cual = 0;
                        foreach (var value in pair.EnumerateArray())
                        {
                            if (value.ValueKind == JsonValueKind.Number)
                            {
                                if (cual == 0) id = value.GetInt64();
                                else if (cual == 1) texto = value.GetInt64();
                            }

                            if (++cual >= 2) break;
                        }

                        if (id == 0) continue;
                        fuera.Add(id);
                        textos.Add(texto);
                    }

                    template.Replies = fuera.ToArray();
                    template.ReplyTexts = textos.ToArray();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NPCs] Could not read template {template.Id}: {ex.Message}");
            }
        }

        private static int[] Array_(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out var holder)) return Array.Empty<int>();
            if (!holder.TryGetProperty("Array", out var list)) return Array.Empty<int>();
            if (list.ValueKind != JsonValueKind.Array) return Array.Empty<int>();

            var fuera = new List<int>();
            foreach (var value in list.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number) fuera.Add(value.GetInt32());
            }
            return fuera.ToArray();
        }

        /// <summary>A list of [id, textId] pairs (dialogMessages, dialogReplies): the ids and their keys.</summary>
        private static (long[] Ids, long[] Texts) Pairs(JsonElement root, string name)
        {
            var ids = new List<long>();
            var texts = new List<long>();
            if (!root.TryGetProperty(name, out var holder) || !holder.TryGetProperty("Array", out var list)
                || list.ValueKind != JsonValueKind.Array)
                return (ids.ToArray(), texts.ToArray());

            foreach (var entry in list.EnumerateArray())
            {
                if (!entry.TryGetProperty("values", out var values) || !values.TryGetProperty("Array", out var pair)
                    || pair.ValueKind != JsonValueKind.Array)
                    continue;
                var numbers = pair.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetInt64()).ToList();
                if (numbers.Count == 0 || numbers[0] == 0) continue;
                ids.Add(numbers[0]);
                texts.Add(numbers.Count > 1 ? numbers[1] : 0);
            }
            return (ids.ToArray(), texts.ToArray());
        }
    }
}
