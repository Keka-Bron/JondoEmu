using System.Collections;
using System.Collections.Concurrent;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 world's interactive elements: the elements a map file marks as interactive, typed by their drawing
/// (the same drawings and interactive types the later client uses), with the skills Skills.d2o gives each type.
/// Zaaps and zaapis are the elements content/dofus2/teleporters.json names (their drawings changed later): zaaps
/// list every zaap in the world and save the respawn point, zaapis list those of the same area. Doors and stairs
/// take the character where the later world's teleports say, when the map and element are still the same.
/// </summary>
internal static class Dofus2Interactives
{
    private const string Tag = "interactives";

    public const int ZaapType = 16;
    public const int ZaapiType = 106;
    private const int ZaapUseSkill = 114;
    private const int ZaapSaveSkill = 44;
    private const int ZaapiUseSkill = 157;
    private const int BaseJob = 1;
    private const int ZaapiCost = 20;
    private const int ZaapCostPerStep = 10;
    private const int ZaapMinimumCost = 10;
    private const uint TeleporterDialog = 10;

    internal sealed record Element(int Id, int Cell, int Type, IReadOnlyList<(int Skill, bool Enabled)> Skills, bool Animated = false)
    {
        /// <summary>The item anybody picks up here in an event, or 0.</summary>
        internal int Finds { get; init; }
    }
    /// <summary>A way through an element; its criterion is one of our own rows', the later world's name what 2.07 lacks.</summary>
    private sealed record Warp(int Skill, long ToMap, int ToCell, string Criterion = "");

    private static string _clientFolder = "";
    private static ElementsFile? _elements;
    private static Dictionary<string, int> _typeOfDrawing = [];
    private static Dictionary<int, List<(int Skill, int Job)>> _skillsOfType = [];
    private static Dictionary<long, (int X, int Y)> _positions = [];

    /// <summary>A map's place on the world map (MapPositions.d2o), (0, 0) when the client has none.</summary>
    public static (int X, int Y) PositionOf(long mapId) => _positions.GetValueOrDefault(mapId);

    private static Dictionary<int, (long Map, int Cell)> _statues = [];

    /// <summary>The map and cell of a class's statue in Astrub, where the balloon from Incarnam lands.</summary>
    public static (long Map, int Cell)? StatueOf(int breed) => _statues.TryGetValue(breed, out var statue) ? statue : null;

    private static HashSet<long> _outdoor = [];

    /// <summary>Whether a map is out of doors (MapPositions.d2o): not a house, a shop, a cave or a dungeon room.</summary>
    public static bool IsOutdoor(long mapId) => _outdoor.Contains(mapId);

    /// <summary>Whether a zaap or another teleporter stands on the map.</summary>
    public static bool HasTeleporter(long mapId) => _teleporters.Keys.Any(k => k.Map == mapId);
    private static Dictionary<int, int> _areaOfSubArea = [];
    private static Dictionary<(long Map, int Element), Warp> _warps = [];
    private static Dictionary<(long Map, int Cell), (long Map, int Cell)> _floorWarps = [];
    private static readonly ConcurrentDictionary<long, IReadOnlyList<Element>> ByMap = new();
    private static Dictionary<(long Map, int Element), int> _teleporters = [];
    private static List<(long Map, int Cell)> _zaaps = [];
    private static List<(long Map, int Cell)> _zaapis = [];
    private static readonly ConcurrentDictionary<long, long> SavePoints = new();

