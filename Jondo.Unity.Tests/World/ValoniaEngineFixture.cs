
using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

// These catalogues are synthetic test inputs for engine opt-ins. They are never installed
// into the production content tree and do not claim that quest2478 was played.
[CollectionDefinition("ValoniaEngineOptIns", DisableParallelization = true)]
public sealed class ValoniaEngineOptInsCollection { }

internal sealed class ValoniaEngineFixture : IDisposable
{
    private readonly Stack<Action> _restore = new();
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private static FieldInfo Field(Type type, string name)
        => type.GetField(name, Static) ?? throw new InvalidOperationException(name);

    private void Swap(FieldInfo field, object? value)
    {
        object? original = field.GetValue(null);
        _restore.Push(() => field.SetValue(null, original));
        field.SetValue(null, value);
    }

    private static T ReadTemporary<T>(string text, Func<string, T> read)
    {
        string file = Path.Combine(Path.GetTempPath(), "jondo-engine-fixture-" + Guid.NewGuid().ToString("N") + ".json");
        try { File.WriteAllText(file, text); return read(file); }
        finally { File.Delete(file); }
    }

    internal ValoniaEngineFixture(string? catalogue = null)
    {
        try
        {
            using var json = JsonDocument.Parse(catalogue ?? Catalogue);
            var root = json.RootElement;
            var bindings = ReadTemporary("{\"bindings\":" + root.GetProperty("bindings").GetRawText() + "}",
                file => QuestBindingContent.Load(file));
            var property = typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings))!;
            object oldBindings = property.GetValue(null)!;
            _restore.Push(() => property.SetValue(null, oldBindings));
            property.SetValue(null, bindings);

            NpcDialogues.Load();
            var dialogues = ReadTemporary("{\"dialogues\":" + root.GetProperty("dialogues").GetRawText() + "}",
                file => NpcDialogueContent.Load(file));
            Swap(Field(typeof(NpcDialogues), "_dialogues"), dialogues);
            Swap(Field(typeof(NpcDialogues), "_loaded"), true);

            // Replace the published NPC table with a copy. Existing maps/templates remain intact.
            var published = Field(typeof(Npcs), "_published");
            object oldTables = published.GetValue(null)!;
            Type tablesType = oldTables.GetType();
            object tables = Activator.CreateInstance(tablesType, nonPublic:true)!;
            var mapsField = tablesType.GetField("ByMap")!;
            var templatesField = tablesType.GetField("Templates")!;
            var oldMaps = (Dictionary<long, List<Npcs.Spawn>>)mapsField.GetValue(oldTables)!;
            var maps = (Dictionary<long, List<Npcs.Spawn>>)mapsField.GetValue(tables)!;
            foreach (var row in oldMaps) maps.Add(row.Key, row.Value);
            var templates = (Dictionary<int, Npcs.Template>)templatesField.GetValue(tables)!;
            foreach (var row in (Dictionary<int, Npcs.Template>)templatesField.GetValue(oldTables)!)
                templates.Add(row.Key, row.Value);
            foreach (var group in root.GetProperty("spawns").EnumerateArray().GroupBy(r => r.GetProperty("map").GetInt64()))
            {
                var wanted = group.Select(r => r.GetProperty("npc").GetInt32()).ToHashSet();
                var actors = oldMaps.TryGetValue(group.Key, out var existing)
                    ? existing.Where(s => !wanted.Contains(s.NpcId)).ToList() : new List<Npcs.Spawn>();
                long actor = -29_000;
                foreach (var row in group)
                {
                    while (actors.Any(s => s.ContextualId == actor)) actor--;
                    int id = row.GetProperty("npc").GetInt32();
                    // Boot only loads templates that are already placed by public content.
                    // Read missing fixture actors from the normal test database into this private copy.
                    if (!templates.ContainsKey(id))
                    {
                        using var db = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                        db.Open(); using var command = db.CreateCommand();
                        command.CommandText = "SELECT Look, Data FROM NpcTemplates WHERE Id=$id;";
                        command.Parameters.AddWithValue("$id", id);
                        using var reader = command.ExecuteReader();
                        Assert.True(reader.Read(), $"Native fixture template {id} is missing");
                        var template = new Npcs.Template { Id = id, Look = reader.IsDBNull(0) ? "" : reader.GetString(0) };
                        var read = typeof(Npcs).GetMethod("ReadData", Static)!;
                        read.Invoke(null, new object[] { reader.IsDBNull(1) ? "" : reader.GetString(1), template });
                        templates.Add(id, template);
                    }
                    Assert.True(templates.ContainsKey(id));
                    actors.Add(new Npcs.Spawn {
                        MapId = group.Key, NpcId = id, Cell = row.GetProperty("cell").GetInt32(),
                        Orientation = 3, ContextualId = actor--,
                        RawLook = templates[id].Look,
                        Criterion = row.GetProperty("criterion").GetString()!,
                    });
                }
                maps[group.Key] = actors;
            }
            Swap(published, tables);

