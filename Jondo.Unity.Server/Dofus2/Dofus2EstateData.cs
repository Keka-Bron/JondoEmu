using System.Collections;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>One map of a house: its chests, the cells and the invisible elements that lead out.</summary>
internal sealed record HouseMap(long Map, IReadOnlyList<int> Chests, IReadOnlyList<int> ExitCells, IReadOnlyList<int> Exits);

/// <summary>The inside of a house: the map one comes in by, the cell, and all its maps.</summary>
internal sealed record HouseRoom(long Entrance, int Cell, IReadOnlyList<HouseMap> Maps)
{
    public int Rooms => Maps.Count;
    public int Chests => Maps.Sum(m => m.Chests.Count);
    public HouseMap? On(long map) => Maps.FirstOrDefault(m => m.Map == map);
}

/// <summary>A house door in the street. Its element id, unique in the world, is the house's id.</summary>
internal sealed record HouseDoor(int Id, long Map, int Cell, int Model, int Price, HouseRoom Room);

/// <summary>A paddock: the map, its gate and how many mounts and objects it takes.</summary>
internal sealed record PaddockPlace(long Map, int Element, int Cell, int Places, int Price, bool Public);

internal enum BreedingKind { Trough, Manger, Lightning, Slapper, Patter, Dragobutt, Remover }

/// <summary>A breeding object and how strong and lasting it is, 1 to 8.</summary>
internal sealed record BreedingObject(int Gid, BreedingKind Kind, int Size);

/// <summary>A mount of Mounts.d2o, with the certificate it is carried in.</summary>
internal sealed record MountModel(int Id, string Name, string Look, int Certificate)
{
    /// <summary>The certificate it has while it is wild, 0 for a kind that never is.</summary>
    public int WildCertificate { get; init; }
}

/// <summary>
/// The places and models of the estates: content/dofus2/houses.json and paddocks.json, and the 2.07 client's
/// Houses.d2o and Mounts.d2o.
/// </summary>
internal static class Dofus2EstateData
{
    private const string Tag = "estates";
    public const int CertificateType = 97;

    public static IReadOnlyDictionary<int, HouseDoor> Doors { get; private set; } = new Dictionary<int, HouseDoor>();
    public static IReadOnlyDictionary<long, PaddockPlace> Paddocks { get; private set; } = new Dictionary<long, PaddockPlace>();
    public static IReadOnlyDictionary<int, BreedingObject> Objects { get; private set; } = new Dictionary<int, BreedingObject>();
    public static IReadOnlyDictionary<int, MountModel> Mounts { get; private set; } = new Dictionary<int, MountModel>();

    /// <summary>The skills a house can offer its visitors.</summary>
    public static IReadOnlySet<int> HouseSkills { get; private set; } = new HashSet<int>();

    private static ILookup<long, HouseDoor> _doorsByMap = Array.Empty<HouseDoor>().ToLookup(d => d.Map);
    private static Dictionary<long, HouseRoom> _roomByMap = [];
    private static Dictionary<int, int> _mountOfCertificate = [];

    public static IEnumerable<HouseDoor> DoorsOn(long map) => _doorsByMap[map];

    /// <summary>The house inside a map belongs to, null for any other map.</summary>
    public static HouseRoom? RoomOn(long map) => _roomByMap.GetValueOrDefault(map);

    /// <summary>The mount a certificate item is for, 0 for any other item.</summary>
    public static int MountOfCertificate(int gid) => _mountOfCertificate.GetValueOrDefault(gid);

    public static void Open(string clientFolder)
    {
        try
        {
            LoadHouses();
            LoadPaddocks();
            LoadMounts(clientFolder);
            HouseSkills = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Skills.d2o")).ReadAll()
                .Where(s => s.GetValueOrDefault("availableInHouse") is true).Select(s => Convert.ToInt32(s["id"])).ToHashSet();
            Dofus2Log.Info(Tag, $"{Doors.Count} houses, {Paddocks.Count} paddocks, {Mounts.Count} mounts");
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the houses and paddocks could not be read: {ex.Message}");
        }
    }

    private static List<int> Ints(JsonElement parent, string name) =>
        parent.GetProperty(name).EnumerateArray().Select(v => v.GetInt32()).ToList();