    public static void Open(string clientFolder)
    {
        _clientFolder = clientFolder;
        var common = Path.Combine(clientFolder, "data", "common");
        _elements = ElementsFile.Open(Path.Combine(clientFolder, "content", "maps", "elements.ele"));

        // The drawing of each interactive type, measured on the later client: the same art, the same type ids.
        var types = new Dictionary<string, int>();
        foreach (var entry in JsonDocument.Parse(File.ReadAllText(Paths.InteractiveTypesJson)).RootElement.EnumerateObject())
            if (entry.Value.TryGetProperty("tipo", out var tipo) && tipo.TryGetInt64(out long type) && type is > 0 and < int.MaxValue)
                types[entry.Name] = (int)type;
        _typeOfDrawing = types;
        Dofus2InteractiveTypes.Open();

        var skills = new Dictionary<int, List<(int, int)>>();
        foreach (var skill in D2oFile.Open(Path.Combine(common, "Skills.d2o")).ReadAll())
        {
            int type = Convert.ToInt32(skill["interactiveId"]);
            if (type <= 0) continue;
            if (!skills.TryGetValue(type, out var list)) skills[type] = list = [];
            list.Add((Convert.ToInt32(skill["id"]), Convert.ToInt32(skill["parentJobId"])));
        }
        _skillsOfType = skills;

        var positions = D2oFile.Open(Path.Combine(common, "MapPositions.d2o")).ReadAll();
        _positions = positions.ToDictionary(p => Convert.ToInt64(p["id"]), p => (Convert.ToInt32(p["posX"]), Convert.ToInt32(p["posY"])));
        _outdoor = positions.Where(p => p.GetValueOrDefault("outdoor") is true).Select(p => Convert.ToInt64(p["id"])).ToHashSet();
        _areaOfSubArea = D2oFile.Open(Path.Combine(common, "SubAreas.d2o")).ReadAll()
            .ToDictionary(s => Convert.ToInt32(s["id"]), s => Convert.ToInt32(s["areaId"]));

        LoadWarps();
        LoadTeleporters();
        LoadSavePoints();
    }

    // ----- the elements of a map ------------------------------------------------------------------------------

    public static IReadOnlyList<Element> On(long mapId) => ByMap.GetOrAdd(mapId, ReadMap);

    private static IReadOnlyList<Element> ReadMap(long mapId)
    {
        var map = Dofus2Maps.Map(mapId);
        if (map is null || _elements is null) return [];
        var found = new Dictionary<int, Element>();
        foreach (var layer in map.Layers)
            foreach (var cell in layer.Cells)
                foreach (var graphic in cell.Elements.OfType<GraphicalElement>())
                {
                    int id = (int)graphic.Identifier;
                    if (id <= 0 || found.ContainsKey(id)) continue;
                    var data = _elements.Get((int)graphic.ElementId);
                    string drawing = Drawing(data);
                    int type = _teleporters.TryGetValue((mapId, id), out int teleporter)
                        ? teleporter
                        : Dofus2InteractiveTypes.Of(mapId, id, drawing) ?? _typeOfDrawing.GetValueOrDefault(drawing, -1);
                    if (type is ZaapType or ZaapiType && teleporter == 0) type = -1; // Not one of the known ones.
                    var skills = new List<(int Skill, bool Enabled)>();
                    var find = Dofus2InteractiveTypes.FindOf((int)graphic.ElementId);
                    if (find is not null)
                    {
                        type = Dofus2JobData.EventElement;
                        skills.Add((find.Skill, true));
                    }
                    foreach (var (skill, job) in _skillsOfType.GetValueOrDefault(type, []))
                        if (find is null && Dofus2InteractiveTypes.Does(id, skill) && skill != Dofus2Souls.RiseSkill && !Dofus2InteractiveTypes.IsFind(skill)) skills.Add((skill, job == BaseJob)); // Skills.d2o files it under obsidian.
                    if (drawing == Dofus2Souls.PhoenixDrawing) skills.Add((Dofus2Souls.RiseSkill, true));
                    if (_warps.TryGetValue((mapId, id), out var warp) && skills.All(s => s.Skill != warp.Skill))
                        skills.Add((warp.Skill, true));
                    if (type < 0 && skills.Count == 0) continue;
                    found[id] = new Element(id, cell.CellId, type, skills, data is EntityElementData) { Finds = find?.Item ?? 0 };
                }
        return found.Values.OrderBy(e => e.Id).ToList();
    }