            var byElementField = Field(typeof(TeleportManager), "_byElement");
            var byMapField = Field(typeof(TeleportManager), "_byMap");
            var byCellField = Field(typeof(TeleportManager), "_byCell");
            var byElement = new Dictionary<(long, int), InteractiveTeleport>(
                (IReadOnlyDictionary<(long, int), InteractiveTeleport>)byElementField.GetValue(null)!);
            var byMap = new Dictionary<long, IReadOnlyList<InteractiveTeleport>>(
                (IReadOnlyDictionary<long, IReadOnlyList<InteractiveTeleport>>)byMapField.GetValue(null)!);
            var byCell = new Dictionary<(long, int), InteractiveTeleport>(
                (IReadOnlyDictionary<(long, int), InteractiveTeleport>)byCellField.GetValue(null)!);
            foreach (var row in root.GetProperty("passages").EnumerateArray())
            {
                var route = new InteractiveTeleport {
                    SourceMapId = row.GetProperty("map").GetInt64(), ElementId = row.GetProperty("element").GetInt32(),
                    NpcId = row.GetProperty("npc").GetInt32(), SourceCellId = row.GetProperty("cell").GetInt32(),
                    DestinationMapId = row.GetProperty("toMap").GetInt64(), DestinationCellId = row.GetProperty("toCell").GetInt32(),
                    InteractiveType = 0, SkillId = 0,
                };
                byElement[(route.SourceMapId, route.ElementId)] = route;
                var routes = byMap.TryGetValue(route.SourceMapId, out var existing) ? existing.ToList() : new List<InteractiveTeleport>();
                routes.RemoveAll(r => r.ElementId == route.ElementId); routes.Add(route);
                byMap[route.SourceMapId] = routes;
                byCell[(route.SourceMapId, route.SourceCellId)] = route;
            }
            Swap(byElementField, byElement); Swap(byMapField, byMap); Swap(byCellField, byCell);
            InteractiveRegistry.Initialize();
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        while (_restore.TryPop(out var restore)) restore();
        InteractiveRegistry.Initialize();
    }

    private const string Catalogue = """
{"bindings":[{"quest":2478,"objective":18789,"kind":"click","elements":[{"map":224658185,"element":529448}],"requires":[{"item":27766,"count":1}],"spends":true,"onlyGives":true,"useMarks":-2478010,"showsNpc":6938,"stayOnMap":true,"map":224658185,"afterObjectives":[18788]}],"dialogues":[{"npc":6938,"map":224658185,"opening":52157,"openings":[{"quest":2478,"message":52157,"afterElement":-2478010,"objective":18788,"pending":18790}],"lines":[{"message":52157,"choices":[{"reply":69946,"quest":2478,"afterElement":-2478010,"afterObjective":18788,"beforeObjective":18789,"completes":18789,"params":[[30,18789]],"passage":-2478102},{"reply":69946,"quest":2478,"afterElement":-2478010,"afterObjective":18789,"beforeObjective":18790,"passage":-2478102}]}]},{"npc":6941,"map":224923656,"opening":51872,"openings":[{"quest":2478,"message":51877,"afterElement":-2478024,"objective":18789,"pending":18790},{"quest":2478,"message":51875,"afterElement":-2478023,"criterion":"Ue!-2478024","objective":18789,"pending":18790},{"quest":2478,"message":51873,"afterElement":-2478022,"criterion":"Ue!-2478023","objective":18789,"pending":18790},{"quest":2478,"message":51872,"criterion":"Ue!-2478021","objective":18789,"pending":18790},{"quest":2478,"message":52158,"objective":18790}],"lines":[{"message":51872,"choices":[{"reply":69643,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"beforeElement":-2478021,"marks":-2478021,"thenNpc":6939,"thenLine":51866}]},{"message":51873,"choices":[{"reply":69645,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"afterElement":-2478022,"beforeElement":-2478023,"next":51874}]},{"message":51874,"choices":[{"reply":69644,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"afterElement":-2478022,"beforeElement":-2478023,"marks":-2478023,"thenNpc":6939,"thenLine":51869}]},{"message":51875,"choices":[{"reply":69646,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"afterElement":-2478023,"beforeElement":-2478024,"next":51876}]},{"message":51876,"choices":[{"reply":69648,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"afterElement":-2478023,"beforeElement":-2478024,"marks":-2478024,"next":51877,"hidesNpcs":[6939,6940]}]},{"message":51877,"choices":[{"reply":69647,"quest":2478,"afterObjective":18789,"beforeObjective":18790,"afterElement":-2478024,"completes":18790,"params":[[30,18790]],"passage":-2478103}]},{"message":52158,"choices":[{"reply":69647,"quest":2478,"afterObjective":18790,"passage":-2478103}]}]}],"spawns":[{"npc":6938,"map":224658185,"cell":341,"orientation":3,"criterion":"Qa=2478&Qo>18788&Qo<18790&Ue=-2478010"},{"npc":6941,"map":224923656,"cell":220,"orientation":3,"criterion":"Qa=2478&Qo>18789"},{"npc":6939,"map":224923656,"cell":203,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":185,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":186,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":187,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":188,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":199,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":200,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":201,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"},{"npc":6940,"map":224923656,"cell":202,"orientation":3,"criterion":"Qa=2478&Qo>18789&Qo<18790&Ue!-2478024"}],"passages":[{"npc":6938,"map":224658185,"element":-2478102,"cell":341,"gfx":0,"type":0,"skill":0,"toMap":224923656,"toCell":343}]}
""";
}