    private static void LoadHouses()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/houses.json"))).RootElement;
        var rooms = root.GetProperty("rooms").EnumerateArray().Select(r => new HouseRoom(
            r.GetProperty("entrance").GetInt64(), r.GetProperty("cell").GetInt32(),
            r.GetProperty("maps").EnumerateArray().Select(m =>
                new HouseMap(m.GetProperty("map").GetInt64(), Ints(m, "chests"), Ints(m, "exitCells"), Ints(m, "exits"))).ToList()))
            .ToDictionary(r => r.Entrance);
        var doors = root.GetProperty("doors").EnumerateArray().Select(d => new HouseDoor(
            d.GetProperty("element").GetInt32(), d.GetProperty("map").GetInt64(), d.GetProperty("cell").GetInt32(),
            d.GetProperty("model").GetInt32(), d.GetProperty("price").GetInt32(), rooms[d.GetProperty("room").GetInt64()]))
            .Where(d => Dofus2Maps.Exists(d.Map)).ToList();
        Doors = doors.ToDictionary(d => d.Id);
        _doorsByMap = doors.ToLookup(d => d.Map);
        _roomByMap = rooms.Values.SelectMany(r => r.Maps, (r, m) => (m.Map, Room: r)).ToDictionary(p => p.Map, p => p.Room);
    }

    private static void LoadPaddocks()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/paddocks.json"))).RootElement;
        Paddocks = root.GetProperty("paddocks").EnumerateArray().Select(p => new PaddockPlace(
            p.GetProperty("map").GetInt64(), p.GetProperty("element").GetInt32(), p.GetProperty("cell").GetInt32(),
            p.GetProperty("places").GetInt32(), p.GetProperty("price").GetInt32(),
            p.TryGetProperty("public", out var open) && open.GetBoolean())).ToDictionary(p => p.Map);
        Objects = root.GetProperty("objects").EnumerateArray().Select(o => new BreedingObject(
            o.GetProperty("item").GetInt32(), Enum.Parse<BreedingKind>(o.GetProperty("kind").GetString()!, ignoreCase: true),
            o.GetProperty("size").GetInt32())).ToDictionary(o => o.Gid);
    }

    /// <summary>The mounts; a mount's certificate is the item of type 97 with its very name.</summary>
    private static void LoadMounts(string clientFolder)
    {
        var common = Path.Combine(clientFolder, "data", "common");
        var texts = D2iFile.Open(Path.Combine(clientFolder, "data", "i18n", "i18n_fr.d2i"));
        var certificates = new Dictionary<string, int>();
        foreach (var item in D2oFile.Open(Path.Combine(common, "Items.d2o")).ReadAll())
            if (Convert.ToInt32(item["typeId"]) == CertificateType && texts.GetText(Convert.ToInt32(item["nameId"])) is { } name)
                certificates.TryAdd(name, Convert.ToInt32(item["id"]));
        var mounts = new Dictionary<int, MountModel>();
        foreach (var row in D2oFile.Open(Path.Combine(common, "Mounts.d2o")).ReadAll())
        {
            int id = Convert.ToInt32(row["id"]);
            string name = texts.GetText(Convert.ToInt32(row["nameId"])) ?? "";
            mounts[id] = new MountModel(id, name, row["look"] as string ?? "", certificates.GetValueOrDefault(name))
                { WildCertificate = certificates.GetValueOrDefault(name + " Sauvage") };
        }
        Mounts = mounts;
        _mountOfCertificate = mounts.Values.Where(m => m.Certificate > 0).ToDictionary(m => m.Certificate, m => m.Id);
    }

    /// <summary>The cells of a paddock a mount or an object can stand on.</summary>
    public static IReadOnlyList<int> FarmCells(long map) => FarmCache.GetOrAdd(map, static id =>
    {
        if (Dofus2Maps.Map(id) is not { } file) return [];
        return Enumerable.Range(0, 560).Where(c => file.Cells[c].FarmCell && Dofus2Maps.IsWalkable(id, c)).ToList();
    });

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, IReadOnlyList<int>> FarmCache = new();
}

/// <summary>The estates' tables in dofus2.db.</summary>
internal static class Dofus2EstateDb
{
    public static readonly object Gate = Dofus2Ledger.Gate;

    private const string Tables = """
        CREATE TABLE IF NOT EXISTS Dofus2Houses (HouseId INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL,
            CharacterId INTEGER NOT NULL, Owner TEXT NOT NULL, Price INTEGER NOT NULL DEFAULT 0, Code TEXT NOT NULL DEFAULT '',
            GuildId INTEGER NOT NULL DEFAULT 0, GuildRights INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS Dofus2HouseChests (Id INTEGER PRIMARY KEY AUTOINCREMENT, HouseId INTEGER NOT NULL,
            Element INTEGER NOT NULL, Code TEXT NOT NULL DEFAULT '', Kamas INTEGER NOT NULL DEFAULT 0, UNIQUE (HouseId, Element));
        CREATE TABLE IF NOT EXISTS Dofus2HouseVisits (CharacterId INTEGER PRIMARY KEY, HouseId INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS Dofus2Paddocks (MapId INTEGER PRIMARY KEY, GuildId INTEGER NOT NULL, Price INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS Dofus2PaddockObjects (MapId INTEGER NOT NULL, Cell INTEGER NOT NULL, Gid INTEGER NOT NULL,
            Durability INTEGER NOT NULL, DurabilityMax INTEGER NOT NULL, PRIMARY KEY (MapId, Cell));
        CREATE TABLE IF NOT EXISTS Dofus2Mounts (Id INTEGER PRIMARY KEY AUTOINCREMENT, Model INTEGER NOT NULL,
            OwnerId INTEGER NOT NULL, Place INTEGER NOT NULL, Map INTEGER NOT NULL DEFAULT 0, Data TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS Dofus2MountsByOwner ON Dofus2Mounts (OwnerId);
        CREATE TABLE IF NOT EXISTS Dofus2Riders (CharacterId INTEGER PRIMARY KEY, Riding INTEGER NOT NULL DEFAULT 0,
            XpRatio INTEGER NOT NULL DEFAULT 0);
        """;

    private static Microsoft.Data.Sqlite.SqliteConnection Connect() => Dofus2Ledger.Open(Tables);

    private static Microsoft.Data.Sqlite.SqliteCommand Command(Microsoft.Data.Sqlite.SqliteConnection connection, string sql, object[] values)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (i + 1), values[i]);
        return command;
    }

    /// <summary>Runs a statement whose parameters are $1, $2...; answers the last row id.</summary>
    public static long Run(string sql, params object[] values)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var command = Command(connection, sql, values);
            command.ExecuteNonQuery();
            using var last = connection.CreateCommand();
            last.CommandText = "SELECT last_insert_rowid();";
            return (long)last.ExecuteScalar()!;
        }
    }

    public static List<T> Read<T>(string sql, Func<Microsoft.Data.Sqlite.SqliteDataReader, T> row, params object[] values)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var command = Command(connection, sql, values);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(row(reader));
            return rows;
        }
    }
}