    /// <summary>The key a drawing has in the interactive type table: a sprite's picture, an animation's bones.</summary>
    private static string Drawing(ElementData? data) => data switch
    {
        EntityElementData entity => new string(entity.EntityLook.TrimStart('{').TakeWhile(char.IsDigit).ToArray()),
        NormalElementData sprite => sprite.GfxId.ToString(),
        _ => "",
    };

    internal static uint SkillUid(int element, int index) => (uint)(element * 8 + index + 1);

    public static List<InteractiveElement> InteractivesOf(long mapId) => On(mapId).Select(e => new InteractiveElement
    {
        ElementId = (uint)e.Id,
        ElementTypeId = e.Type,
        EnabledSkills = e.Skills.Select((s, i) => (s, i)).Where(x => x.s.Enabled)
            .Select(x => new InteractiveElementSkill { SkillId = (uint)x.s.Skill, SkillInstanceUid = SkillUid(e.Id, x.i) }).ToList(),
        DisabledSkills = e.Skills.Select((s, i) => (s, i)).Where(x => !x.s.Enabled)
            .Select(x => new InteractiveElementSkill { SkillId = (uint)x.s.Skill, SkillInstanceUid = SkillUid(e.Id, x.i) }).ToList(),
    }).ToList();

    /// <summary>
    /// The resting state of the elements drawn with bones (gallery lights, trapdoors): the client gives those no
    /// animation of its own (MapRenderer.useDefautState is only on in the map editor), so without a state they are
    /// zero pixels wide, neither seen nor clicked. A resource's state is told by its job.
    /// </summary>
    public static List<StatedElement> StatesOf(long mapId) => On(mapId)
        .Where(e => e.Animated && !e.Skills.Any(s => Dofus2JobData.Skills.TryGetValue(s.Skill, out var skill) && skill.IsGathering))
        .Select(e => new StatedElement { ElementId = (uint)e.Id, ElementCellId = (uint)e.Cell, ElementState = 0 }).ToList();

    // ----- using them -----------------------------------------------------------------------------------------

