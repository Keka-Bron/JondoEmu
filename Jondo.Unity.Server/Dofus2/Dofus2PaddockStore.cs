using System.Collections.Concurrent;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Whose a paddock is and for how much it is on sale (0: it is not). A paddock is known by its map.</summary>
internal sealed class PaddockDeed
{
    public required long Map { get; init; }
    public long GuildId { get; set; }
    public int Price { get; set; }
}

/// <summary>A breeding object standing in a paddock.</summary>
internal sealed class PaddockObject
{
    public required long Map { get; init; }
    public required int Cell { get; set; }
    public required int Gid { get; init; }
    public int Durability { get; set; }
    public int DurabilityMax { get; init; }
    /// <summary>A public paddock's own: it never wears out nor is kept.</summary>
    public bool Permanent { get; init; }
}

internal static class Dofus2PaddockStore
{
    /// <summary>The weakest object of each kind, which the public paddocks have standing in them.</summary>
    public static readonly IReadOnlyList<int> PublicObjects = [7605, 7606, 7798, 7625, 7628, 7634];

    private static readonly Lazy<ConcurrentDictionary<long, PaddockDeed>> Deeds = new(() => new ConcurrentDictionary<long, PaddockDeed>(
        Dofus2EstateDb.Read("SELECT MapId, GuildId, Price FROM Dofus2Paddocks;",
                r => new PaddockDeed { Map = r.GetInt64(0), GuildId = r.GetInt64(1), Price = r.GetInt32(2) })
            .ToDictionary(d => d.Map)), LazyThreadSafetyMode.PublicationOnly);

    private static readonly ConcurrentDictionary<long, List<PaddockObject>> Objects = new();

    public static PaddockDeed? Of(long map) => Deeds.Value.GetValueOrDefault(map);

    public static List<PaddockDeed> OfGuild(long guild) => Deeds.Value.Values.Where(d => d.GuildId == guild).OrderBy(d => d.Map).ToList();

    private static void Put(long map, PaddockDeed? deed)
    {
        var before = Of(map);
        Dofus2Ledger.Undo(() => Put(map, before));
        if (deed is null) Deeds.Value.TryRemove(map, out _);
        else Deeds.Value[map] = deed;
    }

    public static void Save(PaddockDeed deed)
    {
        Dofus2EstateDb.Run("""
            INSERT INTO Dofus2Paddocks (MapId, GuildId, Price) VALUES ($1, $2, $3)
            ON CONFLICT (MapId) DO UPDATE SET GuildId = $2, Price = $3;
            """, deed.Map, deed.GuildId, deed.Price);
        Put(deed.Map, deed);
    }

    public static void Remove(long map)
    {
        Dofus2EstateDb.Run("DELETE FROM Dofus2Paddocks WHERE MapId = $1;", map);
        Put(map, null);
    }

    /// <summary>
    /// What stands in a paddock; lock the list to read it, and to change it do so inside a move of goods. The lock of the
    /// list is the inner one: nothing may be written with it taken from outside a move.
    /// </summary>
    public static List<PaddockObject> ObjectsOn(long map) => Objects.GetOrAdd(map, static id =>
        Dofus2EstateData.Paddocks.GetValueOrDefault(id) is { Public: true } ? Standing(id)
            : Dofus2EstateDb.Read("SELECT Cell, Gid, Durability, DurabilityMax FROM Dofus2PaddockObjects WHERE MapId = $1;",
                r => new PaddockObject { Map = id, Cell = r.GetInt32(0), Gid = r.GetInt32(1), Durability = r.GetInt32(2), DurabilityMax = r.GetInt32(3) }, id));

    /// <summary>The objects of a public paddock, spread evenly over its cells.</summary>
    private static List<PaddockObject> Standing(long map)
    {
        var cells = Dofus2EstateData.FarmCells(map);
        if (cells.Count < PublicObjects.Count * 3) return [];
        return PublicObjects.Select((gid, i) => new PaddockObject
        {
            Map = map, Cell = cells[(2 * i + 1) * cells.Count / (2 * PublicObjects.Count)], Gid = gid,
            Durability = 100, DurabilityMax = 100, Permanent = true,
        }).ToList();
    }

    /// <summary>What stands there is put back as it is now if the move under way fails. With the list locked.</summary>
    public static void Keep(List<PaddockObject> things)
    {
        var before = things.Select(t => (Thing: t, t.Cell)).ToList();
        Dofus2Ledger.Undo(() =>
        {
            lock (things)
            {
                things.Clear();
                foreach (var (thing, cell) in before)
                {
                    thing.Cell = cell;
                    things.Add(thing);
                }
            }
        });
    }

    public static void Save(PaddockObject thing)
    {
        if (thing.Permanent) return;
        Dofus2EstateDb.Run("INSERT OR REPLACE INTO Dofus2PaddockObjects (MapId, Cell, Gid, Durability, DurabilityMax) VALUES ($1, $2, $3, $4, $5);",
            thing.Map, thing.Cell, thing.Gid, thing.Durability, thing.DurabilityMax);
    }

    public static void RemoveObject(long map, int cell) =>
        Dofus2EstateDb.Run("DELETE FROM Dofus2PaddockObjects WHERE MapId = $1 AND Cell = $2;", map, cell);
}
