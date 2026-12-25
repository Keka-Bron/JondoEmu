using System.Collections.Concurrent;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the owner lets the guild do with a shared house: the client's HouseGuildManager bits.</summary>
[Flags]
internal enum HouseRights : uint
{
    None = 0, Shared = 1, EmblemForGuild = 2, EmblemForOthers = 4, GuildEnters = 8, OthersKeptOut = 16,
    GuildOpensChests = 32, ChestsClosedToOthers = 64, Teleport = 128, Respawn = 256,
}

/// <summary>A house somebody owns. A house with no deed is nobody's, for sale at its model's price.</summary>
internal sealed class HouseDeed
{
    public int HouseId { get; init; }
    public long AccountId { get; init; }
    public long CharacterId { get; init; }
    public string Owner { get; init; } = "";
    /// <summary>0 when it is not for sale.</summary>
    public int Price { get; set; }
    public string Code { get; set; } = "";
    public long GuildId { get; set; }
    public HouseRights Rights { get; set; }
}

/// <summary>A chest of a house; its items are kept under <see cref="Key"/> as if it were a character.</summary>
internal sealed class HouseChest
{
    public long Id { get; init; }
    public int HouseId { get; init; }
    public int Element { get; init; }
    public string Code { get; set; } = "";
    public long Kamas { get; set; }
    public long Key => -(4_000_000_000_000 + Id);
}

/// <summary>Who owns each house, its lock, its share and its chests.</summary>
internal static class Dofus2HouseStore
{
    private static readonly Lazy<ConcurrentDictionary<int, HouseDeed>> Deeds = new(() => new(Dofus2EstateDb.Read(
        "SELECT HouseId, AccountId, CharacterId, Owner, Price, Code, GuildId, GuildRights FROM Dofus2Houses;",
        r => new HouseDeed
        {
            HouseId = r.GetInt32(0), AccountId = r.GetInt64(1), CharacterId = r.GetInt64(2), Owner = r.GetString(3),
            Price = r.GetInt32(4), Code = r.GetString(5), GuildId = r.GetInt64(6), Rights = (HouseRights)r.GetInt64(7),
        }).ToDictionary(d => d.HouseId)), LazyThreadSafetyMode.PublicationOnly);

    private static readonly ConcurrentDictionary<(int House, int Element), HouseChest> Chests = new();

    public static HouseDeed? Of(int houseId) => Deeds.Value.GetValueOrDefault(houseId);

    public static List<HouseDeed> OfAccount(long accountId) =>
        Deeds.Value.Values.Where(d => d.AccountId == accountId).OrderBy(d => d.HouseId).ToList();

    public static List<HouseDeed> OfGuild(long guildId) => guildId == 0 ? []
        : Deeds.Value.Values.Where(d => d.GuildId == guildId).OrderBy(d => d.HouseId).ToList();

    /// <summary>The deed is put back as it is now if the move under way fails.</summary>
    public static void Keep(HouseDeed deed)
    {
        var (price, code, guild, rights) = (deed.Price, deed.Code, deed.GuildId, deed.Rights);
        Dofus2Ledger.Undo(() => (deed.Price, deed.Code, deed.GuildId, deed.Rights) = (price, code, guild, rights));
    }

    /// <summary>The same for a chest's kamas and code.</summary>
    public static void Keep(HouseChest chest)
    {
        var (code, kamas) = (chest.Code, chest.Kamas);
        Dofus2Ledger.Undo(() => (chest.Code, chest.Kamas) = (code, kamas));
    }

    private static void Put(int houseId, HouseDeed? deed)
    {
        var before = Of(houseId);
        Dofus2Ledger.Undo(() => Put(houseId, before));
        if (deed is null) Deeds.Value.TryRemove(houseId, out _);
        else Deeds.Value[houseId] = deed;
    }

    public static void Save(HouseDeed deed)
    {
        Dofus2EstateDb.Run("INSERT OR REPLACE INTO Dofus2Houses (HouseId, AccountId, CharacterId, Owner, Price, Code, GuildId, GuildRights) " +
                           "VALUES ($1, $2, $3, $4, $5, $6, $7, $8);",
            deed.HouseId, deed.AccountId, deed.CharacterId, deed.Owner, deed.Price, deed.Code, deed.GuildId, (long)deed.Rights);
        Put(deed.HouseId, deed);
    }

    public static void Remove(int houseId)
    {
        Dofus2EstateDb.Run("DELETE FROM Dofus2Houses WHERE HouseId = $1;", houseId);
        Put(houseId, null);
    }

    /// <summary>The chest an element of a house is, made the first time it is asked for.</summary>
    public static HouseChest ChestOf(int houseId, int element) => Chests.GetOrAdd((houseId, element), static at =>
    {
        HouseChest? Read() => Dofus2EstateDb.Read("SELECT Id, Code, Kamas FROM Dofus2HouseChests WHERE HouseId = $1 AND Element = $2;",
            r => new HouseChest { Id = r.GetInt64(0), HouseId = at.House, Element = at.Element, Code = r.GetString(1), Kamas = r.GetInt64(2) },
            at.House, at.Element).FirstOrDefault();
        if (Read() is { } known) return known;
        Dofus2EstateDb.Run("INSERT OR IGNORE INTO Dofus2HouseChests (HouseId, Element) VALUES ($1, $2);", at.House, at.Element);
        return Read()!;
    });

    public static void Save(HouseChest chest) =>
        Dofus2EstateDb.Run("UPDATE Dofus2HouseChests SET Code = $2, Kamas = $3 WHERE Id = $1;", chest.Id, chest.Code, chest.Kamas);

    /// <summary>The house a character was last inside of, for when it comes back connected in there.</summary>
    public static int VisitOf(long characterId) => Dofus2EstateDb.Read(
        "SELECT HouseId FROM Dofus2HouseVisits WHERE CharacterId = $1;", r => r.GetInt32(0), characterId).FirstOrDefault();

    public static void SaveVisit(long characterId, int houseId) =>
        Dofus2EstateDb.Run("INSERT OR REPLACE INTO Dofus2HouseVisits (CharacterId, HouseId) VALUES ($1, $2);", characterId, houseId);
}