    public static async Task UseAsync(Dofus2Player player, int elementId, uint skillUid)
    {
        var element = On(player.MapId).FirstOrDefault(e => e.Id == elementId);
        int index = (int)skillUid - elementId * 8 - 1;
        if (element is null || index < 0 || index >= element.Skills.Count || !element.Skills[index].Enabled)
            return; // The 2.07 protocol has no use error: the client simply stays where it is.
        int skill = element.Skills[index].Skill;
        await player.Connection.SendAsync(new InteractiveUsedMessage
        {
            EntityId = (uint)player.ActorId, ElemId = (uint)elementId, SkillId = (uint)skill, Duration = 0,
        });

        if (_warps.TryGetValue((player.MapId, elementId), out var warp) && warp.Skill == skill)
        {
            if (warp.Criterion.Length > 0 && !QuestCriterion.Judge(warp.Criterion, Dofus2ItemCriteria.FactsOf(player)).Met)
            {
                await player.Connection.SendAsync(Dofus2Belongings.Line(1, 1));
                return;
            }
            Dofus2World.HangUp(player);
            Dofus2Log.Info(Tag, $"character {player.Character.Id} takes {elementId} on {player.MapId} to {warp.ToMap}");
            await Dofus2World.TeleportAsync(player, warp.ToMap, warp.ToCell);
            return;
        }
        switch (skill)
        {
            case ZaapUseSkill:
                player.Dialog = TeleporterDialog;
                await player.Connection.SendAsync(new ZaapListMessage
                {
                    TeleporterType = 0, SpawnMapId = (uint)SavePointOf(player),
                    MapIds = Destinations(_zaaps, player.MapId).Select(d => (uint)d.Map).ToList(),
                    SubAreaIds = Destinations(_zaaps, player.MapId).Select(d => (uint)Dofus2Maps.SubAreaOf(d.Map)).ToList(),
                    Costs = Destinations(_zaaps, player.MapId).Select(d => (uint)ZaapCost(player.MapId, d.Map)).ToList(),
                });
                break;
            case ZaapSaveSkill:
                SavePoints[player.Character.Id] = player.MapId;
                StoreSavePoint(player.Character.Id, player.MapId);
                await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 6, Parameters = [] });
                break;
            case ZaapiUseSkill:
                player.Dialog = TeleporterDialog;
                var zaapis = Destinations(_zaapis, player.MapId).Where(d => AreaOf(d.Map) == AreaOf(player.MapId)).ToList();
                await player.Connection.SendAsync(new TeleportDestinationsListMessage
                {
                    TeleporterType = 1,
                    MapIds = zaapis.Select(d => (uint)d.Map).ToList(),
                    SubAreaIds = zaapis.Select(d => (uint)Dofus2Maps.SubAreaOf(d.Map)).ToList(),
                    Costs = zaapis.Select(_ => (uint)ZaapiCost).ToList(),
                });
                break;
        }
        await player.Connection.SendAsync(new InteractiveUseEndedMessage { ElemId = (uint)elementId, SkillId = (uint)skill });
    }

    /// <summary>A destination chosen in the zaap or zaapi window: pays and goes beside that teleporter.</summary>
    public static async Task TeleportAsync(Dofus2Player player, int teleporterType, long mapId)
    {
        var list = teleporterType == 0 ? _zaaps : _zaapis;
        var target = list.FirstOrDefault(d => d.Map == mapId);
        if (target.Map == 0 || player.Dialog != TeleporterDialog) return;
        // The window is the one of a teleporter of this map, and of its kind.
        if (list.All(d => d.Map != player.MapId)) return;
        if (teleporterType == 1 && AreaOf(mapId) != AreaOf(player.MapId)) return;
        long cost = teleporterType == 0 ? ZaapCost(player.MapId, mapId) : ZaapiCost;
        KamasUpdateMessage purse;
        lock (Dofus2Ledger.Gate)
        {
            if (player.Progress.Kamas < cost) return;
            purse = Dofus2Commerce.Pay(player, -cost);
        }
        player.Dialog = 0;
        await player.Connection.SendAsync(new LeaveDialogMessage { DialogType = TeleporterDialog });
        await player.Connection.SendAsync(purse);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} travels to {mapId} for {cost} kamas");
        await Dofus2World.TeleportAsync(player, mapId, Beside(mapId, target.Cell));
    }

    /// <summary>A cell trigger (a hole, a staircase drawn on the floor) under a character that stopped there.</summary>
    public static (long Map, int Cell)? FloorWarp(long mapId, int cellId) =>
        _floorWarps.TryGetValue((mapId, cellId), out var to) ? to : null;

    /// <summary>The doors and stairs of a map, and where each leads.</summary>
    internal static ILookup<long, (int Element, int Skill, long ToMap, int ToCell)> Doors() =>
        _warps.ToLookup(w => w.Key.Map, w => (w.Key.Element, w.Value.Skill, w.Value.ToMap, w.Value.ToCell));

    /// <summary>The cells of a map that lead elsewhere when one stops on them.</summary>
    internal static ILookup<long, (int Cell, long ToMap, int ToCell)> FloorWarps() =>
        _floorWarps.ToLookup(w => w.Key.Map, w => (w.Key.Cell, w.Value.Map, w.Value.Cell));

    internal static IReadOnlyList<(long Map, int Cell)> Zaaps => _zaaps;
    internal static IReadOnlyList<(long Map, int Cell)> Zaapis => _zaapis;

    private static IEnumerable<(long Map, int Cell)> Destinations(List<(long Map, int Cell)> list, long from) =>
        list.Where(d => d.Map != from);

    internal static int AreaOf(long mapId) => _areaOfSubArea.GetValueOrDefault(Dofus2Maps.SubAreaOf(mapId), -1);

    /// <summary>What flying between two prisms costs: a zaap's price.</summary>
    internal static long TravelCost(long from, long to) => ZaapCost(from, to);

    private static long ZaapCost(long from, long to)
    {
        if (!_positions.TryGetValue(from, out var a) || !_positions.TryGetValue(to, out var b) || from == to) return 0;
        long dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Max((long)Math.Floor(Math.Sqrt(dx * dx + dy * dy)) * ZaapCostPerStep, ZaapMinimumCost);
    }

    /// <summary>The walkable cell nearest a teleporter, where the traveller arrives.</summary>
    internal static int Beside(long mapId, int cell)
    {
        var free = Enumerable.Range(0, 560).Where(c => c != cell && Dofus2Maps.IsWalkable(mapId, c)).ToList();
        return free.Count == 0 ? cell : free.OrderBy(c => Dofus2Maps.Distance(c, cell)).ThenBy(c => c).First();
    }

    /// <summary>The zaaps and zaapis of content/dofus2/teleporters.json, with the cell each element stands on.</summary>
    private static void LoadTeleporters()
    {
        var teleporters = new Dictionary<(long, int), int>();
        var zaaps = new List<(long, int)>();
        var zaapis = new List<(long, int)>();
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json"))).RootElement;
            foreach (var (kind, type, list) in new[] { ("zaaps", ZaapType, zaaps), ("zaapis", ZaapiType, zaapis) })
                foreach (var entry in root.GetProperty(kind).EnumerateArray())
                {
                    long map = entry.GetProperty("map").GetInt64();
                    int element = entry.GetProperty("element").GetInt32();
                    int cell = CellOf(map, element);
                    if (cell < 0) continue;
                    teleporters[(map, element)] = type;
                    list.Add((map, cell));
                }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the zaaps could not be read: {ex.Message}");
        }
        _teleporters = teleporters;
        _zaaps = zaaps;
        _zaapis = zaapis;
        Dofus2Log.Info(Tag, $"{zaaps.Count} zaaps and {zaapis.Count} zaapis");
    }

    // ----- doors, stairs and cell triggers --------------------------------------------------------------------

    /// <summary>
    /// The later world's element teleports (measured from its world graph) and the authored passages, kept where
    /// the 2.07 map has the same element on the same cell and the destination exists.
    /// </summary>
    private static void LoadWarps()
    {
        var warps = new Dictionary<(long, int), Warp>();
        void Add(long map, int element, int cell, int skill, long toMap, int toCell, string criterion = "")
        {
            if (skill <= 0 || !Dofus2Maps.Exists(toMap) || !SameElement(map, element, cell)) return;
            warps.TryAdd((map, element), new Warp(skill, toMap, Math.Clamp(toCell, 0, 559), criterion));
        }
        var floor = new Dictionary<(long, int), (long, int)>();
        void AddFloor(JsonElement p)
        {
            long map = p.GetProperty("map").GetInt64(), toMap = p.GetProperty("toMap").GetInt64();
            int cell = p.GetProperty("cell").GetInt32(), toCell = p.GetProperty("toCell").GetInt32();
            if (Dofus2Maps.Exists(map) && Dofus2Maps.Exists(toMap) && Dofus2Maps.IsWalkable(map, cell))
                floor.TryAdd((map, cell), (toMap, Math.Clamp(toCell, 0, 559)));
        }
        var statues = new Dictionary<int, (long, int)>();
        try
        {
            // The 2.07 world's own passages come first: the later world's doors only fill in where it has none.
            // A warp with a breed is that class's statue in Astrub.
            var own = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json"))).RootElement;
            if (own.TryGetProperty("warps", out var list))
                foreach (var w in list.EnumerateArray())
                {
                    long map = w.GetProperty("map").GetInt64();
                    int element = w.GetProperty("element").GetInt32();
                    Add(map, element, CellOf(map, element), w.GetProperty("skill").GetInt32(),
                        w.GetProperty("toMap").GetInt64(), w.GetProperty("toCell").GetInt32(),
                        w.TryGetProperty("criterion", out var criterion) ? criterion.GetString() ?? "" : "");
                    if (w.TryGetProperty("breed", out var breed)) statues[breed.GetInt32()] = (map, CellOf(map, element));
                }
            if (own.TryGetProperty("floor", out var ownFloor))
                foreach (var p in ownFloor.EnumerateArray()) AddFloor(p);
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the 2.07 passages could not be read: {ex.Message}");
        }
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString + ";Mode=ReadOnly");
            connection.Open();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT SourceMapId, ElementId, SourceCellId, SkillId, DestinationMapId, DestinationCellId " +
                                 "FROM InteractiveTeleports WHERE Enabled = 1 AND SourceVersion LIKE 'WorldGraph%';";
            using var reader = select.ExecuteReader();
            while (reader.Read())
                Add(reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt64(4), reader.GetInt32(5));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the element teleports could not be read: {ex.Message}");
        }

        try
        {
            var authored = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/teleports.json"))).RootElement;
            // A "remove" row only takes a door away from the later world: it has no destination to read.
            foreach (var p in authored.GetProperty("passages").EnumerateArray().Where(p => !p.TryGetProperty("remove", out _)))
                Add(p.GetProperty("map").GetInt64(), p.GetProperty("element").GetInt32(), p.GetProperty("cell").GetInt32(),
                    p.GetProperty("skill").GetInt32(), p.GetProperty("toMap").GetInt64(), p.GetProperty("toCell").GetInt32());
            var passages = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("interactives/floor_passages.json"))).RootElement;
            foreach (var p in passages.GetProperty("passages").EnumerateArray().Where(p => !p.TryGetProperty("remove", out _))) AddFloor(p);
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the authored passages could not be read: {ex.Message}");
        }
        _warps = warps;
        _statues = statues;
        _floorWarps = floor;
        Dofus2Log.Info(Tag, $"{warps.Count} doors and stairs, {floor.Count} floor passages");
    }

    private static bool SameElement(long mapId, int elementId, int cellId) => CellOf(mapId, elementId) == cellId;

    /// <summary>The cell an interactive element stands on in the 2.07 map file, -1 when the map has no such element.</summary>
    internal static int CellOf(long mapId, int elementId)
    {
        var map = Dofus2Maps.Map(mapId);
        if (map is null) return -1;
        foreach (var layer in map.Layers)
            foreach (var cell in layer.Cells)
                if (cell.Elements.OfType<GraphicalElement>().Any(g => g.Identifier == (uint)elementId))
                    return cell.CellId;
        return -1;
    }

    // ----- the respawn point ----------------------------------------------------------------------------------

    public static long SavePointOf(Dofus2Player player) =>
        SavePoints.TryGetValue(player.Character.Id, out var map) ? map : Dofus2Maps.Start.MapId;

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2SavePoints (CharacterId INTEGER PRIMARY KEY, MapId INTEGER NOT NULL);";
        create.ExecuteNonQuery();
        return connection;
    }

    private static void LoadSavePoints()
    {
        try
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT CharacterId, MapId FROM Dofus2SavePoints;";
            using var reader = select.ExecuteReader();
            while (reader.Read()) SavePoints[reader.GetInt64(0)] = reader.GetInt64(1);
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the save points could not be read: {ex.Message}");
        }
    }

    private static void StoreSavePoint(long characterId, long mapId)
    {
        using var connection = Connect();
        using var upsert = connection.CreateCommand();
        upsert.CommandText = "INSERT INTO Dofus2SavePoints (CharacterId, MapId) VALUES ($c, $m) " +
                             "ON CONFLICT(CharacterId) DO UPDATE SET MapId = $m;";
        upsert.Parameters.AddWithValue("$c", characterId);
        upsert.Parameters.AddWithValue("$m", mapId);
        upsert.ExecuteNonQuery();
    }
}
